using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.Wave;
using Wpf=System.Windows.Controls;
using System.Windows.Forms.Integration;

[assembly: System.Reflection.AssemblyTitle("说呗")]
[assembly: System.Reflection.AssemblyProduct("说呗")]
[assembly: System.Reflection.AssemblyDescription("Windows 语音输入")]
namespace Shuobei {
    internal static class Program {
        internal static readonly uint ShowExisting = Desktop.RegisterWindowMessage("Shuobei.Dictation.Show.1");
        internal static readonly uint ShowOpenAISettings = Desktop.RegisterWindowMessage("Shuobei.Dictation.OpenAISettings.1");
        [STAThread] static void Main(string[] args) {
            // This Framework build otherwise defaults to SSL 3.0 and TLS 1.0.
            System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
            bool owner;
            using (var mutex = new Mutex(true, @"Local\Shuobei.Dictation.1", out owner)) {
                bool openAI=Array.Exists(args,s=>s=="--openai-settings");
                if (!owner) { if(Array.Exists(args,s=>s=="--tray"))return; Desktop.PostMessage(new IntPtr(0xffff), openAI?ShowOpenAISettings:ShowExisting, IntPtr.Zero, IntPtr.Zero); return; }
                Desktop.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var window=new MainWindow();
                bool resumePending=Array.Exists(args,s=>s=="--resume-text");
                if(resumePending || Array.Exists(args,s=>s=="--recent-text")){
                    using(var reader=new StreamReader(Console.OpenStandardInput(),System.Text.Encoding.UTF8)){
                        char[] buffer=new char[64000];int count=reader.ReadBlock(buffer,0,buffer.Length);
                        if(count>0){
                            string text=new string(buffer,0,count);
                            if(resumePending)window.RestorePending(text);else window.RestoreRecent(text);
                        }
                    }
                }
                if(Array.Exists(args,s=>s=="--tray"))window.StartInTray=true;
                if(openAI)window.Shown+=delegate{Desktop.PostMessage(window.Handle,ShowOpenAISettings,IntPtr.Zero,IntPtr.Zero);};
                Application.Run(window);
            }
        }
    }

    internal sealed partial class MainWindow : Form {
        enum Phase { Ready, Recording, Stopping, Processing }
        const string Usage="轻按右 Alt 开始，在想填字的输入框里再按一次结束";
        readonly LibraryView library;
        readonly Action<string,object> saveLocal;
        readonly Wpf.TextBlock status, guide;
        readonly Wpf.Button setup, retry, copy, history;
        readonly Wpf.TextBox result;
        Entry retryRecord;
        DateTime historyDay=DateTime.Today;
        readonly NotifyIcon tray=new NotifyIcon();
        readonly Indicator indicator=new Indicator();
        readonly CorrectionCoach corrections;
        readonly ResultCard resultCard=new ResultCard();
        readonly RecordingCues cues;
        readonly MediaPause media;
        readonly System.Windows.Forms.Timer clock=new System.Windows.Forms.Timer {Interval=60};
        Settings cfg;
        readonly System.Collections.Generic.List<Entry> entries;
        readonly Uri speechEndpoint;
        readonly string editingEndpoint;
        Desktop.RightAlt hotkey;
        long nextHotkeyCheck;
        bool sessionEvents;
        [System.Runtime.InteropServices.DllImport("wtsapi32.dll")]
        static extern bool WTSRegisterSessionNotification(IntPtr window,uint flags);
        [System.Runtime.InteropServices.DllImport("wtsapi32.dll")]
        static extern bool WTSUnRegisterSessionNotification(IntPtr window);
        Desktop.Target target;
        readonly Desktop.WeChatDestination.Clicks chatClicks=new Desktop.WeChatDestination.Clicks();
        Desktop.WeChatDestination weChat;
        Desktop.TimDestination tim;
        Task<Desktop.InputField> initialField;
        readonly Func<IntPtr,bool> isFigma;
        IntPtr commentWindow;
        Task<Desktop.InputField> commentAtStart;
        IVoiceSession voice;
        Task<string> network, selected, nearby;
        CancellationTokenSource work;
        Microphone mic;
        SpeechMeter displayMeter;
        readonly float[] samples=new float[69];
        Phase phase=Phase.Ready;
        volatile bool altDown,hardwarePress,quitting;
        bool closing, inSettings, canRetry, manual;
        bool HoldingAlt {get{return altDown && (!hardwarePress || (hotkey!=null && hotkey.Held));}}
        bool discardRecording;
        bool showingRecovery;
        int rate;
        byte[] lastAudio;
        string raw="", application="", sourceSelection="";
        long began, hideAt, stoppedAt;
        static long Now {get{return (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0/System.Diagnostics.Stopwatch.Frequency));}}

