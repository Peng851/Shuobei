using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Shuobei {
    // One provider owns the entire session. A preset selects its own speech transport.
    internal sealed class CloudService {
        internal readonly string Id,Label,BaseUrl;
        internal readonly string[] Speech,Text;
        CloudService(string id,string label,string url,string[] speech,params string[] text){
            Id=id;Label=label;BaseUrl=url;Speech=speech;Text=text;
        }
        internal static readonly CloudService[] All={
            new CloudService("Bailian","阿里云百炼","https://dashscope.aliyuncs.com/compatible-mode/v1",
                new[]{VoiceSession.Model},GlmDictation.Model,"qwen-flash","qwen-plus","qwen3.8-flash","qwen3.7-plus","qwen4-max",
                "deepseek-v4.1-flash","deepseek-v4-pro","glm-5.2","glm-5.3","kimi-k2.6","kimi-k3"),
            new CloudService("OpenAI","OpenAI","https://api.openai.com/v1",
                new[]{OpenAICloud.SpeechModel},Settings.DefaultOpenAIModel,"gpt-5.4-nano","gpt-5.4","gpt-5.5"),
            new CloudService("DeepSeek","DeepSeek","https://api.deepseek.com",new[]{"asr"},"deepseek-flash","deepseek-v4-pro"),
            new CloudService("Zhipu","智谱 AI","https://open.bigmodel.cn/api/paas/v4",new[]{"glm-asr-2512"},
                "glm-4.7-flash","glm-4.7","glm-5.2","glm-5.3"),
            new CloudService("SiliconFlow","硅基流动","https://api.siliconflow.cn/v1",
                new[]{"FunAudioLLM/SenseVoiceSmall"},"deepseek-ai/DeepSeek-V4-Flash","Pro/zai-org/GLM-5.2","Pro/zai-org/GLM-5.1"),
            new CloudService("Groq","Groq","https://api.groq.com/openai/v1",
                new[]{"whisper-large-v3-turbo"},"openai/gpt-oss-20b","openai/gpt-oss-120b"),
            new CloudService("OpenRouter","OpenRouter","https://openrouter.ai/api/v1",
                new[]{"openai/whisper-1"},"openai/gpt-5.4-mini","deepseek/deepseek-v4-flash","openai/gpt-oss-120b"),
            new CloudService("Custom","自定义 · OpenAI 兼容",null,new string[0])
        };
        internal static CloudService Get(string id){
            foreach(var service in All)if(service.Id==id)return service;
            throw new ArgumentException("请选择可用的服务商。");
        }
        internal static string NormalizeBase(string input){
            string raw=(input??"").Trim();
            Uri u;
            if(raw.Length>1024 || raw.IndexOfAny(new[]{'?','#','\\','\r','\n','\t',' '})>=0 ||
                !Uri.TryCreate(raw,UriKind.Absolute,out u) || u.Scheme!=Uri.UriSchemeHttps ||
                String.IsNullOrEmpty(u.Host) || !String.IsNullOrEmpty(u.UserInfo))
                throw new ArgumentException("请填写 HTTPS 接口地址，不含密钥、参数或片段。");
            string path=u.AbsoluteUri.TrimEnd('/');
            foreach(string suffix in new[]{"/audio/transcriptions","/chat/completions"}){
                if(path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))
                    return path.Substring(0,path.Length-suffix.Length);
            }
            return u.AbsolutePath=="/"?path+"/v1":path;
        }
        internal string Endpoint(Settings settings,bool speech){
            if(speech && Id=="DeepSeek")return BaseUrl+"/v1/tools/asr";
            return (BaseUrl??NormalizeBase(settings.CustomBaseUrl))+(speech?"/audio/transcriptions":"/chat/completions");
        }
    }
    public sealed class ProviderOptions {
        public string Key {get;set;}
        public string SpeechModel {get;set;}
        public string TextModel {get;set;}
        internal ProviderOptions Copy(){return (ProviderOptions)MemberwiseClone();}
    }
    public sealed class Settings {
        internal const string DefaultOpenAIModel="gpt-5.4-mini";
        public string Provider {get;set;}
        public string OpenAIKey {get;set;}
        public string OpenAIModel {get;set;}
        public bool UploadOpenAIAfterStop {get;set;}
        public string CustomBaseUrl {get;set;}
        public Dictionary<string,ProviderOptions> Services {get;set;}
        internal string ServiceId {get{return String.IsNullOrEmpty(Provider)?"Bailian":Provider;}}
        internal bool UsesOpenAI {get{return ServiceId=="OpenAI";}}
        internal bool LiveSpeech {get{return ServiceId=="Bailian" || (UsesOpenAI && !UploadOpenAIAfterStop);}}
        internal string ActiveKey {get{return KeyFor(ServiceId);}}
        internal string EditingModel {get{return ModelFor(ServiceId,false);}}
        internal string RecognitionModel {get{return ModelFor(ServiceId,true);}}
        internal bool CloudReady {
            get{
                if(String.IsNullOrWhiteSpace(ActiveKey))return false;
                try{ValidateCloud();return true;}catch(ArgumentException){return false;}
            }
        }
        ProviderOptions Options(string id,bool create){
            ProviderOptions opts;
            if(Services!=null && Services.TryGetValue(id,out opts) && opts!=null)return opts;
            opts=new ProviderOptions();
            if(create){
                if(Services==null)Services=new Dictionary<string,ProviderOptions>();
                Services[id]=opts;
            }
            return opts;
        }
        internal string KeyFor(string id){
            return (id=="Bailian"?Key:id=="OpenAI"?OpenAIKey:Options(id,false).Key)??"";
        }
        internal string ModelFor(string id,bool speech){
            var service=CloudService.Get(id);
            string value;
            if(speech){
                if(id!="Custom")return service.Speech[0];
                value=Options(id,false).SpeechModel;
            }else value=id=="Bailian"?Model:id=="OpenAI"?OpenAIModel:Options(id,false).TextModel;
            var choices=speech?service.Speech:service.Text;
            return value??(choices.Length==0?"":choices[0]);
        }
        internal void SetKey(string id,string value){
            value=(value??"").Trim();
            if(id=="Bailian")Key=value;
            else if(id=="OpenAI")OpenAIKey=value;
            else Options(id,true).Key=value;
        }
        internal void SetModel(string id,bool speech,string value){
            value=(value??"").Trim();
            if(speech){
                if(id=="Custom")Options(id,true).SpeechModel=value;
            }else if(id=="Bailian")Model=value;
            else if(id=="OpenAI")OpenAIModel=value;
            else Options(id,true).TextModel=value;
        }
        internal void ValidateCloud(){
            CloudService.Get(ServiceId);
            if(ServiceId=="Custom")CloudService.NormalizeBase(CustomBaseUrl);
            var key=ActiveKey;
            if(String.IsNullOrWhiteSpace(key) || key.IndexOfAny(new[]{' ','\r','\n','\t'})>=0)
                throw new ArgumentException("请检查 API Key。");
            foreach(string model in new[]{RecognitionModel,EditingModel})
                if(String.IsNullOrWhiteSpace(model)||model.IndexOfAny(new[]{'\r','\n','\t'})>=0)
                    throw new ArgumentException("请填写模型名称。");
        }
        internal Settings Configured(){
            var value=ForDailyUse();
            if(ServiceId=="OpenAI" || ServiceId=="Bailian"){
                string id=EditingModel.Trim();
                string chosen=ServiceId=="OpenAI"?"openai/":"bailian/",other=ServiceId=="OpenAI"?"bailian/":"openai/";
                if(id.StartsWith(other,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("请检查整理模型前缀。");
                if(id.StartsWith(chosen,StringComparison.OrdinalIgnoreCase))id=id.Substring(chosen.Length).Trim();
                value.SetModel(ServiceId,false,id);
            }
            value.ValidateCloud();
            if(ServiceId=="Custom")value.CustomBaseUrl=CustomBaseUrl.Trim().TrimEnd('/');
            return value;
        }
        public string Key {get;set;}
        public string Model {get;set;}
        public string Words {get;set;}
        public string Style {get;set;}
        public bool EditSelection {get;set;}
        public bool KeepHistory {get;set;}
        public string HistoryPolicy {get;set;}
        public bool PlayCues {get;set;}
        public bool PauseMedia {get;set;}
        public bool UseNearby {get;set;}
        public string MicrophoneName {get;set;}
        public string MicrophoneId {get;set;}
        public string Appearance {get;set;}
        public bool SaveAudio {get;set;}
        public bool Personalize {get;set;}
        public Dictionary<string,WritingProfile> Profiles {get;set;}
        public Settings() { Provider="Bailian"; OpenAIKey=""; OpenAIModel=DefaultOpenAIModel; Key=""; Model=GlmDictation.Model; Words=""; Style="跟随当前应用"; KeepHistory=true; EditSelection=true; PlayCues=true; PauseMedia=true; }
        internal Settings ForDailyUse(){
            var value=(Settings)MemberwiseClone();
            if(Services!=null){
                value.Services=new Dictionary<string,ProviderOptions>();
                foreach(var pair in Services)if(pair.Value!=null)value.Services[pair.Key]=pair.Value.Copy();
            }
            value.PlayCues=true;value.PauseMedia=true;value.Style="跟随当前应用";
            value.UseNearby=false;
            return value;
        }
        internal Settings WithCloud(bool openAI,string input,string key){
            var value=ForDailyUse();value.Provider=openAI?"OpenAI":"Bailian";
            value.SetKey(value.Provider,key);value.SetModel(value.Provider,false,input);
            return value.Configured();
        }
    }
    // Counts only. There is no free-form training text in a profile.
    public sealed class WritingProfile {
        public int Samples {get;set;}
        public int Breaks {get;set;}
        public int Punctuation {get;set;}
        public int Politeness {get;set;}
        public int Numbering {get;set;}
        static int Learn(int value,int delta){return Math.Max(-6,Math.Min(6,value+Math.Sign(delta)));}
        internal static string Scene(string app){
            string s=(app??"").ToLowerInvariant();
            if(s.Contains("codex") || s.Contains("chatgpt") || s.Contains("claude") || s.Contains("copilot"))return "AI 助手";
            foreach(string name in new[]{"即时聊天","电子邮件","文档写作","技术文本"})if(s.Contains(name))return name;
            return "通用写作";
        }
        internal static string Bucket(string app){
            string name=(app??"").Split('·')[0].Trim().ToLowerInvariant();
            switch(name){
                case "wechat":case "weixin":return "微信";
                case "codex":return "Codex";
                case "chatgpt":return "ChatGPT";
                case "outlook":case "olk":return "Outlook";
                case "winword":return "Word";
                case "wps":return "WPS";
                case "code":return "VS Code";
                case "slack":return "Slack";
                case "discord":return "Discord";
                default:return Scene(app);
            }
        }
        static int Count(string value,string pattern){return System.Text.RegularExpressions.Regex.Matches(value,pattern).Count;}
        static string Meaning(string value){
            return System.Text.RegularExpressions.Regex.Replace(value,@"(?m)^\s*\d{1,2}[.、] +|[\s，。,.！!？?、；;：:]","").Replace("您","你");
        }
        internal WritingProfile Updated(string before,string after){
            if(String.IsNullOrWhiteSpace(before) || String.IsNullOrWhiteSpace(after) || before==after || Meaning(before)!=Meaning(after))return null;
            int breaks=Count(after,@"\n+")-Count(before,@"\n+");
            int punctuation=Count(after,@"[，。；、,;]")-Count(before,@"[，。；、,;]");
            int courtesy=Count(after,"您")-Count(before,"您");
            int numbering=Count(after,@"(?m)^\d{1,2}[.、] +")-Count(before,@"(?m)^\d{1,2}[.、] +");
            if(breaks==0 && punctuation==0 && courtesy==0 && numbering==0)return null;
            return new WritingProfile{Samples=Samples+1,Breaks=Learn(Breaks,numbering==0?breaks:0),
                Punctuation=Learn(Punctuation,punctuation),Politeness=Learn(Politeness,courtesy),Numbering=Learn(Numbering,numbering)};
        }
        internal static string Hint(Settings cfg,string app){
            if(!cfg.Personalize)return "";
            string scene=Scene(app),tone="";
            switch(scene){
                case "AI 助手":tone="把意图、限制和具体要求交代清楚，独立需求分段，保留技术标识。";break;
                case "即时聊天":tone="保留口语和亲疏程度，短消息紧凑自然。";break;
                case "电子邮件":tone="行文礼貌清楚，不添加称呼、落款。";break;
                case "文档写作":tone="句子完整，按论述层次组织自然段。";break;
                case "技术文本":tone="代码、版本和参数按原样保留。";break;
            }
            WritingProfile p;
            if(cfg.Profiles!=null && cfg.Profiles.TryGetValue(Bucket(app),out p) && p!=null){
                if(Math.Abs(p.Breaks)>=2)tone+=p.Breaks>0?"倾向把不同层次分段，避免大段文字。":"紧密相关的句子适当合段。";
                if(Math.Abs(p.Punctuation)>=2)tone+=p.Punctuation>0?"语义停顿处注意补标点。":"标点从简，保持口语。";
                if(Math.Abs(p.Politeness)>=2)tone+=p.Politeness>0?"称呼偏礼貌，遵循原称谓。":"倾向自然平辈语气，遵循原称谓。";
                if(Math.Abs(p.Numbering)>=2)tone+=p.Numbering>0?"并列任务倾向编号。":"未明确列举时优先用自然段。";
            }
            return tone.Length==0?"":"\n当前场景偏好仅供参考，服从原意和明确的排版要求。"+tone;
        }
    }

    public sealed class Entry {
        public string AudioId {get;set;}
        public int AudioSeconds {get;set;}
        public long CreatedUtcTicks {get;set;}
        public bool? WasSelectionEdit {get;set;}
        public bool NeedsPolish {get;set;}
        public string Scene {get;set;}
        public string When {get;set;} public string Raw {get;set;} public string Text {get;set;}
        public string Delivery {get;set;}
        public string Timing {get;set;}
        public override string ToString() { string t=(Text??"").Replace("\r"," ").Replace("\n"," ");
            return When+"  "+(String.IsNullOrEmpty(Delivery)?"":Delivery+"  ")+t.Substring(0,Math.Min(t.Length,37)); }
    }
    internal static class Vault {
        internal static readonly string Dir=ProfilePath();
        static string ProfilePath(){
            var root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var current=Path.Combine(root,"Shuobei");
            var legacy=Path.Combine(root,"SuishengInput");
            // Keep an older user's encrypted profile accessible on an in-place upgrade.
            return !Directory.Exists(current) && File.Exists(Path.Combine(legacy,"cloud.dat"))?legacy:current;
        }
        static JavaScriptSerializer Serializer(){return new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue};}
        internal static T Read<T>(string file,T fallback) {
            string p=Path.Combine(Dir,file);
            if(!File.Exists(p))return fallback;
            try {return Serializer().Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(p),null,DataProtectionScope.CurrentUser)));}
            catch (Exception) {return fallback;}
        }
        internal static void Write(string file,object value) {
            Directory.CreateDirectory(Dir); string dest=Path.Combine(Dir,file), tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllBytes(tmp,ProtectedData.Protect(Encoding.UTF8.GetBytes(Serializer().Serialize(value)),null,DataProtectionScope.CurrentUser));
                if(File.Exists(dest)) File.Replace(tmp,dest,null); else File.Move(tmp,dest);
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
