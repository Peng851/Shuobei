using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Shuobei {
    // WinMM indices are session-local. Resolve the saved Windows endpoint before each capture.
    internal sealed class AudioInput {
        internal int Number;
        internal string Id,Name,LegacyName;
        internal bool IsDefault;
        internal const string Disconnected="所选麦克风已断开，请重新连接或在右上角「麦克风」更换设备。";
        const uint QueryInstanceId=0x811,QueryInstanceIdSize=0x812;
        [DllImport("winmm.dll",EntryPoint="waveInMessage")]
        static extern uint GetSize(IntPtr device,uint message,out uint bytes,IntPtr unused);
        [DllImport("winmm.dll",EntryPoint="waveInMessage",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint GetId(IntPtr device,uint message,StringBuilder id,IntPtr bytes);

        internal static string EndpointId(int index){
            uint bytes;var device=new IntPtr(index);
            if(GetSize(device,QueryInstanceIdSize,out bytes,IntPtr.Zero)!=0 || bytes<4 || bytes>65536 || bytes%2!=0)return "";
            var value=new StringBuilder((int)bytes/2);
            return GetId(device,QueryInstanceId,value,new IntPtr(bytes))==0?value.ToString():"";
        }
        internal static AudioInput[] Available(){
            var all=new List<AudioInput>();int count=WaveIn.DeviceCount;
            for(int i=0;i<count;i++){
                try{
                    string shortName=WaveIn.GetCapabilities(i).ProductName;
                    string legacy=all.Any(d=>d.LegacyName==shortName)?shortName+" ("+(i+1)+")":shortName;
                    all.Add(new AudioInput{Number=i,Id=EndpointId(i),Name=legacy,LegacyName=legacy});
                }catch(NAudio.MmException){ /* The device list changed during enumeration. */ }
            }
            if(all.Count==0)return all.ToArray();
            try{
                using(var devices=new MMDeviceEnumerator()){
                    string defaultId="";
                    if(devices.HasDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia)){
                        using(var current=devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia))defaultId=current.ID;
                    }
                    foreach(var input in all){
                        if(input.Id.Length==0)continue;
                        input.IsDefault=String.Equals(input.Id,defaultId,StringComparison.OrdinalIgnoreCase);
                        try{using(var endpoint=devices.GetDevice(input.Id))input.Name=endpoint.FriendlyName;}
                        catch(COMException){ /* Use the WinMM name while Windows refreshes this endpoint. */ }
                    }
                }
            }catch(COMException){ /* The audio service may be restarting. */ }
            return all.ToArray();
        }
        internal static AudioInput Find(AudioInput[] inputs,string preferred,string id){
            if(!String.IsNullOrEmpty(id))return inputs.FirstOrDefault(d=>String.Equals(d.Id,id,StringComparison.OrdinalIgnoreCase));
            if(String.IsNullOrEmpty(preferred))return inputs.FirstOrDefault(d=>d.IsDefault);
            return inputs.FirstOrDefault(d=>d.LegacyName==preferred) ?? inputs.FirstOrDefault(d=>d.Name==preferred);
        }
        internal static AudioInput Resolve(string preferred,string id){
            if(String.IsNullOrEmpty(id) && String.IsNullOrEmpty(preferred))return null;
            if(!String.IsNullOrEmpty(id)){
                int count=WaveIn.DeviceCount;
                for(int i=0;i<count;i++){
                    if(String.Equals(EndpointId(i),id,StringComparison.OrdinalIgnoreCase))
                        return new AudioInput{Number=i,Id=id,Name=preferred};
                }
            }else{
                var legacy=Find(Available(),preferred,"");
                if(legacy!=null)return legacy;
            }
            throw new InvalidOperationException(Disconnected);
        }
    }
}
