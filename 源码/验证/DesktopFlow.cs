using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.Wave;
using Wpf=System.Windows.Controls;
using Shuobei;
using Windows.Media.Control;

// This test substitutes only the microphone, feeding a local synthetic sample
// at recording speed. The hotkey, cloud services, editor and insertion path are real.
namespace Shuobei {
    internal sealed class Microphone:IDisposable {
        internal static bool AllFrames,QuietSample,SilentSample,KeepAudio;
        internal static string ChosenId;
        public readonly int Rate;
        readonly Action<byte[],int> send;readonly EventHandler<StoppedEventArgs> ended;
        readonly Timer timer=new Timer{Interval=100};
        readonly WaveFileReader wav;readonly MemoryStream captured=new MemoryStream();
        Microphone(EventHandler<StoppedEventArgs> stop,Action<byte[],int> push) {
            ended=stop;send=push;AllFrames=false;
            wav=new WaveFileReader(TestPhrase.Open());
            Rate=wav.WaveFormat.SampleRate;
            timer.Tick+=delegate {
                byte[] frame=new byte[Rate/5];int n=wav.Read(frame,0,frame.Length);
                if(n==0){AllFrames=true;timer.Stop();return;}
                if(n!=frame.Length)Array.Resize(ref frame,n);
                if(SilentSample)Array.Clear(frame,0,n);
                else if(QuietSample){
                    for(int i=0;i+1<n;i+=2){
                        short value=(short)(frame[i]|frame[i+1]<<8);
                        int quiet=(int)Math.Round(value*.01584893); // -36 dB
                        frame[i]=(byte)quiet;frame[i+1]=(byte)(quiet>>8);
                    }
                }
                if(KeepAudio)captured.Write(frame,0,n);
                send(frame,Rate);
            };timer.Start();
        }
        public static Microphone Start(EventHandler<StoppedEventArgs> stop,Action<byte[],int> push,string preferred,string id=null,bool keepAudio=true){
            ChosenId=id;KeepAudio=keepAudio;
            return new Microphone(stop,push);
        }
        public void Stop(){timer.Stop();ended(this,new StoppedEventArgs(null));}
        public byte[] Read(){return captured.ToArray();}
        public void Dispose(){timer.Dispose();wav.Dispose();captured.Dispose();}
    }
}
internal sealed class DesktopFlow:Form {
    sealed class AudibleProbe:RecordingCues {
        public readonly List<bool> Played=new List<bool>();
        internal override bool Play(bool starting){
            bool accepted=base.Play(starting);
            if(accepted)Played.Add(starting);
            return accepted;
        }
    }
    [DllImport("user32.dll")] static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [StructLayout(LayoutKind.Sequential)] struct WindowBounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out WindowBounds bounds);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetPixel(IntPtr dc,int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr info);
    [DllImport("ole32.dll")] static extern int OleGetClipboard(out System.Runtime.InteropServices.ComTypes.IDataObject obj);
    [DllImport("ole32.dll")] static extern int OleSetClipboard(System.Runtime.InteropServices.ComTypes.IDataObject obj);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    readonly TextBox editor=new TextBox{Multiline=true,Dock=DockStyle.Fill};
    readonly MainWindow app;
    readonly AudibleProbe cues=new AudibleProbe();
    readonly IntPtr previous;
    readonly bool useFixture;
    readonly string fixturePort;
    static bool copyOnly,libraryFlow,correctionOnly;
    static string mediaApp;
    readonly MediaPause playback;
    int exitCode=1;bool pressed;
    DesktopFlow(Settings cfg,string port) {
        cfg.PlayCues=true;
        fixturePort=port;useFixture=port!=null;previous=Desktop.GetForegroundWindow();
        if(mediaApp!=null){cfg.PlayCues=false;Microphone.SilentSample=true;playback=new MediaPause(PlayerSessions);}
        string route=mediaApp==null?"/desktop":"/empty-recording";
        app=new MainWindow(cfg,new List<Entry>(),port==null?null:new Uri("ws://127.0.0.1:"+port+route),port==null?null:"http://127.0.0.1:"+port+"/desktop-edit",cues,playback);
        Text="说呗 · 自动验收编辑框";Width=470;Height=140;StartPosition=FormStartPosition.CenterScreen;
        Controls.Add(editor);Shown+=async delegate{await Run();};
    }
    static async Task Until(Func<bool> end,int ms,[System.Runtime.CompilerServices.CallerLineNumber]int line=0){
        var sw=Stopwatch.StartNew();
        while(!end()){if(sw.ElapsedMilliseconds>=ms)throw new TimeoutException("Desktop flow timed out at line "+line);await Task.Delay(25);}
    }
    static Point CapsulePoint(IntPtr hwnd,float x,float y){
        WindowBounds b;GetWindowRect(hwnd,out b);
        float scale=(b.Right-b.Left)/(IndicatorArt.LiveWidth+2*IndicatorArt.Left);
        return new Point(b.Left+(int)Math.Round((IndicatorArt.Left+x)*scale),b.Top+(int)Math.Round((IndicatorArt.Top+y)*scale));
    }
    static int SampleBars(IntPtr hwnd){
        Point p=CapsulePoint(hwnd,169,26);
        if(WindowFromPoint(CapsulePoint(hwnd,76,26))==hwnd)throw new Exception("The waveform should pass clicks through");
        if(WindowFromPoint(p)!=hwnd)throw new Exception("Recording capsule is covered or not hit-testable");
        int bright=0;var top=CapsulePoint(hwnd,51,14);var bottom=CapsulePoint(hwnd,99,38);
        using(var image=new Bitmap(bottom.X-top.X+1,bottom.Y-top.Y+1)){
            using(var g=Graphics.FromImage(image))g.CopyFromScreen(top,Point.Empty,image.Size);
            for(int i=0;i<10;i++)for(int y=16;y<36;y++){
                Point sample=CapsulePoint(hwnd,54+i*4.8f,y);
                if(image.GetPixel(sample.X-top.X,sample.Y-top.Y).R>145)bright++;
            }
        }
        return bright;
    }
    static async Task ClickCapsule(IntPtr hwnd,float x){
        var point=CapsulePoint(hwnd,x,26);var previousPoint=Cursor.Position;
        if(WindowFromPoint(point)!=hwnd)throw new Exception("Capsule button is covered");
        try{
            Cursor.Position=point;await Task.Delay(70);
            if(WindowFromPoint(Cursor.Position)!=hwnd)throw new Exception("Capsule lost before click");
            mouse_event(2,0,0,0,UIntPtr.Zero);await Task.Delay(55);mouse_event(4,0,0,0,UIntPtr.Zero);await Task.Delay(35);
        }finally{if(Cursor.Position==point)Cursor.Position=previousPoint;}
    }
    async Task TapRightAlt(bool repeat){
        keybd_event(0xA5,0x38,1,UIntPtr.Zero);pressed=true;
        if(repeat)keybd_event(0xA5,0x38,1,UIntPtr.Zero);
        await Task.Delay(45);keybd_event(0xA5,0x38,3,UIntPtr.Zero);pressed=false;
    }
    async Task FocusEditor(){
        TopMost=true;Activate();SetForegroundWindow(Handle);editor.Focus();await Task.Delay(180);
        if(Desktop.GetForegroundWindow()!=Handle || !editor.Focused){
            var pt=editor.PointToScreen(new Point(20,12));var previousPoint=Cursor.Position;
            if(WindowFromPoint(pt)==editor.Handle){
                Cursor.Position=pt;
                if(WindowFromPoint(Cursor.Position)==editor.Handle){mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);}
                if(Cursor.Position==pt)Cursor.Position=previousPoint;
            }
        }
        if(Desktop.GetForegroundWindow()!=Handle || !editor.Focused)Console.WriteLine("Focus state: editor="+editor.Focused+" ownForeground="+(Desktop.GetForegroundWindow()==Handle)+" foregroundNull="+(Desktop.GetForegroundWindow()==IntPtr.Zero)+" hitTest="+(WindowFromPoint(editor.PointToScreen(new Point(20,12)))==editor.Handle)+" visible="+Visible+" state="+WindowState);
        await Until(()=>Desktop.GetForegroundWindow()==Handle&&editor.Focused,3000);TopMost=false;
    }
    async Task RecoveryPaths(){
        var cfg=new Settings{Key="fixture-only",KeepHistory=false,EditSelection=false,PlayCues=false,PauseMedia=false};
        foreach(string scenario in new[]{"failed","empty-recording","short-recording","short-fallback"}){
            Microphone.SilentSample=scenario=="empty-recording";
            var window=new MainWindow(cfg,new List<Entry>(),new Uri("ws://127.0.0.1:"+fixturePort+"/"+scenario),"http://127.0.0.1:"+fixturePort+(scenario=="short-fallback"?"/desktop-edit":"/forbidden"));
            Func<string,object> state=name=>typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(window);
            try{
                window.Show();window.Hide();await FocusEditor();
                string before=editor.Text;await TapRightAlt(false);
                await Until(()=>state("phase").ToString()=="Recording",2500);await Task.Delay(420);
                await TapRightAlt(false);await Until(()=>state("phase").ToString()=="Ready",6000);
                if(((ResultCard)state("resultCard")).Visible!=(scenario=="short-recording"))throw new Exception("Wrong copy card state after "+scenario);
                if(scenario=="short-fallback"){
                    if(editor.Text==before || ((System.Windows.Controls.TextBlock)state("status")).Text!="已输入")throw new Exception("Short utterance was discarded");
                }else if(editor.Text!=before)throw new Exception("Unsolicited output after "+scenario);
                else if(scenario=="empty-recording"){
                    if(window.Visible || (bool)state("canRetry") || state("lastAudio")!=null || ((System.Windows.Controls.TextBlock)state("status")).Text!="没有识别到语音")throw new Exception("Empty recording retained or offered");
                }else{
                    if(!window.Visible || !((System.Windows.Controls.Button)state("retry")).IsEnabled)throw new Exception("Recovery window missing for "+scenario);
                    bool hasText=((System.Windows.Controls.TextBox)state("result")).Text.Length>0;
                    if(hasText!=(scenario=="short-recording"))throw new Exception("Recovery showed the wrong transcript");
                }
                Console.WriteLine("PASS recovery behavior: "+scenario);
            }finally{
                Microphone.SilentSample=false;
                var quit=typeof(MainWindow).GetMethod("Quit",BindingFlags.Instance|BindingFlags.NonPublic);
                quit.Invoke(window,null);window.Dispose();
            }
        }
    }
    async Task VerifyCorrections(CorrectionCoach coach,Indicator hud,Func<string> learned){
        const string original="把电路图发给我",fixedText="把线路图发给我";
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var mode=typeof(Indicator).GetField("mode",flags);var caption=typeof(Indicator).GetField("caption",flags);
        Func<bool> suggestion=()=>mode.GetValue(hud).ToString()=="Correction" && (bool)typeof(Indicator).GetField("visible",flags).GetValue(hud);
        var exact=SpellingChange.Find(original,fixedText);
        if(exact==null || exact.From!="电路图" || exact.To!="线路图" || SpellingChange.Find(original,original+"谢谢")!=null ||
            SpellingChange.Find("把字体颜色改好","把图片大小改好")!=null || SpellingChange.Find(original,"把图发给我")!=null || SpellingChange.Find(original,"")!=null ||
            SpellingChange.Find(original,"把xianlu图发给我")!=null || !exact.Conflicts("电路图 ≈ 线路图｜设计"))
            throw new Exception("Unsafe or incomplete dictionary rule");
        await FocusEditor();
        var target=Desktop.Target.Current();var input=await Desktop.Identify(target);
        Func<Task> attach=async delegate{
            coach.Stop();editor.Text="前文"+original+"后文";editor.Select(2+original.Length,0);
            DictatedRange probe=null;
            for(int i=0;i<8 && probe==null;i++){
                probe=await Task.Run(()=>DictatedRange.Capture(target,input,original));
                if(probe==null)await Task.Delay(75);
            }
            if(probe==null)throw new Exception("Native editor did not expose the dictated range with fixture focus="+editor.Focused+" position="+editor.SelectionStart);
            string initial=await Task.Run(()=>probe.Read());
            if(initial!=original)throw new Exception("Scoped readback ["+initial+"] prefix="+typeof(DictatedRange).GetField("prefix",flags).GetValue(probe)+" suffix="+typeof(DictatedRange).GetField("suffix",flags).GetValue(probe));
            coach.Watch(target,input,original);await Task.Delay(650);
        };
        const string multi="请核实库存。\r\n\r\n把电路图发给我";
        editor.Text="前文"+multi+"后文";editor.Select(2+multi.Length,0);
        var multiRange=await Task.Run(()=>DictatedRange.Capture(target,input,DictatedRange.Normalize(multi)));
        if(multiRange==null)throw new Exception("Native paragraph boundary prevented capture");
        editor.Select(2+multi.IndexOf("电路图",StringComparison.Ordinal),3);editor.SelectedText="线路图";
        if(await Task.Run(()=>multiRange.Read())!=DictatedRange.Normalize(multi.Replace("电路图","线路图")))
            throw new Exception("Correction crossed a paragraph or included surrounding text");
        editor.Select(2+multi.Length,0);editor.SelectedText="这句是新话";
        editor.Select(2+multi.IndexOf("电路图",StringComparison.Ordinal),3);editor.SelectedText="电路图";
        if(await Task.Run(()=>multiRange.Read())!=null)throw new Exception("Continuation of a multi-paragraph draft remained active");
        foreach(string postfix in new[]{"后文",""}){
            editor.Text="前文Figma"+postfix;editor.Select(7,0);
            var range=await Task.Run(()=>DictatedRange.Capture(target,input,"Figma"));
            if(range==null)throw new Exception("Could not capture end-of-field or embedded native text");
            editor.Select(2,5);editor.SelectedText="FigJam";
            if(await Task.Run(()=>range.Read())!="FigJam")throw new Exception("Longer correction crossed the original boundary");
            editor.Select(2,6);editor.SelectedText="Fig";
            if(await Task.Run(()=>range.Read())!="Fig")throw new Exception("Shorter correction crossed the original boundary");
            editor.Select(2,3);editor.SelectedText="";
            if(await Task.Run(()=>range.Read())!=null)throw new Exception("Deletion kept expired range");
        }
        await attach();
        editor.SelectedText="谢谢";await Task.Delay(1650);
        if(suggestion() || learned()!=null)throw new Exception("Continuation learned as a correction");
        await attach();editor.Select(3,3);editor.SelectedText="线路图";
        await Until(suggestion,6500);
        if(!Equals(caption.GetValue(hud),"电路图  →  线路图") || learned()!=null)throw new Exception("Unexpected test prompt ["+caption.GetValue(hud)+"], saved="+(learned()!=null));
        editor.Select(3,3);editor.SelectedText="电路图";await Until(()=>!suggestion(),1800);
        await attach();editor.Select(3,3);editor.SelectedText="线路图";await Until(suggestion,6500);
        var other=new TextBox{Dock=DockStyle.Top};Controls.Add(other);
        try{other.BringToFront();other.Focus();await Until(()=>!suggestion(),2500);}finally{other.Dispose();}
        if(learned()!=null)throw new Exception("Changed focus wrote dictionary");
        await FocusEditor();await attach();
        editor.Select(3,3);editor.SelectedText="线路图";await Until(suggestion,6500);
        ClickRemember(hud);
        await Until(()=>learned()!=null,3000);
        if(learned()!="电路图 ≈ 线路图" || editor.Text!="前文"+fixedText+"后文" || Desktop.GetForegroundWindow()!=Handle ||
            !Vocabulary.Words(learned()).SequenceEqual(new[]{"线路图"}))throw new Exception("Confirmed correction was not applied correctly");
        Console.WriteLine("PASS scoped correction, full Chinese word, stable nonactivating overlay, undo, continuation, focus loss, explicit save and next dictation");
    }
    static void ClickRemember(Indicator hud){
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var art=(IndicatorArt)typeof(Indicator).GetField("art",flags).GetValue(hud);
        int x=(int)((IndicatorArt.Left+art.Width-68)*art.Scale),y=(int)((IndicatorArt.Top+26)*art.Scale);
        var point=new IntPtr(x+(y<<16));
        Desktop.PostMessage(hud.Handle,0x201,new IntPtr(1),point);Desktop.PostMessage(hud.Handle,0x202,IntPtr.Zero,point);
    }
    async Task VerifyCancellation(){
        var profile=new Settings{Key="fixture-only",KeepHistory=true,EditSelection=false,PlayCues=false,PauseMedia=false};
        var records=new List<Entry>();int saves=0;
        using(var current=new MainWindow(profile,records,new Uri("ws://127.0.0.1:"+fixturePort+"/short-recording"),
            "http://127.0.0.1:"+fixturePort+"/cancel-edit",persist:(file,data)=>saves++)){
            var h=current.Handle;
            int shown=0;current.VisibleChanged+=delegate{if(current.Visible)shown++;};
            profile.Key="";current.StartInTray=true;
            current.Show();
            if(shown!=0 || current.Visible)throw new Exception("Startup flashed a window");
            current.Show();
            if(!current.Visible)throw new Exception("Tray window cannot be restored");
            current.Hide();profile.Key="fixture-only";
            Console.WriteLine("PASS silent launch and restoring from tray");
            Func<string,object> field=n=>typeof(MainWindow).GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(current);
            Action key=()=>{Desktop.PostMessage(h,Desktop.AltPressed,IntPtr.Zero,IntPtr.Zero);Desktop.PostMessage(h,Desktop.AltReleased,IntPtr.Zero,IntPtr.Zero);};
            Action<int> cancel=number=>Desktop.PostMessage(h,Desktop.CancelPressed,new IntPtr(number),IntPtr.Zero);
            await FocusEditor();string before=editor.Text;
            key();await Until(()=>field("phase").ToString()=="Recording",4500);
            await Task.Delay(300);int stamp=(int)field("ticket");cancel(stamp);
            await Until(()=>field("phase").ToString()=="Ready",4200);
            key();await Until(()=>field("phase").ToString()=="Recording",4500);
            cancel(stamp);await Task.Delay(550);
            if(field("phase").ToString()!="Recording")throw new Exception("Stale escape affected next session");
            key();await Until(()=>field("phase").ToString()=="Processing" && ((string)field("raw")).Length>0,4000);
            await Task.Delay(160);cancel((int)field("ticket"));await Until(()=>field("phase").ToString()=="Ready",3000);
            await Task.Delay(1450);
            if(records.Count!=0 || editor.Text!=before || saves!=0 || field("lastAudio")!=null || (bool)field("canRetry") ||
                ((ResultCard)field("resultCard")).Visible || ((Wpf.TextBlock)field("status")).Text!="已取消")
                throw new Exception("Cancellation committed a late result");
            Console.WriteLine("PASS Esc in capture, stale ticket, Esc during delayed polish, no fallback or history");
            typeof(MainWindow).GetMethod("Quit",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(current,null);
            await Task.Delay(100);
        }
    }
    async Task VerifyTim(){
        var area=new System.Windows.Rect(0,0,1275,1040);
        var input=new System.Windows.Rect(260,740,1008,250);
        if(!Desktop.TimDestination.Eligible(true,true,true,false,true,area,input) ||
            Desktop.TimDestination.Eligible(true,false,true,false,true,area,input) ||
            Desktop.TimDestination.Eligible(false,true,true,false,true,area,input) ||
            Desktop.TimDestination.Eligible(true,true,true,true,true,area,input) ||
            Desktop.TimDestination.Eligible(true,true,false,false,true,area,input) ||
            Desktop.TimDestination.Eligible(true,true,true,false,false,area,input) ||
            Desktop.TimDestination.Eligible(true,true,true,false,true,area,new System.Windows.Rect(24,26,390,35)))
                throw new Exception("TIM message edit eligibility");
        var identity=new Desktop.TimDestination.Editor{Identity=new[]{42,101,7}};
        if(identity.Matches(new Desktop.TimDestination.Editor{Identity=new[]{42,101,8}}) || identity.Matches(null))
            throw new Exception("TIM editor changed");
        await FocusEditor();
        using(var host=new System.Windows.Forms.Integration.ElementHost{Dock=DockStyle.Fill}){
            // Unlike a native multiline EDIT (reported as Document), a WPF multiline
            // text box implements the same Edit and ValuePattern contract as TIM.
            var box=new Wpf.TextBox{AcceptsReturn=true};
            host.Child=box;Controls.Add(host);host.BringToFront();host.Focus();box.Focus();
            await Until(()=>Desktop.GetForegroundWindow()==Handle && box.IsKeyboardFocused,2600);
            var t=Desktop.Target.Current();
            if(t.Window!=Handle || !box.IsKeyboardFocused || Desktop.TimDestination.Capture(t,null)!=null)
                throw new Exception("TIM process and window guard");
            // Exercise hit testing and Ctrl+V only on the fixture's own edit, without
            // allowing production callers to bypass the process and window check.
            Func<Desktop.TimDestination> capture=()=>(Desktop.TimDestination)Activator.CreateInstance(
                typeof(Desktop.TimDestination),BindingFlags.Instance|BindingFlags.NonPublic,null,
                new object[]{t,(uint)Process.GetCurrentProcess().Id,null},null);
            using(var chat=capture()){
                var ready=await chat.Check();
                if(ready!=Desktop.TimDestination.Result.Ready)throw new Exception("Test editor not recognized: "+ready);
                chat.Click(Handle,-100000,-100000,true);
                if(await chat.Check()!=Desktop.TimDestination.Result.Changed)throw new Exception("Contact switch not blocked");
            }
            using(var chat=capture()){
                if(await chat.Check()!=Desktop.TimDestination.Result.Ready)throw new Exception("Fixture lost keyboard focus");
                chat.Navigation();
                if(await chat.Check()!=Desktop.TimDestination.Result.Changed)throw new Exception("Keyboard navigation not blocked");
            }
            using(var chat=capture()){
                const string text="第一行\r\n第二行";
                Func<bool> stop=()=>Desktop.GetForegroundWindow()!=Handle || !box.IsKeyboardFocused || !t.StillCurrent();
                var status=await chat.Fill(text,stop);
                if(status!=Desktop.TimDestination.Result.PasteSent || box.Text!=text ||
                   await chat.Fill(text,stop)==Desktop.TimDestination.Result.PasteSent || box.Text!=text)
                    throw new Exception("TIM single multiline paste test failed: "+status+" exact="+(box.Text==text));
            }
            Controls.Remove(host);
        }
        editor.Focus();
        Console.WriteLine("PASS TIM focus, writable role, identity, chat switch, keyboard navigation and single multiline paste in isolated test edit");
    }
    static void CheckCommentReadback(){
        var field=new Desktop.InputField{Chromium=true,ChromiumCombo=true};
        var before=new Desktop.DraftState{Value="正文：结尾",HasCaretReadback=true};
        var after=new Desktop.DraftState{Value="正文：第一行\n第二行结尾",HasCaretReadback=true};
        if(!Desktop.DraftConfirms(field,"第一行\n\n第二行",before,after))throw new Exception("Rich comment normalized paragraph break");
        after.Value="正文：A\u00a0B\u200b结尾";
        if(!Desktop.DraftConfirms(field,"A B",before,after))throw new Exception("Rich comment whitespace");
        before.Value=after.Value="在这里";before.MatchesAtCaret=after.MatchesAtCaret=true;
        before.CaretOffset=after.CaretOffset=3;
        if(Desktop.DraftConfirms(field,"在这里",before,after))throw new Exception("An unchanged comment is not confirmation");
        after.CaretOffset=6;
        if(!Desktop.DraftConfirms(field,"在这里",before,after))throw new Exception("Delayed value with a confirmed new caret span");
        field.Identity=new[]{1,2};
        var rebuilt=new Desktop.InputField{Chromium=true,ChromiumCombo=true,Identity=new[]{1,3}};
        if(!Desktop.SameComment(field,field) || Desktop.SameComment(field,rebuilt) || Desktop.SameComment(field,null))
            throw new Exception("A changed editor cannot receive another paste");
        var a=new Desktop.DraftState{Value="待办",Bounds=new System.Windows.Rect(40,60,250,25)};
        var b=new Desktop.DraftState{Value="待办完成",Bounds=new System.Windows.Rect(40,35,250,50)};
        if(!Desktop.RebuiltCommentConfirms(a,b,"完成") || Desktop.RebuiltCommentConfirms(a,b,"其他") ||
            Desktop.RebuiltCommentConfirms(a,a,"待办") || Desktop.RebuiltCommentConfirms(null,b,"完成"))
            throw new Exception("Rebuilt comment must show the exact insertion");
        b.Bounds=new System.Windows.Rect(200,60,250,25);
        if(Desktop.RebuiltCommentConfirms(a,b,"完成"))throw new Exception("Unrelated comment cannot confirm insertion");
        field.ChromiumCombo=false;
        if(Desktop.DraftConfirms(field,"在这里",before,after))throw new Exception("Non-combo readback became too permissive");
        Console.WriteLine("PASS comment identity, rebuilt editor, line breaks, spaces, stale value, unchanged draft and regular editor guard");
    }
    async Task VerifyLibraryFlow(){
        CheckCommentReadback();
        await VerifyCancellation();
        await VerifyTim();
        const string expectedDraft="会议室已经订好了。\r\n\r\n明天下午三点开会";
        var cfg=new Settings{Key="fixture-only",KeepHistory=true,EditSelection=false,PlayCues=false,PauseMedia=false};
        var records=new List<Entry>();string learned=null;int saves=0;var url="http://127.0.0.1:"+fixturePort;
        var socket=new Uri("ws://127.0.0.1:"+fixturePort+"/short-recording");
        string archive=null;
        string temp=Path.Combine(Path.GetTempPath(),"shuobei-history-"+Guid.NewGuid().ToString("N"));
        var clips=new RecordingArchive(temp);
        cfg.SaveAudio=true;
        using(var sample=new MainWindow(cfg,records,socket,url+"/library-edit",persist:(file,data)=>{
            if(file=="cloud.dat"){learned=((Settings)data).Words;return;}
            if(file!="history.dat")throw new Exception("Unexpected settings write");
            archive=Json.Encode(data);System.Threading.Interlocked.Increment(ref saves);
        },testArchive:clips)){
            var h=sample.Handle;
            Func<string,object> field=n=>typeof(MainWindow).GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(sample);
            Action key=()=>{Desktop.PostMessage(h,Desktop.AltPressed,IntPtr.Zero,IntPtr.Zero);Desktop.PostMessage(h,Desktop.AltReleased,IntPtr.Zero,IntPtr.Zero);};
            await FocusEditor();key();await Until(()=>field("phase").ToString()=="Recording",2500);
            await Task.Delay(550);
            if(Desktop.GetForegroundWindow()!=Handle || !editor.Focused)throw new Exception("Test editor lost focus");
            var target=Desktop.Target.Current();
            typeof(MainWindow).GetMethod("StopAt",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(sample,new object[]{target});
            var hud=(Indicator)field("indicator");
            var caption=typeof(Indicator).GetField("caption",BindingFlags.Instance|BindingFlags.NonPublic);
            if(!Equals(caption.GetValue(hud),"正在整理"))throw new Exception("Expected a single processing caption immediately after stop");
            await Until(()=>field("phase").ToString()=="Ready",8000);
            if(editor.Text!=expectedDraft || records.Count!=1 || records[0].Text!=expectedDraft || records[0].Delivery!="已输入" || saves<2)
                throw new Exception("Draft verification failed. Test editor focused="+(Desktop.GetForegroundWindow()==Handle&&editor.Focused)+
                    ", text matched="+(editor.Text==expectedDraft)+", records="+records.Count+", saves="+saves+
                    ", final matched="+(records.Count==1 && records[0].Text==expectedDraft)+", confirmed="+(records.Count==1 && records[0].Delivery=="已输入"));
            var card=(ResultCard)field("resultCard");
            if(card.Visible)throw new Exception("Unwanted copy card after confirmed delivery");
            int rate;
            if(clips.Load(records[0].AudioId,out rate).Length<2000 || rate!=16000)throw new Exception("No recorded audio");
            var silent=new Entry{Text="回放验证",Raw="回放验证"};records.Add(silent);
            clips.Save(silent,new byte[9600],16000);
            var library=(LibraryView)field("library");
            library.ToggleAudio(silent);await Until(()=>library.Playing==null,4500);
            if(((Wpf.TextBlock)field("status")).Text!="已输入")throw new Exception("Silent playback could not complete");
            clips.Delete(silent.AudioId);records.Remove(silent);
            Console.WriteLine("PASS exact paragraph breaks in native editor, encrypted audio and silent playback");
            var monitor=(CorrectionCoach)field("corrections");
            cfg.Personalize=true;
            await Task.Delay(800);
            int at=editor.Text.IndexOf("\r\n\r\n",StringComparison.Ordinal);
            editor.Select(at,4);editor.SelectedText="";
            await Until(()=>((Settings)field("cfg")).Profiles!=null,6200);
            var profile=((Settings)field("cfg")).Profiles.Values.Single();
            if(profile.Samples!=1||profile.Breaks!=-1)throw new Exception("Wrong paragraph preference");
            Console.WriteLine("PASS local observation of a stable edit to the inserted range");
            learned=null;editor.Text=expectedDraft;editor.Select(editor.TextLength,0);
            monitor.Watch(target,await Desktop.Identify(target),expectedDraft,"通用写作");
            await Task.Delay(600);editor.Select(editor.TextLength-2,2);editor.SelectedText="开课";
            await Until(()=>hud.ShowsCorrection,7000);
            if(!Equals(caption.GetValue(hud),"开会  →  开课") || learned!=null)throw new Exception("Normal delivery failed to attach correction coach");
            ClickRemember(hud);await Until(()=>learned!=null,3000);
            if(learned!="开会 ≈ 开课")throw new Exception("Remember did not persist the confirmed rule");
            editor.Text=expectedDraft;editor.Select(editor.TextLength,0);
            await FocusEditor();key();await Until(()=>field("phase").ToString()=="Recording",2500);
            await Task.Delay(550);
            if(Desktop.GetForegroundWindow()!=Handle || !editor.Focused)throw new Exception("Test editor lost focus before the failure case");
            target=Desktop.Target.Current();
            typeof(MainWindow).GetMethod("StopAt",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(sample,new object[]{target});
            await Until(()=>field("phase").ToString()=="Ready" && card.Visible,8000);
            var failure=records.First();
            if(records.Count!=2 || !failure.NeedsPolish || !failure.Raw.Contains("明天") || !archive.Contains("整理失败"))
                throw new Exception("Cloud failure did not preserve the original transcript in history");
            var window=(System.Windows.Window)System.Windows.Interop.HwndSource.FromHwnd(card.Handle).RootVisual;
            SaveCardPreview(window);
            var originalTheme=card.UseDark;
            card.UseDark=()=>true;
            card.Offer(new string('测',250)+"\n两行",Handle);
            await Task.Delay(130);
            var excerpt=(System.Windows.Controls.TextBlock)window.FindName("Excerpt");
            if(excerpt.ActualWidth>329 || excerpt.ActualHeight>47 || excerpt.Text.Contains("\n") ||
               ((System.Windows.Media.SolidColorBrush)window.Resources["Paper"]).Color.R>100)throw new Exception("Long transcript in dark mode "+excerpt.ActualWidth+"x"+excerpt.ActualHeight);
            var click=new Action<string>(name=>((System.Windows.Controls.Button)window.FindName(name)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)));
            click("Previous");if(excerpt.Text!=failure.Raw)throw new Exception("Previous result");
            click("Next");card.UseDark=originalTheme;click("Dismiss");
            if(!card.Visible || excerpt.Text!=failure.Raw)throw new Exception("Queued result");
            Console.WriteLine("PASS copy card light and dark layouts, queue and long preview");
            var link=(System.Windows.Controls.Button)window.FindName("OpenHistory");
            link.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var view=(LibraryView)field("library");
            if(card.Visible || view.Part<System.Windows.Controls.TextBlock>("Title").Text!="历史记录")throw new Exception("Copy card did not open the history detail");
            view.RetryEntry(failure);
            await Until(()=>field("phase").ToString()=="Ready",8000);
            var saved=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Entry[]>(archive);
            if(records.Count!=2 || failure.NeedsPolish || failure.Delivery!="已重新整理" || saved[0].Text!=expectedDraft ||
                editor.Text!=expectedDraft)throw new Exception("Historical retry duplicated a record or typed into the previous editor");
            typeof(MainWindow).GetMethod("Quit",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(sample,null);
            await Task.Delay(250);
            if(String.IsNullOrEmpty(failure.AudioId) || !clips.Retire(records.Select(r=>r.AudioId),new Entry[0]))throw new Exception("Retry audio access");
            Directory.Delete(Path.Combine(temp,"Clips"));Directory.Delete(temp);
            Console.WriteLine("PASS targeted hotkey recording -> ASR -> GLM -> confirmed two-paragraph draft, saved delivery, copy card detail and historical retry without duplicate input");
        }
    }
    static async Task ClickCard(ResultCard card,System.Windows.FrameworkElement control){
        var p=control.PointToScreen(new System.Windows.Point(control.ActualWidth/2,control.ActualHeight/2));
        var target=new Point((int)Math.Round(p.X),(int)Math.Round(p.Y));var old=Cursor.Position;
        if(WindowFromPoint(target)!=card.Handle)throw new Exception("Copy card action is covered");
        if(copyOnly){
            // Keep the user's pointer in place while exercising the public accessibility action.
            var root=System.Windows.Window.GetWindow(control);
            var hit=root.InputHitTest(root.PointFromScreen(p)) as System.Windows.DependencyObject;
            if(hit==null || (hit!=control && !control.IsAncestorOf(hit)))throw new Exception("Button hit test failed: "+control.Name);
            var handle=card.Handle;string name=control.Name;
            await Task.Run(delegate{
                var surface=System.Windows.Automation.AutomationElement.FromHandle(handle);
                var element=surface.FindFirst(System.Windows.Automation.TreeScope.Descendants,new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.AutomationIdProperty,name));
                var invoke=(System.Windows.Automation.InvokePattern)element.GetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern);invoke.Invoke();
            });
            await Task.Delay(55);return;
        }
        Cursor.Position=target;
        try{
            await Task.Delay(85);
            if(Cursor.Position!=target || WindowFromPoint(target)!=card.Handle)throw new Exception("Button was covered");
            if(!control.IsMouseOver)throw new Exception("Pointer did not reach card button "+control.Name);
            mouse_event(2,0,0,0,UIntPtr.Zero);await Task.Delay(60);mouse_event(4,0,0,0,UIntPtr.Zero);
            await Task.Delay(55);
            Console.WriteLine("Clicked copy card action "+control.Name);
        }finally{if(Cursor.Position==target)Cursor.Position=old;}
    }
    static void SaveCardPreview(System.Windows.Window window){
        var surface=(System.Windows.FrameworkElement)window.Content;
        var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth),(int)Math.Ceiling(surface.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(surface);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using(var file=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"copy-card-preview.png")))png.Save(file);
    }
    async Task VerifyCard(ResultCard card,string s){
        var window=System.Windows.Window.GetWindow((System.Windows.DependencyObject)System.Windows.Interop.HwndSource.FromHwnd(card.Handle).RootVisual);
        var content=(System.Windows.Controls.TextBlock)window.FindName("Excerpt");
        var copyButton=(System.Windows.Controls.Button)window.FindName("Copy");
        var title=(System.Windows.Controls.TextBlock)window.FindName("CopyLabel");
        if(content.Text!=s)throw new Exception("Result card text did not match");
        await Task.Delay(3400);
        if(!card.Visible)throw new Exception("Result card expired");
        SaveCardPreview(window);
        string longText="会议安排已经确认，下面是完整的时间和地点。\r\n"+new string('字',90)+"  末尾。";
        card.Offer(longText,Handle);
        await Task.Delay(150);
        var back=(System.Windows.Controls.Button)window.FindName("Previous");
        var next=(System.Windows.Controls.Button)window.FindName("Next");
        await ClickCard(card,back);await Until(()=>content.Text==s,1200);
        await ClickCard(card,next);await Until(()=>content.Text.EndsWith("末尾。"),1200);
        if(content.Text.Contains("\n") || content.ActualWidth>329 || content.TextTrimming!=System.Windows.TextTrimming.CharacterEllipsis)
            throw new Exception("Long result preview is not bounded");
        System.Runtime.InteropServices.ComTypes.IDataObject oldClipboard;
        if(OleGetClipboard(out oldClipboard)<0)throw new Exception("Clipboard unavailable for test");
        uint stamp=0;
        try{
            await ClickCard(card,copyButton);await Until(()=>title.Text=="已复制",1200);
            stamp=GetClipboardSequenceNumber();
            if(!card.Visible || Clipboard.GetText()!=longText)throw new Exception("Copy did not preserve exact full text");
            await Until(()=>card.Visible && content.Text==s && copyButton.IsEnabled,1600);
            await ClickCard(card,(System.Windows.Controls.Button)window.FindName("Dismiss"));
            await Until(()=>!card.Visible,1200);
        }finally{
            if(stamp!=0&&GetClipboardSequenceNumber()==stamp)OleSetClipboard(oldClipboard);
            if(oldClipboard!=null&&Marshal.IsComObject(oldClipboard))Marshal.ReleaseComObject(oldClipboard);
        }
        Console.WriteLine("PASS modeless dark copy card, exact multiline clipboard, 400 ms confirmation, queue navigation and close button");
    }
    static async Task<GlobalSystemMediaTransportControlsSession[]> PlayerSessions(){
        var sessions=await MediaPause.GetSessions();
        return sessions.Where(s=>String.Equals(s.SourceAppUserModelId,mediaApp,StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    void TapMediaTestHotkey(){
        // Deliver the two messages from the keyboard hook to this test instance only.
        if(!Desktop.PostMessage(app.Handle,Desktop.AltPressed,IntPtr.Zero,IntPtr.Zero) ||
           !Desktop.PostMessage(app.Handle,Desktop.AltReleased,IntPtr.Zero,IntPtr.Zero))throw new Exception("Test hotkey message rejected");
    }
    async Task VerifyMedia(){
        var players=await PlayerSessions();
        if(players.Length!=1)throw new Exception("Expected one session from the named test player");
        var session=players[0];
        if(session.GetPlaybackInfo().PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            throw new Exception("The named player must already be playing for this check");
        app.Show();app.Hide();
        Exception failure=null;
        try{
            TapMediaTestHotkey();
            await Until(()=>session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused,3500);
            var alreadyPaused=new MediaPause(PlayerSessions);alreadyPaused.Begin();await alreadyPaused.Settled;alreadyPaused.End();await alreadyPaused.Settled;
            if(session.GetPlaybackInfo().PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                throw new Exception("An initially paused session was incorrectly resumed");
            TapMediaTestHotkey();
            await Until(()=>session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,3500);
            Console.WriteLine("PASS right Alt paused and resumed "+mediaApp+"; an initially paused session stayed paused");
        }catch(Exception ex){failure=ex;}finally{playback.End();}
        await playback.Settled;
        if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    static void VerifyMicrophone(LibraryView view){
        if(view.Part<Wpf.Button>("MicrophoneSettings")==null)throw new Exception("No sidebar microphone entry");
        var first=new AudioInput{Number=0,Name="前面板麦克风",LegacyName="前面板",Id="front",IsDefault=true};
        var mix=new AudioInput{Number=1,Name="立体声混音",LegacyName="混音",Id="mix"};
        var inputs=new[]{first,mix};
        var profile=new Settings{Key="fixture-only",MicrophoneId="front",MicrophoneName=first.Name};
        if(profile.ForDailyUse().WithCloud(false,"qwen-plus","other").MicrophoneId!="front" ||
            AudioInput.Find(inputs,"前面板","")!=first)throw new Exception("Lost saved microphone");
        string saved=null;
        var dlg=new MicrophoneWindow(profile,view.Root.Resources,(name,id)=>saved=id,()=>inputs);
        var form=(Wpf.StackPanel)dlg.Window.Content;
        var choice=form.Children.OfType<Wpf.ComboBox>().Single();
        var actions=form.Children.OfType<Wpf.DockPanel>().Single();
        var test=actions.Children.OfType<Wpf.Button>().Single();
        var gauge=form.Children.OfType<Wpf.ProgressBar>().Single();
        var save=actions.Children.OfType<Wpf.StackPanel>().Single().Children.OfType<Wpf.Button>().Single(b=>Equals(b.Content,"保存"));
        Action<Wpf.Button> click=b=>b.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.Button.ClickEvent));
        Exception failure=null;
        dlg.Window.ContentRendered+=async delegate{
            try{
                if(choice.SelectedIndex!=1 || !test.IsEnabled)throw new Exception("Incorrect initial microphone");
                click(test);await Until(()=>gauge.Value>0,4000);
                if(Microphone.KeepAudio || Microphone.ChosenId!="front")throw new Exception("Device preview retained audio or used wrong input");
                inputs=new[]{mix};await Until(()=>!test.IsEnabled,3500);
                if(gauge.Value!=0 || saved!=null)throw new Exception("Disconnected preview was not released");
                first.Number=2;inputs=new[]{mix,first};await Until(()=>choice.SelectedIndex==2 && test.IsEnabled,3500);
                choice.SelectedIndex=0;click(test);await Task.Delay(240);
                if(Microphone.ChosenId!="" || Microphone.KeepAudio)throw new Exception("Default microphone preview");
                choice.SelectedIndex=2;
                if(gauge.Value!=0)throw new Exception("Previous test was not stopped");
                click(save);
            }catch(Exception ex){failure=ex;dlg.Window.Close();}
        };
        dlg.Window.ShowDialog();
        if(failure!=null)throw failure;
        if(saved!="front")throw new Exception("Lost microphone after renumbering");
        Console.WriteLine("PASS microphone selector, local-only level meter, hot unplug, new device order, default and saved ID");
    }
    async Task Run(){
        Func<string,object> field=name=>typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(app);
        var diagnostic=new Timer{Interval=250};string last="";
        diagnostic.Tick+=delegate {
            string now=field("phase")+"/"+((System.Windows.Controls.TextBlock)field("status")).Text+"/held="+field("altDown");
            if(now!=last){last=now;var t=(Desktop.Target)field("target");var fg=Desktop.Target.Current();var hud=(Indicator)field("indicator");
                Console.WriteLine("State "+now+" targetEditor="+(t.Window==Handle)+" targetFocus="+(t.Focus==editor.Handle)+" nowEditor="+(fg.Window==Handle)+" nowFocus="+(fg.Focus==editor.Handle)+" targetHUD="+(hud.IsHandleCreated&&t.Window==hud.Handle)+" currentHUD="+(hud.IsHandleCreated&&fg.Window==hud.Handle));}
        };diagnostic.Start();
        try{
            if(mediaApp!=null){await VerifyMedia();exitCode=0;return;}
            if(correctionOnly){
                string savedWords=null;var hud=(Indicator)field("indicator");
                var coach=new CorrectionCoach(hud,()=>savedWords,v=>savedWords=v);
                try{await VerifyCorrections(coach,hud,()=>savedWords);exitCode=0;}finally{coach.Stop();}
                return;
            }
            if(libraryFlow){await VerifyLibraryFlow();exitCode=0;return;}
            if(copyOnly){
                await FocusEditor();
                var card=(ResultCard)field("resultCard");
                string sample="明天下午三点开会。";
                card.Offer(sample,Handle);await Task.Delay(180);
                if(Desktop.GetForegroundWindow()!=Handle)throw new Exception("Result card took focus");
                await VerifyCard(card,sample);
                exitCode=0;return;
            }
            app.Show();app.Hide();await FocusEditor();
            var target=Desktop.Target.Current();
            if(!Desktop.TypeText(target,"中文 ABC"))throw new Exception("Unicode injection rejected");
            await Until(()=>editor.Text=="中文 ABC",1500);
            Console.WriteLine("PASS real foreground Unicode insertion");
            editor.Clear();
            if(!await Desktop.Deliver(target,"第一行\n第二行",await Desktop.Identify(target)))throw new Exception("Multiline paste rejected");
            await Until(()=>editor.Text.Replace("\r","")=="第一行\n第二行",1500);
            Console.WriteLine("PASS multiline insertion");
            editor.Clear();
            var chatCaret=Desktop.Target.Current();
            if(!chatCaret.HasInsertionCaret || !await Desktop.Paste(chatCaret,"收到",true) || editor.Text!="收到")
                throw new Exception("Guarded chat paste failed for a single line");
            if(await Desktop.Paste(chatCaret,"过期位置",true) || editor.Text!="收到")
                throw new Exception("Guarded chat paste accepted a moved caret");
            chatCaret=Desktop.Target.Current();
            if(!await Desktop.Paste(chatCaret,"\n明天见",true) || editor.Text!="收到\r\n明天见")
                throw new Exception("Guarded chat paste failed for multiple lines");
            Console.WriteLine("PASS chat clipboard path inserts at the same caret and rejects a stale caret");
            using(var other=new Form{Text="另一个验收窗口"}) {
                other.Show();other.Activate();await Until(()=>Desktop.GetForegroundWindow()==other.Handle,1500);
                if(Desktop.TypeText(target,"wrong"))throw new Exception("Wrong-target insertion");
                Console.WriteLine("PASS changed foreground suppresses insertion");other.Close();
            }
            await FocusEditor();editor.Clear();
            if(Desktop.ModifiersDown())throw new Exception("Another keyboard modifier is held.");
            Microphone.QuietSample=useFixture;
            await TapRightAlt(true);
            await Until(()=>!((bool)field("altDown"))&&field("phase").ToString()=="Recording",2000);
            var capsule=(Indicator)field("indicator");
            await Task.Delay(120);
            int first=SampleBars(capsule.Handle);
            await Until(()=>Math.Abs(SampleBars(capsule.Handle)-first)>=5,5000);
            if(useFixture){
                await Until(()=>SampleBars(capsule.Handle)>=65,4000);
                Console.WriteLine("PASS visibly expanded desktop waveform for -36 dB speech");
            }
            Console.WriteLine("PASS hands-free capsule stays up after key release and waveform responds to sample audio");
            await Until(()=>Microphone.AllFrames,14000);
            if(field("phase").ToString()!="Recording")throw new Exception("Recording ended before second tap: "+field("phase"));
            if(editor.TextLength!=0)throw new Exception("Editor changed before second tap: length="+editor.TextLength);
            if(cues.Played.Count!=1||!cues.Played[0])throw new Exception("Start cue was not accepted exactly once");
            if(Desktop.GetForegroundWindow()!=Handle)throw new Exception("Test editor lost focus.");
            var wait=Stopwatch.StartNew();await TapRightAlt(false);
            await Until(()=>editor.Text.Contains("下午")||editor.Text.Contains("15")||field("phase").ToString()=="Ready",60000);
            await Task.Delay(150);
            string s=editor.Text;
            if(!s.Contains("明天")||s.Contains("上午")||!(s.Contains("三")||s.Contains("3")||s.Contains("15")))throw new Exception("Time correction mismatch in test result.");
            if(cues.Played.Count!=2||cues.Played[1])throw new Exception("End cue was not accepted exactly once");
            Console.WriteLine("PASS Windows audio output accepted the original start and end cues in order");
            Console.WriteLine("PASS right Alt tap -> hands-free recording -> second tap -> text in foreground");
            Console.WriteLine("Result: "+s+" | second-tap-to-text <= "+wait.Elapsed.TotalSeconds.ToString("0.00")+" s");
            if(useFixture){
                editor.Clear();await FocusEditor();await TapRightAlt(false);
                await Until(()=>field("phase").ToString()=="Recording"&&Microphone.AllFrames,14000);
                await ClickCapsule(capsule.Handle,169);
                await Until(()=>field("phase").ToString()=="Ready"&&editor.Text==s,6000);
                if(cues.Played.Count!=4||!cues.Played[2]||cues.Played[3])throw new Exception("Click-stop sound pair did not match keyboard pair");
                Console.WriteLine("PASS checkmark finishes dictation without stealing editor focus");
                await TapRightAlt(false);
                await Until(()=>field("phase").ToString()=="Recording",2000);
                await ClickCapsule(capsule.Handle,25);
                await Until(()=>field("phase").ToString()=="Ready",5000);
                if(editor.Text!=s || ((System.Windows.Controls.TextBlock)field("status")).Text!="已取消" || (bool)field("canRetry") || field("lastAudio")!=null ||
                    Desktop.GetForegroundWindow()!=Handle)throw new Exception("Cancel affected the editor or left a recording");
                Console.WriteLine("PASS cross cancels and leaves the foreground editor intact");
                var card=(ResultCard)field("resultCard");
                if(card.Visible)throw new Exception("Unwanted result card after successful input or cancellation");
                await TapRightAlt(false);await Until(()=>field("phase").ToString()=="Recording",2000);
                var blur=new Button{Text="非输入区域",Dock=DockStyle.Bottom};Controls.Add(blur);blur.BringToFront();blur.Focus();
                await Until(()=>Microphone.AllFrames,14000);await TapRightAlt(false);
                await Until(()=>field("phase").ToString()=="Ready"&&card.Visible,6000);
                if(editor.Text!=s || Desktop.GetForegroundWindow()!=Handle)throw new Exception("Fallback failed: text unchanged="+(editor.Text==s)+" editor foreground="+(Desktop.GetForegroundWindow()==Handle)+" card foreground="+(Desktop.GetForegroundWindow()==card.Handle));
                await VerifyCard(card,s);
                blur.Dispose();await FocusEditor();
                app.RestorePending("这是迁移后的待整理转写。");
                var retry=typeof(MainWindow).GetMethod("Retry",BindingFlags.Instance|BindingFlags.NonPublic);
                await (Task)retry.Invoke(app,null);
                if(((System.Windows.Controls.TextBox)field("result")).Text!="明天下午三点开会" || editor.Text!=s)throw new Exception("Restored text retry failed");
                Console.WriteLine("PASS text-only retry after application upgrade");
                await RecoveryPaths();
            }
            exitCode=0;
        }catch(Exception e){Console.Error.WriteLine(e.Message+" | "+((System.Windows.Controls.TextBlock)field("guide")).Text);}
        finally{
            diagnostic.Dispose();
            if(pressed)keybd_event(0xA5,0x38,3,UIntPtr.Zero);
            if(Desktop.GetForegroundWindow()==Handle&&previous!=IntPtr.Zero)SetForegroundWindow(previous);
            app.Dispose();Close();Application.ExitThread();
        }
    }
    // No SendInput, microphone, clipboard or cloud. Only the fixture's own
    // Windows hook is detached. Simulate key transitions on its dispatcher.
    sealed class KeySink:NativeWindow, IDisposable {
        internal int Presses,Releases;
        internal KeySink(){CreateHandle(new CreateParams{Parent=new IntPtr(-3)});}
        protected override void WndProc(ref Message m){
            if(m.Msg==Desktop.AltPressed){Presses++;return;}
            if(m.Msg==Desktop.AltReleased){Releases++;return;}
            base.WndProc(ref m);
        }
        public void Dispose(){DestroyHandle();}
    }
    static int VerifyHotkey(){
        try{
            using(var sink=new KeySink())
            using(var key=new Desktop.RightAlt(sink.Handle,()=>0)){
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var type=key.GetType();
                var pump=(System.Windows.Threading.Dispatcher)type.GetField("pump",flags).GetValue(key);
                var field=type.GetField("hook",flags);
                var callback=type.GetMethod("OnKey",flags);
                var unhook=type.GetMethod("UnhookWindowsHookEx",BindingFlags.Static|BindingFlags.NonPublic);
                IntPtr initial=IntPtr.Zero;
                Action<int> simulate=delegate(int msg){
                    IntPtr packet=Marshal.AllocHGlobal(32);
                    try{
                        Marshal.WriteInt32(packet,(int)Keys.RMenu);
                        var ret=(IntPtr)callback.Invoke(key,new object[]{0,new IntPtr(msg),packet});
                        if(ret!=new IntPtr(1))throw new Exception("Shortcut was not handled");
                    }finally{Marshal.FreeHGlobal(packet);}
                };
                pump.Invoke((Action)delegate{
                    initial=(IntPtr)field.GetValue(key);
                    simulate(0x104);simulate(0x104);
                    if(!key.Held || !(bool)unhook.Invoke(null,new object[]{initial}))throw new Exception("Test hook removal failed");
                });
                Application.DoEvents();
                if(sink.Presses!=1 || !key.TakePress().HasValue || key.TakePress().HasValue)throw new Exception("Repeated key down was not filtered");
                Console.WriteLine("PASS independent dispatcher and single right Alt press");
                var elapsed=Stopwatch.StartNew();
                while(key.Held && elapsed.ElapsedMilliseconds<23000)System.Threading.Thread.Sleep(50);
                Application.DoEvents();
                if(key.Held || sink.Releases!=1 || !key.Running)throw new Exception("Lost hook did not recover");
                Console.WriteLine("PASS timer restored missing hook and cleared held key in "+elapsed.ElapsedMilliseconds+" ms");
                pump.Invoke((Action)delegate{
                    IntPtr current=(IntPtr)field.GetValue(key);
                    if(current==IntPtr.Zero || current==initial)throw new Exception("Hook not replaced");
                    simulate(0x104);simulate(0x105);simulate(0x100);
                });
                key.Refresh(true);
                pump.Invoke(System.Windows.Threading.DispatcherPriority.Background,(Action)delegate{});
                Application.DoEvents();
                if(sink.Presses!=3 || sink.Releases!=3 || key.Held || !key.TakePress().HasValue || !key.TakePress().HasValue || key.TakePress().HasValue)
                    throw new Exception("Unbalanced shortcut after refresh");
                Console.WriteLine("PASS next press, release and resume reset");
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    [STAThread] static int Main(string[] args){
        if(args.Length>0 && args[0]=="--hotkey")return VerifyHotkey();
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        if(args.Length>0 && args[0]=="--microphones"){
            var runtime=new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
            try{
                var profile=new Settings();
                var view=new LibraryView(new List<Entry>(),()=>profile,()=>IntPtr.Zero,action=>action());
                VerifyMicrophone(view);
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{runtime.Shutdown();}
        }
        correctionOnly=args.Length>0 && args[0]=="--corrections";
        copyOnly=args.Length>0 && args[0]=="--copy-card";
        libraryFlow=args.Length==2 && args[1]=="--library-flow";
        if(args.Length==3 && args[1]=="--media")mediaApp=args[2];
        string port=(copyOnly||correctionOnly)?"0":args.Length>0?args[0]:null;
        if(!libraryFlow || port==null)return 3;
        Settings cfg=new Settings{Key="fixture-only"};
        cfg.KeepHistory=false;cfg.EditSelection=false;cfg.PauseMedia=mediaApp!=null;
        Desktop.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var test=new DesktopFlow(cfg,port)){Application.Run(test);return test.exitCode;}
    }
}
