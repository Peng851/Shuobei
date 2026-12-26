using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;

namespace Shuobei {
    // Only transport sessions that accepted our pause can be resumed.
    internal sealed class MediaPause {
        sealed class Cycle {
            internal volatile bool Ended;
            internal GlobalSystemMediaTransportControlsSession[] Paused;
        }
        readonly Func<Task<GlobalSystemMediaTransportControlsSession[]>> sessions;
        Task transition=Task.FromResult(0);
        Cycle active;

        internal MediaPause():this(GetSessions){}
        internal MediaPause(Func<Task<GlobalSystemMediaTransportControlsSession[]>> getSessions){sessions=getSessions;}
        static async Task<T> Result<T>(IAsyncOperation<T> operation,CancellationToken token){
            var done=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed=(op,status)=>{
                try{done.TrySetResult(op.GetResults());}
                catch(Exception ex){done.TrySetException(ex);}
            };
            using(token.Register(()=>{
                done.TrySetCanceled();
                try{((IAsyncInfo)operation).Cancel();}catch(Exception){}
            }))return await done.Task.ConfigureAwait(false);
        }
        internal static async Task<GlobalSystemMediaTransportControlsSession[]> GetSessions(){
            using(var deadline=new CancellationTokenSource(2500)){
                var manager=await Result(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(),deadline.Token).ConfigureAwait(false);
                return manager.GetSessions().ToArray();
            }
        }
        // Begin and End are called on the UI thread. Transport requests run off that thread.
        internal void Begin(){
            if(active!=null)return;
            var cycle=active=new Cycle();
            transition=transition.ContinueWith(async ignored=>{
                try{
                    if(cycle.Ended)return;
                    var all=await sessions().ConfigureAwait(false);
                    var paused=await Task.WhenAll(all.Select(s=>Pause(s,cycle))).ConfigureAwait(false);
                    cycle.Paused=paused.Where(s=>s!=null).ToArray();
                }catch(Exception){ /* Windows media controls may be unavailable. */ }
            },TaskScheduler.Default).Unwrap();
        }
        static async Task<GlobalSystemMediaTransportControlsSession> Pause(GlobalSystemMediaTransportControlsSession session,Cycle cycle){
            try{
                var info=session.GetPlaybackInfo();
                if(cycle.Ended || info.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ||
                    !info.Controls.IsPauseEnabled)return null;
                using(var deadline=new CancellationTokenSource(2500)){
                    if(!await Result(session.TryPauseAsync(),deadline.Token).ConfigureAwait(false))return null;
                    // Some players acknowledge the request before publishing their paused state.
                    for(int i=0;i<16 && session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;i++)
                        await Task.Delay(50).ConfigureAwait(false);
                    return session;
                }
            }catch(Exception){ /* The player can exit while its controls are being queried. */ }
            return null;
        }
        internal Task Settled {get{return transition;}}
        internal void End(){
            var cycle=active;
            if(cycle==null)return;
            cycle.Ended=true;active=null;
            transition=transition.ContinueWith(async ignored=>{
                if(cycle.Paused!=null)await Task.WhenAll(cycle.Paused.Select(Resume)).ConfigureAwait(false);
            },TaskScheduler.Default).Unwrap();
        }
        static async Task Resume(GlobalSystemMediaTransportControlsSession session){
            try{
                var info=session.GetPlaybackInfo();
                if(info.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused || !info.Controls.IsPlayEnabled)return;
                using(var deadline=new CancellationTokenSource(2500)){
                    await Result(session.TryPlayAsync(),deadline.Token).ConfigureAwait(false);
                }
            }catch(Exception){ /* A closed or disconnected player needs no restoration. */ }
        }
    }
}
