using System;
using System.IO;
using NAudio.Wave;
using System.Linq;
using System.Speech.Synthesis;
using System.Speech.AudioFormat;

namespace Shuobei {
    // Render a local Windows voice in memory. No prerecorded speech ships with the app.
    internal static class TestPhrase {
        internal static MemoryStream Open(){
            using(var synth=new SpeechSynthesizer())
            using(var audio=new MemoryStream()){
                var available=synth.GetInstalledVoices().Where(v=>v.Enabled).Select(v=>v.VoiceInfo).ToList();
                var voice=available.FirstOrDefault(v=>v.Culture.Name=="zh-CN")
                    ??available.FirstOrDefault(v=>v.Culture.TwoLetterISOLanguageName=="zh")
                    ??available.FirstOrDefault(v=>v.Culture.TwoLetterISOLanguageName=="en")
                    ??available.FirstOrDefault();
                if(voice==null)throw new InvalidOperationException("请安装 Windows 语音包后再测试连接。");
                synth.SelectVoice(voice.Name);
                synth.SetOutputToAudioStream(audio,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                synth.Speak(voice.Culture.TwoLetterISOLanguageName=="zh"
                    ?"这是一段语音连接测试。请提醒我明天下午三点参加项目会议。"
                    :"This is a connection test. Please remind me to attend the project meeting tomorrow at three in the afternoon.");
                synth.SetOutputToNull();
                audio.Position=0;
                using(var pcm=new RawSourceWaveStream(audio,new WaveFormat(16000,16,1)))
                using(var wav=new MemoryStream()){
                    WaveFileWriter.WriteWavFileToStream(wav,pcm);
                    return new MemoryStream(wav.ToArray(),false);
                }
            }
        }
    }
}
