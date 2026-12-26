using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Shuobei {
    // Each entry is 20 ms of microphone audio, independent of the device buffer size.
    internal sealed class SpeechMeter {
        readonly float[] levels=new float[10];
        readonly float[] history=new float[35];
        // Display-only waveform. Never alter the PCM sent to recognition.
        internal void Trace(float[] values){
            lock(levels){
                bool fresh=published!=0 && Stopwatch.GetTimestamp()-published<Stopwatch.Frequency*.28;
                for(int i=0;i<69;i++){
                    int distance=Math.Abs(i-34);
                    float actual=history[Math.Min(34,distance+(i<34?1:0))];
                    float target=fresh?3+62*actual*(1-distance/36f):3;
                    values[i]+=(target-values[i])*(target>values[i]?.84f:.46f);
                }
            }
        }
        readonly double[] recentDb=new double[25];
        int count,signChanges,previousSample,position,used;
        double sum,squares,center,noiseDb=-80,crestDb=-65;
        long published;

        public void Measure(byte[] pcm,int sampleRate){
            int window=sampleRate/50;
            lock(levels){
                for(int i=0;i+1<pcm.Length;i+=2){
                    int sample=(short)(pcm[i]|pcm[i+1]<<8);
                    if(count>0 && (previousSample<center)!=(sample<center))signChanges++;
                    previousSample=sample;
                    sum+=sample;squares+=(double)sample*sample;
                    if(++count==window){
                        double mean=sum/count;
                        double power=Math.Max(0,squares/count-mean*mean)/(32768.0*32768);
                        center=mean;
                        PushLevel(10*Math.Log10(Math.Max(1e-10,power)),signChanges*50);
                        count=signChanges=0;sum=squares=0;
                        published=Stopwatch.GetTimestamp();
                    }
                }
            }
        }
        void PushLevel(double db,int crossingsPerSecond){
            recentDb[position]=db;position=(position+1)%recentDb.Length;
            used=Math.Min(used+1,recentDb.Length);
            double low=db,high=db;
            for(int i=0;i<used;i++){low=Math.Min(low,recentDb[i]);high=Math.Max(high,recentDb[i]);}
            // Learn steady hiss or low hum. A sustained quiet vowel should stay visible.
            if(used>=10 && high-low<3 && (crossingsPerSecond>1600 || crossingsPerSecond<160))
                noiseDb+=.25*(Math.Min(-40,low)-noiseDb);
            noiseDb=Math.Max(-82,Math.Min(noiseDb,db));
            // A local reference follows strong syllables immediately and recovers
            // when the speaker moves away. It only scales the display.
            crestDb=Math.Max(-65,Math.Max(db,crestDb-.32));
            double bottom=Math.Max(noiseDb+4,crestDb-26);
            double span=Math.Max(13,crestDb-bottom);
            Array.Copy(levels,0,levels,1,levels.Length-1);
            levels[0]=(float)Math.Max(0,Math.Min(1,(db-bottom)/span));
            Array.Copy(history,0,history,1,history.Length-1);history[0]=levels[0];
        }
        public void Advance(float[] heights){
            lock(levels){
                bool fresh=published!=0 && Stopwatch.GetTimestamp()-published<Stopwatch.Frequency*.28;
                for(int i=0;i<heights.Length;i++){
                    float distance=Math.Abs(i-4.5f);
                    int lag=i<5?(4-i)*2:(i-5)*2+1;
                    float target=fresh?2+22*levels[lag]*(1-distance*.065f):2;
                    heights[i]+=(target-heights[i])*(target>heights[i]?.85f:.56f);
                }
            }
        }
    }

    internal enum IndicatorMode { Recording, Processing, Notice, Correction }

    internal sealed class IndicatorArt:IDisposable {
        // Insets leave room for the two translucent shadows. Coordinates are in DIPs.
        internal const int Left=36,Top=30,Height=52,LiveWidth=194,WorkWidth=164;
        internal readonly int Width;
        internal readonly float Scale;
        internal readonly Bitmap Background;
        readonly Font font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
        readonly StringFormat centered=new StringFormat{
            Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
        static readonly Color paper=Color.White,ink=Color.FromArgb(17,17,21);
        static Bitmap Load(string file){
            using(var bytes=typeof(IndicatorArt).Assembly.GetManifestResourceStream(file))
            using(var image=new Bitmap(bytes))return new Bitmap(image);
        }
        static readonly Lazy<Bitmap> pill=new Lazy<Bitmap>(()=>Load("pill.png"));
        static readonly Lazy<Bitmap> orb=new Lazy<Bitmap>(()=>Load("orb.png"));
        readonly Font digits=new Font("Segoe UI",13,FontStyle.Regular,GraphicsUnit.Pixel);
        float volume;
        public IndicatorArt(int width,float scale){
            Width=width;Scale=scale;
            Background=new Bitmap((int)Math.Ceiling((width+2*Left)*scale),(int)Math.Ceiling((Top+Height+66)*scale),PixelFormat.Format32bppPArgb);
            PaintBase();
        }
        // Integrate the horizontal spans of the capsule against a Gaussian. Only
        // evaluated for the static backdrop, never in the animation loop.
        static double Normal(double v){
            if(v>3.8)return 1;if(v< -3.8)return 0;
            double a=Math.Abs(v),t=1/(1+.2316419*a);
            double tail=.39894228*Math.Exp(-a*a*.5)*t*(.31938153+t*(-.356563782+t*(1.781477937+t*(-1.821255978+t*1.330274429))));
            return v<0?tail:1-tail;
        }
        double[] Shadow(int w,int h,int sigma,int offset){
            var values=new double[w*h];
            var row=new double[w];
            for(int band=0;band<Height;band+=2){
                double cy=band+1,dy=cy-Height*.5;
                double cap=Math.Sqrt(Height*Height*.25-dy*dy);
                double x1=Height*.5-cap,x2=Width-Height*.5+cap;
                for(int x=0;x<w;x++){
                    double sx=(x+.5)/Scale-Left;
                    row[x]=Normal((sx-x1)/sigma)-Normal((sx-x2)/sigma);
                }
                for(int y=0;y<h;y++){
                    double d=((y+.5)/Scale-Top-offset-cy)/sigma;
                    if(Math.Abs(d)>3.8)continue;
                    double weight=2*.39894228/sigma*Math.Exp(-d*d*.5);
                    for(int x=0;x<w;x++)values[y*w+x]+=row[x]*weight;
                }
            }
            return values;
        }
        void PaintBase(){
            int w=Background.Width,h=Background.Height;
            var near=Shadow(w,h,7,0);var far=Shadow(w,h,10,7);
            var pixels=new int[w*h];
            const float radius=24;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                float px=(x+.5f)/Scale-Left,py=(y+.5f)/Scale-Top-Height*.5f;
                float dx=Math.Max(0,Math.Abs(px-Width*.5f)-(Width*.5f-radius));
                float dy=Math.Max(0,Math.Abs(py)-(Height*.5f-radius));
                double distance=Math.Sqrt(dx*dx+dy*dy)-radius;
                double cover=Clamp(.5-distance*Scale),inner=Clamp(.5-(distance+1)*Scale);
                int i=y*w+x;
                double shade=1-(1-.15*near[i])*(1-.25*far[i]);
                int a=(int)Math.Round(255*(cover+shade*(1-cover)));
                double rim=Math.Max(0,cover-inner);
                int r=(int)Math.Round(17*cover+19*rim),green=r,b=(int)Math.Round(21*cover+19*rim);
                pixels[i]=unchecked((a<<24)|(r<<16)|(green<<8)|b);
            }
            var data=Background.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}finally{Background.UnlockBits(data);}
        }
        static double Clamp(double n){return Math.Max(0,Math.Min(1,n));}
        internal bool Inside(float x,float y){
            float dx=Math.Max(0,Math.Abs(x-Width*.5f)-Width*.5f+24),dy=Math.Max(0,Math.Abs(y-Height*.5f)-Height*.5f+24);
            return dx*dx+dy*dy<=576;
        }
        static void Button(Graphics g,int x,bool finish){
            using(var brush=new SolidBrush(finish?paper:Color.FromArgb(44,44,49)))g.FillEllipse(brush,x-16,10,32,32);
            using(var pen=new Pen(finish?ink:Color.FromArgb(227,227,232),finish?2f:1.5f)){
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                if(finish)g.DrawLines(pen,new[]{new PointF(x-5,26),new PointF(x-1,30),new PointF(x+6,22)});
                else{g.DrawLine(pen,x-4,22,x+4,30);g.DrawLine(pen,x-4,30,x+4,22);}
            }
        }
        void PaintLight(Graphics g,float[] bars){
            float max=0;foreach(float h in bars)max=Math.Max(max,h);
            volume+=(max-volume)*(max>volume?.65f:.30f);
            int n=Math.Max(0,Math.Min(15,(int)Math.Round(volume*.49f)));
            // Clip inside the antialiased outline, preserving click-through corners.
            var saved=g.Save();
            using(var clip=new GraphicsPath()){
                clip.AddArc(1,1,48,50,90,180);clip.AddArc(Width-49,1,48,50,270,180);clip.CloseFigure();
                g.SetClip(clip);
                g.DrawImage(pill.Value,new Rectangle(0,0,Width,Height),n%4*388,n/4*104,388,104,GraphicsUnit.Pixel);
            }
            g.Restore(saved);
        }
        static void Bar(Graphics g,Brush b,float x,float h){
            float y=(Height-h)/2;
            g.FillEllipse(b,x,y,2,2);
            if(h>2){
                g.FillEllipse(b,x,y+h-2,2,2);
                g.FillRectangle(b,x,y+1,2,h-2);
            }
        }
        public void Draw(Graphics g,IndicatorMode mode,string caption,float[] bars,double seconds,bool warning){
            var state=g.Save();
            try{
                g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(Background,0,0);
                g.CompositingMode=CompositingMode.SourceOver;g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(Scale,Scale);g.TranslateTransform(Left,Top);
                if(mode==IndicatorMode.Recording){
                    PaintLight(g,bars);
                    Button(g,25,false);Button(g,Width-25,true);
                    using(var brush=new SolidBrush(warning||!String.IsNullOrEmpty(caption)?Color.FromArgb(254,194,98):Color.White))
                        for(int i=0;i<bars.Length;i++)Bar(g,brush,53+i*4.8f,bars[i]);
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),digits,Brushes.White,new RectangleF(100,0,48,Height),centered);
                    if(!String.IsNullOrEmpty(caption))g.DrawString(caption,font,Brushes.White,new RectangleF(146,0,Width-191,Height),centered);
                }else if(mode==IndicatorMode.Correction){
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(caption,font,Brushes.White,new RectangleF(8,0,Width-110,Height),centered);
                    using(var pen=new Pen(Color.FromArgb(100,100,100)))g.DrawLine(pen,Width-98,8,Width-98,Height-8);
                    g.DrawString("记住",font,Brushes.White,new RectangleF(Width-97,0,55,Height),centered);
                    Button(g,Width-24,false);
                }else{
                    if(mode==IndicatorMode.Processing){
                        int step=(int)(seconds*25)%142;if(step>=72)step=142-step;
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(orb.Value,new Rectangle(10,10,32,32),step%9*128,step/9*128,128,128,GraphicsUnit.Pixel);
                        Button(g,Width-25,false);
                    }
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(caption,font,Brushes.White,mode==IndicatorMode.Processing?new RectangleF(40,0,Width-84,Height):glyphArea(),centered);
                }
            }finally{g.Restore(state);}
        }
        RectangleF glyphArea(){return new RectangleF(6,0,Width-12,Height);}
        public void Dispose(){Background.Dispose();font.Dispose();digits.Dispose();centered.Dispose();}
    }
}
