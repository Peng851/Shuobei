using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Shuobei {
    internal static partial class Desktop {
        // Classic TIM exposes the window as the focused UIA element, without a Win32
        // caret. Its windowless message editor reports its own focus via hit testing.
        internal sealed class TimDestination : IDisposable {
            internal enum Result { Ready, PasteSent, NoEditor, Changed, Busy, Unconfirmed }
            internal sealed class Editor {
                internal int[] Identity;
                internal System.Windows.Rect Bounds;
                internal bool Matches(Editor other){
                    return other!=null && Identity!=null && Identity.Length>0 && other.Identity!=null &&
                        System.Linq.Enumerable.SequenceEqual(Identity,other.Identity);
                }
            }
            [StructLayout(LayoutKind.Sequential)] struct Point { internal int X,Y; }
            [StructLayout(LayoutKind.Sequential)] struct Rect { internal int Left,Top,Right,Bottom; }
            [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rect rect);
            [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point pt);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
            [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint kind);

            readonly Target target;
            readonly uint pid;
            readonly WeChatDestination.Clicks clicks;
            readonly Task<Editor> atStop;
            volatile bool changed;
            bool pasteAttempted;
            internal static TimDestination Capture(Target t,WeChatDestination.Clicks listener){
                if(t.Window==IntPtr.Zero || t.Focus!=t.Window || !t.StillCurrent())return null;
                var cls=new System.Text.StringBuilder(96);
                GetClassName(t.Window,cls,cls.Capacity);
                uint process;
                if(cls.ToString()!="TXGuiFoundation" || WindowProcess(t.Window,out process)==0)return null;
                try{
                    using(var p=Process.GetProcessById((int)process)){
                        if(!String.Equals(p.ProcessName,"TIM",StringComparison.OrdinalIgnoreCase))return null;
                    }
                }catch(ArgumentException){return null;}catch(System.ComponentModel.Win32Exception){return null;}
                return new TimDestination(t,process,listener);
            }
            TimDestination(Target t,uint process,WeChatDestination.Clicks listener){
                target=t;pid=process;clicks=listener;
                if(clicks!=null)clicks.ActiveTim=this;
                atStop=Probe();
            }
            bool Current(){
                uint owner;
                return !changed && target.StillCurrent() && WindowProcess(target.Window,out owner)!=0 &&
                    owner==pid && IsWindowEnabled(target.Window);
            }
            // Pointer motion does not affect the target. A click elsewhere in the
            // same HWND can switch contacts while keeping the very same editor ID.
            internal void Click(IntPtr root,int x,int y,bool left){
                if(root!=target.Window)return;
                if(!left || atStop==null || atStop.Status!=TaskStatus.RanToCompletion ||
                    atStop.Result==null || !atStop.Result.Bounds.Contains(x,y))changed=true;
            }
            internal void Navigation(IntPtr? foreground=null){
                if((foreground??GetForegroundWindow())==target.Window)changed=true;
            }
            public void Dispose(){
                changed=true;
                if(clicks!=null && clicks.ActiveTim==this)clicks.ActiveTim=null;
            }
            internal static bool Eligible(bool edit,bool focused,bool enabled,bool password,bool writable,
                System.Windows.Rect area,System.Windows.Rect box){
                return edit && focused && enabled && !password && writable && !box.IsEmpty &&
                    area.Contains(box) && box.Width>=area.Width*.24 && box.Height>=22 &&
                    box.Bottom>=area.Top+area.Height*.65;
            }
            // Probe locations are only discovery hints. A positive hit must be a
            // writable, focused Edit belonging to this TIM window. Never read Value.
            Editor Inspect(){
                try{
                    Rect size;Point origin=new Point();
                    if(!Current() || !GetClientRect(target.Window,out size) || !ClientToScreen(target.Window,ref origin) ||
                        size.Right<=0 || size.Bottom<=0)return null;
                    var area=new System.Windows.Rect(origin.X,origin.Y,size.Right,size.Bottom);
                    int inset=Math.Min(76,size.Bottom/5);
                    int[] heights={(int)(size.Bottom*.875),size.Bottom-inset,(int)(size.Bottom*.79),
                        size.Bottom-Math.Min(114,size.Bottom/4),(int)(size.Bottom*.92)};
                    foreach(int y in heights){
                        if(!Current())return null;
                        var pt=new Point{X=origin.X+(int)(size.Right*.57),Y=origin.Y+y};
                        if(GetAncestor(WindowFromPoint(pt),2)!=target.Window)continue;
                        var e=AutomationElement.FromPoint(new System.Windows.Point(pt.X,pt.Y));
                        if(e==null)continue;
                        var info=e.Current;
                        if(info.ProcessId!=pid || info.ControlType!=ControlType.Edit || info.IsPassword)continue;
                        var bounds=info.BoundingRectangle;
                        if(!bounds.Contains(pt.X,pt.Y))continue;
                        object pattern;
                        bool writable=e.TryGetCurrentPattern(ValuePattern.Pattern,out pattern) &&
                            !((ValuePattern)pattern).Current.IsReadOnly;
                        if(!Eligible(true,info.HasKeyboardFocus,info.IsEnabled,info.IsPassword,writable,area,bounds))return null;
                        var id=e.GetRuntimeId();
                        if(id==null || id.Length==0 || !Current())return null;
                        return new Editor{Identity=id,Bounds=bounds};
                    }
                }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(ExternalException){}
                return null;
            }
            async Task<Editor> Probe(){
                var task=Task.Run((Func<Editor>)Inspect);
                try{return await Task.WhenAny(task,Task.Delay(900))==task?await task:null;}
                catch(Exception){return null;}
            }
            internal async Task<Result> Check(){
                var initial=await atStop;
                if(!Current())return Result.Changed;
                if(initial==null)return Result.NoEditor;
                var live=await Probe();
                if(!Current() || !initial.Matches(live))return Result.Changed;
                return Result.Ready;
            }
            internal async Task<Result> Fill(string text,Func<bool> blocked){
                if(pasteAttempted)return Result.Unconfirmed;
                if(blocked() || ModifiersDown())return Result.Busy;
                var status=await Check();
                if(status!=Result.Ready)return status;
                Func<bool> stop=()=>blocked() || !Current();
                if(stop())return Result.Changed;
                bool sent=false;
                bool ok=await Paste(target,text,false,null,()=>sent=true,stop,"",()=>{
                    if(pasteAttempted || stop())return false;
                    pasteAttempted=true;return true;
                });
                if(ok)return Result.PasteSent;
                if(sent)return Result.Unconfirmed;
                return Current()?Result.Busy:Result.Changed;
            }
        }
    }
}
