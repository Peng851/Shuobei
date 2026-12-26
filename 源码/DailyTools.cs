using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using NAudio.Wave;

namespace Shuobei {
    internal sealed partial class MainWindow {
        readonly RecordingArchive archive;
        readonly List<string> retiredClips=new List<string>();
        AudioInput[] lastInputs;
        long nextCheck;
        bool checking,micNotice;
        volatile bool acceptCancel;
        volatile int ticket;
        int playVersion;
        WaveOutEvent speaker;
        RawSourceWaveStream sound;
        void BeginSession(){
            StopReplay();
            ticket=ticket==Int32.MaxValue?1:ticket+1;
            discardRecording=false;acceptCancel=true;
        }
        void RequestCancel(){
            if(!acceptCancel || quitting)return;
            acceptCancel=false;discardRecording=true;
            if(work!=null)work.Cancel();
            if(voice!=null)voice.Cancel();
            indicator.Dismiss();status.Text="已取消";library.SetPhase(0);
            if(phase==Phase.Recording)Stop();
        }
        void Learn(string app,string before,string after){
            if(!cfg.Personalize||inSettings||quitting||phase!=Phase.Ready)return;
            var value=cfg.ForDailyUse();
            value.Profiles=cfg.Profiles==null?new Dictionary<string,WritingProfile>():new Dictionary<string,WritingProfile>(cfg.Profiles);
            string key=WritingProfile.Bucket(app);
            WritingProfile p;value.Profiles.TryGetValue(key,out p);
            var updated=(p??new WritingProfile()).Updated(before,after);
            if(updated==null)return;
            value.Profiles[key]=updated;
            try{saveLocal("cloud.dat",value);cfg=value;library.RefreshCounts();}
            catch{status.Text="写作偏好未能保存";}
        }
        void ApplyOptions(string appearance,bool audio,bool personalize,bool startup,bool clear){
            var value=cfg.ForDailyUse();
            value.Appearance=appearance;value.SaveAudio=audio;value.Personalize=personalize;
            if(clear)value.Profiles=null;
            bool old=archive!=null && SignIn.Enabled();
            if(archive!=null && old!=startup)SignIn.Set(startup);
            try{saveLocal("cloud.dat",value);}
            catch{if(archive!=null && old!=startup)SignIn.Set(old);throw;}
            cfg=value;library.SyncTheme();resultCard.RefreshColors();library.RefreshCounts();
            status.Text=clear?"已清除学习记录":"偏好已保存";
        }
        void SaveInput(string name,string id){
            if((cfg.MicrophoneName??"")==name && (cfg.MicrophoneId??"")==id)return;
            var value=cfg.ForDailyUse();value.MicrophoneName=name;value.MicrophoneId=id;
            saveLocal("cloud.dat",value);cfg=value;lastInputs=null;
            status.Text=String.IsNullOrEmpty(name)?"麦克风 · 跟随系统默认":"麦克风 · "+MicrophoneWindow.Display(name);
        }
        void BuildInputs(ToolStripMenuItem menu){
            while(menu.DropDownItems.Count>0){
                var old=menu.DropDownItems[0];menu.DropDownItems.RemoveAt(0);old.Dispose();
            }
            bool automatic=String.IsNullOrEmpty(cfg.MicrophoneId)&&String.IsNullOrEmpty(cfg.MicrophoneName);
            Action<string,string,string,bool> add=(label,name,id,active)=>{
                var it=new ToolStripMenuItem(label.Replace("&","&&")){Checked=active,Enabled=phase==Phase.Ready&&!inSettings};
                it.Click+=delegate{Manage(()=>SaveInput(name,id));};menu.DropDownItems.Add(it);
            };
            add("跟随系统默认","","",automatic);
            try{
                var all=AudioInput.Available();
                var chosen=AudioInput.Find(all,cfg.MicrophoneName,cfg.MicrophoneId);
                foreach(var item in all)add(MicrophoneWindow.Display(item.Name)+(item.IsDefault?"（系统默认）":""),item.Name,item.Id,!automatic&&item==chosen);
                if(!automatic && chosen==null)menu.DropDownItems.Add("所选设备已断开").Enabled=false;
            }catch{menu.DropDownItems.Add("暂时无法获取输入设备").Enabled=false;}
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add("打开麦克风设置及测试",null,delegate{Restore();ConfigureMicrophone();});
        }
        async void MonitorInputs(){
            if(checking||archive==null||quitting||inSettings)return;
            checking=true;
            try{
                var current=await Task.Run(()=>AudioInput.Available());
                if(IsDisposed||quitting||inSettings)return;
                string message=InputDevices.Change(lastInputs,current,cfg);
                lastInputs=current;
                if(message.Length==0)return;
                micNotice=true;tray.BalloonTipTitle="说呗 · 麦克风";tray.BalloonTipText=message;tray.BalloonTipIcon=ToolTipIcon.Info;tray.ShowBalloonTip(4500);
                if(phase==Phase.Ready)status.Text=message;
            }catch(Exception){ /* A device can disappear while Windows is enumerating it. */ }
            finally{checking=false;}
        }
        void StopReplay(){
            playVersion++;
            if(speaker!=null){try{speaker.Dispose();}catch{}speaker=null;}
            if(sound!=null){sound.Dispose();sound=null;}
            if(library.Playing!=null){library.Playing=null;library.Refresh();}
        }
        async void Replay(Entry row){
            if(archive==null||phase!=Phase.Ready||inSettings||!entries.Contains(row))return;
            bool stop=library.Playing==row;StopReplay();if(stop)return;
            int version=playVersion;
            library.Playing=row;library.Refresh();
            try{
                int frequency=0;
                var data=await Task.Run(()=>archive.Load(row.AudioId,out frequency));
                if(version!=playVersion||quitting||IsDisposed)return;
                sound=new RawSourceWaveStream(new MemoryStream(data,4,data.Length-4,false),new WaveFormat(frequency,16,1));
                speaker=new WaveOutEvent();
                speaker.PlaybackStopped+=(s,e)=>{
                    if(IsDisposed||!IsHandleCreated)return;
                    try{BeginInvoke((Action)delegate{if(version==playVersion){StopReplay();if(e.Exception!=null)status.Text="播放设备不可用";}});}
                    catch(InvalidOperationException){}
                };
                speaker.Init(sound);speaker.Play();
            }catch{if(version==playVersion){StopReplay();status.Text="无法播放，请检查录音文件和输出设备";}}
        }
        void Retire(IEnumerable<Entry> removed){
            if(archive==null)return;
            foreach(var r in removed)if(!String.IsNullOrEmpty(r.AudioId))retiredClips.Add(r.AudioId);
        }
        void Cleanup(IEnumerable<Entry> keep){
            if(archive==null||retiredClips.Count==0)return;
            if(archive.Retire(retiredClips,keep))retiredClips.Clear();
            else{micNotice=false;tray.ShowBalloonTip(4500,"说呗","部分过期录音暂时无法清理，下次保存时重试",ToolTipIcon.Warning);}
        }
        async Task<bool> SaveHistory(Entry record=null,byte[] audio=null){
            var snapshot=entries.ToArray();int sampleRate=rate;
            bool attach=archive!=null && cfg.KeepHistory && cfg.SaveAudio && audio!=null && record!=null && snapshot.Contains(record) && String.IsNullOrEmpty(record.AudioId);
            bool recorded=true;
            bool stored=await Task.Run(()=>{
                if(attach)try{archive.Save(record,audio,sampleRate);}catch{recorded=false;}
                try{saveLocal("history.dat",snapshot);return true;}
                catch{
                    if(attach){archive.Delete(record.AudioId);record.AudioId=null;record.AudioSeconds=0;}
                    return false;
                }
            });
            if(stored)Cleanup(snapshot);
            if(!recorded&&!quitting){micNotice=false;tray.ShowBalloonTip(4000,"说呗","录音保存失败，请检查剩余空间",ToolTipIcon.Warning);}
            return stored;
        }
    }
}
