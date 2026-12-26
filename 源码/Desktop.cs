using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace Shuobei {
    internal static partial class Desktop {
        internal const int AltPressed = 0x8001, AltReleased = 0x8002, CancelPressed=0x8003, ChatNavigated=0x8004;
        internal sealed class RightAlt : IDisposable {
            delegate IntPtr Filter(int code, IntPtr msg, IntPtr data);
            [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type, Filter fn, IntPtr module, uint thread);
            [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
            [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
            [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
            readonly Filter callback;
            readonly Func<int> cancellableSession;
            readonly IntPtr window;
            readonly System.Threading.Thread worker;
            readonly TaskCompletionSource<System.Windows.Threading.Dispatcher> started=new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
            readonly System.Windows.Threading.Dispatcher pump;
            readonly System.Collections.Generic.Queue<Target> presses=new System.Collections.Generic.Queue<Target>();
            IntPtr hook;
            bool escapeHeld,received;
            volatile bool down,stopped;
            internal bool Held {get{return down;}}
            internal bool Running {get{return !stopped && worker.IsAlive;}}
            internal RightAlt(IntPtr hwnd,Func<int> getTicket){
                window=hwnd;callback=OnKey;cancellableSession=getTicket;
                worker=new System.Threading.Thread(Listen){Name="说呗 · 右 Alt",IsBackground=true};
                worker.SetApartmentState(System.Threading.ApartmentState.STA);
                worker.Start();
                pump=started.Task.GetAwaiter().GetResult();
            }
            // Windows dispatches low-level callbacks on the thread that installed the
            // hook. Keep this pump independent of UI rendering, audio and clipboard I/O.
            void Listen(){
                System.Windows.Threading.DispatcherTimer timer=null;
                try{
                    var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
                    if(!Install(false))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
                    timer.Tick+=delegate{Maintain();};
                    timer.Start();
                    started.TrySetResult(dispatcher);
                    System.Windows.Threading.Dispatcher.Run();
                }catch(Exception ex){started.TrySetException(ex);}
                finally{
                    stopped=true;
                    if(timer!=null)timer.Stop();
                    if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);
                    hook=IntPtr.Zero;
                }
            }
            void Maintain(){
                // Timeout removal is silent. A recent callback proves liveness only
                // for this interval. Renew after a quiet interval, without simulating input.
                if(!received)Install(false);
                received=false;
            }
            bool Install(bool resetKeys){
                if(stopped)return false;
                var next=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);
                if(next==IntPtr.Zero)return false;
                var prior=hook;hook=next;
                bool lost=prior!=IntPtr.Zero && !UnhookWindowsHookEx(prior);
                if(resetKeys || lost){
                    escapeHeld=false;
                    if(down){down=false;PostMessage(window,AltReleased,IntPtr.Zero,IntPtr.Zero);}
                }
                return true;
            }
            internal void Refresh(bool resetKeys){
                if(!Running)return;
                pump.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send,(Action)delegate{Install(resetKeys);});
            }
            IntPtr OnKey(int code, IntPtr msg, IntPtr data) {
                if(code<0 || stopped)return CallNextHookEx(hook,code,msg,data);
                received=true;
                int key=Marshal.ReadInt32(data);
                if(key==(int)Keys.Escape){
                    bool press=msg.ToInt32()==0x100 || msg.ToInt32()==0x104;
                    if(escapeHeld){if(!press)escapeHeld=false;return new IntPtr(1);}
                    int ticket=press && cancellableSession!=null ? cancellableSession():0;
                    if(ticket!=0 && !IsDown(Keys.ControlKey) && !IsDown(Keys.LWin) && !IsDown(Keys.RWin) &&
                         PostMessage(window,CancelPressed,new IntPtr(ticket),IntPtr.Zero)){
                        escapeHeld=true;return new IntPtr(1);
                    }
                }
                if(key!=(int)Keys.RMenu){
                    if((msg.ToInt32()==0x100 || msg.ToInt32()==0x104) &&
                        IsChatNavigation((Keys)key,(Marshal.ReadInt32(data,8)&0x20)!=0 || IsDown(Keys.Menu),
                            IsDown(Keys.LWin)||IsDown(Keys.RWin),IsDown(Keys.ControlKey)))PostMessage(window,ChatNavigated,GetForegroundWindow(),IntPtr.Zero);
                    return CallNextHookEx(hook,code,msg,data);
                }
                bool pressed=msg.ToInt32()==0x100 || msg.ToInt32()==0x104;
                if (down!=pressed) {
                    down=pressed;
                    if(pressed){
                        var atKey=Target.Current();
                        lock(presses){
                            if(PostMessage(window,AltPressed,new IntPtr(1),IntPtr.Zero))presses.Enqueue(atKey);
                        }
                    }else PostMessage(window,AltReleased,IntPtr.Zero,IntPtr.Zero);
                }
                return new IntPtr(1);
            }
            public void Dispose(){
                if(stopped)return;
                stopped=true;
                pump.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Send);
                if(!pump.CheckAccess())worker.Join(1000);
            }
            internal Target? TakePress(){lock(presses)return presses.Count==0?(Target?)null:presses.Dequeue();}
            internal static bool IsChatNavigation(Keys key,bool alt,bool win,bool ctrl){
                if(key==Keys.Tab || key==Keys.Escape)return !alt && !win;
                return ctrl && (key==Keys.F || key==Keys.K || key==Keys.Up || key==Keys.Down || (key>=Keys.D0 && key<=Keys.D9));
            }
        }
        [DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")] static extern uint WindowProcess(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder text,int max);
        internal static string AppName(IntPtr window) {
            uint pid; WindowProcess(window,out pid);
            try {
                string name; using(var p=Process.GetProcessById((int)pid)) name=p.ProcessName;
                if(String.Equals(name,"TIM",StringComparison.OrdinalIgnoreCase))return name+" · 即时聊天";
                var title=new System.Text.StringBuilder(256);GetWindowText(window,title,title.Capacity);
                string match=(name+" "+title).ToLowerInvariant(), scene="通用写作";
                if(System.Text.RegularExpressions.Regex.IsMatch(match,"outlook|gmail|邮箱|邮件|thunderbird"))scene="电子邮件";
                else if(System.Text.RegularExpressions.Regex.IsMatch(match,"wechat|weixin|微信|slack|teams|飞书|钉钉|discord|telegram"))scene="即时聊天";
                else if(System.Text.RegularExpressions.Regex.IsMatch(match,"winword|wps|word 文档|notion|docs.google|文档"))scene="文档写作";
                else if(System.Text.RegularExpressions.Regex.IsMatch(match,"code.exe|visual studio|pycharm|terminal|powershell|github"))scene="技术文本";
                return name+" · "+scene;
            } catch { return ""; }
        }
        internal static string Selected(Target target) {
            if (!target.StillCurrent()) return "";
            try {
                var e=AutomationElement.FocusedElement; object pattern;
                if(e==null || e.Current.IsPassword || !e.TryGetCurrentPattern(TextPattern.Pattern,out pattern)) return "";
                var selected=((TextPattern)pattern).GetSelection();
                if(selected.Length!=1) return "";
                string value=selected[0].GetText(12001);
                return value.Length<=12000 && target.StillCurrent() ? value : "";
            } catch { return ""; }
        }
        internal static string Nearby(Target target) {
            if(!target.StillCurrent())return "";
            try {
                var e=AutomationElement.FocusedElement;object p;
                if(e==null||e.Current.IsPassword||!e.TryGetCurrentPattern(TextPattern.Pattern,out p))return "";
                var r=((TextPattern)p).GetSelection();if(r.Length!=1)return "";
                var left=r[0].Clone();var right=r[0].Clone();
                var start=System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
                var end=System.Windows.Automation.Text.TextPatternRangeEndpoint.End;
                var unit=System.Windows.Automation.Text.TextUnit.Character;
                left.MoveEndpointByRange(end,r[0],start);left.MoveEndpointByUnit(start,unit,-120);
                right.MoveEndpointByRange(start,r[0],end);right.MoveEndpointByUnit(end,unit,60);
                return target.StillCurrent()?left.GetText(120)+"｜"+right.GetText(60):"";
            }catch{return "";}
        }
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThread state);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(Keys key);
        [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [StructLayout(LayoutKind.Sequential)] struct GuiThread {
            internal int size, flags;
            internal IntPtr active, focus, capture, menu, move, caret;
            internal int left, top, right, bottom;
        }
        [StructLayout(LayoutKind.Sequential)] struct Keyboard {
            internal ushort key, scan; internal uint flags, time; internal UIntPtr extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mouse {
            internal int x, y; internal uint data, flags, time; internal UIntPtr extra;
        }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion {
            [FieldOffset(0)] internal Keyboard key;
            [FieldOffset(0)] internal Mouse mouse;
        }
        [StructLayout(LayoutKind.Sequential)] struct INPUT {
            internal uint type; internal InputUnion data;
        }
        internal static bool IsDown(Keys k) { return (GetAsyncKeyState(k) & 0x8000) != 0; }
        internal static bool ModifiersDown() {
            return IsDown(Keys.ControlKey) || IsDown(Keys.Menu) || IsDown(Keys.ShiftKey) ||
                   IsDown(Keys.LWin) || IsDown(Keys.RWin);
        }

        internal struct Target {
            internal IntPtr Window, Focus, Caret;
            internal int CaretX,CaretY,CaretWidth,CaretHeight;
            internal bool HasInsertionCaret {
                get{return Focus!=IntPtr.Zero && Caret==Focus && CaretWidth>0 && CaretHeight>0;}
            }
            internal bool SameCaret(Target other){
                return HasInsertionCaret && Window==other.Window && Focus==other.Focus && Caret==other.Caret &&
                    CaretX==other.CaretX && CaretY==other.CaretY && CaretWidth==other.CaretWidth && CaretHeight==other.CaretHeight;
            }
            internal bool SameWeChatPosition(Target other){
                // Qt's small IME caret can be recreated and rounded to another pixel.
                return HasInsertionCaret && other.HasInsertionCaret && Window==other.Window && Focus==other.Focus &&
                    Math.Abs((long)CaretX-other.CaretX)<=4 && Math.Abs((long)CaretY-other.CaretY)<=4;
            }
            internal static Target Current() {
                IntPtr hwnd = GetForegroundWindow();
                var info = new GuiThread { size = Marshal.SizeOf(typeof(GuiThread)) };
                uint tid = hwnd == IntPtr.Zero ? 0 : GetWindowThreadProcessId(hwnd, IntPtr.Zero);
                bool got = tid != 0 && GetGUIThreadInfo(tid, ref info);
                return new Target {Window=hwnd,Focus=got?info.focus:IntPtr.Zero,Caret=got?info.caret:IntPtr.Zero,
                    CaretX=info.left,CaretY=info.top,CaretWidth=info.right-info.left,CaretHeight=info.bottom-info.top};
            }
            internal bool StillCurrent() {
                var now = Current();
                return Window != IntPtr.Zero && Window == now.Window && Focus == now.Focus;
            }
        }

        internal static bool TypeText(Target target, string text,Action sent=null,Func<bool> permitSend=null) {
            // WM_CHAR text packets do not trigger the virtual Enter key in chat apps.
            var events = new INPUT[text.Length * 2];
            for (int i = 0; i < text.Length; i++) {
                events[2*i].type = events[2*i+1].type = 1;
                events[2*i].data.key.scan = events[2*i+1].data.key.scan = text[i];
                events[2*i].data.key.flags = 4;        // KEYEVENTF_UNICODE
                events[2*i+1].data.key.flags = 4 | 2; // KEYEVENTF_KEYUP
            }
            if(events.Length==0 || ModifiersDown() || !target.StillCurrent() || (permitSend!=null&&!permitSend()))return false;
            uint count=SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(INPUT)));
            if(count>0 && sent!=null)sent();
            return count==(uint)events.Length;
        }
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,System.Text.StringBuilder name,int length);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowStyle(IntPtr h,int index);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        internal sealed class InputField {
            internal bool Native,WeChatCaret,WeChatClicked,Chromium,Composer,ChromiumCombo;
            internal bool RichValue {get{return Composer || ChromiumCombo;}}
            internal int[] Identity;
        }
        internal static bool IsCodexWindow(IntPtr window){
            uint pid;
            if(window==IntPtr.Zero || WindowProcess(window,out pid)==0)return false;
            try{using(var process=Process.GetProcessById((int)pid)){
                return String.Equals(process.ProcessName,"ChatGPT",StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(process.ProcessName,"Codex",StringComparison.OrdinalIgnoreCase);
            }}catch(ArgumentException){return false;}
        }
        internal static bool IsFigmaWindow(IntPtr window){
            uint pid;
            if(window==IntPtr.Zero || WindowProcess(window,out pid)==0)return false;
            try{using(var p=Process.GetProcessById((int)pid)){
                return String.Equals(p.ProcessName,"Figma",StringComparison.OrdinalIgnoreCase);
            }}catch(ArgumentException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
        }
        internal static bool IsWeChatWindow(IntPtr window){
            uint pid;if(window==IntPtr.Zero || WindowProcess(window,out pid)==0)return false;
            try{using(var p=Process.GetProcessById((int)pid)){
                return String.Equals(p.ProcessName,"Weixin",StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(p.ProcessName,"WeChat",StringComparison.OrdinalIgnoreCase);
            }}catch(ArgumentException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
        }
        static bool ComposerClass(string name){
            return Array.IndexOf((name??"").Split(' '),"ProseMirror")>=0;
        }
        static bool BelongsToWindow(AutomationElement e,IntPtr window){
            for(int i=0;e!=null && i<64;i++,e=TreeWalker.RawViewWalker.GetParent(e)){
                if(e.Current.NativeWindowHandle==window.ToInt64())return true;
            }
            return false;
        }
        // A null result means Windows could not identify the focused control. An empty
        // InputField means it positively identified a different control in this window.
        static InputField InspectComposer(Target target){
            try{
                var e=AutomationElement.FocusedElement;
                if(e==null || !e.Current.HasKeyboardFocus || !target.StillCurrent())return null;
                AutomationElement editor=null;
                for(int depth=0;e!=null && depth<64;depth++,e=TreeWalker.RawViewWalker.GetParent(e)){
                    var info=e.Current;
                    if(editor==null && ComposerClass(info.ClassName) && info.FrameworkId=="Chrome")editor=e;
                    if(info.NativeWindowHandle!=target.Window.ToInt64())continue;
                    if(!target.StillCurrent())return null;
                    if(editor==null || editor.Current.IsPassword || !editor.Current.IsEnabled)return new InputField();
                    object v;
                    if(editor.TryGetCurrentPattern(ValuePattern.Pattern,out v)){
                        if(((ValuePattern)v).Current.IsReadOnly)return new InputField();
                    }else{
                        if(!editor.TryGetCurrentPattern(TextPattern.Pattern,out v))return null;
                        var ranges=((TextPattern)v).GetSelection();
                        if(ranges.Length!=1 || !Object.Equals(ranges[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute),false))return null;
                    }
                    return new InputField{Chromium=true,Composer=true,Identity=editor.GetRuntimeId()};
                }
            }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(ExternalException){}
            return null;
        }
        internal static AutomationElement FocusedField(InputField field){
            var e=AutomationElement.FocusedElement;
            if(e==null || e.Current.IsPassword || !e.Current.HasKeyboardFocus)return null;
            for(int depth=0;e!=null && depth<64;depth++,e=TreeWalker.RawViewWalker.GetParent(e)){
                if(System.Linq.Enumerable.SequenceEqual(field.Identity,e.GetRuntimeId()))return e;
                if(!field.Composer || e.Current.ControlType==ControlType.Window)break;
            }
            return null;
        }
        static bool IsNativeText(IntPtr h){
            var name=new System.Text.StringBuilder(160);GetClassName(h,name,name.Capacity);
            string cls=name.ToString();
            return cls.Equals("Edit",StringComparison.OrdinalIgnoreCase)||cls.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)||cls.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase);
        }
        static bool IsWeChatHost(Target target,AutomationElement.AutomationElementInformation info){
            if(info.ControlType!=ControlType.Window && info.ControlType!=ControlType.Pane)return false;
            if(info.NativeWindowHandle!=target.Focus.ToInt64() && info.NativeWindowHandle!=target.Window.ToInt64())return false;
            var cls=new System.Text.StringBuilder(128);GetClassName(target.Focus,cls,cls.Capacity);
            if(!cls.ToString().StartsWith("Qt",StringComparison.Ordinal) || !cls.ToString().Contains("QWindow"))return false;
            uint pid;WindowProcess(target.Focus,out pid);
            if(pid!=info.ProcessId)return false;
            using(var process=Process.GetProcessById((int)pid)){
                return String.Equals(process.ProcessName,"Weixin",StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(process.ProcessName,"WeChat",StringComparison.OrdinalIgnoreCase);
            }
        }
        static InputField FocusedEditor(Target target,bool allowChatClick=false){
            try{
                if(!target.StillCurrent())return null;
                var element=AutomationElement.FocusedElement;
                if(element==null)return null;
                var info=element.Current;
                if(!info.IsEnabled || info.IsPassword)return null;
                // In opaque Qt windows the focused HWND owns the insertion caret. UIA
                // may expose only the window, including while it is rebuilding its tree.
                if((target.HasInsertionCaret || allowChatClick) && IsWeChatHost(target,info)){
                    if(target.SameWeChatPosition(Target.Current()))return new InputField{WeChatCaret=true};
                    if(allowChatClick && !target.HasInsertionCaret && target.Focus==target.Window && target.StillCurrent() && info.HasKeyboardFocus)
                        return new InputField{WeChatClicked=true};
                }
                if(!info.HasKeyboardFocus)return null;
                object pattern;
                bool writable=false;
                bool valueEditor=info.ControlType==ControlType.Edit || info.ControlType==ControlType.Document || info.ControlType==ControlType.Custom;
                if(valueEditor && element.TryGetCurrentPattern(ValuePattern.Pattern,out pattern))
                    writable=!((ValuePattern)pattern).Current.IsReadOnly;
                else if(element.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                    // Chromium can expose contenteditable as a Group. The text range
                    // at the caret reports writability independently of the role.
                    var range=((TextPattern)pattern).GetSelection();
                    if(range.Length==1)writable=Object.Equals(range[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute),false);
                }
                if(!writable)return null;
                if(!target.StillCurrent())return null;
                int[] id=element.GetRuntimeId();
                bool rich=ComposerClass(info.ClassName);
                return id!=null&&id.Length>0?new InputField{Identity=id,Chromium=info.FrameworkId=="Chrome" || rich,
                    // Figma comments expose an editable ARIA combobox. A plain dropdown
                    // never reaches this point: we still require a writable text range.
                    ChromiumCombo=info.FrameworkId=="Chrome" && info.ControlType==ControlType.ComboBox,
                    Composer=rich && info.FrameworkId=="Chrome" && BelongsToWindow(element,target.Window)}:null;
            }catch(Exception){return null;}
        }
        internal static async Task<InputField> Identify(Target target,InputField onTimeout=null,bool allowChatClick=false){
            if(target.Focus==IntPtr.Zero || !target.StillCurrent())return null;
            if(IsNativeText(target.Focus)){
                // ES_READONLY and ES_PASSWORD are also respected by hosted native edits.
                return IsWindowEnabled(target.Focus)&&(GetWindowStyle(target.Focus,-16)&0x820)==0?new InputField{Native=true}:null;
            }
            var probe=Task.Run(()=>{
                if(IsCodexWindow(target.Window)){
                    var chat=InspectComposer(target);if(chat!=null && chat.Composer)return chat;
                }
                return FocusedEditor(target,allowChatClick);
            });
            return await Task.WhenAny(probe,Task.Delay(1200))==probe?await probe:onTimeout;
        }
        internal enum WeChatResult { Inserted, PasteSent, WindowChanged, FieldChanged, NoCaret, CaretLost, SelectionChanged, Busy, Unconfirmed }
        internal sealed class WeChatDestination : IDisposable {
            readonly Target start;
            readonly string caption;
            readonly Stopwatch age=Stopwatch.StartNew();
            Target anchor;
            internal bool IsOriginalForeground {get{return GetForegroundWindow()==start.Window;}}
            readonly uint process;
            bool changedField;
            long textClickUntil=-1;
            int textClickY;
            delegate IntPtr MouseFilter(int code,IntPtr msg,IntPtr data);
            readonly Clicks clicks;
            readonly long clickAtStop;
            internal bool UsedComposerClick {get;private set;}
            [StructLayout(LayoutKind.Sequential)] struct Point {internal int X,Y;}
            [StructLayout(LayoutKind.Sequential)] struct CursorInfo {internal int size,flags;internal IntPtr cursor;internal Point position;}
            [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
            [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance,IntPtr id);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
            [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd,ref Point point);
            [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int kind,MouseFilter callback,IntPtr module,uint thread);
            [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
            [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
            [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flag);
            static string Caption(IntPtr h){
                var s=new System.Text.StringBuilder(512);GetWindowText(h,s,s.Capacity);return s.ToString();
            }
            // Only a real click in the lower text area of the main Qt chat can attest to
            // a focused composer when neither MSAA nor UI Automation exposes the editor.
            internal sealed class Clicks : IDisposable {
                readonly MouseFilter callback;
                readonly IntPtr hook;
                readonly IntPtr textCursor=LoadCursor(IntPtr.Zero,new IntPtr(32513));
                readonly uint ownProcess;
                IntPtr window;
                uint owner;
                long version;
                Rectangle bounds;
                internal WeChatDestination Active;
                internal TimDestination ActiveTim;
                internal bool Listening {get{return hook!=IntPtr.Zero;}}
                [StructLayout(LayoutKind.Sequential)] struct Rectangle {internal int Left,Top,Right,Bottom;}
                [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rectangle rect);
                internal Clicks(){
                    using(var p=Process.GetCurrentProcess())ownProcess=(uint)p.Id;
                    callback=OnMouse;
                    hook=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);
                }
                internal void Navigation(IntPtr foreground){
                    if(ActiveTim!=null)ActiveTim.Navigation(foreground);
                    if(window==foreground)Clear();
                    if(Active!=null && Active.start.Window==foreground)Active.changedField=true;
                }
                void Clear(){if(window!=IntPtr.Zero){window=IntPtr.Zero;version++;}}
                internal long Proof(Target target){
                    if(!Listening || window==IntPtr.Zero || target.Window!=window || target.Focus!=window)return 0;
                    uint pid;Rectangle current;
                    if(WindowProcess(window,out pid)==0 || pid!=owner || !GetClientRect(window,out current) ||
                        current.Right!=bounds.Right || current.Bottom!=bounds.Bottom){Clear();return 0;}
                    return version;
                }
                static bool IsMainChat(IntPtr root){
                    if(!IsWeChatWindow(root))return false;
                    var cls=new System.Text.StringBuilder(96);GetClassName(root,cls,cls.Capacity);
                    if(!cls.ToString().StartsWith("Qt",StringComparison.Ordinal) || !cls.ToString().Contains("QWindow"))return false;
                    string title=Caption(root);
                    return title=="微信" || title=="Weixin" || title=="WeChat";
                }
                IntPtr OnMouse(int code,IntPtr msg,IntPtr data){
                    int message=msg.ToInt32();
                    if(code>=0 && (message==0x201 || message==0x204 || message==0x207 || message==0x20b)){
                        var screen=(Point)Marshal.PtrToStructure(data,typeof(Point));
                        var root=GetAncestor(WindowFromPoint(screen),2);
                        // The non-activating dictation checkmark is another way to end speech.
                        uint pid;
                        if(root!=IntPtr.Zero && WindowProcess(root,out pid)!=0 &&
                            (pid!=ownProcess || (GetWindowStyle(root,-20)&0x08000000)==0)){
                            if(ActiveTim!=null)ActiveTim.Click(root,screen.X,screen.Y,message==0x201);
                            var cursor=new CursorInfo{size=Marshal.SizeOf(typeof(CursorInfo))};
                            bool beam=message==0x201 && GetCursorInfo(ref cursor) && cursor.cursor==textCursor &&
                                Math.Abs((long)cursor.position.X-screen.X)<=4 && Math.Abs((long)cursor.position.Y-screen.Y)<=4;
                            Point client=screen;Rectangle box;
                            bool composer=false;
                            if(beam && ScreenToClient(root,ref client) && GetClientRect(root,out box) &&
                                client.X>=box.Right*0.30 && client.X<box.Right && client.Y>=box.Bottom*0.76 && client.Y<box.Bottom &&
                                IsMainChat(root)){
                                composer=true;
                                if(window!=root){Clear();version++;window=root;WindowProcess(root,out owner);}
                                bounds=box;
                            }else Clear();
                            if(Active!=null && root==Active.start.Window)Active.OnChatClick(message,screen,beam,composer);
                        }
                    }
                    return CallNextHookEx(hook,code,msg,data);
                }
                public void Dispose(){if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);Clear();Active=null;}
            }
            internal WeChatDestination(Target start,Clicks clicks){
                this.start=start;anchor=start;caption=Caption(start.Window);WindowProcess(start.Window,out process);
                this.clicks=clicks;clickAtStop=clicks.Proof(start);clicks.Active=this;
            }
            void OnChatClick(int message,Point pt,bool textPointer,bool composer){
                if(changedField)return;
                if(!anchor.HasInsertionCaret && composer && clickAtStop!=0 && clicks.Proof(start)==clickAtStop)return;
                bool onRow=anchor.HasInsertionCaret && ScreenToClient(anchor.Focus,ref pt) &&
                    Math.Abs((long)pt.Y-anchor.CaretY)<=24;
                if(message==0x201 && onRow && textPointer){
                    textClickY=pt.Y;textClickUntil=age.ElapsedMilliseconds+900;
                }else if(!onRow || Math.Abs((long)pt.X-anchor.CaretX)>32)changedField=true;
            }
            public void Dispose(){if(clicks.Active==this)clicks.Active=null;}
            internal void Observe(Target now){
                if(now.Window!=start.Window){
                    // A foreground change suspends delivery. Revalidate the original window on return.
                    // Navigation inside this chat remains latched, including while it regains focus.
                    if(!clicks.Listening)changedField=true;
                    return;
                }
                if(!changedField && !anchor.HasInsertionCaret && now.HasInsertionCaret &&
                    (start.Focus==IntPtr.Zero || start.Focus==now.Focus))anchor=now;
                if(!changedField && textClickUntil>=age.ElapsedMilliseconds && now.HasInsertionCaret &&
                    now.Focus==anchor.Focus && Math.Abs((long)now.CaretY-textClickY)<=24)anchor=now;
                // Missing samples (including a zero focus HWND) carry no evidence of a new field.
                if(!now.HasInsertionCaret && !clicks.Listening && anchor.HasInsertionCaret)changedField=true;
            }
            internal async Task<WeChatResult> Fill(string text,InputField initial,string selection,Func<bool> blocked){
                var wait=Stopwatch.StartNew();var reason=WeChatResult.NoCaret;
                do{
                    var here=Target.Current();Observe(here);
                    if(changedField)return WeChatResult.FieldChanged;
                    if(here.Window!=start.Window || here.Focus==IntPtr.Zero){await Task.Delay(75);continue;}
                    uint pid;WindowProcess(here.Window,out pid);
                    if(pid!=process)return WeChatResult.WindowChanged;
                    if(Caption(start.Window)!=caption){reason=WeChatResult.WindowChanged;await Task.Delay(75);continue;}
                    if(blocked() || ModifiersDown()){reason=WeChatResult.Busy;await Task.Delay(75);continue;}
                    // A previously identified opaque Qt chat exposes no editable UIA element.
                    // Its own native caret is sufficient evidence when the original HWND is focused again.
                    var timeoutField=initial!=null && initial.WeChatCaret && anchor.SameWeChatPosition(here)?initial:null;
                    bool clicked=clickAtStop!=0 && clicks.Proof(here)==clickAtStop && !anchor.HasInsertionCaret && !here.HasInsertionCaret;
                    var live=await Identify(here,timeoutField,clicked);
                    if(live!=null && here.StillCurrent()){
                        if(live.WeChatClicked){
                            if(!clicked || clicks.Proof(here)!=clickAtStop || (initial!=null && !initial.WeChatClicked))return WeChatResult.FieldChanged;
                        }else if(live.WeChatCaret){
                            if(initial!=null && !initial.WeChatCaret)return WeChatResult.FieldChanged;
                            if(anchor.HasInsertionCaret && !anchor.SameWeChatPosition(here)){
                                reason=WeChatResult.FieldChanged;await Task.Delay(75);continue;
                            }
                            if(!anchor.HasInsertionCaret){reason=WeChatResult.NoCaret;await Task.Delay(75);continue;}
                        }else if(initial==null || initial.WeChatCaret || initial.Native!=live.Native ||
                            (initial.Native?start.Focus!=here.Focus:!System.Linq.Enumerable.SequenceEqual(initial.Identity,live.Identity))){
                            return WeChatResult.FieldChanged;
                        }
                        if(selection.Length!=0){
                            var get=Task.Run(()=>Selected(here));
                            if(await Task.WhenAny(get,Task.Delay(900))!=get || await get!=selection)return WeChatResult.SelectionChanged;
                        }
                        Func<bool> stop=()=>blocked() || !IsOriginalForeground || changedField || Caption(start.Window)!=caption;
                        if(live.Native){
                            if(!stop() && await Deliver(here,text,live))return WeChatResult.Inserted;
                        }else{
                            bool sent=false;
                            bool opaque=live.WeChatCaret || live.WeChatClicked;
                            Func<bool> permit=live.WeChatClicked?(Func<bool>)(()=>clicks.Proof(Target.Current())==clickAtStop && !changedField):null;
                            if(await Paste(here,text,live.WeChatCaret,opaque?null:live,()=>sent=true,stop,selection,permit)){
                                UsedComposerClick=live.WeChatClicked;
                                return opaque?WeChatResult.PasteSent:WeChatResult.Inserted;
                            }
                            if(sent)return WeChatResult.Unconfirmed;
                        }
                        reason=WeChatResult.Busy;
                    }
                    await Task.Delay(75);
                }while(wait.ElapsedMilliseconds<4000);
                if(!IsOriginalForeground)return WeChatResult.WindowChanged;
                return reason==WeChatResult.NoCaret && anchor.HasInsertionCaret?WeChatResult.CaretLost:reason;
            }
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,IntPtr w,string text,uint flags,uint timeout,out UIntPtr result);
        [DllImport("ole32.dll")] static extern int OleGetClipboard(out System.Runtime.InteropServices.ComTypes.IDataObject obj);
        [DllImport("ole32.dll")] static extern int OleSetClipboard(System.Runtime.InteropServices.ComTypes.IDataObject obj);
        internal sealed class DraftState {
            public string Value;
            public bool HasCaretReadback,MatchesAtCaret,HasSelection,SelectedExpected;
            public int CaretOffset=-1;
            internal System.Windows.Rect Bounds;
        }
        static string LineFeeds(string text){return text.Replace("\r\n","\n").Replace('\r','\n');}
        static string RichText(string value){
            return System.Text.RegularExpressions.Regex.Replace(value.Replace('\u00a0',' ').Replace("\u200b",""),"\n{2,}","\n");
        }
        static DraftState ReadDraft(Target target,InputField field,string expected,DraftState before){
            try{
                if(!target.StillCurrent())return null;
                var e=FocusedField(field);
                if(e==null || !e.Current.IsEnabled || e.Current.IsPassword)return null;
                var state=new DraftState();object pattern;
                if(field.ChromiumCombo)state.Bounds=e.Current.BoundingRectangle;
                // Only examine the focused editor. These local checks never enter history or a cloud request.
                if((field.RichValue || e.Current.ControlType==ControlType.Edit) && e.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)){
                    var v=((ValuePattern)pattern).Current;
                    if(v.IsReadOnly)return null;
                    string value=v.Value;
                    if(value!=null && value.Length<=65536)state.Value=LineFeeds(value);
                    // For a rich combo, get a baseline caret as well. Its Value can lag
                    // behind the rendered draft, especially when a mention is present.
                    if(field.ChromiumCombo){
                        if(before!=null && ChangedDraft(before.Value,state.Value,expected,true))return target.StillCurrent()?state:null;
                    }else if(!String.IsNullOrEmpty(state.Value) && (before==null
                        ? state.Value.IndexOf(expected,StringComparison.Ordinal)<0
                        : before.Value!=null && (!before.SelectedExpected || ChangedDraft(before.Value,state.Value,expected,field.Composer))))
                        return target.StillCurrent()?state:null;
                }
                try{
                    if(e.TryGetCurrentPattern(TextPattern.Pattern,out pattern))ReadCaret((TextPattern)pattern,expected,state);
                }catch(InvalidOperationException){ /* The value can still confirm delivery. */ }
                return target.StillCurrent()?state:null;
            }catch(Exception){return null;}
        }
        static void ReadCaret(TextPattern pattern,string expected,DraftState state){
            var selection=pattern.GetSelection();
            if(selection.Length!=1)return;
            var start=System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
            var end=System.Windows.Automation.Text.TextPatternRangeEndpoint.End;
            var unit=System.Windows.Automation.Text.TextUnit.Character;
            var range=selection[0].Clone();
            state.HasSelection=range.CompareEndpoints(start,range,end)!=0;
            int limit=expected.Length*2+8;
            state.SelectedExpected=state.HasSelection && LineFeeds(range.GetText(limit))==expected;
            range.MoveEndpointByRange(start,range,end);
            range.MoveEndpointByUnit(start,unit,-(expected.Length+2));
            state.MatchesAtCaret=LineFeeds(range.GetText(limit)).EndsWith(expected,StringComparison.Ordinal);
            if(state.MatchesAtCaret){
                range.MoveEndpointByRange(start,range,end);
                state.CaretOffset=-range.MoveEndpointByUnit(start,unit,-1000000);
            }
            state.HasCaretReadback=true;
        }
        static async Task<DraftState> ReadDraftAsync(Target target,InputField field,string expected,DraftState before=null){
            var probe=Task.Run(()=>ReadDraft(target,field,expected,before));
            return await Task.WhenAny(probe,Task.Delay(field.Composer?1600:800))==probe?await probe:null;
        }
        internal static bool InsertedValue(string before,string after,string text){
            if(before==null || after==null || before==after || text.Length==0 || after.Length<text.Length)return false;
            int removed=before.Length+text.Length-after.Length;
            if(removed<0)return false;
            int common=Math.Min(before.Length,after.Length),prefix=0,suffix=0;
            while(prefix<common && before[prefix]==after[prefix])prefix++;
            while(suffix<common && before[before.Length-1-suffix]==after[after.Length-1-suffix])suffix++;
            // Inserting at any point in this interval preserves both sides, including when a selection was replaced.
            int first=Math.Max(0,after.Length-text.Length-suffix);
            int last=Math.Min(prefix,after.Length-text.Length);
            return first<=last && after.IndexOf(text,first,last-first+text.Length,StringComparison.Ordinal)>=0;
        }
        static bool ChangedDraft(string before,string after,string text,bool rich){
            if(InsertedValue(before,after,text))return true;
            return rich && before!=null && after!=null && before!=after &&
                InsertedValue(RichText(before),RichText(after),RichText(text));
        }
        internal static bool DraftConfirms(InputField field,string text,DraftState before,DraftState after){
            if(before==null || after==null)return false;
            if(before.Value!=null && after.Value!=null && (before.Value.Length>0 || after.Value.Length>0)){
                if(ChangedDraft(before.Value,after.Value,text,field.RichValue))return true;
                if(before.Value==after.Value && before.SelectedExpected && after.MatchesAtCaret && !after.HasSelection)return true;
                if(!field.ChromiumCombo)return false;
            }
            return before.HasCaretReadback && after.HasCaretReadback && after.MatchesAtCaret &&
                (!before.MatchesAtCaret || before.CaretOffset!=after.CaretOffset || (before.HasSelection && !after.HasSelection));
        }
        internal static bool SameComment(InputField a,InputField b){
            return a!=null && b!=null && a.ChromiumCombo && b.ChromiumCombo &&
                a.Identity!=null && a.Identity.Length!=0 && b.Identity!=null &&
                System.Linq.Enumerable.SequenceEqual(a.Identity,b.Identity);
        }
        // Recreated controls are read only. Require both a matching footprint and
        // the exact insertion delta. Never send another paste to a replacement.
        internal static bool RebuiltCommentConfirms(DraftState before,DraftState after,string text){
            if(before==null || after==null || before.Value==null || after.Value==null)return false;
            var a=before.Bounds;var b=after.Bounds;
            return !a.IsEmpty && !b.IsEmpty && a.Width>0 && b.Width>0 && a.Height>0 && b.Height>0 &&
                Math.Abs(a.Left-b.Left)<=8 && Math.Abs(a.Width-b.Width)<=12 &&
                (Math.Abs(a.Top-b.Top)<=8 || Math.Abs(a.Bottom-b.Bottom)<=8) &&
                ChangedDraft(before.Value,after.Value,text,true);
        }
        internal sealed class CommentAttempt {
            internal bool Recovered,Sent,Rebuilt,ReadBack,Changed;
            internal string Report(){
                if(!Sent)return "未发出粘贴";
                if(Rebuilt)return "评论框重建后已核对新增文字";
                if(Changed)return "已发出粘贴，草稿有变化但未匹配全文";
                if(ReadBack)return "已发出粘贴，未检测到草稿变化";
                return "已发出粘贴，无法读回原评论框";
            }
        }
        internal static async Task<ComposerDelivery> FillComment(Target target,InputField expected,string text,
            string selection,CommentAttempt attempt,Func<bool> cancelled){
            // Retry only a preflight that did not issue Ctrl+V. Even a partial
            // SendInput can deliver V, so the sent flag is sticky across failures.
            try{
                for(int pass=0;pass<2;pass++){
                    if(pass>0)await Task.Delay(120);
                    if(cancelled() || !target.StillCurrent() || ModifiersDown())break;
                    var live=await Identify(target);
                    if(live!=null && !SameComment(expected,live))break;
                    if(live==null)continue;
                    if(await Paste(target,text,false,live,()=>attempt.Sent=true,cancelled,selection,comment:attempt))
                        return ComposerDelivery.Confirmed;
                    if(attempt.Sent)break;
                }
            }catch(Exception){ /* Keep a recovery card even if the UIA provider exits. */ }
            return attempt.Sent?ComposerDelivery.Unconfirmed:ComposerDelivery.NoEditor;
        }
        static async Task<bool> ConfirmPaste(Target target,InputField field,string text,DraftState before,CommentAttempt comment=null){
            var elapsed=Stopwatch.StartNew();
            do{
                await Task.Delay(80);
                if(!target.StillCurrent()){
                    if(comment!=null && elapsed.ElapsedMilliseconds<500)continue;
                    return false;
                }
                var after=await ReadDraftAsync(target,field,text,before);
                if(DraftConfirms(field,text,before,after))return true;
                if(comment!=null){
                    if(after!=null && before.Value!=null && after.Value!=null){
                        comment.ReadBack=true;
                        comment.Changed|=before.Value!=after.Value;
                    }else if(after==null && target.StillCurrent()){
                        var replacement=await Identify(target);
                        if(replacement!=null && replacement.ChromiumCombo && !SameComment(field,replacement)){
                            var draft=await ReadDraftAsync(target,replacement,text,before);
                            if(RebuiltCommentConfirms(before,draft,text)){
                                comment.Rebuilt=true;return true;
                            }
                        }
                    }
                }
            }while(elapsed.ElapsedMilliseconds<(field.Composer?4800:2200));
            return false;
        }
        internal enum ComposerDelivery { NoEditor, Confirmed, NotSent, Unconfirmed, KeysHeld, FocusUnavailable, DraftUnavailable, SelectionChanged, ChannelBusy, InputRejected }
        internal static string DeliveryReason(ComposerDelivery result){
            switch(result){
                case ComposerDelivery.KeysHeld:return "快捷键或修饰键仍按下";
                case ComposerDelivery.FocusUnavailable:return "未能确认消息框焦点";
                case ComposerDelivery.DraftUnavailable:return "暂时无法核对输入框内容";
                case ComposerDelivery.SelectionChanged:return "未能确认原来选中的文字";
                case ComposerDelivery.ChannelBusy:return "剪贴板写入通道正忙";
                case ComposerDelivery.InputRejected:return "未能向已选消息框发送输入";
                default:return "未能写入";
            }
        }
        // A timed-out clipboard worker must never send a paste after another method has taken over.
        sealed class SendPermit {
            int state; // 0 = available, 1 = send claimed, 2/3 = closed without/with claim
            internal bool Claim(){return System.Threading.Interlocked.CompareExchange(ref state,1,0)==0;}
            internal void Unused(){System.Threading.Interlocked.CompareExchange(ref state,0,1);}
            internal bool Close(){
                for(;;){int old=System.Threading.Volatile.Read(ref state);
                    if(old>=2 || System.Threading.Interlocked.CompareExchange(ref state,old+2,old)==old)return (old&1)!=0;}
            }
            internal bool Closed {get{return System.Threading.Volatile.Read(ref state)>=2;}}
        }
        static int clipboardWorker;
        internal static async Task<ComposerDelivery> FillComposer(IntPtr window,string text,string expectedSelection,Func<bool> cancelled,Func<bool> keyHeld=null,bool preserveSelection=false,InputField atStop=null){
            var outcome=await TryFillComposer(window,text,expectedSelection,cancelled,keyHeld,preserveSelection);
            if(outcome==ComposerDelivery.NoEditor && !preserveSelection && atStop!=null && atStop.Composer && !cancelled()){
                // Only a previously confirmed keyboard-focused editor can recover here.
                // A hover popup can briefly replace the UIA focus report. Never activate a window.
                var focusWait=Stopwatch.StartNew();
                while(focusWait.ElapsedMilliseconds<800 && !cancelled()){
                    var here=Target.Current();
                    if(here.Window!=window)return outcome;
                    var lookup=Task.Run(()=>InspectComposer(here));
                    int remaining=Math.Max(1,800-(int)focusWait.ElapsedMilliseconds);
                    if(await Task.WhenAny(lookup,Task.Delay(remaining))!=lookup)return outcome;
                    if(IsExpectedComposer(await lookup,atStop) && here.StillCurrent() && !cancelled())
                        return await TryFillComposer(window,text,expectedSelection,cancelled,keyHeld,preserveSelection,atStop);
                    await Task.Delay(70);
                }
                return outcome;
            }
            if(preserveSelection || cancelled() || (outcome!=ComposerDelivery.KeysHeld && outcome!=ComposerDelivery.FocusUnavailable &&
                outcome!=ComposerDelivery.DraftUnavailable && outcome!=ComposerDelivery.InputRejected))return outcome;
            // Only recover attempts that sent nothing. Confirm the current editor again after the transient condition clears.
            var grace=Stopwatch.StartNew();
            while(!cancelled() && GetForegroundWindow()==window && ((keyHeld!=null && keyHeld()) || ModifiersDown()) && grace.ElapsedMilliseconds<900)await Task.Delay(60);
            if(cancelled())return ComposerDelivery.NotSent;
            if(GetForegroundWindow()!=window)return ComposerDelivery.NoEditor;
            if((keyHeld!=null && keyHeld()) || ModifiersDown())return ComposerDelivery.KeysHeld;
            var target=Target.Current();
            var probe=Task.Run(()=>InspectComposer(target));
            if(await Task.WhenAny(probe,Task.Delay(800))!=probe)return ComposerDelivery.FocusUnavailable;
            var field=await probe;
            if(field==null || !target.StillCurrent())return ComposerDelivery.FocusUnavailable;
            if(!field.Composer)return ComposerDelivery.NoEditor;
            return await TryFillComposer(window,text,expectedSelection,cancelled,keyHeld,preserveSelection);
        }
        static async Task<ComposerDelivery> TryFillComposer(IntPtr window,string text,string expectedSelection,Func<bool> cancelled,Func<bool> keyHeld,bool preserveSelection,InputField required=null){
            var permit=new SendPermit();
            var result=new TaskCompletionSource<ComposerDelivery>(TaskCreationOptions.RunContinuationsAsynchronously);
            if(System.Threading.Interlocked.CompareExchange(ref clipboardWorker,1,0)==0){
                // The clipboard owner can block an OLE call. Keep its entire STA and message pump off the hotkey/UI thread.
                var worker=new System.Threading.Thread(delegate(){
                    try{
                        Application.OleRequired();
                        using(var context=new WindowsFormsSynchronizationContext()){
                            System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                            context.Post(async delegate{
                                try{result.TrySetResult(await FillComposerCore(window,text,expectedSelection,()=>permit.Closed||cancelled(),keyHeld,preserveSelection,permit,required));}
                                catch(Exception){result.TrySetResult(permit.Close()?ComposerDelivery.Unconfirmed:ComposerDelivery.NotSent);}
                                finally{Application.ExitThread();}
                            },null);
                            Application.Run();
                        }
                    }catch(Exception){result.TrySetResult(permit.Close()?ComposerDelivery.Unconfirmed:ComposerDelivery.NotSent);}
                    finally{System.Threading.Interlocked.Exchange(ref clipboardWorker,0);}
                });
                worker.IsBackground=true;worker.SetApartmentState(System.Threading.ApartmentState.STA);worker.Start();
                if(await Task.WhenAny(result.Task,Task.Delay(4500))==result.Task)return await result.Task;
            }
            if(permit.Close()){
                // The paste may already be in the editor's queue. Never retry it.
                if(await Task.WhenAny(result.Task,Task.Delay(650))==result.Task)return await result.Task;
                return ComposerDelivery.Unconfirmed;
            }
            // Clipboard preparation stalled before sending. Plain text can still reach a verified composer via Unicode.
            if(cancelled() || preserveSelection)return ComposerDelivery.NotSent;
            if(expectedSelection.Length!=0 || text.IndexOfAny(new[]{'\r','\n'})>=0)return ComposerDelivery.ChannelBusy;
            var target=Target.Current();
            if(target.Window!=window)return ComposerDelivery.NoEditor;
            var lookup=Task.Run(()=>InspectComposer(target));
            if(await Task.WhenAny(lookup,Task.Delay(600))!=lookup)return ComposerDelivery.FocusUnavailable;
            var editor=await lookup;
            if(editor==null)return ComposerDelivery.FocusUnavailable;
            if(!IsExpectedComposer(editor,required))return ComposerDelivery.NoEditor;
            var before=await ReadDraftAsync(target,editor,text);
            if(before==null)return ComposerDelivery.DraftUnavailable;
            if(cancelled())return ComposerDelivery.NotSent;
            if(!target.StillCurrent())return ComposerDelivery.FocusUnavailable;
            if((keyHeld!=null && keyHeld()) || ModifiersDown())return ComposerDelivery.KeysHeld;
            // Recheck UIA identity after reading the draft: Chromium can change fields within the same native HWND.
            var recheck=Task.Run(()=>FocusedField(editor)!=null);
            if(await Task.WhenAny(recheck,Task.Delay(500))!=recheck || !await recheck)return ComposerDelivery.FocusUnavailable;
            if(cancelled())return ComposerDelivery.NotSent;
            if((keyHeld!=null && keyHeld()) || ModifiersDown())return ComposerDelivery.KeysHeld;
            bool issued=false;
            if(TypeText(target,text,()=>issued=true) && await ConfirmPaste(target,editor,text,before))return ComposerDelivery.Confirmed;
            return issued?ComposerDelivery.Unconfirmed:ComposerDelivery.InputRejected;
        }
        static bool IsExpectedComposer(InputField field,InputField required){
            return field!=null && field.Composer && (required==null || System.Linq.Enumerable.SequenceEqual(field.Identity,required.Identity));
        }
        static async Task<ComposerDelivery> FillComposerCore(IntPtr window,string text,string expectedSelection,Func<bool> cancelled,Func<bool> keyHeld,bool preserveSelection,SendPermit permit,InputField required){
            var wait=Stopwatch.StartNew();
            Func<bool> blocked=()=>cancelled() || (keyHeld!=null && keyHeld());
            bool other=false;
            var reason=ComposerDelivery.FocusUnavailable;
            do{
                if(cancelled())return ComposerDelivery.NotSent;
                if(GetForegroundWindow()!=window){other=false;reason=ComposerDelivery.FocusUnavailable;await Task.Delay(90);continue;}
                var here=Target.Current();
                var probe=Task.Run(()=>InspectComposer(here));
                var field=await Task.WhenAny(probe,Task.Delay(1400))==probe?await probe:null;
                other=field!=null && !IsExpectedComposer(field,required) && here.Window==window && here.StillCurrent();
                reason=ComposerDelivery.FocusUnavailable;
                if(IsExpectedComposer(field,required) && here.Window==window && here.StillCurrent()){
                    if(preserveSelection)return ComposerDelivery.NotSent;
                    if(blocked() || ModifiersDown()){reason=ComposerDelivery.KeysHeld;await Task.Delay(80);continue;}
                    if(expectedSelection.Length!=0){
                        var selection=Task.Run(()=>Selected(here));
                        if(await Task.WhenAny(selection,Task.Delay(1000))!=selection || await selection!=expectedSelection)
                            return ComposerDelivery.SelectionChanged;
                    }
                    if(cancelled() || !here.StillCurrent())continue;
                    var sent=false;
                    if(await Paste(here,text,false,field,()=>sent=true,blocked,expectedSelection,permit.Claim))return ComposerDelivery.Confirmed;
                    if(sent)return ComposerDelivery.Unconfirmed;
                    permit.Unused();
                    reason=ComposerDelivery.InputRejected;
                    // Only switch input methods when no paste keystroke reached Windows.
                    if(expectedSelection.Length==0 && text.IndexOfAny(new[]{'\r','\n'})<0 && !ModifiersDown() && !blocked()){
                        var before=await ReadDraftAsync(here,field,text);
                        if(before==null)reason=ComposerDelivery.DraftUnavailable;
                        if(before!=null && !blocked()){
                            bool any=false;
                            if(TypeText(here,text,()=>any=true,permit.Claim) && await ConfirmPaste(here,field,text,before))
                                return ComposerDelivery.Confirmed;
                            if(any)return ComposerDelivery.Unconfirmed;
                            permit.Unused();
                        }
                    }
                    if(wait.ElapsedMilliseconds>=2400 && here.StillCurrent())return reason;
                }
                await Task.Delay(90);
            }while(wait.ElapsedMilliseconds<2400);
            var foreground=GetForegroundWindow();
            return foreground!=IntPtr.Zero && (foreground!=window || other)?ComposerDelivery.NoEditor:reason;
        }
        // A dispatched paste with unavailable readback is not a missing editor.
        // Never issue a second paste or tell the user to paste an already delivered draft.
        internal static async Task<ComposerDelivery> DeliverChecked(Target target,string text,InputField initial){
            bool sent=false;
            try{
                if(await Deliver(target,text,initial,()=>sent=true))return ComposerDelivery.Confirmed;
            }catch(Exception){ /* The original draft remains recoverable even if UIA disappears. */ }
            return sent?ComposerDelivery.Unconfirmed:ComposerDelivery.NoEditor;
        }
        internal static async Task<bool> Deliver(Target target,string text,InputField initial,Action comboSent=null) {
            if(initial==null||!target.StillCurrent()||ModifiersDown())return false;
            var current=Target.Current();
            if(initial.WeChatCaret && !target.SameCaret(current))return false;
            var live=await Identify(current);
            if(live==null || initial.Native!=live.Native || initial.WeChatCaret!=live.WeChatCaret || !target.StillCurrent() || ModifiersDown())return false;
            if(live.Native){
                UIntPtr response;
                return SendMessageTimeout(target.Focus,0x00c2,new IntPtr(1),
                    text.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n"),2,800,out response)!=IntPtr.Zero;
            }
            if(!initial.WeChatCaret && !System.Linq.Enumerable.SequenceEqual(initial.Identity,live.Identity))return false;
            if(initial.ChromiumCombo!=live.ChromiumCombo)return false;
            if(live.Chromium)return await Paste(target,text,false,live,live.ChromiumCombo?comboSent:null);
            if(!initial.WeChatCaret && text.IndexOfAny(new[]{'\r','\n'})<0) return TypeText(target,text);
            return await Paste(target,text,initial.WeChatCaret);
        }
        internal static async Task<bool> Paste(Target target,string text,bool requireSameCaret,InputField verify=null,Action sent=null,Func<bool> cancelled=null,string selection="",Func<bool> permitSend=null,CommentAttempt comment=null) {
            if(!target.StillCurrent() || ModifiersDown() || (requireSameCaret && !target.SameCaret(Target.Current())))return false;
            text=LineFeeds(text);
            var before=verify==null?null:await ReadDraftAsync(target,verify,text);
            if(verify!=null && before==null)return false;
            if(comment!=null && comment.Recovered && (!before.HasCaretReadback || before.HasSelection))return false;
            System.Runtime.InteropServices.ComTypes.IDataObject old;
            if(OleGetClipboard(out old)<0)return false;
            uint stamp=0;
            try {
                if(cancelled!=null && cancelled())return false;
                Clipboard.SetText(text.Replace("\n","\r\n"));
                stamp=GetClipboardSequenceNumber();
                if(verify!=null && (verify.Composer || sent!=null)){
                    var check=Task.Run(delegate{
                        var e=FocusedField(verify);
                        if(e==null || !e.Current.IsEnabled)return false;
                        if(comment!=null && comment.Recovered){
                            object p;
                            if(!e.TryGetCurrentPattern(TextPattern.Pattern,out p))return false;
                            var ranges=((TextPattern)p).GetSelection();
                            var start=System.Windows.Automation.Text.TextPatternRangeEndpoint.Start;
                            var end=System.Windows.Automation.Text.TextPatternRangeEndpoint.End;
                            if(ranges.Length!=1 || ranges[0].CompareEndpoints(start,ranges[0],end)!=0 ||
                                !Object.Equals(ranges[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute),false))return false;
                        }
                        return selection.Length==0 || Selected(target)==selection;
                    });
                    if(await Task.WhenAny(check,Task.Delay(1400))!=check || !await check)return false;
                }
                var events=new INPUT[4];
                for(int i=0;i<4;i++){events[i].type=1;events[i].data.key.key=(ushort)(i==0||i==3?Keys.ControlKey:Keys.V);events[i].data.key.flags=i>=2?2u:0u;}
                if((cancelled!=null && cancelled()) || !target.StillCurrent() || ModifiersDown() || stamp!=GetClipboardSequenceNumber() ||
                    (requireSameCaret && !target.SameCaret(Target.Current())))return false;
                if(permitSend!=null && !permitSend())return false;
                uint count=SendInput(4,events,Marshal.SizeOf(typeof(INPUT)));
                if(count>=2 && sent!=null)sent();
                if(count!=4){
                    if(count>0){var up=new[]{events[2],events[3]};SendInput(2,up,Marshal.SizeOf(typeof(INPUT)));}
                    return false;
                }
                if(verify!=null)return await ConfirmPaste(target,verify,text,before,comment);
                await Task.Delay(500);return true;
            }catch(ExternalException){return false;}
            catch(ElementNotAvailableException){return false;}
            finally{
                if(stamp!=0&&stamp==GetClipboardSequenceNumber())OleSetClipboard(old);
                if(old!=null&&Marshal.IsComObject(old))Marshal.ReleaseComObject(old);
            }
        }
    }
}
