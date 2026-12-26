using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bar=System.Windows.Shapes.Rectangle;

namespace Shuobei {
    internal sealed partial class LibraryView {
        internal bool Night{get{return isDark==true;}}
        Brush Ink{get{return (Brush)Root.Resources["Ink"];}}
        Brush Mid{get{return (Brush)Root.Resources["Mid"];}}
        Brush Soft{get{return (Brush)Root.Resources["Soft"];}}
        readonly Bar[] waveParts=new Bar[69];
        readonly Brush[] glow=new Brush[16];
        readonly BitmapSource[] orbit=new BitmapSource[72];
        BitmapSource glowMap,orbMap;
        double envelope;
        int mode;
        StackPanel playback;
        static StackPanel Badge(string icon,string caption){
            var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var m=Label(icon,14);m.FontFamily=new FontFamily("Segoe MDL2 Assets");m.Margin=new Thickness(0,0,8,0);
            panel.Children.Add(m);panel.Children.Add(Label(caption,13));return panel;
        }
        void BuildStudio(){
            var themes=Part<StackPanel>("ThemeButtons");
            var icons=new[]{"\uE706","\uE708","\uE7F4"};
            int index=0;
            foreach(string name in new[]{"浅色","深色","跟随系统"}){
                string choice=name;
                var option=Button(name,()=>Part<ComboBox>("Appearance").SelectedItem=choice);
                option.Tag=choice;option.Content=Badge(icons[index++],name);option.Padding=new Thickness(13,7,13,7);
                AutomationProperties.SetName(option,name);themes.Children.Add(option);
            }
            Part<Button>("ToggleTheme").Click+=delegate{
                LoadOptions();Part<ComboBox>("Appearance").SelectedItem=Night?"浅色":"深色";
            };
            SetupPrompt(true);
            Part<Button>("AllRecords").Click+=(s,e)=>Show("历史记录");
            Part<Button>("ShowDraft").Click+=(s,e)=>OpenDraft(Part<Border>("Draft").Visibility!=Visibility.Visible);
            Part<Button>("HideDraft").Click+=(s,e)=>OpenDraft(false);
            Part<TextBox>("Result").TextChanged+=delegate{UpdateDraftButton();};
            Root.SizeChanged+=delegate{
                double space=Math.Max(28,Math.Min(70,Root.ActualWidth*.066));
                Part<Grid>("Workspace").Margin=new Thickness(space,Root.ActualHeight<555?19:30,space,0);
                Part<Grid>("Hero").Height=Root.ActualHeight<555?131:166;
            };
            var wave=Part<Canvas>("Wave");
            for(int i=0;i<waveParts.Length;i++){
                double pos=Math.Abs(i-34)/34d;
                var bar=new Bar{Width=3.1,Height=3,RadiusX=1.55,RadiusY=1.55,Fill=Brushes.White,Opacity=Math.Min(1,3.7-pos*3.38),UseLayoutRounding=false,SnapsToDevicePixels=false};
                Canvas.SetLeft(bar,i*6.06);Canvas.SetTop(bar,32.5);
                wave.Children.Add(bar);waveParts[i]=bar;
            }
            UpdateDraftButton();
        }
        internal void SetupPrompt(bool configured){
            AutomationProperties.SetName(Part<Button>("StartDictation"),configured?"开始听写":"配置云端听写");
            Part<Button>("StartDictation").Content=Badge(configured?"\uE720":"\uE753",configured?"开始听写":"云端设置");
            Part<TextBlock>("IdleTitle").Text=configured?"准备好听写了":"连接听写服务";
        }
        void SelectTheme(){
            foreach(Button b in Part<StackPanel>("ThemeButtons").Children){
                bool on=Equals(b.Tag,Part<ComboBox>("Appearance").SelectedItem);
                b.Background=on?(Brush)Root.Resources["Chip"]:Brushes.Transparent;
                b.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;b.Foreground=on?Ink:Mid;
                b.BorderBrush=on?Line:Brushes.Transparent;
            }
        }
        internal void OpenDraft(bool open){
            Part<Border>("Draft").Visibility=open?Visibility.Visible:Visibility.Collapsed;
            Part<ScrollViewer>("HomeScroll").ScrollToTop();UpdateDraftButton();
        }
        void UpdateDraftButton(){
            var draft=Part<Button>("ShowDraft");
            draft.Content=Part<Border>("Draft").Visibility==Visibility.Visible?"收起全文":"最近全文";
            draft.Visibility=Part<TextBox>("Result").Text.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
        static BitmapSource LoadSheet(string name){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name+".png")){
                var map=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                map.Freeze();return map;
            }
        }
        static BitmapSource Frame(BitmapSource sheet,int frame,int columns,int w,int h){
            var tile=new CroppedBitmap(sheet,new Int32Rect(frame%columns*w,frame/columns*h,w,h));
            tile.Freeze();return tile;
        }
        internal void SetPhase(int current){
            mode=current;
            Part<Border>("Standby").Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            Part<Border>("Listening").Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
            Part<Border>("Polishing").Visibility=mode>=2?Visibility.Visible:Visibility.Collapsed;
            Part<Button>("CancelWork").Visibility=mode==2?Visibility.Visible:Visibility.Hidden;
            Part<TextBlock>("WorkTitle").Text=mode==3?"正在填入":"正在整理";
            Part<TextBlock>("WorkHelp").Text=mode==3?"请保持输入框焦点":"按 Esc 取消";
            if(mode==1){envelope=0;OpenDraft(false);}
            if(mode!=0)Part<ScrollViewer>("HomeScroll").ScrollToTop();
        }
        internal bool OnHome{get{return page=="首页";}}
        internal void Animate(double seconds,float[] samples){
            if(!OnHome || mode==0)return;
            if(mode>=2){
                int step=(int)(seconds*25)%142;if(step>=72)step=142-step;
                if(orbMap==null)orbMap=LoadSheet("orb");
                Part<Image>("Orb").Source=orbit[step]??(orbit[step]=Frame(orbMap,step,9,128,128));return;
            }
            Part<TextBlock>("Duration").Text=TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss");
            double peak=0;
            for(int i=0;i<69;i++){
                double h=Math.Min(66,Math.Max(3,samples[i]));peak=Math.Max(h,peak);
                var bar=waveParts[i];bar.Height=h;Canvas.SetTop(bar,34-h/2);
            }
            envelope+=(peak-envelope)*(peak>envelope?.56:.28);
            int tile=Math.Max(0,Math.Min(15,(int)Math.Round(envelope*.166)));
            if(glowMap==null)glowMap=LoadSheet("glow");
            if(glow[tile]==null){
                var b=new ImageBrush(Frame(glowMap,tile,2,648,125)){Stretch=Stretch.Fill};b.Freeze();glow[tile]=b;
            }
            Part<Border>("Listening").Background=glow[tile];
        }
        internal void ShowPlaybackProgress(double ratio){
            if(playback==null || Playing==null)return;
            int i=0;
            foreach(Bar bar in playback.Children)bar.Fill=i++<ratio*24?Ink:Muted;
        }
        static string AppLabel(Entry row){
            string scene=row.Scene??"";
            string name=scene.Split('·')[0].Trim();
            switch(name.ToLowerInvariant()){
                case "weixin":case "wechat":return "微信";
                case "olk":case "outlook":return "Outlook";
                case "winword":return "Word";
                case "code":return "VS Code";
                case "msedge":return "Edge";case "chrome":return "Chrome";case "notepad":return "记事本";
                case "随声输入":case "说呗":case "":return row.WasSelectionEdit==true?"选区改写":"听写";
                default:return name;
            }
        }
        Border SourceIcon(Entry row){
            string scene=WritingProfile.Scene(row.Scene),name=AppLabel(row);
            string mark=name=="微信"||scene=="即时聊天"?"M3,13 Q2,11.5 2,9.5 C2,5 5.6,1.5 10,1.5 C14.6,1.5 18,5 18,9.5 C18,14 14.6,17.5 10,17.5 Q8.5,17.5 7,17 L2,18 Z":
                scene=="AI 助手"||scene=="技术文本"||name=="VS Code"?"M4,2 H16 Q19,2 19,5 V15 Q19,18 16,18 H4 Q1,18 1,15 V5 Q1,2 4,2 M5,7 L8,10 5,13 M10,13 H14":
                scene=="电子邮件"?"M3,3 H17 Q19,3 19,5 V15 Q19,17 17,17 H3 Q1,17 1,15 V5 Q1,3 3,3 M1,5 L10,11 19,5":
                "M5,1 H12 L17,6 V17 Q17,19 15,19 H5 Q3,19 3,17 V3 Q3,1 5,1 M12,1 V6 H17 M7,10 H13 M7,14 H13";
            var path=new System.Windows.Shapes.Path{Data=Geometry.Parse(mark),Stroke=Mid,StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,Width=20,Height=20,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            return new Border{CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),BorderBrush=Line,Background=Soft,Width=38,Height=38,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Child=path};
        }
        Button PlayButton(Entry row){
            bool active=Playing==row;
            var button=Button("",()=>{if(ToggleAudio!=null)ToggleAudio(row);});
            button.BorderThickness=new Thickness(0);button.Padding=new Thickness(0);button.Margin=new Thickness(0,0,9,0);
            var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var icon=Label(active?"■":"▶",10,Mid);icon.Width=17;panel.Children.Add(icon);
            var bars=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            if(active)playback=bars;
            for(int i=0;i<24;i++){
                double h=3+Math.Sin(i*Math.PI/24)*(4+Math.Cos(i*2.38+row.AudioSeconds)*4);
                bars.Children.Add(new Bar{Width=1,Height=h,Margin=new Thickness(0,0,1,0),Fill=Muted});
            }
            panel.Children.Add(bars);
            var time=Label(TimeSpan.FromSeconds(row.AudioSeconds).ToString(@"mm\:ss"),12,Mid);
            time.Margin=new Thickness(8,0,0,0);panel.Children.Add(time);
            button.Content=new Border{Background=active?Active:Soft,Padding=new Thickness(12,0,12,0),CornerRadius=new CornerRadius(17),Height=33,Child=panel};
            button.ToolTip=active?"停止回放":"播放录音";AutomationProperties.SetName(button,(string)button.ToolTip);
            return button;
        }
        void DrawRecent(){
            var panel=Part<StackPanel>("RecentRows");panel.Children.Clear();
            if(entries.Count==0)Empty(panel,settings().KeepHistory?"还没有听写记录":"已关闭历史记录，可从最近全文取回文字");
            foreach(var row in entries.Take(3))AddTranscript(panel,row,true);
        }
        internal ContextMenu HistoryMenu(Entry row){
            var menu=new ContextMenu();
            Menu(menu,"查看详情",()=>{expanded=row;Refresh();});
            Menu(menu,"复制原始转写",()=>CopyText(row.Raw));
            Menu(menu,"删除这条记录",()=>manage(()=>RemoveEntry(row)));
            return menu;
        }
        void AddTranscript(StackPanel panel,Entry row,bool recent){
            bool available=!String.IsNullOrEmpty(row.AudioId);
            var grid=Row(panel);grid.MinHeight=85;
            Columns(grid,53,available?215:75);Place(grid,SourceIcon(row),0);
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            string line=(row.Text??row.Raw??"").Trim();
            var body=Label(System.Text.RegularExpressions.Regex.Replace(line,@"[\r\n]+","  "),15);
            body.TextWrapping=TextWrapping.NoWrap;body.TextTrimming=TextTrimming.CharacterEllipsis;
            text.Children.Add(body);
            var stamp=HistoryItems.LocalDate(row);
            string when=stamp==DateTime.MinValue?"":stamp.ToString(recent && stamp.Date!=DateTime.Today?"MM-dd  HH:mm":"HH:mm");
            var meta=Label(AppLabel(row)+(when.Length==0?"":"   ·   "+when)+(row.NeedsPolish?"   ·   待整理":""),12,Muted);
            meta.Margin=new Thickness(0,5,0,0);text.Children.Add(meta);
            Action expand=()=>{if(recent)ShowEntry(row);else{expanded=expanded==row?null:row;Refresh();}};
            var open=Button("",expand);open.Content=text;open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            open.HorizontalAlignment=HorizontalAlignment.Stretch;open.Padding=new Thickness(0,8,4,8);
            open.ToolTip="查看原始转写与写入状态";AutomationProperties.SetName(open,"查看听写详情");Place(grid,open,1);
            var tools=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            if(available)tools.Children.Add(PlayButton(row));
            tools.Children.Add(Icon("\uE8C8","复制成稿",()=>CopyText(row.Text??row.Raw)));
            if(recent)tools.Children.Add(Icon("\uE70D","展开记录",expand));
            else{
                Button more=null;more=Icon("\uE712","更多操作",()=>{
                    var m=HistoryMenu(row);
                    m.PlacementTarget=more;m.Placement=PlacementMode.Bottom;m.IsOpen=true;});tools.Children.Add(more);
            }
            Place(grid,tools,2);
        }
    }
}
