using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shuobei;

class CloudRegression {
    static void Check(bool condition,string label){if(!condition)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static void CheckContinuations(){
        const string app="Figma · 通用写作";
        Check(Editor.DesignApp(app) && !Editor.DesignApp("TIM · 即时聊天"),"UI placement hints are scoped to design contexts");
        string source="主入口应该放在下面。 订单或发票的项目。";
        string repaired=Editor.RepairPosition(source,true);
        Check(repaired=="主入口应该放在订单或发票的项目下面。" && Editor.RepairPosition(repaired,true)==repaired,
            "a deferred UI placement reference is reattached once");
        Check(Editor.RepairPosition(source,false)==source,"ambiguous bare project reference is preserved outside a layout context");
        Check(Editor.RepairPosition("标志应该在下面，在品牌名的下面。",false)=="标志应该在品牌名的下面。",
            "explicit repeated direction joins outside design apps");
        Check(Editor.RepairPosition("说明放在下方。\r\n\r\n在图例的下方。",true)=="说明放在图例的下方。",
            "same placement split across two model paragraphs");
        Check(Editor.RepairPosition("注释移到。\n\n预览框右侧。",true)=="注释移到预览框右侧。",
            "an unfinished placement verb cannot form a paragraph");
        foreach(var separate in new[]{
            "提示放在下面。另一个问题是颜色。",
            "提示放在下面。第二点，按钮放大。",
            "提示放在下面。标题在图片的下面。",
            "提示放在左侧。不是在标题的左侧。",
            "提示放在下面。对齐的按钮需要放大。",
            "提示放在下面。\r\n\r\n1. 导入项目\r\n2. 校验项目",
            "提示放在下面。显示在标题的上面。",
            "提示放在下面。下载按钮呢？",
            "提示放在下面。接下来修改右边的按钮。",
            "提示放在下面。新的项目。"
        })Check(Editor.RepairPosition(separate,true)==separate,"protect distinct placement, negation, numbering or new subject");
        var request=new GlmDictation("提示移到右边。").BuildRequest(new Settings(),app,"",new string[0],"");
        var messages=(System.Collections.IList)Json.Parse(Json.Encode(request))["messages"];
        var rules=Json.Value(messages[0] as Dictionary<string,object>,"content");
        Check(rules.Contains("先还原句意") && rules.Contains("默认一段") && rules.Contains("并列的选项名") &&
              !rules.Contains("第二段正文"),"prompt checks dependent phrases before starting another paragraph");
    }
    static void CheckGlmParagraphs(){
        var plan=new GlmDictation("今天下午开会。周末带猫去复查。");
        Func<object,string> render=row=>plan.Render(Json.Encode(new{units=new[]{row}}));
        Check(render(new{id=1,paragraphs=new[]{"今天下午开会。","周末带猫去复查。"}})=="今天下午开会。\r\n\r\n周末带猫去复查。",
            "short independent topics do not have a minimum length");
        Check(render(new{id=1,text="今天下午开会。\n\n周末带猫去复查。"})=="今天下午开会。\r\n\r\n周末带猫去复查。",
            "legacy GLM text retains deliberate blank lines");
        Check(render(new{id=1,paragraphs=new[]{"先把这个\n文件发我，\n我看看。"}})=="先把这个文件发我，我看看。",
            "soft wraps inside one thought are not new paragraphs");
        foreach(var bad in new object[]{new string[0],new[]{"只有第一段"," "},new object[]{null},new object[]{new{subject="不要写入"}},null,"正文"}){
            bool rejected=false;
            try{render(new{id=1,paragraphs=bad,text="残缺的回退数据"});}catch(System.IO.IOException){rejected=true;}
            Check(rejected,"invalid paragraph arrays never insert partial output");
        }
        var hints=new GlmDictation("我们已经检查了两批，现在看第三批。柜门尺寸有误，右边的拉手也没有装好。相比之下，上一批柜门就合适多了。");
        var request=hints.BuildRequest(new Settings(),"","",new string[0],"");
        var messages=(System.Collections.IList)Json.Parse(Json.Encode(request))["messages"];
        var input=Json.Parse(Json.Value(messages[1] as Dictionary<string,object>,"content"));
        Check(Json.Value(input,"transcript")=="我们已经检查了两批，现在看第三批。\n\n柜门尺寸有误，右边的拉手也没有装好。\n\n相比之下，上一批柜门就合适多了。",
            "progress and contrast cues remain optional within the same request");
        var linked=new GlmDictation("试了两次才打开。另外一次是我把密码输错了。");
        Check(linked.Render(Json.Encode(new{paragraphs=new[]{"试了两次才打开，另外一次是我把密码输错了。"}}))==
            "试了两次才打开，另外一次是我把密码输错了。","a connector does not force a paragraph");
        var mixed=new GlmDictation("合同我已经看完了。签字页我明天再发给你。另外，明天要带两个东西，第一个是相机，第二个是电池。");
        string body=mixed.Render(Json.Encode(new{units=new object[]{
            new{id=1,paragraphs=new[]{"合同我已经看完了。","签字页我明天再发给你。"}},
            new{id=2,intro="明天要带两样东西",items=new[]{"相机","电池"}}
        }}));
        Check(body=="合同我已经看完了。\r\n\r\n签字页我明天再发给你。\r\n\r\n明天要带两样东西：\r\n\r\n1. 相机\r\n2. 电池",
            "ordinary sections can have multiple paragraphs next to a protected list");
        var list=new GlmDictation("我有两点建议。第一点，按钮放大。另外边距也加大。第二点，保留配色。两项都请周五前确认。");
        Check(list.Render(Json.Encode(new{units=new[]{new{id=1,intro="我有两点建议",items=new[]{"按钮放大，边距也加大。","保留配色。"},closing="两项都请周五前确认。"}}}))==
            "我有两点建议：\r\n\r\n1. 按钮放大，边距也加大\r\n2. 保留配色\r\n\r\n两项都请周五前确认。",
            "connectors inside an item do not split the sequence and independent closing is not numbered");
        string fallback=list.Render(Json.Encode(new{units=new[]{new{id=1,intro="我有两点建议",items=new[]{"按钮放大。"}}}}));
        Check(fallback.Contains("2. 保留配色") && fallback.Contains("周五前确认"),"missing numbered item falls back to complete spoken list");
        var design=new GlmDictation("这个界面不太好用，按钮太小。另外，正文看不清。另外，能不能把按钮都放大？");
        var feedbackRequest=Json.Encode(design.BuildRequest(new Settings(),"","",new string[0],""));
        Check(feedbackRequest.Contains("\\\"heading\\\"") && !feedbackRequest.Contains("paragraphs"),"feedback has a dedicated top-level heading field");
        Check(design.Render(Json.Encode(new{heading="界面不太好用",units=new[]{
            new{id=1,text="按钮\n\n太小。"},new{id=2,text="正文看不清。"},new{id=3,text="能不能把按钮都放大？"}}}))==
            "界面不太好用：\r\n\r\n1. 按钮太小。\r\n2. 正文看不清。\r\n3. 能不能把按钮都放大？","structured feedback keeps its heading and item boundaries");
    }
    static async Task CheckProviders(string http){
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
        var cfg=new Settings{Key="speech-test",OpenAIKey="editor-test"};
        var request=new byte[100];for(int i=0;i<request.Length;i++)request[i]=(byte)i;
        Check(cfg.CloudReady && cfg.ServiceId=="Bailian" && cfg.ActiveKey=="speech-test","legacy selection");
        Check(CloudService.Get("DeepSeek").Endpoint(cfg,false)=="https://api.deepseek.com/chat/completions" &&
              CloudService.Get("DeepSeek").Endpoint(cfg,true)=="https://api.deepseek.com/v1/tools/asr" &&
              CloudService.Get("Zhipu").Endpoint(cfg,true)=="https://open.bigmodel.cn/api/paas/v4/audio/transcriptions" &&
              CloudService.Get("OpenRouter").Endpoint(cfg,true)=="https://openrouter.ai/api/v1/audio/transcriptions" &&
              CloudService.Get("Groq").Endpoint(cfg,true)=="https://api.groq.com/openai/v1/audio/transcriptions" &&
              CloudService.Get("SiliconFlow").Endpoint(cfg,true)=="https://api.siliconflow.cn/v1/audio/transcriptions" &&
              CloudService.Get("OpenAI").Endpoint(cfg,false)==OpenAICloud.EditingUrl &&
              CloudService.Get("Bailian").Endpoint(cfg,false)==Editor.DefaultUrl,"official speech and text endpoints");
        cfg.CustomBaseUrl="https://example.org/proxy/v1/chat/completions/";
        Check(CloudService.Get("Custom").Endpoint(cfg,true)=="https://example.org/proxy/v1/audio/transcriptions" &&
              CloudService.NormalizeBase("https://example.org/")=="https://example.org/v1","custom base URL and full endpoint normalization");
        foreach(string bad in new[]{"","http://example.org","https://name@example.org","https://example.org/?token=hidden","https://example.org/#fragment","file:///config"}){
            bool blocked=false;try{CloudService.NormalizeBase(bad);}catch(ArgumentException){blocked=true;}
            Check(blocked,"reject invalid API address");
        }
        foreach(var id in new[]{"DeepSeek","Zhipu","SiliconFlow","Groq","OpenRouter","Custom","OpenAI"}){
            cfg.Provider=id;
            Check(id=="OpenAI" || !cfg.CloudReady,"missing key cannot borrow another provider's credentials");
            cfg.SetKey(id,"demo-"+id);
            if(id=="Custom"){cfg.SetModel(id,false,"team/fast");cfg.SetModel(id,true,"team/asr");}
            var selected=serializer.Deserialize<Settings>(Json.Encode(cfg.Configured()));
            Check(selected.CloudReady && selected.ActiveKey=="demo-"+id && selected.EditingModel==cfg.EditingModel,"provider profile serialization "+id);
            if(!selected.LiveSpeech)Check(SpeechSessions.Create(selected)==null &&
                await OpenAICloud.Transcribe(selected,request,16000,CancellationToken.None,http+"/speech-"+id)=="下午见","file transcription protocol "+id);
            Check(await Editor.Polish(selected,"下午见","测试","",CancellationToken.None,http+"/edit-"+id)=="下午见","editor protocol and isolated auth "+id);
        }
        cfg.Provider="Bailian";
        Check(await Editor.Polish(cfg,"下午见","测试","",CancellationToken.None,http+"/route-bailian")=="下午见","switch back to original key and GLM");
        cfg.Provider="Zhipu";
        var draft=cfg.ForDailyUse();draft.SetKey("Zhipu","");
        Check(!draft.CloudReady && cfg.CloudReady,"editing a draft does not change credentials");
        bool blockedRedirect=false;
        try{await Editor.Polish(cfg,"示例","测试","",CancellationToken.None,http+"/redirect-test");}
        catch(System.IO.IOException ex){blockedRedirect=ex.Message.Contains("307");}
        Check(blockedRedirect,"do not forward dictation to a redirect");
        var full=new byte[48000*2*300];
        int bytes=0,parts=0;
        while(bytes<full.Length){
            int count=OpenAICloud.SegmentLength(full,bytes,48000,8000000/(48000*2));
            if(count<2 || count%2!=0 || count+44>8*1024*1024)throw new Exception("file limit");
            bytes+=count;parts++;
        }
        Check(bytes==full.Length && parts==4,"full five minutes at 48 kHz fit ASR byte and duration limits");
        foreach(var id in new[]{"Zhipu","DeepSeek"}){
            cfg.Provider=id;
            int rate=8000,seconds=id=="Zhipu"?31:121;
            var pcm=new byte[rate*2*seconds];pcm[0]=11;pcm[pcm.Length-1]=12;
            Check(await OpenAICloud.Transcribe(cfg,pcm,rate,CancellationToken.None,http+"/long-"+id)=="起点 末尾",
                "segmented audio preserves the complete recording in order "+id);
        }
    }
    static async Task Run(int port){
        string ws="ws://127.0.0.1:"+port, http="http://127.0.0.1:"+port;
        // No external services or user credentials are used by this suite.
        var cfg=new Settings{Key="fixture-only",Model="qwen-plus",Words="说呗",Style="自然聊天"};
        var glm=new Settings{Key="fixture-only"};
        await CheckProviders(http);
        CheckGlmParagraphs();
        CheckContinuations();
        const string placement="主入口应该放在下面。 订单或发票的项目。";
        foreach(var profile in new[]{glm,cfg}){
            string position=await Editor.Polish(profile,placement,"Figma · 通用写作","",CancellationToken.None,http+"/position");
            Check(position=="主入口应该放在订单或发票的项目下面。\r\n\r\n另外，明天要发布新版本",
                "repair a forced split after ASR and retain a separate request for "+profile.Model);
        }
        const string layers="预览时右边的字被遮住了，小屏幕上尤其明显。我希望面板可以拖动宽度，关掉以后还能记住。";
        Check(await Editor.Polish(glm,layers,"聊天","",CancellationToken.None,http+"/glm-layers")==
            "预览时右边的字被遮住了，小屏幕上尤其明显。\r\n\r\n我希望面板可以拖动宽度，关掉以后还能记住",
            "GLM same subject, distinct observation and request below 65 characters");
        Check(await Editor.Polish(glm,"我到库房拿了样品，带回办公室核对了颜色。看完就交给了采购。","聊天","",CancellationToken.None,http+"/glm-story")==
            "我到库房拿了样品，带回办公室核对了颜色。看完就交给了采购","GLM continuous story remains one paragraph");
        Check(await Editor.Polish(glm,"本周的页面已经改完了。另外一个项目还缺两张图，得等摄影师发来。下周的拍摄谁来跟进？","聊天","",CancellationToken.None,http+"/glm-contrast")==
            "本周的页面已经改完了。\r\n\r\n另一个项目还缺两张图，得等摄影师发来。\r\n\r\n下周的拍摄谁来跟进？",
            "GLM can find additional boundaries after a transition and preserve the final question");
        const string glmSpeech="智谱的 JML 模型能不能用？";
        Check(await Editor.Polish(glm,glmSpeech,"聊天","未选区改写",CancellationToken.None,http+"/glm-format","附近私有文本")=="智谱的 GLM 模型能不能用？","GLM default uses structured dictation, context-aware spelling and final question");
        bool missingUnit=false;
        try{await Editor.Polish(glm,glmSpeech,"","",CancellationToken.None,http+"/glm-missing");}
        catch(System.IO.IOException){missingUnit=true;}
        Check(missingUnit,"GLM incomplete structured reply does not reach the input box");
        Check(await Editor.Polish(glm,"改写选区，语气客气一点","","发过来",CancellationToken.None,http+"/edit")=="请发给我","GLM selection edits keep their original request contract");
        var openAI=new Settings{Provider="OpenAI",Key="fixture-only",OpenAIKey="openai-fixture"};
        foreach(string path in new[]{"openai-buffer","openai-buffer-failed"}){
            using(var stream=SpeechSessions.Create(openAI,new Uri(ws+"/"+path))){
                var a=new byte[2000];var b=new byte[2000];
                for(int i=0;i<a.Length;i++){a[i]=1;b[i]=2;}
                stream.Push(a);var job=stream.Run(16000,null);stream.Push(b);stream.EndInput();
                bool streamFailed=false;string final="";
                try{final=await job;}catch(System.IO.IOException){streamFailed=true;}
                Check(path.EndsWith("failed")?streamFailed:final=="完整句尾","OpenAI early stop preserves the full upload and matches committed item: "+path);
            }
        }
        openAI.UploadOpenAIAfterStop=true;
        Check(SpeechSessions.Create(openAI)==null,"OpenAI file upload remains selectable");
        var pcm=new byte[100];for(int i=0;i<pcm.Length;i++)pcm[i]=(byte)i;
        string heard=await OpenAICloud.Recognize(openAI.ActiveKey,pcm,16000,CancellationToken.None,http+"/openai-transcribe");
        Check(await Editor.Polish(openAI,heard,"","",CancellationToken.None,http+"/openai-polish")=="明天下午在图书馆见","OpenAI WAV transcription and editing use the separate OpenAI key and model");
        bool quota=false;
        try{await OpenAICloud.Recognize(openAI.ActiveKey,pcm,16000,CancellationToken.None,http+"/openai-quota");}
        catch(System.IO.IOException e){quota=e.Message.Contains("额度");}Check(quota,"OpenAI credit exhaustion is identified");
        var large=new byte[48000*2*300];
        var wav=OpenAICloud.UploadWave(large,48000);
        Check(wav.Length==large.Length/2+44 && BitConverter.ToInt32(wav,24)==24000,"five minutes at 48 kHz fit in one WAV and retain the full duration");
        var legacy=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>("{\"Key\":\"old-key\"}");
        Check(!legacy.UsesOpenAI && legacy.ActiveKey=="old-key" && legacy.OpenAIModel=="gpt-5.4-mini","existing Bailian settings migrate without sharing credentials");
        var endings=new[]{
            new[]{"收到。","收到"},new[]{"明天见．","明天见"},new[]{"行｡","行"},new[]{"好的","好的"},
            new[]{"先发给我。\r\n我看看。","先发给我。\r\n我看看"},new[]{"可以吗？","可以吗？"},
            new[]{"Really?","Really?"},new[]{"太好了！","太好了！"},new[]{"稍等……","稍等……"},
            new[]{"Wait...","Wait..."},new[]{"Got it.","Got it"},new[]{"版本 3.14。","版本 3.14"},
            new[]{"打开 example.com.","打开 example.com"},new[]{"在 U.S.","在 U.S."},new[]{"下午 3 p.m.。","下午 3 p.m."},
            new[]{"“好。”。","“好”"},new[]{"他说「行吗？」。","他说「行吗？」"},new[]{"“OK.”","“OK”"}
        };
        foreach(var sample in endings)Check(Editor.RemoveFinalPeriod(sample[0])==sample[1],"ending: "+sample[0].Replace("\r\n"," / "));
        foreach(var profile in new[]{glm,cfg}){
            string saved=profile.Words;profile.Words="权利 → 权力";
            const string raw="公民享有权利，部门依法行使权利";
            string output=await Editor.Polish(profile,raw,"设计","",CancellationToken.None,http+"/word-context");
            Check(output=="公民享有权利，部门依法行使权力","same sound, different contexts, no forced replacement");
            profile.Words=saved;
        }
        var parts=new List<string>();
        using(var quick=new VoiceSession(cfg.Key,new Uri(ws+"/quick"))){
            var job=quick.Run(16000,null);
            var p=new byte[128];for(int i=0;i<p.Length;i++)p[i]=(byte)(i+1);
            for(int i=0;i<50;i++)quick.Push(p);
            quick.EndInput();
            Check(await job=="收到","200 ms utterance stopped before handshake keeps every sample and waits for the late final");
        }
        using(var session=new VoiceSession(cfg.Key,new Uri(ws+"/asr"))){
            session.Push(new byte[]{1,2,3,4});
            var result=session.Run(16000,s=>parts.Add(s));
            session.Push(new byte[]{5,6,7,8});session.EndInput();
            Check(await result=="明天上午十点开会。 不对，改到下午三点。","ordered final segments, revision and last segment after release");
            Check(parts.Contains("明天上午"),"interim preview before final");
        }
        string normal=await Editor.Polish(cfg,"明天上午十点开会。不对，改到下午三点。","notepad","private selection",CancellationToken.None,http+"/polish");
        Check(normal=="明天下午三点开会","normal dictation excludes selection and carries glossary, style and context");
        Check(Editor.IsEdit("请改写选区，让语气客气一些。"),"explicit selection command");
        string edited=await Editor.Polish(cfg,"请改写选区，让语气客气一些。","notepad","发过来",CancellationToken.None,http+"/edit");
        Check(edited=="请发给我","selected text editing");
        string wrap=await Editor.Polish(cfg,"货已经签收，仓库还没收到，请查一下。","聊天","",CancellationToken.None,http+"/soft-wrap");
        Check(wrap=="货已经签收，仓库还没收到。请查一下","one topic remains continuous despite Markdown line breaks");
        string topics=await Editor.Polish(cfg,"三点开会。说件别的事，番茄开花了。","","",CancellationToken.None,http+"/topics");
        Check(topics=="三点在二楼开会。\r\n\r\n阳台的番茄开花了","intentional paragraph boundary survives cleanup");
        string one=await Editor.Polish(cfg,"货已经签收。仓库还没收到。请查一下。","","",CancellationToken.None,http+"/one-subject");
        Check(one==wrap,"line breaks inside a single identified topic are merged");
        var flash=new Settings{Key="fixture-only",Model="qwen-flash"};
        string project=await Editor.Polish(flash,"仓库上午清点了三遍，两个货架上的样品全都对上了。我们已经核实过最后一批货的数量，登记表也填好了。下午把两份结果发给采购，让同事一起确认。","","",CancellationToken.None,http+"/same-project");
        Check(project=="仓库上午清点了三遍。\r\n\r\n下午把结果发给采购","Flash preserves different points within the same project");
        string spoken="我说下使用感受，首先第一个我想说的是字号偏小，手机上看不清。第二个问题是按钮的位置。第三点，保留配色。以上就是我的反馈。";
        string numbered=await Editor.Polish(flash,spoken,"Codex","",CancellationToken.None,http+"/spoken-points");
        Check(numbered=="我说下使用感受。\r\n1. 字号偏小，手机上看不清。\r\n2. 按钮的位置。\r\n3. 保留配色。\r\n\r\n以上就是我的反馈","numbered spoken points retain introduction, details, and unnumbered closing");
        Check(Editor.MayListPoints("第一点字号，第二点颜色") && Editor.MayListPoints("第一，收货，第二，签字。") &&
            !Editor.MayListPoints("我第一次只读了第一章，第二次才读完第二章。"),"spoken list detection distinguishes ordinals from chapters and repetitions");
        string inline=await Editor.Polish(flash,"我有三个问题，第一个是页面加载慢，第二个是字号太小，第三个是预览偶尔会卡住。","Codex","",CancellationToken.None,http+"/inline-points");
        Check(inline=="我有三个问题\r\n1. 页面加载慢\r\n2. 字号太小\r\n3. 预览偶尔会卡住","inline model response is formatted into three numbered items");
        string reference="我想知道第一点和第二点有什么区别。";
        Check(Editor.FormatInlinePoints(reference)==reference,"a reference to two points remains prose");
        string jobs="现在只有两个任务。 一个是整理收据。 一个是寄样品。";
        Check(Editor.PreserveStatementEnding("排在周五。","排在周五呢。")=="排在周五。" &&
            Editor.PreserveStatementEnding("再等一等啊。","再等一等啊。")=="再等一等啊。" &&
            Editor.PreserveStatementEnding("怎么安排？","怎么安排呢？")=="怎么安排呢？",
            "declarative endings keep spoken particles and reject unsupported additions");
        Check(Editor.PendingFileCopy.IsMatch("这份文件还没考到硬盘上") &&
            !Editor.PendingFileCopy.IsMatch("文件管理这门课还没考，考试在周五") &&
            !Editor.PendingFileCopy.IsMatch("这些照片还没有考虑好怎么分类") &&
            !Editor.PendingFileCopy.IsMatch("程序没卡，我看过日志了"),
            "copy homophones require a file object and a complete verb");
        Check(Editor.MayListPoints(jobs) && Editor.FormatInlinePoints(jobs)=="现在只有两个任务：\r\n\r\n1. 整理收据。\r\n2. 寄样品。","counted parallel tasks keep their introduction and item boundaries");
        string incompleteJobs="还有三个任务。 一个是登记，另一个是盖章。";
        string incidental="一个是我的，一个是你的。";
        Check(Editor.FormatSpokenInitials("查看S D K的版本","查看sdk的版本")=="查看 SDK 的版本" &&
            Editor.FormatSpokenInitials("有 A B C 三个选项","有 A B C 三个选项")=="有 A B C 三个选项",
            "spelled acronym has standard casing and spacing, independently listed choices remain separate");
        Check(Editor.ResolveEnglishQuestionRepair("你说的是Printer吗？ Pr- print。")=="你说的是Print吗？" &&
            Editor.ResolveEnglishQuestionRepair("你说的是Printer吗？ 还是 Print？")=="你说的是Printer吗？ 还是 Print？" &&
            Editor.ResolveEnglishQuestionRepair("要用 Excel 吗？ Pr- print。")=="要用 Excel 吗？ Pr- print。",
            "a stuttered near-sounding English correction preserves the question and distinct alternatives");
        Check(Editor.FormatInlinePoints(incompleteJobs)==incompleteJobs && Editor.FormatInlinePoints(incidental)==incidental,
            "parallel wording alone or a mismatched count does not manufacture a complete numbered list");
        string paused="谈一下使用感受，首先第一个。 字号太小。 第二个问题是。 找不到按钮。 第三点是我想保留配色。";
        string kept=await Editor.Polish(flash,paused,"Codex","",CancellationToken.None,http+"/dropped-point");
        Check(kept=="谈一下使用感受\r\n1. 字号太小。\r\n2. 找不到按钮。\r\n3. 我想保留配色","preserve all explicit items if ASR pauses after labels and the model omits an item");
        string account="昨天我们在一楼仓库把退回来的样品逐件登记，又到二楼和采购同事把纸质单据核对了一次，两个仓库的数量现在已经对上了。";
        string request="明天上午麻烦把这两份登记表放到同一个文件夹里，交接的时候可以直接拿来用，省得大家再去找纸质单据。";
        Check(Editor.NormalizeParagraphs(account+"\n\n"+request,modelParagraph:true)==account+"\r\n\r\n"+request,"a deliberate break inside a long model paragraph survives");
        bool incomplete=false;
        try{await Editor.Polish(cfg,"三点开会。阳台的番茄开花了。","","",CancellationToken.None,http+"/broken-layout");}
        catch(System.IO.IOException){incomplete=true;}
        Check(incomplete,"topic labels or incomplete paragraphs are never inserted as text");
        string layout=await Editor.Polish(cfg,"改写选区，分成标题和副标题。","","标题和副标题",CancellationToken.None,http+"/edit-lines");
        Check(layout=="标题\n副标题","explicit selection layout is preserved");
        Check(Editor.NormalizeParagraphs("Open the\r\nwindow.  \nPlease keep it open.")=="Open the window. Please keep it open.","English wraps retain word spaces");
        Check(Editor.NormalizeParagraphs("待办\n1. 查订单\n2. 查签收")=="待办\r\n1. 查订单\r\n2. 查签收","numbered items keep their structure");
        string fragments="工单编号是732。蓝色。Zebra。能不能。先等等。";
        foreach(string path in new[]{"lost-tail","invented-clause","broken-wrap"}){
            string safe=await Editor.Polish(cfg,fragments,"聊天","",CancellationToken.None,http+"/"+path);
            Check(safe.Contains("732") && safe.Contains("Zebra") && safe.Contains("能不能") && safe.Contains("先等等") &&
                !safe.Contains("退款") && !safe.Contains("\n"),path+" keeps the recognized words together");
        }
        bool failed=false;
        try{await Editor.Polish(cfg,"请改写选区","","",CancellationToken.None,http+"/edit");}catch(InvalidOperationException){failed=true;}
        Check(failed,"missing selection preserves original");
        foreach(string path in new[]{"failed","wrong-id","closed"}){
            failed=false;
            using(var session=new VoiceSession(cfg.Key,new Uri(ws+"/"+path))){
                session.EndInput();try{await session.Run(16000,null);}catch(Exception){failed=true;}
            }
            Check(failed,path+" does not return an incomplete transcript");
        }
        foreach(string path in new[]{"forbidden","truncated","empty"}){
            failed=false;try{await Editor.Polish(cfg,"测试","","",CancellationToken.None,http+"/"+path);}catch(Exception){failed=true;}
            Check(failed,path+" does not return text for automatic insertion");
        }
        cfg.Words="EchoNote\n野梅 ≈ 页眉｜排版用页眉，植物用野梅\n书签 ≈ 书笺";
        string plain;
        Check(Vocabulary.ContextHints("今天开会",cfg.Words,out plain).Length==0 && plain=="EchoNote\n页眉\n书笺","unrelated contextual notes stay local");
        Check(Vocabulary.ContextHints("回到页眉样式",cfg.Words,out plain).Length==1,"either spelling is eligible for contextual review");
        string resultText=await Editor.Polish(cfg,"看看野梅样式","文档","",CancellationToken.None,http+"/context-ok");
        Check(resultText=="看看页眉样式","only the checked body is returned for insertion");
        foreach(string path in new[]{"context-missing","context-broken"}){
            failed=false;try{await Editor.Polish(cfg,"看看野梅样式","","",CancellationToken.None,http+"/"+path);}catch(System.IO.IOException){failed=true;}
            Check(failed,path+" does not insert the analysis or malformed output");
        }
    }
    static int Main(string[] args){try{Run(Int32.Parse(args[0])).GetAwaiter().GetResult();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
