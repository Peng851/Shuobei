using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shuobei;

class LibraryRegression {
    static void Check(bool passed,string what){if(!passed)throw new Exception(what);}
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject {
        foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()){
            if(child is T)yield return (T)child;
            foreach(var next in Children<T>(child))yield return next;
        }
    }
    static void Render(FrameworkElement root,string file,int width=960,int height=638){
        root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(root);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var fs=File.Create(file))png.Save(fs);
    }
    static Entry Sample(string text,DateTime time){return new Entry{Raw=text,Text=text,Delivery="已输入",CreatedUtcTicks=time.ToUniversalTime().Ticks};}
    [STAThread] static int Main(string[] args){
        try{Run(args[0]);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static void Run(string output){
        new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var old=new List<Entry>{new Entry{When="01-01 09:00"},new Entry{When="12-31 20:15"}};
        Check(HistoryItems.DateLegacy(old,new DateTime(2026,1,2)) && HistoryItems.LocalDate(old[1]).Year==2025,"cross-year legacy migration");
        var now=DateTime.Today.AddHours(12);
        var entries=new List<Entry>{Sample("明天下午三点开会，记得带上设计稿",now),Sample("周末的读书会改在图书馆二楼，你有时间参加吗？",now.AddMinutes(-5)),
            Sample("1. 先确认原始文件\n2. 再核对导出尺寸",now.AddMinutes(-12)),Sample("可以把演示文档发给我吗？",now.AddDays(-1)),
            Sample("改写选区，把语气改得自然些",now.AddDays(-1).AddMinutes(-18))};
        entries[2].Raw="第一点先确认原始文件，第二点再核对导出尺寸";entries[4].WasSelectionEdit=true;
        for(int i=0;i<51;i++)entries.Add(Sample("归档样本 "+i,now.AddDays(-40).AddHours(-i)));
        Check(HistoryScope(entries,now),"history limits");
        var failed=entries[5];failed.NeedsPolish=true;
        var cfg=new Settings{Key="test-key",Appearance="浅色",Words="EchoNote\nInkstone\n千问 → Qwen\n野梅 ≈ 页眉｜文档排版",HistoryPolicy="永久"};
        var view=new LibraryView(entries,()=>cfg,()=>IntPtr.Zero,a=>a());
        string copied=null;Entry retry=null;
        view.RemoveEntry=e=>entries.Remove(e);view.ChangePolicy=v=>cfg.HistoryPolicy=v;
        var imported=Vocabulary.ImportTerms(new StringReader("echonote\n\"ACME, Inc.\"\n\"ACME, Inc.\""),cfg.Words);
        Check(imported.SequenceEqual(new[]{"ACME, Inc."}),"CSV quoting and duplicate handling");
        bool rejected=false;try{Vocabulary.ImportTerms(new StringReader("valid\nwrong,extra"),cfg.Words);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"malformed import rejected as a whole");
        view.CopyText=value=>copied=value;view.RetryEntry=e=>retry=e;
        view.SaveWords=value=>{cfg.Words=value;view.Refresh();};
        view.Part<TextBlock>("Status").Text="就绪 · 右 Alt";
        view.Show("历史记录");var rows=view.Part<StackPanel>("HistoryRows");
        entries[0].AudioId=Guid.NewGuid().ToString("N");entries[0].AudioSeconds=12;
        entries[0].Scene="Weixin · 即时聊天";entries[1].Scene="Codex · 通用写作";entries[2].Scene="文档 · 文档写作";
        view.ReadStartup=()=>false;
        view.ToggleAudio=e=>{view.Playing=view.Playing==e?null:e;view.Refresh();};view.Refresh();
        Render(view.Root,Path.Combine(output,"history.png"));
        view.Show("首页");
        view.Part<TextBlock>("Guide").Text="轻按右 Alt 开始，再按一次结束";
        Render(view.Root,Path.Combine(output,"standby.png"),1020,728);
        var draft=view.Part<TextBox>("Result");var draftButton=view.Part<Button>("ShowDraft");
        Check(draftButton.Visibility==Visibility.Collapsed,"no empty draft action");
        draft.Text=entries[0].Text;Click(draftButton);
        Check(view.Part<Border>("Draft").Visibility==Visibility.Visible && draftButton.Visibility==Visibility.Visible,"draft disclosure");
        view.Part<TextBlock>("Status").Text="正在听 · 再按右 Alt 结束";view.SetPhase(1);
        Check(view.Part<Border>("Draft").Visibility==Visibility.Collapsed && draft.Text==entries[0].Text,"recording hides but retains draft");
        var sampleBars=Enumerable.Range(0,69).Select(i=>(float)(3+Math.Sin(i*Math.PI/69)*(30+Math.Sin(i*.41)*12+Math.Cos(i*3.2)*15))).ToArray();
        for(int i=0;i<5;i++)view.Animate(9,sampleBars);
        Render(view.Root,Path.Combine(output,"recording.png"),1020,728);
        view.Part<TextBlock>("Status").Text="正在整理";view.SetPhase(2);view.Animate(.72,sampleBars);Render(view.Root,Path.Combine(output,"polish.png"),1020,728);
        Check(view.Part<TextBlock>("Duration").Text=="00:09" && view.Part<Image>("Orb").Source!=null &&
              view.Part<Button>("CancelWork").Visibility==Visibility.Visible,"live meter, timer and processing");
        view.SetPhase(3);
        Check(view.Part<Button>("CancelWork").Visibility!=Visibility.Visible,"commit cannot be cancelled");
        view.Part<TextBlock>("Status").Text="就绪 · 右 Alt";view.SetPhase(0);
        Click(view.Part<Button>("AllRecords"));Check(!view.OnHome,"all records");
        Console.WriteLine("PASS home, recent draft, timer, animation and cancel controls");
        Click(Children<Button>(rows).Single(b=>AutomationProperties.GetName(b)=="播放录音"));
        Check(view.Playing==entries[0],"playing");
        Click(Children<Button>(rows).Single(b=>AutomationProperties.GetName(b)=="停止回放"));
        Check(view.Playing==null,"stopped");
        view.SaveOptions=(theme,audio,learn,startup,clear)=>{cfg.Appearance=theme;cfg.SaveAudio=audio;cfg.Personalize=learn;view.SyncTheme();};
        cfg.Personalize=cfg.SaveAudio=true;Click(view.Part<Button>("GeneralNav"));
        Click(view.Part<Button>("ToggleTheme"));Check(view.Night,"quick dark mode");
        Click(view.Part<Button>("ToggleTheme"));Check(!view.Night,"quick light mode");
        Click(Children<Button>(view.Part<StackPanel>("ThemeButtons")).Single(b=>AutomationProperties.GetName(b)=="深色"));
        Check(cfg.Appearance=="深色","night applied");
        Render(view.Root,Path.Combine(output,"options.png"));
        view.Show("历史记录");Render(view.Root,Path.Combine(output,"night.png"),764,450);
        cfg.Appearance="浅色";view.SyncTheme();
        Click(Children<Button>(rows).First(b=>AutomationProperties.GetName(b)=="复制成稿"));
        Check(copied==entries[0].Text,"history copy");
        Click(Children<Button>(rows).First(b=>AutomationProperties.GetName(b)=="查看听写详情"));
        var actions=view.HistoryMenu(entries[0]).Items.OfType<MenuItem>().ToList();
        Check(actions.Select(a=>(string)a.Header).SequenceEqual(new[]{"查看详情","复制原始转写","删除这条记录"}),"history actions");
        var details=Children<TextBox>(rows).ToArray();
        Check(details.Length==2 && details.All(d=>d.IsReadOnly &&
            d.ContextMenu.Items.OfType<MenuItem>().Select(i=>(string)i.Header).SequenceEqual(new[]{"复制选中文字","加入词典"})),
            "read-only draft and transcript context menus");
        string existing=cfg.Words;
        var detail=details[0];int termAt=detail.Text.IndexOf("设计稿",StringComparison.Ordinal);
        Check(termAt>=0,"selection fixture");detail.Select(termAt,3);
        ((MenuItem)detail.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(copied=="设计稿" && cfg.Words==existing,"copy selection without changing dictionary");
        actions[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(copied==entries[0].Raw && cfg.Words==existing,"copy raw transcript without changing dictionary");
        Console.WriteLine("PASS history menu, read-only details, copy selection and raw text");
        Click(Children<Button>(rows).First(b=>Equals(b.Content,"重试整理")));Check(retry==failed,"retry chosen entry");
        Click(Children<Button>(rows).First(b=>Equals(b.Content,"显示更多记录")));
        Check(Children<Button>(rows).Count(b=>AutomationProperties.GetName(b)=="复制成稿")==entries.Count,"history pagination");
        view.Part<TextBox>("HistoryQuery").Text="原始文件";
        Check(Children<Button>(rows).Count(b=>AutomationProperties.GetName(b)=="复制成稿")==1,"history search");
        view.Part<TextBox>("HistoryQuery").Clear();
        Click(Children<Button>(view.Part<StackPanel>("HistoryFilters")).First(b=>Equals(b.Content,"选区改写")));
        Check(Children<Button>(rows).Count(b=>AutomationProperties.GetName(b)=="复制成稿")==1,"history category");
        Click(view.Part<Button>("WordsNav"));Render(view.Root,Path.Combine(output,"dictionary.png"));
        var words=view.Part<StackPanel>("WordRows");Check(Children<Button>(words).Count(b=>AutomationProperties.GetName(b)=="编辑词条")==4,"legacy terms and rules");
        view.Part<TextBox>("WordsQuery").Text="页眉";Check(Children<Button>(words).Count(b=>AutomationProperties.GetName(b)=="编辑词条")==1,"search displayed word");
        view.Part<TextBox>("WordsQuery").Clear();
        Check(view.Root.FindName("WordFilters")==null && Children<TextBlock>(words).Any(t=>t.Text=="Qwen") &&
            !Children<TextBlock>(words).Any(t=>t.Text.Contains("→") || t.Text.Contains("≈") || t.Text=="固定替换"),"word-only rows");
        string grouped="线路图\n线陆图 → 线路图\n线录图 ≈ 线路图｜设计\n独立词";
        Check(Vocabulary.Words(grouped).SequenceEqual(new[]{"线路图","独立词"}) &&
            !Vocabulary.ImportTerms(new StringReader("线路图"),grouped).Any(),"legacy duplicate and CSV");
        string renamed=Vocabulary.Save(grouped,"草图","线路图"),glossary;
        Check(Vocabulary.ContextHints("线录图",renamed,out glossary).Single()=="线录图 / 草图：设计" &&
            Vocabulary.Remove(renamed,"草图")=="独立词","rename and remove whole word including hints");
        Exception modalError=null;
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,(Action)delegate{
            var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="添加到词典");
            try{
                var input=Children<TextBox>(dialog).First();var save=Children<Button>(dialog).Single(b=>Equals(b.Content,"添加词汇"));
                input.Text="echonote";Click(save);Check(dialog.IsVisible && cfg.Words.Split('\n').Length==4,"case-insensitive duplicate");
                input.Text="DaVinci Resolve";Click(save);Check(!dialog.IsVisible,"save closes dialog");
            }catch(Exception ex){modalError=ex;dialog.Close();}
        });
        Click(view.Part<Button>("NewWord"));if(modalError!=null)throw modalError;
        Check(cfg.Words.StartsWith("DaVinci Resolve\n"),"new dictionary entry");
        view.Part<TextBlock>("Guide").Text="轻按右 Alt 开始说话，再按一次结束。";
        view.Part<TextBox>("Result").Text=entries[0].Text;Click(view.Part<Button>("HomeNav"));
        Render(view.Root,Path.Combine(output,"home.png"),764,450);
        Check(view.Root.FindName("CheckCloud")==null && view.Root.FindName("HideWindow")==null,"home actions removed");
        VerifyCloudSettings(cfg,view.Root.Resources,output);
        var temp=Path.Combine(output,"vault-"+Guid.NewGuid().ToString("N")+".dat");
        try{
            var archive=new[]{Sample(new string('测',2100000),now)};
            Vault.Write(temp,archive);var restore=Vault.Read<Entry[]>(temp,null);
            Check(restore!=null && restore[0].Text==archive[0].Text,"encrypted large archive round-trip");
        }finally{if(File.Exists(temp))File.Delete(temp);}
        Console.WriteLine("PASS library navigation, history retention, migration, full-text search, details, copy, pagination, retry routing, dictionary modal, provider separation and encrypted archive");
    }
    static void VerifyCloudSettings(Settings cfg,ResourceDictionary styles,string output){
        Settings probed=null,saved=null;int calls=0;CancellationToken lastToken=default(CancellationToken);
        var pending=new TaskCompletionSource<bool>();
        var prefs=new Preferences(cfg,styles,(value,token)=>{calls++;probed=value;lastToken=token;return pending.Task;},value=>saved=value);
        var form=(FrameworkElement)prefs.Window.Content;
        Func<string,TextBox> box=label=>Children<TextBox>(form).Single(c=>AutomationProperties.GetName(c)==label);
        var services=Children<ComboBox>(form).Single();
        var name=box("模型名称");var pass=Children<PasswordBox>(form).Single();
        var address=box("接口地址");var audio=box("语音模型");
        var check=Children<Button>(form).Single(b=>Equals(b.Content,"测试连接"));
        Action<string> preview=file=>{
            form.Measure(new Size(466,Double.PositiveInfinity));
            Render(form,Path.Combine(output,file+".png"),466,(int)Math.Ceiling(form.DesiredSize.Height));
        };
        Check(Equals(services.SelectedItem,"阿里云百炼") && services.Items.Count==8 && services.Items.Contains("OpenAI") &&
            services.Items.Contains("DeepSeek") && services.Items.Contains("智谱 AI") && !Children<RadioButton>(form).Any(),"single provider menu");
        preview("settings");
        Check(!address.IsVisible && pass.Padding.Left==4 && name.Padding.Left==4 &&
              Math.Abs(pass.ActualWidth-name.ActualWidth)<0.1 && pass.ActualHeight==name.ActualHeight,"aligned cloud fields");
        services.SelectedItem="DeepSeek";
        Check(pass.Password=="" && name.Text=="deepseek-flash","no credential borrowing");
        pass.Password="test-deep";name.Text="deepseek-v4-pro";
        services.SelectedItem="智谱 AI";
        Check(name.Text=="glm-4.7-flash" && pass.Password=="","switch model");
        services.SelectedItem="DeepSeek";
        Check(name.Text=="deepseek-v4-pro" && pass.Password=="test-deep","per-service drafts");
        services.SelectedItem="自定义 · OpenAI 兼容";
        Check(!pass.IsEnabled,"address required before entering a custom key");
        address.Text="https://example.com/v1";pass.Password="test-only";name.Text="example-chat";audio.Text="example-asr";
        preview("custom");
        address.Text="https://example.org/v1";
        Check(pass.Password=="","changing host clears only custom credential");
        services.SelectedItem="OpenAI";
        Check(pass.Password=="" && name.Text==Settings.DefaultOpenAIModel,"OpenAI available from standard dialog");
        services.SelectedItem="Groq";
        Check(name.Text=="openai/gpt-oss-20b","linked models");
        services.SelectedItem="阿里云百炼";
        Check(pass.Password=="test-key" && name.Text==cfg.Model,"restore original");
        Func<string,bool> has=value=>Children<TextBlock>(form).Any(t=>t.Text==value);
        Func<bool> closed=()=>prefs.Value==null && saved==null && cfg.Key=="test-key";
        pass.Password="";Click(check);Check(has("失败") && calls==0,"missing key without a request");
        pass.Password="new-test";name.Text="gpt-custom";Click(check);
        Check(calls==1 && !check.IsEnabled && !probed.UsesOpenAI && probed.Key=="new-test" && probed.EditingModel=="gpt-custom" && closed(),"tested unsaved explicit provider and model");
        name.Text="qwen-plus";Check(lastToken.IsCancellationRequested && check.IsEnabled,"edit cancels stale check");
        pending.SetResult(true);Application.Current.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,(Action)delegate{});
        Check(!has("成功") && !has("失败"),"stale result cleared");
        pending=new TaskCompletionSource<bool>();pending.SetException(new Exception("private server detail"));Click(check);
        Check(has("失败") && !has("private server detail") && closed(),"failure only");
        pending=new TaskCompletionSource<bool>();pending.SetResult(true);Click(check);
        Check(has("成功") && !has("失败") && probed.Model=="qwen-plus" && closed(),"success only");
        Exception dialogError=null;
        prefs.Window.ContentRendered+=(s,e)=>{
            try{
                services.IsDropDownOpen=true;
                var options=((Popup)services.Template.FindName("PART_Popup",services)).Child as FrameworkElement;
                options.Measure(new Size(services.ActualWidth,Double.PositiveInfinity));
                Render(options,Path.Combine(output,"provider-menu.png"),(int)services.ActualWidth,(int)Math.Ceiling(options.DesiredSize.Height));
                services.IsDropDownOpen=false;
                var choose=Children<Button>(form).Single(b=>AutomationProperties.GetName(b)=="选择模型");Click(choose);
                var popup=(Popup)typeof(Preferences).GetField("picker",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(prefs);
                var list=popup.Child;
                var items=Children<Button>(list).ToArray();
                Check(popup.IsOpen && items.Length>=12 && items.Any(i=>Equals(i.Tag,GlmDictation.Model)),"open preset menu");
                var panel=(FrameworkElement)list;panel.Measure(new Size(name.ActualWidth,Double.PositiveInfinity));
                Render(panel,Path.Combine(output,"model-menu.png"),(int)name.ActualWidth,(int)Math.Ceiling(panel.DesiredSize.Height));
                var search=Children<TextBox>(list).Single();
                search.Text="DEEPSEEK";
                Check(Children<Button>(list).Any(i=>Equals(i.Tag,"deepseek-v4-pro")) &&
                    !Children<Button>(list).Any(i=>Equals(i.Tag,"qwen-flash")),"filter without altering model");
                search.Text="qwen-f";Click(Children<Button>(list).Single(i=>Equals(i.Tag,"qwen-flash")));
                Check(!popup.IsOpen,"close after selecting");
                Check(name.Text=="qwen-flash" && !has("成功"),"model changed and previous check cleared");
                Click(Children<Button>(form).Single(b=>Equals(b.Content,"保存设置")));
            }catch(Exception ex){dialogError=ex;prefs.Window.Close();}
        };
        prefs.Window.ShowDialog();if(dialogError!=null)throw dialogError;
        Check(saved.Services==null || saved.Services.Count==0,"abandoned secrets not persisted");
        Check(saved==prefs.Value && saved.Key=="new-test" && saved.Model=="qwen-flash" && cfg.Key=="test-key","save commits selected draft");
        var old=cfg.WithCloud(true,"openai/custom","old-openai");
        var legacy=new Preferences(old,styles,(v,t)=>Task.FromResult(true),v=>{throw new Exception("unexpected save");});
        var content=(FrameworkElement)legacy.Window.Content;
        var selector=Children<ComboBox>(content).Single(c=>AutomationProperties.GetName(c)=="云端服务");
        var legacyKey=Children<PasswordBox>(content).Single(c=>AutomationProperties.GetName(c)=="API Key");
        var legacyModel=Children<TextBox>(content).Single(c=>AutomationProperties.GetName(c)=="模型名称");
        Check(Equals(selector.SelectedItem,"OpenAI") && legacyKey.Password=="old-openai","existing OpenAI configuration restored");
        legacyKey.Password="edited-openai";selector.SelectedItem="阿里云百炼";
        Check(legacyKey.Password=="test-key" && legacyModel.Text==cfg.Model,"provider-specific credentials");
        selector.SelectedItem="OpenAI";Check(legacyKey.Password=="edited-openai" && legacyModel.Text=="custom" && old.OpenAIKey=="old-openai","provider draft is isolated");
        legacy.Window.Close();
        var single=new Preferences(cfg,styles,(v,t)=>Task.FromResult(true),v=>saved=v);
        var view=(FrameworkElement)single.Window.Content;
        single.Window.ContentRendered+=delegate{
            try{
                Children<ComboBox>(view).Single().SelectedItem="DeepSeek";
                Children<PasswordBox>(view).Single().Password="text-demo";
                Children<TextBox>(view).Single(t=>AutomationProperties.GetName(t)=="模型名称").Text="my-model";
                Click(Children<Button>(view).Single(b=>Equals(b.Content,"保存设置")));
            }catch(Exception ex){dialogError=ex;single.Window.Close();}
        };
        single.Window.ShowDialog();if(dialogError!=null)throw dialogError;
        Check(saved==single.Value && saved.Key=="test-key" && saved.ActiveKey=="text-demo" &&
              saved.ServiceId=="DeepSeek" && saved.EditingModel=="my-model" && cfg.ServiceId=="Bailian","save provider and typed model");
        var reopened=new Preferences(saved,styles,(v,t)=>Task.FromResult(true),v=>{throw new Exception("unexpected save");});
        var opened=(FrameworkElement)reopened.Window.Content;
        Check(Equals(Children<ComboBox>(opened).Single().SelectedItem,"DeepSeek") &&
              Children<PasswordBox>(opened).Single().Password=="text-demo","restore selected service");
        reopened.Window.Close();
        cfg.PlayCues=false;cfg.PauseMedia=false;cfg.Style="会议要点";cfg.UseNearby=true;
        var daily=cfg.WithCloud(false,"bailian/gpt-custom","other");
        Check(!daily.UsesOpenAI && daily.Model=="gpt-custom" && daily.Key=="other" && daily.PlayCues && daily.PauseMedia &&
            !daily.UseNearby && daily.Style=="跟随当前应用","explicit service and daily options");
        bool invalid=false;try{cfg.WithCloud(false,"openai/custom","k");}catch(ArgumentException){invalid=true;}Check(invalid,"conflicting prefix rejected");
        Console.WriteLine("PASS provider selector, model menu, unsaved check, success/failure, stale cancellation, save, and OpenAI compatibility");
    }
    static bool HistoryScope(List<Entry> rows,DateTime now){
        return HistoryItems.Retained(rows,"最近 50 条",now).Count==50 && HistoryItems.Retained(rows,"7 天",now).Count==5 &&
            HistoryItems.Retained(rows,"30 天",now).Count==5 && HistoryItems.Retained(rows,"不保存",now).Count==0 &&
            HistoryItems.Retained(rows,"永久",now).Count==rows.Count;
    }
}
