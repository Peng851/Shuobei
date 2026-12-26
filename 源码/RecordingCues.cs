using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Shuobei {
    internal class RecordingCues : IDisposable {
        [DllImport("winmm.dll",EntryPoint="PlaySoundW",ExactSpelling=true)]
        static extern bool PlaySound(IntPtr wav,IntPtr module,uint flags);
        GCHandle start, end;
        public RecordingCues(){
            start=Load("record-start.wav");
            try{end=Load("record-end.wav");}catch{start.Free();throw;}
        }
        static GCHandle Load(string name){
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using(var reader=new BinaryReader(source)){
                return GCHandle.Alloc(reader.ReadBytes(checked((int)source.Length)),GCHandleType.Pinned);
            }
        }
        internal virtual bool Play(bool starting){
            // SND_MEMORY | SND_NODEFAULT | SND_ASYNC. Samples stay pinned until playback stops.
            return PlaySound((starting?start:end).AddrOfPinnedObject(),IntPtr.Zero,0x0004|0x0002|0x0001);
        }
        public void Dispose(){
            if(!start.IsAllocated)return;
            PlaySound(IntPtr.Zero,IntPtr.Zero,0);
            start.Free();end.Free();
        }
    }
}
