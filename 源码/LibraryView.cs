using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Shuobei {
    internal sealed partial class LibraryView {
        internal readonly UserControl Root;
        readonly List<Entry> entries;
        readonly Func<Settings> settings;
        readonly Func<IntPtr> owner;
        readonly Action<Action> manage;
        internal Action<string> CopyText,SaveWords,ChangePolicy;
        internal Action<Entry> RemoveEntry,RetryEntry;
        string page,historyFilter="全部";
        Entry expanded;
        int historyLimit=40,wordLimit=50;
        bool rendering;
        internal Action<Entry> ToggleAudio;
        internal Entry Playing;
        internal Action<string,bool,bool,bool,bool> SaveOptions;
        internal Func<bool> ReadStartup;
        bool loading;
        bool? isDark;
        internal static void TitleBar(IntPtr hwnd,bool dark){
            if(hwnd==IntPtr.Zero)return;
            int on=dark?1:0;
            try{DwmSetWindowAttribute(hwnd,20,ref on,4);}catch(EntryPointNotFoundException){}
        }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int bytes);
        internal static void ThemeDialog(Window dialog,ResourceDictionary resources){
            dialog.SourceInitialized+=delegate{
                TitleBar(new WindowInteropHelper(dialog).Handle,((SolidColorBrush)resources["Paper"]).Color.R<128);
            };
        }

        Brush Muted{get{return (Brush)Root.Resources["Muted"];}}
        Brush Line{get{return (Brush)Root.Resources["Line"];}}
        Brush Active{get{return (Brush)Root.Resources["Active"];}}
        Brush Hover{get{return (Brush)Root.Resources["Hover"];}}
        Brush Paper{get{return (Brush)Root.Resources["Paper"];}}
        internal void SyncTheme(){
            string choice=settings().Appearance;
            bool dark=choice=="深色";
            if(choice!="浅色" && !dark){
                try{dark=Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}catch{}
            }
            if(isDark==dark)return;
            isDark=dark;
            Action<string,string,string> set=(name,light,night)=>Root.Resources[name]=BrushOf(dark?night:light);
            set("CanvasBrush","#FFFFFF","#19191C");set("Ink","#19191D","#F3F3F5");
            set("Paper","#FFFFFF","#19191C");set("Line","#EBEBEE","#313135");
            set("Active","#ECECEF","#414145");set("Hover","#F4F4F6","#2B2B30");
            set("Muted","#72727D","#A5A5B1");set("Accent","#242429","#EAEAF1");
            set("SwitchOff","#D0D0D5","#46464F");set("Soft","#F6F6F7","#242428");
            set("Mid","#54545D","#C2C2CA");set("Edge","#E2E2E5","#3B3B41");
            set("Chip","#FFFFFF","#414145");
            Part<System.Windows.Shapes.Path>("ThemeMark").Data=Geometry.Parse(dark?
                "M14,10 A4,4 0 1 0 6,10 A4,4 0 1 0 14,10 M10,1 V3 M10,17 V19 M1,10 H3 M17,10 H19 M3.5,3.5 L5,5 M15,15 L16.5,16.5 M16.5,3.5 L15,5 M5,15 L3.5,16.5":
                "M16.8,12 A7.5,7.5 0 1 1 8,3 A6.4,6.4 0 0 0 16.8,12 Z");
            string label=dark?"切换为浅色":"切换为深色";
            Part<Button>("ToggleTheme").ToolTip=label;AutomationProperties.SetName(Part<Button>("ToggleTheme"),label);
            if(page!=null){TitleBar(owner(),dark);Show(page);}
        }
        internal void AddWord(){manage(()=>EditWord(""));}
        void LoadOptions(){
            var s=settings();loading=true;
            try{
                Part<ComboBox>("Appearance").SelectedItem=s.Appearance=="深色"||s.Appearance=="浅色"?s.Appearance:"跟随系统";
                Part<CheckBox>("AtLogin").IsChecked=ReadStartup!=null && ReadStartup();
                Part<CheckBox>("Learn").IsChecked=s.Personalize;
                Part<CheckBox>("Archive").IsChecked=s.SaveAudio;
                Part<CheckBox>("Archive").IsEnabled=s.KeepHistory;
                Part<TextBlock>("ArchiveNote").Text=s.KeepHistory?"新录音在本机加密，随历史记录一同删除。关闭后保留已有录音。":"当前不保存历史。请先在历史记录页选择保留期限。";
                RefreshCounts();SelectTheme();
            }finally{loading=false;}
        }
        internal void RefreshCounts(){
            var p=settings().Profiles;
            Part<TextBlock>("Learned").TextWrapping=TextWrapping.Wrap;
            Part<TextBlock>("Learned").Text=p==null||p.Count==0?"暂无学习记录":String.Join("   ",p.Where(kv=>kv.Value!=null).Select(kv=>kv.Key+" "+kv.Value.Samples+" 次"));
            Part<DockPanel>("LearningCounts").Visibility=p!=null && p.Count>0?Visibility.Visible:Visibility.Collapsed;
        }
        void UpdateOptions(bool clear){
            if(loading||SaveOptions==null)return;
            try{
                manage(()=>{
                    if(clear&&!Confirm("清除学习记录","清除所有场景的偏好统计？词典和听写历史会保留。"))return;
                    SaveOptions((string)Part<ComboBox>("Appearance").SelectedItem,Part<CheckBox>("Archive").IsChecked==true,
                        Part<CheckBox>("Learn").IsChecked==true,Part<CheckBox>("AtLogin").IsChecked==true,clear);
                });
            }finally{LoadOptions();}
        }
        static Brush BrushOf(string color){var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(color);brush.Freeze();return brush;}
        internal LibraryView(List<Entry> records,Func<Settings> cfg,Func<IntPtr> ownerHandle,Action<Action> modal){
            entries=records;settings=cfg;owner=ownerHandle;manage=modal;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("main-view.xaml"))Root=(UserControl)XamlReader.Load(s);
            SyncTheme();BuildStudio();
            Part<Button>("GeneralNav").Click+=(s,e)=>Show("偏好设置");
            Part<ComboBox>("Appearance").ItemsSource=new[]{"跟随系统","浅色","深色"};
            Part<ComboBox>("Appearance").SelectionChanged+=(s,e)=>UpdateOptions(false);
            foreach(var id in new[]{"AtLogin","Archive","Learn"})Part<CheckBox>(id).Click+=(s,e)=>UpdateOptions(false);
            Part<Button>("Forget").Click+=(s,e)=>UpdateOptions(true);
            Part<Button>("HomeNav").Click+=(s,e)=>{Show("首页");Part<ScrollViewer>("HomeScroll").ScrollToTop();};
            Part<Button>("HistoryNav").Click+=(s,e)=>Show("历史记录");
            Part<Button>("WordsNav").Click+=(s,e)=>Show("词典");
            Part<Button>("NewWord").Click+=(s,e)=>manage(()=>EditWord(""));
            Part<Button>("ImportWords").Click+=(s,e)=>manage(ImportWords);
            Part<Button>("Retention").Click+=(s,e)=>{
                var menu=new ContextMenu();foreach(var p in HistoryItems.Policies){
                    string chosen=p;var item=new MenuItem{Header=p,IsCheckable=true,IsChecked=p==HistoryItems.Policy(settings())};
                    item.Click+=(o,a)=>manage(()=>ChangePolicy(chosen));menu.Items.Add(item);}
                menu.PlacementTarget=(Button)s;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
            };
            BuildFilters("HistoryFilters",new[]{"全部","听写","选区改写"},v=>{historyFilter=v;historyLimit=40;Part<ScrollViewer>("HistoryScroll").ScrollToTop();Refresh();});
            Part<TextBox>("HistoryQuery").TextChanged+=(s,e)=>{historyLimit=40;Part<ScrollViewer>("HistoryScroll").ScrollToTop();Refresh();};
            Part<TextBox>("WordsQuery").TextChanged+=(s,e)=>{wordLimit=50;Part<ScrollViewer>("WordsScroll").ScrollToTop();Refresh();};
        }
        internal T Part<T>(string n) where T:FrameworkElement{return (T)Root.FindName(n);}
        void BuildFilters(string name,string[] labels,Action<string> choose){
            var bar=Part<StackPanel>(name);
            foreach(var label in labels){string v=label;var b=Button(v,()=>choose(v));b.FontSize=12;b.Padding=new Thickness(9,3,9,3);bar.Children.Add(b);}
        }
        internal void Show(string name){
            page=name;Part<TextBlock>("Title").Text=name=="首页"?"听写":name;
            Part<StackPanel>("Keys").Visibility=name=="首页"?Visibility.Visible:Visibility.Collapsed;
            Part<StackPanel>("HistoryActions").Visibility=page=="历史记录"?Visibility.Visible:Visibility.Collapsed;
            if(page=="偏好设置")LoadOptions();
            string[] labels={"首页","历史记录","词典","偏好设置"},keys={"Home","History","Words","General"};
            for(int i=0;i<labels.Length;i++){
                bool active=labels[i]==page;var nav=Part<Button>(keys[i]+"Nav");
                nav.Foreground=active?Ink:Mid;nav.BorderBrush=active?Ink:Brushes.Transparent;nav.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                Part<Grid>(keys[i]+"Page").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            }
            Part<Button>("ImportWords").Visibility=Part<Button>("NewWord").Visibility=page=="词典"?Visibility.Visible:Visibility.Collapsed;
            Refresh();
        }
        internal bool ShowEntry(Entry record){
            int position=entries.IndexOf(record);if(position<0)return false;
            expanded=record;historyFilter="全部";Part<TextBox>("HistoryQuery").Clear();
            historyLimit=Math.Max(40,position+1);Show("历史记录");
            var list=Part<StackPanel>("HistoryRows");var item=list.Children.OfType<Border>().FirstOrDefault(b=>b.Tag==record);
            if(item!=null)item.Dispatcher.BeginInvoke((Action)(()=>item.BringIntoView()));
            return true;
        }
        internal void Refresh(){
            if(rendering)return;rendering=true;
            try{
                if(page=="历史记录"){SelectFilter("HistoryFilters",historyFilter);DrawHistory();}
                if(page=="词典")DrawWords();
                if(page=="首页")DrawRecent();
            }finally{rendering=false;}
        }
        void SelectFilter(string name,string current){
            foreach(Button b in Part<StackPanel>(name).Children){bool active=(string)b.Content==current;b.Background=active?Active:Brushes.Transparent;b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;}
        }
        static Button Button(string label,Action click){
            var b=new Button{Content=label,VerticalAlignment=VerticalAlignment.Center};
            b.Click+=(s,e)=>{e.Handled=true;click();};return b;
        }
        static TextBlock Label(string value,double size,Brush ink=null){
            var t=new TextBlock{Text=value,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            if(ink!=null)t.Foreground=ink;return t;
        }
        static Button Icon(string glyph,string label,Action click){
            var b=Button(glyph,click);b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=14;b.Padding=new Thickness(7);
            b.ToolTip=label;AutomationProperties.SetName(b,label);return b;
        }
        void Group(StackPanel panel,string title){
            var t=Label(title,12,Muted);t.Margin=new Thickness(1,13,0,7);panel.Children.Add(t);
        }
        void Empty(StackPanel panel,string text){
            var t=Label(text,14,Muted);t.HorizontalAlignment=HorizontalAlignment.Center;t.Margin=new Thickness(4,38,4,12);panel.Children.Add(t);
        }
        static bool Matches(string query,params string[] values){
            return query.Length==0 || values.Any(v=>v!=null && v.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0);
        }
        static string GroupDate(DateTime stamp){
            if(stamp==DateTime.MinValue)return "较早记录";
            if(stamp.Date==DateTime.Today)return "今天";
            if(stamp.Date==DateTime.Today.AddDays(-1))return "昨天";
            return stamp.ToString(stamp.Year==DateTime.Today.Year?"M 月 d 日":"yyyy 年 M 月 d 日");
        }
        Grid Row(StackPanel panel){
            var g=new Grid{MinHeight=51,Background=Brushes.Transparent,Margin=new Thickness(0)};
            g.MouseEnter+=(s,e)=>g.Background=Hover;g.MouseLeave+=(s,e)=>g.Background=Brushes.Transparent;
            var border=new Border{BorderBrush=Line,Background=Paper,BorderThickness=new Thickness(0,0,0,1),Child=g};
            panel.Children.Add(border);return g;
        }
        static void Columns(Grid g,double first,double last){
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(first)});
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(last)});
        }
        static void Place(Grid g,UIElement control,int column){Grid.SetColumn(control,column);g.Children.Add(control);}
        void DrawHistory(){
            string policy=HistoryItems.Policy(settings());
            Part<Button>("Retention").Content=Badge("\uE7B8",policy+"    ⌄");
            var panel=Part<StackPanel>("HistoryRows");panel.Children.Clear();
            string q=Part<TextBox>("HistoryQuery").Text.Trim();int count=0;string group=null;
            foreach(var row in entries){
                if(historyFilter!="全部" && (historyFilter=="选区改写")!=(row.WasSelectionEdit??Editor.IsEdit(row.Raw??"")))continue;
                if(!Matches(q,row.Text,row.Raw,row.Scene,AppLabel(row)))continue;
                if(++count>historyLimit)break;
                DateTime stamp=HistoryItems.LocalDate(row);string day=GroupDate(stamp);
                if(day!=group){Group(panel,day);group=day;}
                AddTranscript(panel,row,false);
                if(row.NeedsPolish && !(row.WasSelectionEdit??Editor.IsEdit(row.Raw??"")))panel.Children.Add(Button("重试整理",()=>RetryEntry(row)));
                if(expanded==row){
                    var detail=new StackPanel();detail.Children.Add(Label("成稿",12,Muted));detail.Children.Add(Selectable(row.Text));
                    detail.Children.Add(Label("原始转写",12,Muted));detail.Children.Add(Selectable(row.Raw));
                    detail.Children.Add(Label(String.Join("   ",new[]{row.Delivery,row.Timing}.Where(v=>!String.IsNullOrWhiteSpace(v))),12,Muted));
                    panel.Children.Add(new Border{Tag=row,Child=detail,Background=Hover,Padding=new Thickness(16,12,16,14),CornerRadius=new CornerRadius(6)});
                }
            }
            if(count==0)Empty(panel,q.Length>0?"没有找到匹配的记录":policy=="不保存"?"历史记录已关闭":"这里还没有听写记录");
            if(count>historyLimit)panel.Children.Add(Button("显示更多记录",()=>{historyLimit+=40;Refresh();}));
        }
        static void Menu(ContextMenu menu,string label,Action action){var item=new MenuItem{Header=label};item.Click+=(s,e)=>action();menu.Items.Add(item);}
        TextBox Selectable(string text){var field=new TextBox{Text=text??"",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(0,5,0,10),IsTabStop=true};
            var menu=new ContextMenu();Menu(menu,"复制选中文字",()=>CopyText(field.SelectedText));
            Menu(menu,"加入词典",()=>manage(()=>EditWord(field.SelectedText.Trim())));
            menu.Opened+=(s,e)=>{string value=field.SelectedText.Trim();
                ((MenuItem)menu.Items[0]).IsEnabled=value.Length>0;
                ((MenuItem)menu.Items[1]).IsEnabled=value.Length>0 && value.Length<=100 && value.IndexOfAny(new[]{'\r','\n','→','≈','｜','|'})<0 && !value.Contains("->");
            };
            field.ContextMenu=menu;return field;
        }
        void DrawWords(){
            var panel=Part<StackPanel>("WordRows");panel.Children.Clear();
            string query=Part<TextBox>("WordsQuery").Text.Trim();
            var words=Vocabulary.Words(settings().Words).Where(word=>Matches(query,word)).ToList();
            foreach(string word in words.Take(wordLimit)){
                string entry=word;var grid=Row(panel);grid.MinHeight=62;Columns(grid,9,72);
                Place(grid,Label(entry,14),1);var actions=new StackPanel{Orientation=Orientation.Horizontal};
                actions.Children.Add(Icon("\uE70F","编辑词条",()=>manage(()=>EditWord(entry,previous:entry))));
                actions.Children.Add(Icon("\uE74D","删除词条",()=>manage(()=>{
                    if(Confirm("删除词条","删除「"+entry+"」？"))SaveWords(Vocabulary.Remove(settings().Words,entry));
                })));Place(grid,actions,2);
            }
            if(words.Count==0)Empty(panel,query.Length>0?"没有找到匹配的词语":"这里还没有词语");
            if(words.Count>wordLimit)panel.Children.Add(Button("显示更多词条",()=>{wordLimit+=50;Refresh();}));
        }
        internal bool Confirm(string title,string question){
            return System.Windows.Forms.MessageBox.Show(System.Windows.Forms.Control.FromHandle(owner()),question,title,
                System.Windows.Forms.MessageBoxButtons.OKCancel,System.Windows.Forms.MessageBoxIcon.Question,System.Windows.Forms.MessageBoxDefaultButton.Button2)==System.Windows.Forms.DialogResult.OK;
        }
        void ImportWords(){
            using(var picker=new System.Windows.Forms.OpenFileDialog{Filter="单列 CSV 文件 (*.csv)|*.csv",Title="导入词条"}){
                if(picker.ShowDialog(System.Windows.Forms.Control.FromHandle(owner()))!=System.Windows.Forms.DialogResult.OK)return;
                if(new FileInfo(picker.FileName).Length>5L*1024*1024)throw new InvalidDataException("请选择小于等于 5 MB 的 CSV 文件。");
                var existing=settings().Words;List<string> added;
                using(var reader=new StreamReader(picker.FileName,new System.Text.UTF8Encoding(false,true),true))added=Vocabulary.ImportTerms(reader,existing);
                if(added.Count==0){System.Windows.Forms.MessageBox.Show(System.Windows.Forms.Control.FromHandle(owner()),"没有可添加的新词。","导入词典");return;}
                var preview=String.Join("、",added.Take(4));
                if(!Confirm("导入词典","添加 "+added.Count+" 个新词？\n\n"+preview+(added.Count>4?"……":"")))return;
                var merged=String.Join("\n",added.Concat(Vocabulary.Lines(existing)));
                SaveWords(merged);Part<TextBox>("WordsQuery").Clear();Part<ScrollViewer>("WordsScroll").ScrollToTop();Refresh();
            }
        }
        void EditWord(string seed,string previous=null){
            var window=new Window{Title=previous==null?"添加到词典":"编辑词条",Width=436,SizeToContent=SizeToContent.Height,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=Paper,Foreground=(Brush)Root.Resources["Ink"],
                FontFamily=Root.FontFamily,FontSize=14};new WindowInteropHelper(window).Owner=owner();
            window.Resources.MergedDictionaries.Add(Root.Resources);ThemeDialog(window,Root.Resources);
            var form=new StackPanel{Margin=new Thickness(25,20,25,22)};window.Content=form;
            var title=Label(window.Title,23);title.FontWeight=FontWeights.SemiBold;form.Children.Add(title);
            var label=Label("词语",13);label.Margin=new Thickness(0,14,0,5);form.Children.Add(label);
            var word=new TextBox{Text=seed};AutomationProperties.SetName(word,"词语");form.Children.Add(word);
            var error=Label("",12,Brushes.Firebrick);form.Children.Add(error);
            var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
            var cancel=Button("取消",()=>window.Close());cancel.IsCancel=true;footer.Children.Add(cancel);
            var save=Button(previous==null?"添加词汇":"保存",()=>{
                try{
                    string words=Vocabulary.Save(settings().Words,word.Text,previous);
                    SaveWords(words);window.DialogResult=true;
                }catch(Exception ex){error.Text=ex.Message;}
            });
            save.Style=(Style)Root.FindResource("Primary");save.Margin=new Thickness(7,0,0,0);save.IsDefault=true;footer.Children.Add(save);form.Children.Add(footer);
            window.ContentRendered+=(s,e)=>{word.Focus();word.SelectAll();};window.ShowDialog();
        }
    }
}
