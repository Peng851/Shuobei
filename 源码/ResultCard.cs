using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Shuobei {
    internal sealed class ResultCard:IDisposable {
        sealed class Item {internal string Text;internal bool Raw,CheckDraft;internal Entry Record;}
        readonly List<Item> items=new List<Item>();
        readonly DispatcherTimer feedback=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        readonly DispatcherTimer motion=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
        readonly System.Diagnostics.Stopwatch sweep=new System.Diagnostics.Stopwatch();
        readonly RadialGradientBrush light=new RadialGradientBrush{RadiusX=.30,RadiusY=.60};
        Window window;
        FrameworkElement panel,pages,check;
        TextBlock excerpt,label,count;
        Button copy,previous,next;
        int index;
        IntPtr anchor;
        bool disposing;
        internal Func<bool> UseDark;
        internal event Func<Entry,bool> OpenHistory;
        public bool Visible { get{return window!=null && window.IsVisible;} }
        public IntPtr Handle { get{return window==null?IntPtr.Zero:new WindowInteropHelper(window).Handle;} }
        public ResultCard(){feedback.Tick+=delegate{feedback.Stop();ShowRemaining();};}

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        T Part<T>(string name) where T:FrameworkElement{return (T)window.FindName(name);}

        void CreateWindow(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("copy-card.xaml"))
                window=(Window)XamlReader.Load(stream);
            panel=Part<Grid>("Card");pages=Part<StackPanel>("Pages");check=Part<FrameworkElement>("Check");
            excerpt=Part<TextBlock>("Excerpt");label=Part<TextBlock>("CopyLabel");count=Part<TextBlock>("Count");
            copy=Part<Button>("Copy");previous=Part<Button>("Previous");next=Part<Button>("Next");
            light.GradientStops.Add(new GradientStop(Color.FromRgb(255,178,116),0));
            light.GradientStops.Add(new GradientStop(Color.FromRgb(239,133,182),.36));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(170,145,117,253),.68));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0,145,117,253),1));
            Part<Border>("Rim").BorderBrush=light;motion.Tick+=delegate{MoveLight();};
            copy.Click+=delegate{CopyCurrent();};
            Part<Button>("OpenHistory").Click+=delegate{if(!feedback.IsEnabled && index<items.Count && OpenHistory!=null && OpenHistory(items[index].Record))DismissCurrent();};
            Part<Button>("Dismiss").Click+=delegate{DismissCurrent();};
            previous.Click+=delegate{if(index>0){index--;RefreshItem();}};
            next.Click+=delegate{if(index+1<items.Count){index++;RefreshItem();}};
            window.PreviewKeyDown+=delegate(object sender,KeyEventArgs args){
                if(args.Key==Key.Escape){args.Handled=true;DismissCurrent();}
            };
            window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs args){
                if(!disposing){args.Cancel=true;window.Dispatcher.BeginInvoke((Action)DismissCurrent);}
            };
            window.SourceInitialized+=delegate{
                IntPtr h=Handle;
                SetWindowLong(h,-20,GetWindowLong(h,-20)|0x80|0x08000000);
                HwndSource.FromHwnd(h).AddHook(HitTest);
            };
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(window);
            new WindowInteropHelper(window).EnsureHandle();
        }

        IntPtr HitTest(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
            if(msg==0x84 && panel.IsVisible){
                long coords=l.ToInt64();
                var point=panel.PointFromScreen(new Point((short)coords,(short)(coords>>16)));
                if(!new Rect(panel.RenderSize).Contains(point)){handled=true;return new IntPtr(-1);}
            }
            return IntPtr.Zero;
        }
        void Place(){
            var area=Forms.Screen.FromHandle(anchor).WorkingArea;
            var source=HwndSource.FromHwnd(Handle);
            var scale=source.CompositionTarget.TransformToDevice;
            panel.Width=Math.Max(1,Math.Min(360,area.Width/scale.M11-12));
            var surface=(FrameworkElement)window.Content;
            surface.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double height=surface.DesiredSize.Height;
            int x=area.Left+(int)Math.Round((area.Width-surface.DesiredSize.Width*scale.M11)/2);
            // Position the visible card, independently of the transparent shadow margin.
            int y=Math.Max(area.Top-(int)Math.Round(panel.Margin.Top*scale.M22),
                area.Bottom-(int)Math.Round((height-panel.Margin.Bottom+50)*scale.M22));
            window.Left=x/scale.M11;window.Top=y/scale.M22;
            SetWindowPos(Handle,IntPtr.Zero,x,y,0,0,0x1|0x4|0x10);
        }
        public void Offer(string text,IntPtr screenWindow,bool raw=false,Entry record=null,bool checkDraft=false){
            if(window==null)CreateWindow();
            feedback.Stop();items.Add(new Item{Text=text,Raw=raw,Record=record,CheckDraft=checkDraft});index=items.Count-1;anchor=screenWindow;
            RefreshItem();
            if(!Visible){
                IntPtr before=Desktop.GetForegroundWindow();window.Show();
                Place();
                if(before!=IntPtr.Zero && Desktop.GetForegroundWindow()==Handle)SetForegroundWindow(before);
            }
        }
        void MoveLight(){
            double turns=sweep.Elapsed.TotalSeconds/2.35;
            if(turns>=3){motion.Stop();sweep.Stop();turns=3;}
            double w=panel.ActualWidth>0?panel.ActualWidth:360,h=panel.ActualHeight>0?panel.ActualHeight:146;
            double d=(turns%1)*(w+h)*2;
            light.Center=light.GradientOrigin=d<w?new Point(d/w,0):d<w+h?new Point(1,(d-w)/h):
                d<2*w+h?new Point((2*w+h-d)/w,1):new Point(0,(2*w+2*h-d)/h);
        }
        internal void RefreshColors(){
            if(window==null)return;
            bool dark=UseDark!=null && UseDark();
            window.Resources["Paper"]=dark?new SolidColorBrush(Color.FromRgb(36,36,41)):Brushes.White;
            window.Resources["Ink"]=new SolidColorBrush(dark?Color.FromRgb(246,246,249):Color.FromRgb(27,27,32));
            window.Resources["Mid"]=new SolidColorBrush(dark?Color.FromRgb(202,202,212):Color.FromRgb(85,85,99));
            window.Resources["Edge"]=new SolidColorBrush(dark?Color.FromRgb(69,69,79):Color.FromRgb(231,231,236));
        }
        void RefreshItem(){
            RefreshColors();motion.Stop();sweep.Restart();MoveLight();
            if(SystemParameters.ClientAreaAnimation)motion.Start();
            Part<TextBlock>("CardTitle").Text=items[index].Raw?"整理失败 · 复制原始转写":
                items[index].CheckDraft?"请核对草稿，未写入时可复制":"听写已就绪";
            excerpt.Text=Regex.Replace(items[index].Text,"[ \\t\\r\\n\\f]+"," ").Trim(' ');
            Part<Button>("OpenHistory").Visibility=items[index].Record!=null?Visibility.Visible:Visibility.Collapsed;
            pages.Visibility=items.Count>1?Visibility.Visible:Visibility.Collapsed;
            count.Text=(index+1)+" / "+items.Count;
            previous.IsEnabled=index>0;next.IsEnabled=index+1<items.Count;
            label.Text="复制全文";Part<FrameworkElement>("CopyIcon").Visibility=Visibility.Visible;check.Visibility=Visibility.Collapsed;
            copy.IsEnabled=true;AutomationProperties.SetName(copy,"复制全文");Place();
        }
        void CopyCurrent(){
            if(feedback.IsEnabled || items.Count==0)return;
            try{Forms.Clipboard.SetDataObject(items[index].Text,true,5,60);}
            catch(ExternalException){label.Text="重试复制";AutomationProperties.SetName(copy,"重试复制全文");return;}
            items.RemoveAt(index);
            label.Text="已复制";Part<FrameworkElement>("CopyIcon").Visibility=Visibility.Collapsed;check.Visibility=Visibility.Visible;
            AutomationProperties.SetName(copy,"已复制");copy.IsEnabled=false;previous.IsEnabled=next.IsEnabled=false;
            feedback.Start();
        }
        void DismissCurrent(){
            if(feedback.IsEnabled)feedback.Stop();else if(items.Count>0)items.RemoveAt(index);
            ShowRemaining();
        }
        void ShowRemaining(){
            if(items.Count==0){excerpt.Text="";motion.Stop();sweep.Stop();window.Hide();return;}
            index=Math.Min(index,items.Count-1);RefreshItem();
        }
        public void Dispose(){
            disposing=true;motion.Stop();feedback.Stop();items.Clear();
            if(window!=null)window.Close();
        }
    }
}
