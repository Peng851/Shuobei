using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace Shuobei {
    internal static class CloudCheck {
        internal static async Task Run(Settings settings,CancellationToken token) {
            settings=settings.Configured();settings.Words="";settings.Personalize=false;settings.Profiles=null;
            using(var input=await Task.Run(()=>TestPhrase.Open(),token))
            using(var wav=new WaveFileReader(input)){
                int rate=wav.WaveFormat.SampleRate;
                if(wav.WaveFormat.BitsPerSample!=16||wav.WaveFormat.Channels!=1)throw new InvalidDataException("自检音频格式有误。");
                string raw;
                using(var session=SpeechSessions.Create(settings)){
                    if(session==null){
                        using(var pcm=new MemoryStream()){
                            wav.CopyTo(pcm);
                            raw=await OpenAICloud.Transcribe(settings,pcm.ToArray(),rate,token);
                        }
                    }else{
                        using(token.Register(session.Cancel)){
                            var job=session.Run(rate,null);
                            byte[] buffer=new byte[rate/5];int n;
                            try{
                                while((n=wav.Read(buffer,0,buffer.Length))>0){
                                    await Task.Delay(Math.Max(1,n*1000/(rate*2)),token);
                                    if(job.IsFaulted)await job;
                                    byte[] frame=new byte[n];Array.Copy(buffer,frame,n);session.Push(frame);
                                }
                            }catch(OperationCanceledException){session.Cancel();}
                            session.EndInput();raw=await job;
                        }
                    }
                }
                if(String.IsNullOrWhiteSpace(raw))throw new IOException("云端没有返回语音文字。");
                token.ThrowIfCancellationRequested();
                string final=await Editor.Polish(settings,raw,"日程安排","",token,null);
                if(String.IsNullOrWhiteSpace(final))throw new IOException("整理结果为空。");
            }
        }
    }
}
