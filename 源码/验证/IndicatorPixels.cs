using System;
using System.Drawing;
using System.Drawing.Imaging;
using Shuobei;

internal static class IndicatorPixels {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    static int Main(string[] args){
        try{MeterRegression.Run();}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        using(var sheet=new Bitmap(560,186))
        using(var sheetGraphics=Graphics.FromImage(sheet)){
            sheetGraphics.Clear(Color.FromArgb(247,246,244));
            using(var dark=new SolidBrush(Color.FromArgb(44,45,48)))sheetGraphics.FillRectangle(dark,280,0,280,186);
            foreach(float scale in new[]{1f,1.25f,1.5f,2f}){
                using(var art=new IndicatorArt(IndicatorArt.LiveWidth,scale))
                using(var bitmap=new Bitmap(art.Background.Width,art.Background.Height,PixelFormat.Format32bppPArgb)){
                    float[] bars={3,4,7,10,16,13,11,8,5,3};
                    using(var g=Graphics.FromImage(bitmap))art.Draw(g,IndicatorMode.Recording,"",bars,1,false);
                    Func<float,float,Color> pixel=(x,y)=>bitmap.GetPixel((int)((IndicatorArt.Left+x)*scale),(int)((IndicatorArt.Top+y)*scale));
                    Check(pixel(48,14).R<55 && pixel(48,14).B<68,"Panel interior");
                    Check(pixel(25,16).R==44 && pixel(169,16).G>=235,"Button palette");
                    Check(bitmap.GetPixel(0,0).A==0 && pixel(89,-2).A<90,"Transparent desktop and soft shadow");
                    int partial=0;
                    for(int y=0;y<(int)(23*scale);y++)for(int x=0;x<(int)(23*scale);x++){
                        var c=bitmap.GetPixel(x+(int)(IndicatorArt.Left*scale),y+(int)(IndicatorArt.Top*scale));
                        if(c.A>75 && c.A<240)partial++;
                    }
                    Check(partial>=3*scale,"Missing partial-coverage pixels on rounded end");
                    int peaks=0;bool wasBright=false;
                    for(int x=(int)((IndicatorArt.Left+51)*scale);x<(int)((IndicatorArt.Left+99)*scale);x++){
                        bool bright=bitmap.GetPixel(x,(int)((IndicatorArt.Top+26)*scale)).R>140;
                        if(bright && !wasBright)peaks++;
                        wasBright=bright;
                    }
                    Check(peaks==10,"Expected ten distinct bars, got "+peaks);
                    if(scale==1f){
                        sheetGraphics.DrawImageUnscaled(bitmap,7,2);sheetGraphics.DrawImageUnscaled(bitmap,287,2);
                        using(var processing=new IndicatorArt(IndicatorArt.WorkWidth,1))
                        using(var other=new Bitmap(processing.Background.Width,processing.Background.Height,PixelFormat.Format32bppPArgb)){
                            using(var g=Graphics.FromImage(other))processing.Draw(g,IndicatorMode.Processing,"正在整理",bars,.85,false);
                            sheetGraphics.DrawImageUnscaled(other,22,80);sheetGraphics.DrawImageUnscaled(other,302,80);
                        }
                    }
                    Console.WriteLine("PASS silhouette, alpha channel, palette and ten distinct bars at "+scale*100+"% scale");
                }
            }
            if(args.Length>0)sheet.Save(args[0],ImageFormat.Png);
        }
        return 0;
    }
}