        public MainWindow():this(Vault.Read("cloud.dat",new Settings()).ForDailyUse(),Vault.Read("history.dat",new System.Collections.Generic.List<Entry>()),persistInitialHistory:true) {}
        internal MainWindow(Settings profile,System.Collections.Generic.List<Entry> records,Uri speechAddress=null,string editingAddress=null,RecordingCues sounds=null,MediaPause playback=null,bool persistInitialHistory=false,Action<string,object> persist=null,RecordingArchive testArchive=null,Func<IntPtr,bool> commentHost=null) {
            isFigma=commentHost??Desktop.IsFigmaWindow;
            archive=persistInitialHistory?new RecordingArchive(Vault.Dir):testArchive;
            cfg=profile; entries=records;saveLocal=persist??Vault.Write;
            corrections=new CorrectionCoach(indicator,()=>cfg.Words,StoreWords);
            corrections.LearnLayout=Learn;
            corrections.Feedback+=(message,owner)=>{indicator.Display(message,owner);hideAt=Now+1700;};
            cues=sounds??new RecordingCues();
            media=playback??new MediaPause();
            speechEndpoint=speechAddress;editingEndpoint=editingAddress;
            Text="说呗";Font=new Font("Microsoft YaHei UI",9.5f);
            using(var iconStream=typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))Icon=new Icon(iconStream);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            BackColor=Color.White;ClientSize=new Size(1020,728);MinimumSize=new Size(780,490);ClientSize=new Size(Math.Min(ClientSize.Width,Screen.PrimaryScreen.WorkingArea.Width-40),Math.Min(ClientSize.Height,Screen.PrimaryScreen.WorkingArea.Height-85));StartPosition=FormStartPosition.CenterScreen;
            PrepareHistory(persistInitialHistory);
            library=new LibraryView(entries,()=>cfg,()=>Handle,Manage);
            HandleCreated+=delegate{LibraryView.TitleBar(Handle,((System.Windows.Media.SolidColorBrush)library.Root.Resources["Paper"]).Color.R<128);};
            Controls.Add(new ElementHost{Dock=DockStyle.Fill,Child=library.Root});
            status=library.Part<Wpf.TextBlock>("Status");guide=library.Part<Wpf.TextBlock>("Guide");guide.Text=Usage;
            setup=library.Part<Wpf.Button>("Setup");history=library.Part<Wpf.Button>("HistoryNav");
            result=library.Part<Wpf.TextBox>("Result");copy=library.Part<Wpf.Button>("Copy");retry=library.Part<Wpf.Button>("Retry");
            indicator.FinishRequested+=Stop;indicator.CancelRequested+=RequestCancel;
            library.Part<Wpf.Button>("StartDictation").Click+=delegate{
                if(phase!=Phase.Ready||inSettings||quitting)return;
                if(!cfg.CloudReady)Configure();else Start();
            };
            library.Part<Wpf.Button>("StopAccept").Click+=delegate{Stop();};
            library.Part<Wpf.Button>("StopDiscard").Click+=delegate{RequestCancel();};
            library.Part<Wpf.Button>("CancelWork").Click+=delegate{RequestCancel();};
            resultCard.UseDark=()=>library.Night;
            setup.Click+=delegate{Configure();};
            library.Part<Wpf.Button>("MicrophoneSettings").Click+=delegate{ConfigureMicrophone();};
            retry.IsEnabled=copy.IsEnabled=false;
            result.TextChanged+=delegate{copy.IsEnabled=result.Text.Length>0;};
            copy.Click+=delegate{CopyText(result.Text);};retry.Click+=async delegate{await Retry();};
            library.ToggleAudio=Replay;library.SaveOptions=ApplyOptions;library.ReadStartup=()=>archive!=null && SignIn.Enabled();
            VisibleChanged+=delegate{if(!Visible)StopReplay();};
            library.CopyText=CopyText;library.SaveWords=StoreWords;library.ChangePolicy=SetHistoryPolicy;
            library.RemoveEntry=RemoveEntry;library.RetryEntry=async e=>{if(phase!=Phase.Ready || inSettings || !entries.Contains(e))return;
                if(canRetry && retryRecord!=e && !library.Confirm("重试整理","改为重试这条历史记录？"))return;
                lastAudio=null;selected=null;nearby=null;raw=e.Raw;sourceSelection="";application=e.Scene??"";retryRecord=e;canRetry=true;
                library.Show("首页");result.Text=raw;await Retry();};
            resultCard.OpenHistory+=record=>{if(!entries.Contains(record))return false;Restore();return library.ShowEntry(record);};
            var menu=new ContextMenuStrip();
            menu.Items.Add("打开说呗",null,delegate{Restore();});
            menu.Items.Add("历史记录",null,delegate{Restore();library.Show("历史记录");});
            menu.Items.Add("词典",null,delegate{Restore();library.Show("词典");});
            menu.Items.Add("添加新词",null,delegate{Restore();library.Show("词典");library.AddWord();});
            var devices=new ToolStripMenuItem("麦克风");devices.DropDownItems.Add("获取输入设备");
            devices.DropDownOpening+=delegate{BuildInputs(devices);};menu.Items.Add(devices);
            menu.Items.Add("偏好设置",null,delegate{Restore();library.Show("偏好设置");});
            tray.BalloonTipClicked+=delegate{if(phase==Phase.Ready&&!inSettings && micNotice){Restore();ConfigureMicrophone();}};
            menu.Items.Add("云端设置",null,delegate{Restore(); Configure();});
            menu.Items.Add("复制最近文字",null,delegate{CopyText(result.Text);});
            menu.Items.Add("退出",null,delegate{Quit();});
            tray.Icon=Icon;tray.Text=Text;tray.ContextMenuStrip=menu;tray.Visible=true;tray.DoubleClick+=delegate{Restore();};
            if(String.IsNullOrWhiteSpace(cfg.Key)) cfg.Key=Environment.GetEnvironmentVariable("DASHSCOPE_API_KEY")??"";
            if(cfg.KeepHistory && entries.Count>0)result.Text=entries[0].Text;
            library.Show("首页");
            Shown+=delegate{EnableHotkey();clock.Start();}; clock.Tick+=delegate{Tick();};
        }
        internal void RestoreRecent(string text){result.Text=text;}
        internal void RestorePending(string text){
            library.Show("首页");raw=text;result.Text=text;canRetry=retry.IsEnabled=true;library.OpenDraft(true);
            Shown+=delegate{status.Text="原始转写已保留 · 可重试整理";};
        }
        void Restore(){library.Refresh();if(!Visible)Show();WindowState=FormWindowState.Normal;Activate();}
        internal bool StartInTray;
        protected override void SetVisibleCore(bool value){
            if(value && StartInTray){
                StartInTray=false;var handle=Handle;
                EnableHotkey();clock.Start();base.SetVisibleCore(false);return;
            }
            base.SetVisibleCore(value);
        }
        protected override bool ShowWithoutActivation{get{return showingRecovery;}}
        void RevealRecovery(){
            library.Show("首页");if(canRetry)library.OpenDraft(true);
            if(Visible && WindowState!=FormWindowState.Minimized)return;
            showingRecovery=true;
            try{WindowState=FormWindowState.Normal;Show();}
            finally{showingRecovery=false;}
        }
        void ConfigureMicrophone(){
            Manage(delegate{
                var dialog=new MicrophoneWindow(cfg,library.Root.Resources,SaveInput);
                new System.Windows.Interop.WindowInteropHelper(dialog.Window).Owner=Handle;
                dialog.Window.ShowDialog();
            });
        }
        void Configure(bool openAI=false){
            if(phase!=Phase.Ready || inSettings)return;
            StopReplay();corrections.Stop();inSettings=true;
            try {
                var dialog=new Preferences(cfg,library.Root.Resources,CloudCheck.Run,updated=>saveLocal("cloud.dat",updated),openAI);
                new System.Windows.Interop.WindowInteropHelper(dialog.Window).Owner=Handle;
                if(dialog.Window.ShowDialog()==true){cfg=dialog.Value;library.Refresh();EnableHotkey();}
            }finally{inSettings=false;}
        }
        void EnableHotkey(){
            library.SetupPrompt(cfg.CloudReady);
            if(!cfg.CloudReady){status.Text="请先打开云端设置";guide.Text="先打开右上角的云端设置，保存 API Key，然后轻按右 Alt 试说一句。";return;}
            try{
                if(hotkey==null || !hotkey.Running){
                    if(hotkey!=null)hotkey.Dispose();
                    hotkey=new Desktop.RightAlt(Handle,()=>acceptCancel?ticket:0);
                }else hotkey.Refresh(false);
                if(!sessionEvents)sessionEvents=WTSRegisterSessionNotification(Handle,0);
                status.Text="就绪 · 右 Alt";if(!canRetry)guide.Text=Usage;
            }catch(Exception ex){status.Text="快捷键启动失败";guide.Text=ex.Message;}
        }
        protected override void OnHandleDestroyed(EventArgs e){
            if(sessionEvents){WTSUnRegisterSessionNotification(Handle);sessionEvents=false;}
            if(hotkey!=null){hotkey.Dispose();hotkey=null;}
            altDown=false;
            base.OnHandleDestroyed(e);
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(clock!=null && clock.Enabled && !quitting)EnableHotkey();
        }
        void CopyText(string text){if(String.IsNullOrEmpty(text))return;try{Clipboard.SetText(text);status.Text="已复制";}catch{status.Text="剪贴板忙，请再试一次";}}
        void Manage(Action action){
            if(phase!=Phase.Ready || inSettings)return;
            StopReplay();corrections.Stop();inSettings=true;
            try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"说呗");}finally{inSettings=false;}
        }
        void StoreWords(string words){
            string previous=cfg.Words;cfg.Words=words;
            try{saveLocal("cloud.dat",cfg);}catch{cfg.Words=previous;throw;}
            library.Refresh();
        }
        void PrepareHistory(bool persist=true){
            bool changed=HistoryItems.DateLegacy(entries,DateTime.Now);
            var keep=HistoryItems.Retained(entries,HistoryItems.Policy(cfg),DateTime.Now);
            if(changed || keep.Count!=entries.Count){
                if(library!=null && library.Playing!=null && !keep.Contains(library.Playing))StopReplay();
                Retire(entries.Except(keep));
                entries.Clear();entries.AddRange(keep);
                try{if(persist){saveLocal("history.dat",entries);Cleanup(entries);}}catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.Cryptography.CryptographicException){}
            }
        }
        void SetHistoryPolicy(string policy){
            var keep=HistoryItems.Retained(entries,policy,DateTime.Now);
            int removed=entries.Count-keep.Count;
            if(removed>0 && !library.Confirm("调整保存历史","此设置将删除 "+removed+" 条已有记录，继续吗？"))return;
            string old=cfg.HistoryPolicy;bool enabled=cfg.KeepHistory;
            cfg.KeepHistory=policy!="不保存";if(cfg.KeepHistory)cfg.HistoryPolicy=policy;
            try{saveLocal("cloud.dat",cfg);}catch{cfg.HistoryPolicy=old;cfg.KeepHistory=enabled;throw;}
            if(removed>0){
                try{saveLocal("history.dat",keep);}catch{
                    cfg.HistoryPolicy=old;cfg.KeepHistory=enabled;saveLocal("cloud.dat",cfg);throw;
                }
                Retire(entries.Except(keep));entries.Clear();entries.AddRange(keep);Cleanup(keep);library.Refresh();
            }else library.Refresh();
        }
        void RemoveEntry(Entry e){
            if(!entries.Contains(e) || !library.Confirm("删除历史记录","删除这条听写记录和关联的录音？"))return;
            var keep=new System.Collections.Generic.List<Entry>(entries);keep.Remove(e);
            saveLocal("history.dat",keep);Retire(new[]{e});entries.Remove(e);Cleanup(keep);library.Refresh();
        }
        void AddHistory(Entry e){
            entries.Insert(0,e);var keep=HistoryItems.Retained(entries,HistoryItems.Policy(cfg),DateTime.Now);
            if(keep.Count!=entries.Count){Retire(entries.Except(keep));entries.Clear();entries.AddRange(keep);}
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==Program.ShowExisting && IsHandleCreated){Restore();return;}
            if(m.Msg==Program.ShowOpenAISettings && IsHandleCreated){
                if(!inSettings && phase==Phase.Ready)BeginInvoke((Action)delegate{Restore();Configure(true);});
                return;
            }
            // Session connect/unlock and automatic resume can lose a physical key-up.
            if(hotkey!=null && ((m.Msg==0x02B1 && (m.WParam.ToInt32()==1 || m.WParam.ToInt32()==3 || m.WParam.ToInt32()==8)) ||
                (m.Msg==0x0218 && (m.WParam.ToInt32()==18 || m.WParam.ToInt32()==7))))hotkey.Refresh(true);
            if(m.Msg==Desktop.ChatNavigated){chatClicks.Navigation(m.WParam);return;}
            if(m.Msg==Desktop.CancelPressed){if(m.WParam==new IntPtr(ticket))RequestCancel();return;}
            if(m.Msg==Desktop.AltPressed){
                var atKey=m.WParam!=IntPtr.Zero && hotkey!=null?hotkey.TakePress():null;
                if(!atKey.HasValue && (m.WParam!=IntPtr.Zero || altDown))return;
                hardwarePress=atKey.HasValue;
                altDown=true;
                if(!quitting&&!inSettings){
                    if(phase==Phase.Ready)Start();
                    else if(phase==Phase.Recording)StopAt(atKey);
                }
                return;
            }
            if(m.Msg==Desktop.AltReleased){altDown=false;return;}
            base.WndProc(ref m);
        }
        void Start(){
            BeginSession();corrections.Stop();
            retryRecord=null;
            target=Desktop.Target.Current();
            // Keep a control identity only; don't capture draft text at recording start.
            commentWindow=isFigma(target.Window)?target.Window:IntPtr.Zero;
            commentAtStart=commentWindow!=IntPtr.Zero?Desktop.Identify(target):null;
            initialField=null;selected=null;nearby=null;application="";
            manual=false;discardRecording=false;hideAt=0;stoppedAt=0;
            raw="";sourceSelection="";lastAudio=null;canRetry=false;retry.IsEnabled=false;work=new CancellationTokenSource();
            voice=SpeechSessions.Create(cfg,speechEndpoint);
            try {
                if(cfg.PauseMedia)media.Begin();
                var meter=new SpeechMeter();displayMeter=meter;Array.Clear(samples,0,samples.Length);
                var session=voice;
                mic=Microphone.Start(Stopped,(frame,sampleRate)=>{meter.Measure(frame,sampleRate);if(session!=null)session.Push(frame);},cfg.MicrophoneName,cfg.MicrophoneId);rate=mic.Rate;began=Now;phase=Phase.Recording;library.SetPhase(1);
                if(cfg.PlayCues)cues.Play(true);
                if(session!=null){network=session.Run(rate,text=>Preview(session,text));Observe(network);}
                setup.IsEnabled=history.IsEnabled=false;status.Text="正在听 · 再按右 Alt 结束";indicator.StartRecording(target.Window,meter);
            }catch(Exception ex){media.End();if(mic!=null){mic.Dispose();mic=null;}Ready("无法开始录音",toast:false);guide.Text=ex.Message;RevealRecovery();}
        }
        async void Observe(Task<string> task){
            try{await task;}catch{if(network==task && phase==Phase.Recording){status.Text="连接失败 · 再按右 Alt 结束后可重试";indicator.WarnConnecting(target.Window);}}
        }
        void Preview(IVoiceSession session,string text) {
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke((Action)delegate{if(phase==Phase.Recording && voice==session){string line=text.Replace("\n"," ");status.Text="正在听 · "+(line.Length>12?"…"+line.Substring(line.Length-12):line);}});}catch(InvalidOperationException){}
        }
        void BindDestination(Desktop.Target destination){
            target=destination;
            tim=Desktop.TimDestination.Capture(destination,chatClicks);
            initialField=tim==null?Desktop.Identify(destination):Task.FromResult<Desktop.InputField>(null);
            if(Desktop.IsWeChatWindow(destination.Window)){
                weChat=new Desktop.WeChatDestination(destination,chatClicks);
            }
            selected=cfg.EditSelection?ReadContext(destination,initialField,true):Task.FromResult("");
            nearby=cfg.UseNearby?ReadContext(destination,initialField,false):Task.FromResult("");
            application=Desktop.AppName(destination.Window);
        }
        static async Task<string> ReadContext(Desktop.Target destination,Task<Desktop.InputField> field,bool selection){
            var editor=await field;
            if(editor==null || editor.WeChatCaret)return "";
            return await Task.Run(()=>selection?Desktop.Selected(destination):Desktop.Nearby(destination));
        }
        void Stop(){StopAt(null);}
        void StopAt(Desktop.Target? atKey){if(phase!=Phase.Recording)return;stoppedAt=Now;phase=Phase.Stopping;status.Text="正在整理";
            if(discardRecording){indicator.Dismiss();status.Text="正在取消";}
            try{
                var destination=atKey??Desktop.Target.Current();
                mic.Stop();
                if(!discardRecording && !quitting)BindDestination(destination);
                media.End();
                if(!quitting&&cfg.PlayCues)cues.Play(false);
                if(!quitting&&!discardRecording){library.SetPhase(2);indicator.Processing(target.Window);}
            }catch(Exception ex){if(voice!=null)voice.Cancel();status.Text=ex.Message;var m=mic;if(m!=null)Stopped(m,new StoppedEventArgs(ex));}
        }
        void Stopped(object sender,StoppedEventArgs args){
            if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(async delegate{
                  var source=(Microphone)sender;if(mic!=source)return;mic=null;media.End();
                if(stoppedAt==0)stoppedAt=Now;
                try{if(!discardRecording)lastAudio=source.Read();}finally{source.Dispose();}
                if(discardRecording){
                    if(voice!=null)voice.EndInput();
                    try{if(network!=null)await network;}catch(Exception){ /* The cancelled session may already have disconnected. */ }
                    Ready("已取消");return;
                }
                if(args.Exception!=null && !quitting){
                    phase=Phase.Processing;
                    if(voice!=null)voice.Cancel();
                    canRetry=lastAudio!=null && lastAudio.Length>0;
                    Ready("麦克风连接中断",toast:false);
                    guide.Text="请在右上角「麦克风」检查输入设备。"+(canRetry?"点「重试」可以整理中断前的录音。":"");
                    RevealRecovery();return;
                }
                if(voice is CommittedSpeech && args.Exception==null && !quitting && !ShortSpeech.HasSignal(lastAudio,rate)){
                    voice.Cancel();
                    try{if(network!=null)await network;}catch(Exception){}
                    if(discardRecording)Ready("已取消");else NoSignal();return;
                }
                if(phase==Phase.Recording&&!quitting){
                    BindDestination(Desktop.Target.Current());indicator.Processing(target.Window);
                }
                if(voice!=null){voice.EndInput();if(args.Exception!=null||quitting)voice.Cancel();}
                phase=Phase.Processing;library.SetPhase(2);
                await ProcessAudio(args.Exception);
            }));
        }
        async Task Retry(){
            if(phase!=Phase.Ready||!canRetry||(raw.Length==0&&lastAudio==null))return;
            BeginSession();corrections.Stop();manual=true;weChat=null;target=Desktop.Target.Current();work=new CancellationTokenSource();
            stoppedAt=Now;
            phase=Phase.Processing;library.SetPhase(2);setup.IsEnabled=history.IsEnabled=retry.IsEnabled=false;status.Text="正在重试";
            if(raw.Length==0)voice=SpeechSessions.Create(cfg,speechEndpoint);
            if(voice!=null){
                for(int offset=0;offset<lastAudio.Length;offset+=rate/5){
                    var slice=new byte[Math.Min(rate/5,lastAudio.Length-offset)];Array.Copy(lastAudio,offset,slice,0,slice.Length);voice.Push(slice);
                }
                voice.EndInput();network=voice.Run(rate,null);
            }
            await ProcessAudio(null);
        }
        async Task<Desktop.WeChatResult> FillWeChat(string text,string selection){
            var chat=weChat;
            if(HoldingAlt)status.Text="松开右 Alt 后填入微信";
            if(quitting)return Desktop.WeChatResult.Busy;
            return await chat.Fill(text,await initialField,selection,()=>quitting||HoldingAlt);
        }
        void NoSignal(){
            // Keep an empty dictation quiet. The main window can still show the outcome.
            Ready(lastAudio==null || lastAudio.Length==0?"麦克风未返回录音":"没有识别到语音",toast:false);
        }
        async Task<Desktop.InputField> RecoverComment(){
            // A temporary overlay can own foreground at stop. Only reclaim a previously
            // identified Figma editor in that case. Never focus a window or click into it.
            var here=Desktop.Target.Current();
            if(!isFigma(here.Window))return null;
            bool returning=target.Window!=here.Window;
            if(returning && (commentWindow!=here.Window || commentAtStart==null))return null;
            var start=commentAtStart!=null && commentAtStart.Status==TaskStatus.RanToCompletion?commentAtStart.Result:null;
            if(returning && (start==null || !start.ChromiumCombo))return null;
            var candidate=await Desktop.Identify(here);
            if(candidate==null || !candidate.ChromiumCombo || !here.StillCurrent())return null;
            if(commentWindow==here.Window && start!=null && start.ChromiumCombo && !Desktop.SameComment(start,candidate))return null;
            await Task.Delay(130);
            if(quitting || HoldingAlt || !here.StillCurrent() || !isFigma(here.Window))return null;
            var live=await Desktop.Identify(here);
            if(!Desktop.SameComment(candidate,live) || !here.StillCurrent())return null;
            target=here;
            return live;
        }
        async Task ProcessAudio(Exception captureError){
            bool polishing=false;
            Exception failure=null;
            try{
                if(network!=null){raw=await network;network=null;work.Token.ThrowIfCancellationRequested();}
                if(quitting){Ready("");return;}
                if(captureError!=null)throw new IOException("麦克风录音中断。",captureError);
                if(raw.Length==0){
                    if(!ShortSpeech.HasSignal(lastAudio,rate)){NoSignal();return;}
                    if(!cfg.LiveSpeech && voice==null){
                        status.Text="正在识别";
                        raw=await OpenAICloud.Transcribe(cfg,lastAudio,rate,work.Token,speechEndpoint==null?null:speechEndpoint.AbsoluteUri);
                        if(quitting){Ready("");return;}
                    }else if(cfg.ServiceId=="Bailian" && lastAudio.Length<=rate*2*8){
                        status.Text="正在重新识别短句";
                        raw=await ShortSpeech.Recognize(cfg.Key,lastAudio,rate,editingEndpoint??Editor.DefaultUrl,work.Token);
                        if(quitting){Ready("");return;}
                    }
                    if(raw.Length==0)throw new IOException("已录到声音，但云端没有返回文字。可以重试这段录音。");
                }
                work.Token.ThrowIfCancellationRequested();long recognizedAt=Now;
                status.Text="正在整理";indicator.Processing(target.Window);
                if(Editor.IsEdit(raw)&&selected!=null&&cfg.EditSelection && await Task.WhenAny(selected,Task.Delay(900))==selected)sourceSelection=await selected;
                string context=nearby!=null&&nearby.Status==TaskStatus.RanToCompletion?nearby.Result:"";
                work.Token.ThrowIfCancellationRequested();polishing=true;
                var final=await Editor.Polish(cfg,raw,application,sourceSelection,work.Token,editingEndpoint,context);
                work.Token.ThrowIfCancellationRequested();acceptCancel=false;long editedAt=Now;
                polishing=false;
                if(quitting){Ready("");return;}
                result.Text=final;canRetry=false;library.SetPhase(3);indicator.Dismiss();
                Task<bool> historyWrite=Task.FromResult(true);
                Entry saved=null;
                if(cfg.KeepHistory){
                    bool existing=manual && retryRecord!=null && entries.Contains(retryRecord);
                    saved=existing?retryRecord:new Entry{CreatedUtcTicks=DateTime.UtcNow.Ticks,When=DateTime.Now.ToString("MM-dd HH:mm")};
                    saved.Raw=raw;saved.Text=final;saved.WasSelectionEdit=cfg.EditSelection && Editor.IsEdit(raw);saved.Scene=application;saved.NeedsPolish=false;
                    saved.Timing=String.Format("识别收尾 {0:0.0} 秒　校对 {1:0.0} 秒",(recognizedAt-stoppedAt)/1000.0,(editedAt-recognizedAt)/1000.0);
                    if(manual)saved.Delivery="已重新整理";
                    if(!existing)AddHistory(saved);
                    historyWrite=SaveHistory(saved,lastAudio);}
                string done="文字已就绪",pasteDetail="";bool offer=!Visible||!ContainsFocus;
                bool checkDraft=false;
                IntPtr stoppedWindow=target.Window;
                if(!manual && target.Window!=Handle){
                    status.Text="文字已就绪 · 正在填入";
                    if(HoldingAlt && target.Window==Desktop.GetForegroundWindow()){
                        status.Text=weChat==null?"松开右 Alt 后填入":"松开右 Alt 后填入微信";
                    }
                    long end=Now+1200;
                    while((HoldingAlt||Desktop.ModifiersDown())&&Now<end&&!quitting)await Task.Delay(25);
                    if(quitting){Ready("");return;}
                    string selection=cfg.EditSelection && Editor.IsEdit(raw)?sourceSelection:"";
                    if(tim!=null){
                        var outcome=await tim.Fill(final,()=>quitting||HoldingAlt);
                        if(quitting){Ready("");return;}
                        offer=outcome!=Desktop.TimDestination.Result.PasteSent && outcome!=Desktop.TimDestination.Result.Unconfirmed;
                        switch(outcome){
                            case Desktop.TimDestination.Result.PasteSent:done="已向 TIM 粘贴";break;
                            case Desktop.TimDestination.Result.Changed:done="TIM 输入位置已改变 · 可复制";break;
                            case Desktop.TimDestination.Result.Busy:done="TIM 未能接收输入 · 可复制";break;
                            case Desktop.TimDestination.Result.Unconfirmed:done="请核对 TIM 草稿 · 全文已保留";break;
                            default:done="未找到 TIM 消息输入框 · 可复制";break;
                        }
                    }else if(weChat!=null){
                        var outcome=await FillWeChat(final,selection);
                        if(quitting){Ready("");return;}
                        bool pasted=outcome==Desktop.WeChatResult.Inserted || outcome==Desktop.WeChatResult.PasteSent;
                        if(outcome==Desktop.WeChatResult.Inserted && !Editor.IsEdit(raw) && initialField.Status==TaskStatus.RanToCompletion)
                            corrections.Watch(target,initialField.Result,final,application);
                        offer=!pasted && outcome!=Desktop.WeChatResult.Unconfirmed;
                        switch(outcome){
                            case Desktop.WeChatResult.Inserted:done="已输入微信";break;
                            case Desktop.WeChatResult.PasteSent:done="已向微信粘贴";break;
                            case Desktop.WeChatResult.WindowChanged:done="微信窗口已切换 · 可复制";break;
                            case Desktop.WeChatResult.FieldChanged:done="微信输入位置已改变 · 可复制";break;
                            case Desktop.WeChatResult.SelectionChanged:done="微信选中文字已改变 · 可复制";break;
                            case Desktop.WeChatResult.Busy:done="微信未能接收输入 · 可复制";break;
                            case Desktop.WeChatResult.Unconfirmed:done="请核对微信草稿 · 全文已保留";break;
                            case Desktop.WeChatResult.CaretLost:done="写入时未能确认微信输入光标 · 可复制";break;
                            default:done="未找到微信输入光标 · 可复制";break;
                        }
                    }else{
                        var endField=await initialField;
                        bool recovered=false;
                        if(endField==null && !quitting && !HoldingAlt && selection.Length==0 && context.Length==0 && !Editor.IsEdit(raw)){
                            endField=await RecoverComment();
                            recovered=endField!=null;
                        }
                        var comment=endField!=null && endField.ChromiumCombo && isFigma(target.Window)
                            ? new Desktop.CommentAttempt{Recovered=recovered}:null;
                        bool codex=Desktop.IsCodexWindow(target.Window) && (endField==null || endField.Composer);
                        var composer=codex?await Desktop.FillComposer(target.Window,final,selection,()=>quitting,()=>HoldingAlt,atStop:endField):Desktop.ComposerDelivery.NoEditor;
                        if(!codex && endField!=null){
                            long deadline=Now+2400;
                            while(!target.StillCurrent() && Now<deadline && !quitting)await Task.Delay(75);
                        }
                        bool same=!codex && target.StillCurrent();
                        if(same && selection.Length>0){
                            var initial=target;Task<string> current=Task.Run(()=>Desktop.Selected(initial));
                            same=await Task.WhenAny(current,Task.Delay(900))==current && String.Equals(await current,sourceSelection,StringComparison.Ordinal);
                        }
                        if(!quitting && same && !HoldingAlt){
                            composer=comment!=null
                                ?await Desktop.FillComment(target,endField,final,selection,comment,()=>quitting || HoldingAlt)
                                :await Desktop.DeliverChecked(target,final,endField);
                        }
                        bool delivered=composer==Desktop.ComposerDelivery.Confirmed;
                        if(delivered && !Editor.IsEdit(raw))
                            corrections.Watch(target,endField,final,recovered?Desktop.AppName(target.Window):application);
                        checkDraft=comment!=null && composer==Desktop.ComposerDelivery.Unconfirmed;
                        offer=composer==Desktop.ComposerDelivery.NoEditor || checkDraft;
                        if(comment!=null){
                            if(recovered)pasteDetail+="　已重新确认 Figma 评论框";
                            pasteDetail+="　"+(delivered && !comment.Rebuilt?"已核对新增文字":comment.Report());
                        }else if(endField!=null && endField.ChromiumCombo)
                            pasteDetail=offer?"　未发出粘贴":delivered?"　已核对新增文字":"　粘贴已发出，未能核对文字";
                        done=delivered?"已输入":checkDraft?"未确认写入 · 可复制":offer?"文字已就绪 · 可复制":
                            composer==Desktop.ComposerDelivery.Unconfirmed?"请核对草稿 · 全文已保留":Desktop.DeliveryReason(composer)+" · 全文已保留";
                    }
                    if(saved!=null){
                        long deliveredAt=Now;
                        IntPtr finalWindow=Desktop.GetForegroundWindow();
                        await historyWrite;
                        saved.Delivery=done;
                        if(offer || stoppedWindow!=target.Window)
                            saved.Timing+="　停录："+application+"　回填："+(finalWindow==stoppedWindow?"同一窗口":Desktop.AppName(finalWindow));
                        if(weChat!=null && weChat.UsedComposerClick)saved.Timing+="　已核对微信输入区点击";
                        saved.Timing+=pasteDetail;
                        saved.Timing+=String.Format("　输入与确认 {0:0.0} 秒",(deliveredAt-editedAt)/1000.0);
                        historyWrite=SaveHistory();
                    }
                }
                bool stored=await historyWrite;
                Ready(stored?done:done+" · 历史未写入",!offer);
                if(!quitting && (manual || target.Window==Handle || (!cfg.KeepHistory && Visible && library.OnHome)))library.OpenDraft(true);
                if(offer && !quitting)OfferCopy(final,false,saved,checkDraft);
            }catch(Exception ex){failure=ex;}
            if(failure!=null){
                acceptCancel=false;
                if(discardRecording){canRetry=false;raw="";Ready("已取消");return;}
                if(!quitting){
                    canRetry=raw.Length>0||(lastAudio!=null&&lastAudio.Length>0);
                    result.Text=raw;
                    string detail=failure.GetBaseException().Message;
                    guide.Text=detail;
                    if(polishing && raw.Length>0 && cfg.KeepHistory && (retryRecord==null || !entries.Contains(retryRecord))){
                        retryRecord=new Entry{When=DateTime.Now.ToString("MM-dd HH:mm"),CreatedUtcTicks=DateTime.UtcNow.Ticks,
                            Raw=raw,Text=raw,Scene=application,NeedsPolish=true,WasSelectionEdit=cfg.EditSelection && Editor.IsEdit(raw),Delivery="整理失败 · 已保留原始转写"};
                        AddHistory(retryRecord);await SaveHistory(retryRecord,lastAudio);
                    }
                    if(polishing && raw.Length>0 && !manual && weChat!=null && !(cfg.EditSelection && Editor.IsEdit(raw))){
                        var fallback=await FillWeChat(raw,"");
                        if(quitting){Ready("");return;}
                        if(fallback==Desktop.WeChatResult.Inserted || fallback==Desktop.WeChatResult.PasteSent ||
                            fallback==Desktop.WeChatResult.Unconfirmed){
                            Ready(fallback==Desktop.WeChatResult.Unconfirmed?"请核对微信草稿 · 原文已保留":"整理失败 · 原始转写已粘贴到微信");
                            return;
                        }
                    }
                    if(polishing && raw.Length>0 && !manual && Desktop.IsCodexWindow(target.Window)){
                        var fallback=await Desktop.FillComposer(target.Window,raw,"",()=>quitting,()=>HoldingAlt,
                            preserveSelection:cfg.EditSelection && Editor.IsEdit(raw),
                            atStop:initialField!=null && initialField.Status==TaskStatus.RanToCompletion?initialField.Result:null);
                        if(quitting){Ready("");return;}
                        if(fallback!=Desktop.ComposerDelivery.NoEditor){
                            Ready(fallback==Desktop.ComposerDelivery.Confirmed?"整理失败 · 已输入原始转写":
                                fallback==Desktop.ComposerDelivery.Unconfirmed?"请核对草稿 · 原文已保留":"整理失败 · 原文已保留，可重试");
                            return;
                        }
                    }
                    Ready(raw.Length>0?"整理失败 · 已保留原文，可重试":canRetry?"识别失败 · 已保留录音，可重试":"录音不可用，请重新听写");
                    RevealRecovery();
                    if(raw.Length>0 && !manual)OfferCopy(raw,true,retryRecord);
                }else Ready("");
            }
        }
        void OfferCopy(string text,bool original,Entry entry,bool checkDraft=false){
            try{resultCard.Offer(text,Desktop.GetForegroundWindow(),original,entry,checkDraft);}
            catch(Exception){Restore();}
        }
        void Ready(string message,bool toast=true){
            acceptCancel=false;
            commentWindow=IntPtr.Zero;commentAtStart=null;
            if(tim!=null){tim.Dispose();tim=null;}
            if(weChat!=null){weChat.Dispose();weChat=null;}
            phase=Phase.Ready;displayMeter=null;library.SetPhase(0);
            if(canRetry)library.OpenDraft(true);
            if(Visible)library.Refresh();
            if(voice!=null){
                var session=voice;
                if(network!=null && !network.IsCompleted){session.Cancel();network.ContinueWith(t=>session.Dispose(),TaskScheduler.Default);}
                else session.Dispose();
                voice=null;
            }
            network=null;if(work!=null){work.Dispose();work=null;}
            setup.IsEnabled=history.IsEnabled=true;retry.IsEnabled=canRetry;status.Text=message;
            if(quitting){CloseAfterPlayback();return;}
            if(!canRetry){lastAudio=null;guide.Text=Usage;}
            if(indicator.ShowsCorrection){hideAt=0;return;}
            if(message.Length>0&&toast){indicator.Display(message,target.Window);hideAt=Now+(message.Length>6?3200:950);}
            else{hideAt=0;indicator.Dismiss();}
        }
        void Tick(){
            if(!quitting && clock.Enabled && Now>=nextHotkeyCheck){
                nextHotkeyCheck=Now+10000;
                if((hotkey==null || !hotkey.Running) && cfg.CloudReady)EnableHotkey();
            }
            corrections.CheckFocus();
            if(Visible && WindowState!=FormWindowState.Minimized){
                if(phase!=Phase.Ready && library.OnHome){
                    if(phase==Phase.Recording && displayMeter!=null)displayMeter.Trace(samples);
                    library.Animate(Math.Max(0,Now-(phase==Phase.Recording?began:stoppedAt))/1000.0,samples);
                }
                if(speaker!=null && sound!=null){
                    try{library.ShowPlaybackProgress(speaker.GetPosition()/(double)Math.Max(1,sound.Length));}
                    catch(NAudio.MmException){}
                    catch(InvalidOperationException){}
                }
            }
            if(Now>=nextCheck){nextCheck=Now+4000;if(!inSettings){bool dark=library.Night;library.SyncTheme();if(dark!=library.Night)resultCard.RefreshColors();}MonitorInputs();}
            if(phase==Phase.Ready && !inSettings && DateTime.Today!=historyDay){historyDay=DateTime.Today;PrepareHistory();if(Visible)library.Refresh();}
            if(weChat!=null)weChat.Observe(Desktop.Target.Current());
            if(phase==Phase.Recording){
                long length=Now-began;
                if(length>=300000)Stop();
                else indicator.RecordingNote(target.Window,length>=240000?"录音还剩不到一分钟":hardwarePress && HoldingAlt && length>=1200?"松开后可继续说话":"");
            }
            if(hideAt!=0&&Now>=hideAt){hideAt=0;indicator.DismissNotice();}
        }
        void Quit(){
            if(quitting)return;acceptCancel=false;quitting=true;StopReplay();corrections.Stop();indicator.Dismiss();
            if(work!=null)work.Cancel();if(voice!=null)voice.Cancel();
            if(phase==Phase.Recording)Stop();else if(phase==Phase.Ready)CloseAfterPlayback();
        }
        async void CloseAfterPlayback(){media.End();await media.Settled;if(!IsDisposed){closing=true;Close();}}
        protected override void OnFormClosing(FormClosingEventArgs e){if(!closing&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}base.OnFormClosing(e);}
        protected override void OnFormClosed(FormClosedEventArgs e){
            if(tim!=null)tim.Dispose();
            if(weChat!=null)weChat.Dispose();
            StopReplay();corrections.Stop();chatClicks.Dispose();if(hotkey!=null)hotkey.Dispose();clock.Stop();clock.Dispose();tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();resultCard.Dispose();indicator.Dispose();cues.Dispose();base.OnFormClosed(e);
        }
    }
}
