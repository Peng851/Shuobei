using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Shuobei {
    internal sealed class Preferences {
        internal readonly Window Window;
        internal Settings Value;
        readonly Settings original,draft;
        readonly ResourceDictionary styles;
        readonly Func<Settings,CancellationToken,Task> checkCloud;
        readonly Action<Settings> persist;
        readonly ComboBox service=new ComboBox();
        readonly PasswordBox key=new PasswordBox();
        readonly TextBox model=new TextBox();
        readonly TextBox address=new TextBox{Tag="https://…/v1",Height=38,Padding=new Thickness(4,0,4,0)};
        readonly TextBox customSpeech=new TextBox{Tag="输入服务商提供的语音模型 ID",Height=38,Padding=new Thickness(4,0,4,0)};
        readonly TextBlock mode=new TextBlock(),keyHint=new TextBlock(),modelHint=new TextBlock();
        readonly StackPanel endpointFields=new StackPanel(),speechFields=new StackPanel();
        readonly Button check=new Button{Content="测试连接",MinWidth=90,ToolTip="使用 Windows 合成样音测试当前服务，可能产生 API 费用"};
        readonly TextBlock status=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        readonly Button choose=new Button{Content="▾",Width=32,Height=26,Padding=new Thickness(0),Margin=new Thickness(0,0,4,0),
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right,ToolTip="选择模型"};
        readonly Popup picker=new Popup{StaysOpen=false,AllowsTransparency=true,Placement=PlacementMode.Bottom};
        readonly TextBox search=new TextBox{Tag="搜索模型",Height=34,Padding=new Thickness(4,0,4,0)};
        readonly StackPanel results=new StackPanel();
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=218};
        CancellationTokenSource checking;
        bool loading;

        Brush Color(string name){return (Brush)styles[name];}
        static void Name(DependencyObject el,string name){AutomationProperties.SetName(el,name);}
        internal Preferences(Settings cfg,ResourceDictionary styles,Func<Settings,CancellationToken,Task> checkCloud,Action<Settings> persist,bool openAISettings=false){
            this.styles=styles;original=cfg;draft=cfg.ForDailyUse();this.checkCloud=checkCloud;this.persist=persist;
            if(openAISettings)draft.Provider="OpenAI";
            Window=new Window{Title="云端设置",Width=482,MaxWidth=SystemParameters.WorkArea.Width,MaxHeight=SystemParameters.WorkArea.Height,
                SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Color("Paper"),Foreground=Color("Ink"),FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),FontSize=14,UseLayoutRounding=true};
            Window.Resources.MergedDictionaries.Add(styles);LibraryView.ThemeDialog(Window,styles);
            var root=new DockPanel{Background=Color("Paper")};Window.Content=root;
            var actions=new DockPanel{Margin=new Thickness(24,15,24,18)};
            var footer=new Border{BorderBrush=Color("Line"),BorderThickness=new Thickness(0,1,0,0),Child=actions};
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            var right=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(right,Dock.Right);
            var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(0,0,8,0)};
            var save=new Button{Content="保存设置",Style=(Style)styles["Primary"],IsDefault=true,MinWidth=92};
            save.Click+=(s,e)=>Save();right.Children.Add(cancel);right.Children.Add(save);actions.Children.Add(right);
            check.Style=(Style)styles["Outline"];DockPanel.SetDock(check,Dock.Left);check.Click+=async(s,e)=>await Check();actions.Children.Add(check);
            status.Margin=new Thickness(10,0,8,0);actions.Children.Add(status);
            var fields=new StackPanel{Margin=new Thickness(24,3,24,22)};
            root.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=fields});
            service.Style=(Style)styles["CloudService"];Name(service,"云端服务");
            foreach(var item in CloudService.All)service.Items.Add(item.Label);
            service.SelectedItem=CloudService.Get(draft.ServiceId).Label;
            fields.Children.Add(Header("云端服务",service,mode));fields.Children.Add(service);
            Name(address,"接口地址");address.Text=draft.CustomBaseUrl??"";
            endpointFields.Children.Add(Header("接口地址",address,new TextBlock{Text="Base URL · HTTPS"}));
            endpointFields.Children.Add(address);fields.Children.Add(endpointFields);
            key.Style=(Style)styles["CloudField"];Name(key,"API Key");
            fields.Children.Add(Header("API Key",key));
            var keyRow=new Grid();keyRow.Children.Add(key);Hint(keyRow,keyHint);
            fields.Children.Add(keyRow);
            Name(customSpeech,"语音模型");
            speechFields.Children.Add(Header("语音模型",customSpeech,new TextBlock{Text="/audio/transcriptions"}));
            speechFields.Children.Add(customSpeech);fields.Children.Add(speechFields);
            fields.Children.Add(Header("整理模型",model,new TextBlock{Text="可选择或手动输入"}));
            model.Style=(Style)styles["CloudField"];model.Padding=new Thickness(4,0,36,0);Name(model,"模型名称");Name(choose,"选择模型");
            var modelRow=new Grid();modelRow.Children.Add(model);Hint(modelRow,modelHint);modelHint.Text="输入模型 ID";
            modelRow.Children.Add(choose);fields.Children.Add(modelRow);
            InitPicker();
            LoadFields();
            service.SelectionChanged+=delegate{
                var item=service.SelectedItem as string;
                if(item==null)return;
                Capture();draft.Provider=CloudService.All.Single(v=>v.Label==item).Id;LoadFields();
            };
            address.TextChanged+=delegate{
                if(loading)return;
                // Never attach a key entered for another custom host.
                draft.CustomBaseUrl=address.Text;key.Clear();draft.SetKey("Custom","");KeyState();ResetCheck();
            };
            key.PasswordChanged+=delegate{KeyState();if(!loading)ResetCheck();};
            model.TextChanged+=delegate{modelHint.Visibility=model.Text.Length==0?Visibility.Visible:Visibility.Collapsed;if(!loading)ResetCheck();};
            customSpeech.TextChanged+=delegate{if(!loading)ResetCheck();};
            Window.Closed+=delegate{picker.IsOpen=false;ResetCheck();};
            if(openAISettings)Window.ContentRendered+=delegate{key.Focus();};
        }
        DockPanel Header(string title,Control target,TextBlock note=null){
            var panel=new DockPanel{Margin=new Thickness(0,15,0,6)};
            var label=new Label{Content=title,Target=target,Padding=new Thickness(0),FontWeight=FontWeights.SemiBold};
            panel.Children.Add(label);
            if(note!=null){
                note.HorizontalAlignment=HorizontalAlignment.Right;note.VerticalAlignment=VerticalAlignment.Center;
                note.Foreground=Color("Muted");note.FontSize=12;panel.Children.Add(note);
            }
            return panel;
        }
        void Hint(Grid row,TextBlock hint){
            hint.Margin=new Thickness(10,0,0,0);hint.Foreground=Color("Muted");hint.IsHitTestVisible=false;
            hint.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(hint);
        }
        void KeyState(){
            bool ok=true;
            if(draft.ServiceId=="Custom"){
                try{CloudService.NormalizeBase(address.Text);}
                catch(ArgumentException){ok=false;}
            }
            key.IsEnabled=ok;keyHint.Text=!ok?"请先填写有效的接口地址":draft.ServiceId=="Bailian"?"输入百炼北京地域的 API Key":"输入 API Key";
            keyHint.Visibility=key.Password.Length==0?Visibility.Visible:Visibility.Collapsed;
        }
        void Capture(){
            draft.SetKey(draft.ServiceId,key.Password);
            draft.SetModel(draft.ServiceId,false,model.Text);
            if(draft.ServiceId=="Custom")draft.SetModel("Custom",true,customSpeech.Text);
        }
        void LoadFields(){
            loading=true;
            try{
                picker.IsOpen=false;ResetCheck();
                bool custom=draft.ServiceId=="Custom";
                endpointFields.Visibility=speechFields.Visibility=custom?Visibility.Visible:Visibility.Collapsed;
                mode.Text=draft.LiveSpeech?"实时识别":"停录后识别";
                service.ToolTip=CloudService.Get(draft.ServiceId).BaseUrl??"需同时支持语音转写和对话接口";
                key.Password=draft.ActiveKey;KeyState();
                model.Text=draft.EditingModel;model.CaretIndex=0;
                modelHint.Visibility=model.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                customSpeech.Text=custom?draft.RecognitionModel:"";
            }finally{loading=false;}
        }
        Settings Selected(){
            Capture();
            var value=original.ForDailyUse();value.Provider=draft.ServiceId;
            value.SetKey(value.ServiceId,draft.ActiveKey);value.SetModel(value.ServiceId,false,draft.EditingModel);
            if(value.ServiceId=="Custom"){
                value.CustomBaseUrl=address.Text;value.SetModel("Custom",true,customSpeech.Text);
            }
            return value.Configured();
        }
        void InitPicker(){
            var body=new StackPanel();
            body.Resources.MergedDictionaries.Add(styles);TextBlock.SetForeground(body,Color("Ink"));
            picker.PlacementTarget=model;picker.VerticalOffset=3;Name(search,"搜索模型");
            picker.Child=new Border{BorderBrush=Color("Edge"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),
                Background=Color("Paper"),Padding=new Thickness(6),Child=body};
            search.Margin=new Thickness(1,1,1,5);body.Children.Add(search);
            scroll.Content=results;body.Children.Add(scroll);
            choose.Click+=delegate{OpenPicker();};
            model.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Down || e.Key==Key.F4){e.Handled=true;OpenPicker();}};
            search.TextChanged+=delegate{Filter();};
            picker.Opened+=delegate{search.Focus();};
            body.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){picker.IsOpen=false;model.Focus();e.Handled=true;return;}
                if(e.Key==Key.Return && search.IsKeyboardFocused){
                    var first=results.Children.OfType<Button>().FirstOrDefault();
                    if(first!=null)Accept((string)first.Tag);
                    e.Handled=true;return;
                }
                if(e.Key!=Key.Down && e.Key!=Key.Up)return;
                int index=results.Children.IndexOf(Keyboard.FocusedElement as UIElement)+(e.Key==Key.Down?1:-1);
                if(index<0)search.Focus();
                else if(index<results.Children.Count)results.Children[index].Focus();
                e.Handled=true;
            };
        }
        void OpenPicker(){
            search.Text="";Filter();picker.Width=model.ActualWidth;picker.IsOpen=true;
        }
        void Accept(string id){
            model.Text=id;picker.IsOpen=false;model.Focus();model.CaretIndex=id.Length;
        }
        void Filter(){
            var preset=CloudService.Get(draft.ServiceId);
            string query=search.Text.Trim();
            var choices=new[]{original.ModelFor(preset.Id,false)}.Concat(preset.Text)
                .Where(id=>!String.IsNullOrWhiteSpace(id) && id.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            results.Children.Clear();
            Action<string,string> add=(id,label)=>{
                var row=new Button{Tag=id,Content=label,HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(9,6,9,6)};
                if(model.Text==id){row.Background=Color("Soft");row.FontWeight=FontWeights.SemiBold;}
                row.Click+=delegate{Accept(id);};results.Children.Add(row);
            };
            foreach(var id in choices)add(id,id);
            if(query.Length>0 && !choices.Contains(query))add(query,"使用输入的模型  ·  "+query);
            if(results.Children.Count==0)results.Children.Add(new TextBlock{Text="直接输入服务商提供的模型 ID",Foreground=Color("Muted"),Margin=new Thickness(9,6,9,6)});
            scroll.ScrollToTop();
        }
        void ResetCheck(){
            var active=checking;checking=null;
            if(active!=null)active.Cancel();
            check.Content="测试连接";check.IsEnabled=true;status.Text="";
        }
        async Task Check(){
            if(checking!=null)return;
            using(var request=new CancellationTokenSource(TimeSpan.FromSeconds(90))){
                checking=request;check.Content="测试中…";check.IsEnabled=false;status.Text="";
                bool ok=false;
                try{
                    var settings=Selected();
                    await checkCloud(settings,request.Token);
                    ok=!request.IsCancellationRequested;
                }catch(Exception){ /* Report only the outcome. */ }
                if(checking!=request)return;
                checking=null;check.Content="测试连接";check.IsEnabled=true;
                status.Foreground=ok?Window.Foreground:Brushes.IndianRed;status.Text=ok?"成功":"失败";
            }
        }
        void Save(){
            try{
                var updated=Selected();
                persist(updated);Value=updated;Window.DialogResult=true;
            }catch(ArgumentException ex){ResetCheck();status.Foreground=Brushes.IndianRed;status.Text=ex.Message;}
            catch(Exception){ResetCheck();status.Foreground=Brushes.IndianRed;status.Text="无法保存设置，请重试。";}
        }
    }
}
