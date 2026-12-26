using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Shuobei {
    internal static class SignIn {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run",Name="说呗";
        internal static string Command(string path){return "\""+path+"\" --tray";}
        internal static bool Enabled(){
            try{return String.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,Name,null) as string,
                Command(System.Windows.Forms.Application.ExecutablePath),StringComparison.OrdinalIgnoreCase);}
            catch{return false;}
        }
        internal static void Set(bool on){
            using(var k=Registry.CurrentUser.CreateSubKey(Key)){
                if(on)k.SetValue(Name,Command(System.Windows.Forms.Application.ExecutablePath),RegistryValueKind.String);
                else if(Enabled())k.DeleteValue(Name,false);
            }
        }
    }
    internal static class InputDevices {
        static string Identity(AudioInput d){return d==null?"":String.IsNullOrEmpty(d.Id)?d.Name:d.Id;}
        internal static string Change(AudioInput[] before,AudioInput[] now,Settings cfg){
            bool fixedInput=!String.IsNullOrEmpty(cfg.MicrophoneId)||!String.IsNullOrEmpty(cfg.MicrophoneName);
            AudioInput next=AudioInput.Find(now,cfg.MicrophoneName,cfg.MicrophoneId);
            AudioInput previous=before==null?null:AudioInput.Find(before,cfg.MicrophoneName,cfg.MicrophoneId);
            if(next==null && (before==null || previous!=null || (now.Length==0 && before.Length>0))){
                if(now.Length==0)return "未发现可用的麦克风";
                if(fixedInput)return "选定的麦克风已断开，请选择输入设备";
                return "系统默认麦克风不可用";
            }
            if(next!=null && (before==null || Identity(previous)!=Identity(next))){
                string name=next.Name??"";
                if(name.Contains("立体声混音")||name.ToLowerInvariant().Contains("stereo mix"))return "当前输入是立体声混音，请检查麦克风";
                if(before!=null)return (fixedInput?"麦克风已重新连接 · ":"默认输入已变更 · ")+name;
            }
            if(before!=null){
                var added=now.FirstOrDefault(d=>!before.Any(b=>Identity(b)==Identity(d)));
                if(added!=null)return "检测到新输入设备 · "+added.Name;
            }
            return "";
        }
    }
    internal sealed class RecordingArchive {
        readonly string folder;
        internal RecordingArchive(string dir){folder=Path.Combine(dir,"Clips");}
        string FileFor(string id){
            Guid parsed;
            if(!Guid.TryParseExact(id,"N",out parsed))throw new InvalidDataException("录音编号无效");
            return Path.Combine(folder,parsed.ToString("N")+".clip");
        }
        internal void Save(Entry row,byte[] pcm,int rate){
            if(row==null || pcm==null || pcm.Length==0 || !String.IsNullOrEmpty(row.AudioId))return;
            if(rate<8000 || rate>48000 || pcm.Length%2!=0)throw new InvalidDataException();
            Directory.CreateDirectory(folder);
            string id=Guid.NewGuid().ToString("N"),path=FileFor(id);
            var bytes=new byte[4+pcm.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(rate),0,bytes,0,4);
            Buffer.BlockCopy(pcm,0,bytes,4,pcm.Length);
            try{
                var encrypted=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
                File.WriteAllBytes(path+".tmp",encrypted);File.Move(path+".tmp",path);
                row.AudioSeconds=(pcm.Length+rate*2-1)/(rate*2);row.AudioId=id;
            }finally{Array.Clear(bytes,0,bytes.Length);if(File.Exists(path+".tmp"))File.Delete(path+".tmp");}
        }
        internal byte[] Load(string id,out int rate){
            string path=FileFor(id);
            if(new FileInfo(path).Length>32*1024*1024)throw new InvalidDataException();
            byte[] bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            rate=BitConverter.ToInt32(bytes,0);
            if(rate<8000 || rate>48000 || bytes.Length<6 || bytes.Length%2!=0)throw new InvalidDataException();
            return bytes;
        }
        internal bool Delete(string id){
            if(String.IsNullOrEmpty(id))return true;
            try{File.Delete(FileFor(id));return true;}catch{return false;}
        }
        // Called only after the replacement index was saved. Never scan unrelated files.
        internal bool Retire(IEnumerable<string> ids,IEnumerable<Entry> kept){
            var live=new HashSet<string>(kept.Select(r=>r.AudioId),StringComparer.OrdinalIgnoreCase);
            bool ok=true;foreach(var id in ids.Distinct())if(!live.Contains(id))ok=Delete(id)&&ok;
            return ok;
        }
    }
}
