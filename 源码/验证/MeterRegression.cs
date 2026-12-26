using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Wave;
using Shuobei;

internal static class MeterRegression {
    static void Check(bool valid,string detail){if(!valid)throw new Exception(detail);}
    static float[] AtRest(){return Enumerable.Repeat(2f,10).ToArray();}
    static byte[] Frame(int length,Func<int,int> sample){
        var data=new byte[length*2];
        for(int i=0;i<length;i++){
            int value=Math.Max(-32768,Math.Min(32767,sample(i)));
            data[i*2]=(byte)value;data[i*2+1]=(byte)(value>>8);
        }
        return data;
    }
    static List<float> Replay(SpeechMeter meter,float[] bars,short[] source,int rate,int gainDb){
        double gain=Math.Pow(10,gainDb/20.0);
        var trace=new List<float>();
        for(int start=0;start<source.Length;start+=rate/10){
            int count=Math.Min(rate/10,source.Length-start);
            byte[] pcm=Frame(count,i=>(int)Math.Round(source[start+i]*gain));
            meter.Measure(pcm,rate);
            for(int tick=0;tick<2;tick++){
                meter.Advance(bars);
                Check(bars.All(x=>x>=2 && x<=24),"Bar outside capsule");
                trace.Add(bars.Max());
            }
        }
        return trace;
    }
    public static void Run(){
        short[] speech;int rate;
        using(var source=TestPhrase.Open())
        using(var wav=new WaveFileReader(source)){
            rate=wav.WaveFormat.SampleRate;
            Check(wav.WaveFormat.Channels==1 && wav.WaveFormat.BitsPerSample==16,"Unexpected sample format");
            byte[] pcm=new byte[checked((int)wav.Length)];
            Check(wav.Read(pcm,0,pcm.Length)==pcm.Length,"Incomplete sample");
            speech=new short[pcm.Length/2];Buffer.BlockCopy(pcm,0,speech,0,pcm.Length);
        }
        foreach(int gain in new[]{0,-18,-30,-36,-42}){
            var trace=Replay(new SpeechMeter(),AtRest(),speech,rate,gain);
            var sorted=trace.OrderBy(x=>x).ToArray();
            int swings=0;
            for(int i=2;i<trace.Count;i+=2)
                if(Math.Abs(trace[i]-trace[i-2])>=2 && Math.Max(trace[i],trace[i-2])>=8)swings++;
            var p90=sorted[(int)(sorted.Length*.9)];
            Console.WriteLine("Speech {0} dB: p90 {1:F1}, peak {2:F1} DIPs; {3} syllable-level changes",gain,p90,sorted.Last(),swings);
            Check(p90>=13 && swings>=12,"Low or static speech response at "+gain+" dB");
        }
        var meter=new SpeechMeter();var heights=AtRest();
        Replay(meter,heights,speech.Take(rate).ToArray(),rate,0);
        var quieter=Replay(meter,heights,speech,rate,-36);
        Check(quieter.Skip(20).Take(20).Max()>13,"Lost quiet syllables after a loud voice");
        foreach(int hz in new[]{16000,44100,48000}){
            meter=new SpeechMeter();heights=AtRest();var random=new Random(32);
            for(int i=0;i<24;i++){
                meter.Measure(Frame(hz/10,j=>random.Next(-64,65)+350),hz);
                meter.Advance(heights);
            }
            Check(heights.Max()<3.5,"Steady noise/DC raised the meter");
            // 50 ms chunks exercise analysis windows spanning a callback boundary.
            for(int i=0;i<16;i++){
                meter.Measure(Frame(hz/20,j=>(int)(180*Math.Sin(2*Math.PI*200*j/hz))+350),hz);
                meter.Advance(heights);
            }
            Check(heights.Max()>13,"A sustained quiet voiced tone vanished");
            for(int i=0;i<12;i++){meter.Measure(new byte[hz/5],hz);meter.Advance(heights);}
            Check(heights.Max()<2.1,"Pause did not return to dots");
            Console.WriteLine("PASS steady background, soft voiced sound and pause at "+hz+" Hz");
        }
    }
}
