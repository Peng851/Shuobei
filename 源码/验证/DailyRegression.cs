using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Shuobei;

internal static class DailyRegression {
    static void Check(bool pass,string title){if(!pass)throw new Exception(title);Console.WriteLine("PASS "+title);}
    static byte[] Wave(int rate,int amplitude){
        var data=new byte[rate/25];
        for(int i=0;i<data.Length;i+=2){
            short v=(short)Math.Round(amplitude*Math.Sin(2*Math.PI*i*110/rate));
            data[i]=(byte)v;data[i+1]=(byte)(v>>8);
        }
        return data;
    }
    static void Inputs(){
        var a=new AudioInput{Id="a",Name="Front",IsDefault=true};
        var b=new AudioInput{Id="b",Name="USB"};
        var mix=new AudioInput{Id="m",Name="Stereo Mix",IsDefault=true};
        var cfg=new Settings{MicrophoneId="a",MicrophoneName="Front"};
        Check(InputDevices.Change(null,new[]{a},cfg)=="" && InputDevices.Change(new[]{a},new[]{a,b},cfg).Contains("USB"),"new device");
        Check(InputDevices.Change(new[]{a,b},new[]{b},cfg).Contains("断开") && InputDevices.Change(new[]{b},new[]{a,b},cfg).Contains("重新连接"),"disconnect and return");
        Check(InputDevices.Change(new[]{a,b},new[]{b,a},cfg)=="","ignore reordering");
        Check(InputDevices.Change(new[]{a},new[]{mix},new Settings()).Contains("混音"),"warn on stereo mix");
        foreach(int hz in new[]{16000,44100,48000}){
            var pause=new byte[hz*2*10];
            var quiet=Wave(hz,45);
            var spoken=Wave(hz,1200);
            Check(!ShortSpeech.HasSignal(pause,hz),"all-silent recording stays empty "+hz);
            Check(ShortSpeech.HasSignal(quiet.Concat(quiet).ToArray(),hz),"soft speech is retained "+hz);
            Check(ShortSpeech.HasSignal(pause.Concat(spoken).Concat(pause).Concat(spoken).ToArray(),hz),
                "long pauses preserve speech "+hz);
        }
    }
    static void Clips(){
        string root=Path.Combine(Path.GetTempPath(),"shuobei-verify-"+Guid.NewGuid().ToString("N"));
        var archive=new RecordingArchive(root);var row=new Entry();var second=new Entry();byte[] pcm=Wave(16000,3000);
        try{
            archive.Save(row,pcm,16000);string first=row.AudioId;int rate;
            var path=Path.Combine(root,"Clips",first+".clip");
            byte[] encrypted=File.ReadAllBytes(path);
            Check(!encrypted.SequenceEqual(pcm) && ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser).Skip(4).SequenceEqual(pcm),"DPAPI current-user encryption");
            Check(archive.Load(first,out rate).Skip(4).SequenceEqual(pcm) && rate==16000 && row.AudioSeconds==1,"PCM and rate round trip");
            archive.Save(row,pcm,16000);Check(first==row.AudioId,"retry reuses existing audio");
            archive.Save(second,pcm,16000);
            Check(archive.Retire(new[]{first,second.AudioId},new[]{second}) && !File.Exists(path) &&
                archive.Load(second.AudioId,out rate).Length>0,"remove only retired history audio");
            Check(!archive.Delete("../outside"),"reject unsafe audio ID");
            Check(archive.Delete(second.AudioId)&&Directory.GetFiles(Path.Combine(root,"Clips")).Length==0,"no plaintext or temp files left");
        }finally{
            archive.Delete(row.AudioId);archive.Delete(second.AudioId);
            if(Directory.Exists(Path.Combine(root,"Clips")))Directory.Delete(Path.Combine(root,"Clips"));
            if(Directory.Exists(root))Directory.Delete(root);
        }
    }
    static void Learning(){
        var cfg=new Settings{Personalize=true,Profiles=new Dictionary<string,WritingProfile>()};
        var p=new WritingProfile();
        Check(p.Updated("周二","周三")==null && p.Updated("测试","测试一下")==null,"ignore content changes");
        string app="Weixin · 即时聊天";string key=WritingProfile.Bucket(app);
        string normal=WritingProfile.Hint(cfg,app);
        cfg.Profiles[key]=p.Updated("甲。乙","甲。\n乙");
        Check(WritingProfile.Hint(cfg,app)==normal,"one change does not steer the model");
        cfg.Profiles[key]=cfg.Profiles[key].Updated("丙。丁","丙。\n\n丁");
        Check(WritingProfile.Hint(cfg,app).Contains("倾向把") && !WritingProfile.Hint(cfg,"Slack · 即时聊天").Contains("倾向把"),"independent writing habits");
        var sample=new GlmDictation("准备好了");
        string request=Json.Encode(sample.BuildRequest(cfg,app,"",new string[0],""));
        Check(request.Contains("倾向把")&&!request.Contains("甲。乙")&&!request.Contains("丙。丁"),"only the derived preference travels in an existing request");
        Check(new WritingProfile().Updated("你好","您好").Politeness==1 && new WritingProfile().Updated("甲乙","甲，乙").Punctuation==1 &&
            new WritingProfile().Updated("甲\n乙","1. 甲\n2. 乙").Numbering==1,"learn greeting, punctuation and numbering");
        cfg.Personalize=false;Check(WritingProfile.Hint(cfg,app)=="","disable personalization");
    }
    static int Main(){
        try{
            Check(SignIn.Command(@"C:\test dir\app.exe")=="\"C:\\test dir\\app.exe\" --tray","quoted startup path");
            Check(!new Settings().SaveAudio&&!new Settings().Personalize,"clean install privacy defaults");
            Inputs();Learning();Clips();return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
