using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.Wave;

namespace Shuobei {
    internal sealed class Microphone : IDisposable {
        [StructLayout(LayoutKind.Sequential,Pack=2)] struct PcmFormat {
            public ushort tag,channels;
            public uint rate,bytesPerSecond;
            public ushort align,bits,extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct Header {
            public IntPtr data;
            public uint length,recorded;
            public IntPtr user;
            public uint flags,loops;
            public IntPtr next,reserved;
        }
        [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr handle,IntPtr device,ref PcmFormat format,IntPtr callback,IntPtr instance,uint flags);
        [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr h,IntPtr header,uint size);
        [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr h,IntPtr header,uint size);
        [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr h,IntPtr header,uint size);
        [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr h);
        static readonly uint headerSize=(uint)Marshal.SizeOf(typeof(Header));
        sealed class Slot {internal IntPtr header,data;internal bool prepared,queued;}
        readonly Slot[] slots=new Slot[8];
        readonly AutoResetEvent signal=new AutoResetEvent(false);
        readonly MemoryStream audio;
        readonly object gate=new object();
        readonly Action<byte[],int> publish;
        readonly EventHandler<StoppedEventArgs> stopped;
        IntPtr handle;
        Thread worker;
        int nextSlot;
        bool stopping,disposed;
        Exception stopError;
        public readonly int Rate;

        static void Check(uint error,string operation){
            if(error!=0)throw new IOException(operation+"失败，Windows 音频错误 "+error+"。");
        }
        Microphone(int rate,Action<byte[],int> push,EventHandler<StoppedEventArgs> end,bool keepAudio){
            Rate=rate;publish=push;stopped=end;if(keepAudio)audio=new MemoryStream();
        }
        void Open(AudioInput selected){
            int device=selected==null?-1:selected.Number;
            var format=new PcmFormat{tag=1,channels=1,rate=(uint)Rate,bytesPerSecond=(uint)Rate*2,align=2,bits=16};
            Check(waveInOpen(out handle,new IntPtr(device),ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000),"打开麦克风");
            if(selected!=null && !String.IsNullOrEmpty(selected.Id) &&
                !String.Equals(AudioInput.EndpointId(device),selected.Id,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(AudioInput.Disconnected);
            int bytes=(Rate/50)*2; // 20 ms, including the first packet
            for(int i=0;i<slots.Length;i++){
                var slot=slots[i]=new Slot();
                slot.data=Marshal.AllocHGlobal(bytes);slot.header=Marshal.AllocHGlobal((int)headerSize);
                Marshal.StructureToPtr(new Header{data=slot.data,length=(uint)bytes},slot.header,false);
                Check(waveInPrepareHeader(handle,slot.header,headerSize),"准备录音缓冲区");slot.prepared=true;
                Queue(slot);
            }
            // All buffers are already owned by the device when capture starts.
            Check(waveInStart(handle),"启动录音");
            worker=new Thread(Collect){IsBackground=true,Name="说呗 · 麦克风"};worker.Start();
        }
        void Queue(Slot slot){
            Check(waveInAddBuffer(handle,slot.header,headerSize),"提交录音缓冲区");slot.queued=true;
        }
        void Drain(){
            while(slots[nextSlot].queued){
                var slot=slots[nextSlot];
                var header=(Header)Marshal.PtrToStructure(slot.header,typeof(Header));
                if((header.flags&1)==0)break; // WHDR_DONE
                slot.queued=false;nextSlot=(nextSlot+1)%slots.Length;
                if(header.recorded>0){
                    int n=checked((int)header.recorded);
                    if(n>header.length)throw new IOException("录音设备返回的数据长度无效。");
                    var frame=new byte[n];Marshal.Copy(slot.data,frame,0,n);
                    if(audio!=null)audio.Write(frame,0,n);
                    publish(frame,Rate);lastFrame.Restart();
                }
                if(!stopping)Queue(slot);
            }
        }
        readonly System.Diagnostics.Stopwatch lastFrame=new System.Diagnostics.Stopwatch();
        void Collect(){
            Exception failure=null;
            try{
                lastFrame.Start();
                for(;;){
                    signal.WaitOne(500);
                    lock(gate){
                        Drain();
                        if(stopping){failure=stopError;break;}
                        if(lastFrame.ElapsedMilliseconds>3000)throw new IOException("麦克风已停止返回音频。");
                    }
                }
            }catch(Exception ex){failure=ex;}
            finally{lock(gate){stopping=true;ReleaseDevice();}}
            stopped(this,new StoppedEventArgs(failure));
        }
        public static Microphone Start(EventHandler<StoppedEventArgs> onStopped,Action<byte[],int> publish,string preferred,string id=null,bool keepAudio=true){
            Exception last=null;
            foreach(int rate in new[]{16000,48000,44100}){
                var selected=AudioInput.Resolve(preferred,id);
                var mic=new Microphone(rate,publish,onStopped,keepAudio);
                try{mic.Open(selected);return mic;}
                catch(Exception ex){last=ex;mic.Dispose();}
            }
            throw new InvalidOperationException("无法打开麦克风。请检查 Windows 声音输入设备和桌面应用的麦克风权限。",last);
        }
        public void Stop(){
            lock(gate){
                if(stopping||handle==IntPtr.Zero)return;
                stopping=true;
                // Reset returns every queued header, including the partially filled last one.
                uint error=waveInReset(handle);
                if(error!=0)stopError=new IOException("结束录音时设备返回错误 "+error+"。");
                signal.Set();
            }
        }
        void ReleaseDevice(){
            if(handle==IntPtr.Zero)return;
            waveInReset(handle);
            foreach(var slot in slots){
                if(slot==null)continue;
                if(slot.prepared && waveInUnprepareHeader(handle,slot.header,headerSize)!=0)continue;
                if(slot.header!=IntPtr.Zero)Marshal.FreeHGlobal(slot.header);
                if(slot.data!=IntPtr.Zero)Marshal.FreeHGlobal(slot.data);
            }
            waveInClose(handle);handle=IntPtr.Zero;
        }
        public byte[] Read(){lock(gate)return audio==null?new byte[0]:audio.ToArray();}
        public void Dispose(){
            if(disposed)return;disposed=true;
            Stop();
            if(worker!=null && worker.IsAlive && worker!=Thread.CurrentThread)worker.Join();
            lock(gate){ReleaseDevice();if(audio!=null)audio.Dispose();signal.Dispose();}
        }
    }
}
