using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Shuobei {
    internal static class SpeechSessions {
        internal static IVoiceSession Create(Settings cfg, Uri address=null){
            if(!cfg.LiveSpeech)return null;
            if(cfg.ServiceId=="Bailian")return new VoiceSession(cfg.Key,address??VoiceSession.PublicEndpoint);
            return new CommittedSpeech(cfg.OpenAIKey,address);
        }
    }

    internal sealed class CommittedSpeech : IVoiceSession {
        internal static readonly Uri Endpoint=new Uri("wss://api.openai.com/v1/realtime?intent=transcription");
        readonly BlockingCollection<byte[]> frames=new BlockingCollection<byte[]>();
        readonly CancellationTokenSource cancel;
        readonly string key;
        readonly Uri endpoint;
        internal CommittedSpeech(string apiKey,Uri address=null){
            key=apiKey;endpoint=address??Endpoint;cancel=new CancellationTokenSource();
        }
        public void Push(byte[] frame){if(frame.Length!=0 && !cancel.IsCancellationRequested)frames.Add(frame);}
        public void EndInput(){
            if(!frames.IsAddingCompleted){cancel.CancelAfter(TimeSpan.FromSeconds(55));frames.CompleteAdding();}
        }
        public void Cancel(){cancel.Cancel();}
        public void Dispose(){cancel.Dispose();frames.Dispose();}
        static Task Send(ClientWebSocket s,object value,CancellationToken token){
            return s.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(Json.Encode(value))),WebSocketMessageType.Text,true,token);
        }
        static async Task<Dictionary<string,object>> Read(ClientWebSocket s,CancellationToken token){
            var buf=new byte[8192];
            using(var message=new MemoryStream()){
                WebSocketReceiveResult part;
                do{
                    part=await s.ReceiveAsync(new ArraySegment<byte>(buf),token).ConfigureAwait(false);
                    if(part.MessageType!=WebSocketMessageType.Text)throw new IOException("OpenAI 实时连接中断，可以重试录音。");
                    if(message.Length+part.Count>1024*1024)throw new IOException("OpenAI 实时响应过大。");
                    message.Write(buf,0,part.Count);
                }while(!part.EndOfMessage);
                var ev=Json.Parse(Encoding.UTF8.GetString(message.ToArray()));
                if(Json.Value(ev,"type")=="error"){
                    var error=Json.Child(ev,"error");
                    throw new IOException("OpenAI 实时听写失败（"+Json.Value(error,"code")+"）。");
                }
                return ev;
            }
        }
        // Retain the fractional sample position across microphone packets, including a short last packet.
        internal sealed class Resampler {
            int phase,previous;bool started;
            internal void Append(byte[] pcm,int rate,Stream dst){
                for(int i=0;i+1<pcm.Length;i+=2){
                    int current=(short)(pcm[i]|pcm[i+1]<<8);
                    if(!started){previous=current;started=true;}
                    phase+=24000;
                    while(phase>=rate){
                        phase-=rate;
                        int value=current+(previous-current)*phase/24000;
                        dst.WriteByte((byte)value);dst.WriteByte((byte)(value>>8));
                    }
                    previous=current;
                }
            }
        }
        static Task SendAudio(ClientWebSocket s,MemoryStream data,CancellationToken token){
            string audio=Convert.ToBase64String(data.GetBuffer(),0,(int)data.Length);
            data.SetLength(0);
            return Send(s,new {type="input_audio_buffer.append",audio=audio},token);
        }
        async Task Upload(ClientWebSocket socket,int rate,CancellationToken token){
            var converter=new Resampler();long sent=0;
            using(var pending=new MemoryStream()){
                foreach(var frame in frames.GetConsumingEnumerable(token)){
                    converter.Append(frame,rate,pending);
                    if(pending.Length>=4800){sent+=pending.Length;await SendAudio(socket,pending,token).ConfigureAwait(false);}
                }
                // A manually committed Realtime audio item must contain at least 100 ms.
                if(sent+pending.Length<4800)pending.SetLength(4800-sent);
                if(pending.Length>0)await SendAudio(socket,pending,token).ConfigureAwait(false);
            }
            await Send(socket,new {type="input_audio_buffer.commit"},token).ConfigureAwait(false);
        }
        static async Task<string> Result(ClientWebSocket socket,Action<string> preview,CancellationToken token){
            string committed="";
            var finals=new Dictionary<string,string>();
            var failures=new HashSet<string>();
            var partial=new StringBuilder();
            for(;;){
                var ev=await Read(socket,token).ConfigureAwait(false);
                string id=Json.Value(ev,"item_id");
                if(id.Length==0)continue;
                switch(Json.Value(ev,"type")){
                    case "input_audio_buffer.committed": committed=id;break;
                    case "conversation.item.input_audio_transcription.delta":
                        if(preview!=null){partial.Append(Json.Value(ev,"delta"));preview(partial.ToString());}
                        break;
                    case "conversation.item.input_audio_transcription.completed":
                        finals[id]=Json.Value(ev,"transcript").Trim();break;
                    case "conversation.item.input_audio_transcription.failed":failures.Add(id);break;
                }
                if(failures.Contains(committed))throw new IOException("OpenAI 实时识别没有完成，可以重试。");
                string final;
                if(finals.TryGetValue(committed,out final))return final;
            }
        }
        public async Task<string> Run(int rate,Action<string> preview){
            try{return await Recognize(rate,preview).ConfigureAwait(false);}
            finally{cancel.Cancel();}
        }
        async Task<string> Recognize(int rate,Action<string> preview){
            using(var socket=new ClientWebSocket())
            using(var setup=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token)){
                setup.CancelAfter(15000);
                socket.Options.SetRequestHeader("Authorization","Bearer "+key);
                await socket.ConnectAsync(endpoint,setup.Token).ConfigureAwait(false);
                var created=await Read(socket,setup.Token).ConfigureAwait(false);
                if(Json.Value(created,"type")!="session.created" && Json.Value(created,"type")!="transcription_session.created")throw new IOException("实时语音会话未建立。");
                await Send(socket,new {type="session.update",session=new {type="transcription",audio=new {input=new {format=new {type="audio/pcm",rate=24000},
                    transcription=new {model=OpenAICloud.SpeechModel},turn_detection=(object)null}}}},setup.Token).ConfigureAwait(false);
                var ack=await Read(socket,setup.Token).ConfigureAwait(false);
                if(Json.Value(ack,"type")!="session.updated" && Json.Value(ack,"type")!="transcription_session.updated")throw new IOException("实时语音设置未生效。");
                var upload=Task.Run(()=>Upload(socket,rate,cancel.Token));
                var result=Result(socket,preview,cancel.Token);
                string text=null;Exception error=null;
                try{
                    var first=await Task.WhenAny(upload,result).ConfigureAwait(false);
                    await first.ConfigureAwait(false);
                    if(first==result&&!frames.IsAddingCompleted)throw new IOException("实时语音提前结束。");
                    await upload.ConfigureAwait(false);
                    text=await result.ConfigureAwait(false);
                }catch(Exception ex){error=ex;}
                cancel.Cancel();socket.Abort();
                try{await Task.WhenAll(upload,result).ConfigureAwait(false);}catch{}
                if(error!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
                return text;
            }
        }
    }
}
