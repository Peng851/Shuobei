using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shuobei {
    // A topmost, non-activating alpha surface. A binary window region loses the
    // fractional coverage at the edges, even when the interior is antialiased.
    internal sealed class Indicator:NativeWindow,IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct BitmapInfo {
            public uint size;public int width,height;public ushort planes,bits;
            public uint compression,imageBytes;public int xResolution,yResolution;public uint used,important;
        }
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend {public byte operation,flags,opacity,alpha;}
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr h,IntPtr screen,ref Point dest,ref Size size,IntPtr source,ref Point origin,uint key,ref Blend blend,uint flags);
        [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateCompatibleDC(IntPtr parent);
        [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint mode,out IntPtr bits,IntPtr file,uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int kind,out uint x,out uint y);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd,ref Point point);
        [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr GetCapture();
        [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance,IntPtr id);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);

        readonly Timer animation=new Timer{Interval=50};
        readonly Stopwatch elapsed=new Stopwatch();
        readonly float[] bars=new float[10];
        IndicatorArt art;
        SpeechMeter meter;
        IntPtr dc,dib,previous;
        Bitmap surface;
        Point position;
        IndicatorMode mode;
        string caption="";
        bool warning,visible;
        int pressed;
        public event Action FinishRequested,CancelRequested,RememberRequested,IgnoreRequested;
        public bool IsHandleCreated {get{return Handle!=IntPtr.Zero;}}

        static IntPtr PhysicalPixels(){
            try{return SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){return IntPtr.Zero;}
        }
        static void RestoreDpi(IntPtr prior){if(prior!=IntPtr.Zero)SetThreadDpiAwarenessContext(prior);}
        static float MonitorScale(IntPtr owner){
            try{uint x,y;if(GetDpiForMonitor(MonitorFromWindow(owner,2),0,out x,out y)==0 && x>0)return x/96f;}
            catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            using(var desktop=Graphics.FromHwnd(IntPtr.Zero))return desktop.DpiX/96f;
        }
        public Indicator(){
            IntPtr prior=PhysicalPixels();
            try{CreateHandle(new CreateParams{Caption="说呗状态",Style=unchecked((int)0x80000000),
                ExStyle=0x08000000|0x00080000|0x80|0x8});}finally{RestoreDpi(prior);}
            animation.Tick+=delegate{
                if(mode==IndicatorMode.Recording && meter!=null)meter.Advance(bars);
                PaintFrame();
            };
        }
        void ReleaseSurface(){
            if(surface!=null){surface.Dispose();surface=null;}
            if(previous!=IntPtr.Zero){SelectObject(dc,previous);previous=IntPtr.Zero;}
            if(dib!=IntPtr.Zero){DeleteObject(dib);dib=IntPtr.Zero;}
            if(dc!=IntPtr.Zero){DeleteDC(dc);dc=IntPtr.Zero;}
            if(art!=null){art.Dispose();art=null;}
        }
        void Allocate(int width,float scale){
            if(art!=null&&art.Width==width&&art.Scale==scale)return;
            ReleaseSurface();art=new IndicatorArt(width,scale);
            int w=art.Background.Width,h=art.Background.Height;
            var info=new BitmapInfo{size=40,width=w,height=-h,planes=1,bits=32};
            IntPtr bits;dc=CreateCompatibleDC(IntPtr.Zero);
            dib=CreateDIBSection(dc,ref info,0,out bits,IntPtr.Zero,0);
            if(dc==IntPtr.Zero||dib==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            previous=SelectObject(dc,dib);
            surface=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,bits);
        }
        void PaintFrame(){
            if(!visible || surface==null)return;
            using(var g=Graphics.FromImage(surface))art.Draw(g,mode,caption,bars,elapsed.Elapsed.TotalSeconds,warning);
            var size=surface.Size;var origin=Point.Empty;
            var blend=new Blend{opacity=255,alpha=1};
            IntPtr prior=PhysicalPixels();
            try{
                if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref position,ref size,dc,ref origin,0,ref blend,2))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }finally{RestoreDpi(prior);}
        }
        void Present(IntPtr owner,int width,bool keepTime=false){
            IntPtr prior=PhysicalPixels();
            try{
                if(owner==IntPtr.Zero)owner=Desktop.GetForegroundWindow();
                float scale=MonitorScale(owner);Allocate(width,scale);
                var area=Screen.FromHandle(owner).WorkingArea;
                position=new Point(area.Left+(area.Width-surface.Width)/2,area.Bottom-(int)Math.Round((IndicatorArt.Top+IndicatorArt.Height+30)*scale));
                visible=true;pressed=0;if(!keepTime)elapsed.Restart();PaintFrame();
                SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x1|0x2|0x10|0x40);
                animation.Enabled=mode==IndicatorMode.Recording || mode==IndicatorMode.Processing;
            }finally{RestoreDpi(prior);}
        }
        public void StartRecording(IntPtr owner,SpeechMeter input){
            meter=input;mode=IndicatorMode.Recording;warning=false;caption="";
            for(int i=0;i<bars.Length;i++)bars[i]=2;
            Present(owner,IndicatorArt.LiveWidth);
        }
        public void WarnConnecting(IntPtr owner){warning=true;RecordingNote(owner,"");}
        public void RecordingNote(IntPtr owner,string text){
            if(warning)text="连接中断，结束后可重试";
            if(!visible || mode!=IndicatorMode.Recording || caption==text)return;
            caption=text;Present(owner,IndicatorArt.LiveWidth+text.Length*15,true);
        }
        public void Processing(IntPtr owner){
            if(visible && mode==IndicatorMode.Processing)return;
            mode=IndicatorMode.Processing;meter=null;caption="正在整理";Present(owner,IndicatorArt.WorkWidth);
        }
        public void Display(string text,IntPtr owner){
            mode=IndicatorMode.Notice;meter=null;caption=text;
            Present(owner,Math.Min(380,Math.Max(80,26+text.Length*14)));
        }
        internal void Suggest(string from,string to,IntPtr owner){
            mode=IndicatorMode.Correction;meter=null;caption=from+"  →  "+to;
            Present(owner,Math.Min(720,130+caption.Length*15));
        }
        internal bool ShowsCorrection {get{return visible && mode==IndicatorMode.Correction;}}
        internal void HideCorrection(){if(ShowsCorrection)Dismiss();}
        internal void DismissNotice(){if(visible && mode==IndicatorMode.Notice)Dismiss();}
        internal void Dismiss(){
            visible=false;meter=null;animation.Stop();elapsed.Reset();pressed=0;
            if(IsHandleCreated){if(GetCapture()==Handle)ReleaseCapture();ShowWindow(Handle,0);}
        }
        int Hit(Point pixel){
            if(!visible||art==null || (mode!=IndicatorMode.Recording && mode!=IndicatorMode.Correction && mode!=IndicatorMode.Processing))return 0;
            float x=pixel.X/art.Scale-IndicatorArt.Left,y=pixel.Y/art.Scale-IndicatorArt.Top;
            if(!art.Inside(x,y))return 0;
            if(mode==IndicatorMode.Correction){
                if(x>=art.Width-36)return 4;
                return x>=art.Width-98 && x<art.Width-40?3:0;
            }
            float dx=x-25,dy=y-26;
            if(mode==IndicatorMode.Recording && dx*dx+dy*dy<=256)return 1;
            dx=x-(art.Width-25);
            if(dx*dx+dy*dy>256)return 0;
            return mode==IndicatorMode.Processing?1:2;
        }
        static Point Coordinates(IntPtr value){
            long xy=value.ToInt64();return new Point((short)(xy&65535),(short)((xy>>16)&65535));
        }
        protected override void WndProc(ref Message m){
            switch(m.Msg){
                case 0x21:m.Result=new IntPtr(3);return; // MA_NOACTIVATE
                case 0x84:
                    var at=Coordinates(m.LParam);ScreenToClient(Handle,ref at);
                    m.Result=new IntPtr(Hit(at)==0?-1:1);return;
                case 0x20:
                    if((m.LParam.ToInt64()&65535)==1){SetCursor(LoadCursor(IntPtr.Zero,new IntPtr(32649)));m.Result=new IntPtr(1);return;}
                    break;
                case 0x201:
                    pressed=Hit(Coordinates(m.LParam));if(pressed!=0)SetCapture(Handle);return;
                case 0x202:
                    int hit=Hit(Coordinates(m.LParam)),down=pressed;pressed=0;
                    if(GetCapture()==Handle)ReleaseCapture();
                    if(hit!=0&&hit==down){var action=hit==1?CancelRequested:hit==2?FinishRequested:hit==3?RememberRequested:IgnoreRequested;if(action!=null)action();}
                    return;
                case 0x215:pressed=0;break;
            }
            base.WndProc(ref m);
        }
        public void Dispose(){Dismiss();animation.Dispose();ReleaseSurface();if(IsHandleCreated)DestroyHandle();}
    }
}
