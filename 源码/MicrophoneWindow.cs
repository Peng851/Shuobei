using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;

namespace Shuobei {
    internal sealed class MicrophoneWindow {
        internal readonly Window Window;
        readonly ComboBox choices=new ComboBox();
        readonly TextBlock current=new TextBlock{FontSize=12,Foreground=Brushes.DimGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,16)};
        readonly ProgressBar level=new ProgressBar{Height=7,Maximum=100,Foreground=Brushes.DimGray,Background=Brushes.WhiteSmoke,BorderThickness=new Thickness(0)};
        readonly TextBlock status=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,8,0,4)};
        readonly Button test=new Button{Content="测试麦克风"};
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        readonly Stopwatch duration=new Stopwatch(),refresh=Stopwatch.StartNew();
        readonly Action<string,string> save;
        readonly Func<AudioInput[]> enumerate;
        AudioInput[] devices=new AudioInput[0];
        string preferred,id;
        Microphone capture;
        int peak;
        bool refreshing,received;
        bool Automatic {get{return String.IsNullOrEmpty(id) && String.IsNullOrEmpty(preferred);}}

        internal MicrophoneWindow(Settings settings,ResourceDictionary styles,Action<string,string> save,Func<AudioInput[]> enumerate=null){
            this.save=save;this.enumerate=enumerate??AudioInput.Available;
            preferred=settings.MicrophoneName??"";id=settings.MicrophoneId??"";
            Window=new Window{Title="麦克风",Width=500,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)styles["Paper"],
                FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),FontSize=14,UseLayoutRounding=true};
            Window.Resources.MergedDictionaries.Add(styles);LibraryView.ThemeDialog(Window,styles);Window.Foreground=(Brush)styles["Ink"];current.Foreground=(Brush)styles["Muted"];level.Foreground=(Brush)styles["Ink"];level.Background=(Brush)styles["Line"];
            var form=new StackPanel{Margin=new Thickness(24,20,24,20),Background=(Brush)styles["Paper"]};Window.Content=form;
            form.Children.Add(new TextBlock{Text="输入设备",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,6)});
            choices.Style=(Style)styles["CloudService"];AutomationProperties.SetName(choices,"输入设备");
            form.Children.Add(choices);form.Children.Add(current);form.Children.Add(level);form.Children.Add(status);
            AutomationProperties.SetName(level,"麦克风电平");
            var actions=new DockPanel{Margin=new Thickness(0,16,0,0)};
            var right=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(right,Dock.Right);
            var confirm=new Button{Content="保存",IsDefault=true,Style=(Style)styles["Primary"],MinWidth=68};
            right.Children.Add(new Button{Content="取消",IsCancel=true,Margin=new Thickness(0,0,8,0)});right.Children.Add(confirm);
            actions.Children.Add(right);test.Style=(Style)styles["Outline"];test.HorizontalAlignment=HorizontalAlignment.Left;
            actions.Children.Add(test);form.Children.Add(actions);
            choices.DropDownOpened+=(s,e)=>Reload();
            choices.SelectionChanged+=(s,e)=>{
                if(refreshing || choices.SelectedIndex<0)return;
                int i=choices.SelectedIndex-1;if(i>=devices.Length)return;
                EndTest();preferred=i<0?"":devices[i].Name;id=i<0?"":devices[i].Id;
                ShowInput();
            };
            test.Click+=(s,e)=>{if(capture!=null)FinishTest();else BeginTest();};
            confirm.Click+=(s,e)=>{
                EndTest();Reload();
                var selected=AudioInput.Find(devices,preferred,id);
                if(!Automatic){
                    if(selected==null){ShowInput();return;}
                    preferred=selected.Name;id=selected.Id;
                }
                try{save(preferred,id);Window.DialogResult=true;}
                catch(Exception){status.Text="保存失败，请重试。";}
            };
            timer.Tick+=(s,e)=>Tick();
            Window.ContentRendered+=(s,e)=>{Reload();timer.Start();};
            Window.Closed+=(s,e)=>{timer.Stop();EndTest();};
            Reload();
        }
        internal static string Display(string name){return name.Replace("Mic in at front panel (Green)","前面板麦克风（绿色）").Replace("Mic in at front panel (Pink)","前面板麦克风（粉色）");}
        void Reload(){
            refresh.Restart();
            AudioInput[] next;
            try{next=enumerate();}catch(Exception){next=new AudioInput[0];}
            if(choices.Items.Count>0 && next.Length==devices.Length && next.Zip(devices,(a,b)=>
                a.Id==b.Id && a.Name==b.Name && a.IsDefault==b.IsDefault && a.Number==b.Number).All(same=>same))return;
            EndTest();devices=next;refreshing=true;
            try{
                choices.Items.Clear();choices.Items.Add("跟随系统默认");
                foreach(var device in devices){
                    string label=Display(device.Name);
                    if(devices.Count(d=>d.Name==device.Name)>1)label+=" · "+(device.Number+1);
                    choices.Items.Add(label);
                }
                var chosen=AudioInput.Find(devices,preferred,id);
                if(Automatic)choices.SelectedIndex=0;
                else if(chosen!=null)choices.SelectedIndex=Array.IndexOf(devices,chosen)+1;
                else{
                    choices.Items.Add(new ComboBoxItem{Content=Display(preferred)+"（已断开）",IsEnabled=false});
                    choices.SelectedIndex=choices.Items.Count-1;
                }
            }finally{refreshing=false;}
            ShowInput();
        }
        void ShowInput(){
            var chosen=AudioInput.Find(devices,preferred,id);
            bool available=chosen!=null || (Automatic && devices.Length>0);
            if(!available)current.Text="等待麦克风连接";
            else if(Automatic)current.Text=chosen==null?"使用 Windows 默认输入设备":"当前使用 "+Display(chosen.Name);
            else current.Text=chosen.IsDefault?"这也是 Windows 默认输入设备。":"已选择独立的输入设备。";
            current.ToolTip=chosen==null?null:chosen.Name;test.IsEnabled=available;
            status.Text=available?"点击测试后说几句话，音量条会随声音变化。":"请重新连接麦克风，或选择其他输入设备。";
        }
        void Measure(byte[] frame,int rate){
            int top=0;
            for(int i=0;i+1<frame.Length;i+=2)top=Math.Max(top,Math.Abs((int)BitConverter.ToInt16(frame,i)));
            if(top>Volatile.Read(ref peak))Interlocked.Exchange(ref peak,top);
        }
        void BeginTest(){
            peak=0;received=false;
            try{
                capture=Microphone.Start(OnStopped,Measure,preferred,id,false);
                duration.Restart();test.Content="停止测试";status.Text="请对着麦克风说话，6 秒后自动结束。";
            }catch(Exception ex){status.Text=ex.Message;}
        }
        void OnStopped(object source,StoppedEventArgs args){
            Window.Dispatcher.BeginInvoke((Action)delegate{
                if(capture!=source)return;
                EndTest();Reload();status.Text="麦克风连接中断，请重新连接后再试。";
            });
        }
        void EndTest(){
            var device=capture;capture=null;duration.Reset();level.Value=0;test.Content="测试麦克风";
            if(device!=null)device.Dispose();
        }
        void FinishTest(){
            EndTest();
            status.Text=received?"已收到声音。":"声音很弱或没有声音，请检查插头、麦克风静音键和输入音量。";
        }
        void Tick(){
            if(refresh.ElapsedMilliseconds>=1500 && !choices.IsDropDownOpen)Reload();
            if(capture==null)return;
            int value=Interlocked.Exchange(ref peak,0);
            if(value>=100)received=true;
            double amount=value<4?0:Math.Min(100,Math.Max(0,(20*Math.Log10(value/32768.0)+72)*1.6));
            level.Value=Math.Max(amount,level.Value*.70);
            if(duration.ElapsedMilliseconds>=6000)FinishTest();
        }
    }
}
