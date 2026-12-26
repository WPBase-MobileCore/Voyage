using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace Voyage
{
    interface IPlaybackSource { Task CloseAsync(); }

    sealed class DashSource : IPlaybackSource
    {
        sealed class Reader
        {
            public readonly DashTrack Track;
            public readonly SemaphoreSlim Gate=new SemaphoreSlim(1);
            public Queue<Unit> Samples=new Queue<Unit>();
            Task<Queue<Unit>> next;
            readonly Action<string> trace;
            readonly int budget;
            public async Task Drain()
            {
                Interlocked.Exchange(ref Last,0);
                Samples.Clear();
                var pending=next;
                next=null;
                if(pending==null)return;
                try { (await pending.ConfigureAwait(false)).Clear(); }
                catch(OperationCanceledException) {}
                catch(Exception e) { PlaybackLog.Write("discard-prefetch",e); }
            }
            public int Index;
            public long Last;
            public Reader(DashTrack t,int budget,Action<string> trace)
            {
                Track=t;this.budget=budget;this.trace=trace;
            }
            public async Task<Unit> Read(CancellationToken ct)
            {
                await Gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if(Samples.Count==0)
                    {
                        if(Index>=Track.Count) return null;
                        var fetch=next??Track.Fetch(Index,ct,trace);
                        next=null;
                        var queue=await fetch.ConfigureAwait(false);
                        ct.ThrowIfCancellationRequested();
                        Samples=queue;Index++;
                    }
                    if(!ct.IsCancellationRequested && next==null && Index<Track.Count && Track.Size(Index)<=budget &&
                        Samples.Count<=(Track.Audio?80:48))
                    {
                        next=Track.Fetch(Index,ct,trace);
                    }
                    var unit=Samples.Dequeue();
                    Interlocked.Exchange(ref Last,unit.Pts);
                    return unit;
                }
                finally { Gate.Release(); }
            }
        }
        readonly Reader audio,video;
        readonly CancellationTokenSource lifetime;
        readonly VideoStreamDescriptor picture;
        readonly object sync=new object();
        readonly CallbackFence callbacks=new CallbackFence();
        readonly SemaphoreSlim starting=new SemaphoreSlim(1);
        CallbackFence samples=new CallbackFence();
        volatile string failure;
        CancellationTokenSource epoch;
        public MediaStreamSource Source {get;}
        public string Error=>failure;
        long cursor,initial;
        readonly bool limited;
        public bool VideoSupplied=>Interlocked.Read(ref video.Last)>0;
        public void Progress(double seconds)=>Interlocked.Exchange(ref cursor,(long)(seconds*10000000));
        public string Times => " V="+Interlocked.Read(ref video.Last)/10000+" A="+Interlocked.Read(ref audio.Last)/10000;
        public DashSource(DashTrack v,DashTrack a,CancellationToken ct,bool low=false,Action<string> trace=null,double resume=0,bool speed=true)
        {
            limited=low;initial=resume>0 && resume*10000000<v.Length?(long)(resume*10000000):0;
            video=new Reader(v,low?1024*1024:3145728,trace);audio=new Reader(a,262144,trace);
            lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
            epoch=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var props=VideoEncodingProperties.CreateH264();
            if(v.Codec!="H264")props.Subtype=v.Codec;
            props.Width=(uint)v.Width; props.Height=(uint)v.Height;
            picture=new VideoStreamDescriptor(props);
            var sound=new AudioStreamDescriptor(AudioEncodingProperties.CreateAac((uint)a.Rate,(uint)a.Channels,128000));
            Source=new MediaStreamSource(picture,sound){Duration=TimeSpan.FromTicks(Math.Max(v.Length,a.Length)),CanSeek=true,BufferTime=TimeSpan.FromSeconds(low?1:2)};
            if(speed && Adjustable)AllowSpeed(Source);
            Source.Starting+=Start;
            Source.SampleRequested+=Pull;
        }
        // Without this declaration (added in 15063) the system accepts a playback rate but keeps playing at normal speed.
        internal static readonly bool Adjustable=Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Media.Core.MediaStreamSource","MaxSupportedPlaybackRate");
        static void AllowSpeed(MediaStreamSource source){source.MaxSupportedPlaybackRate=2;}
        int seek;
        async void Start(MediaStreamSource sender,MediaStreamSourceStartingEventArgs args)
        {
            if(!callbacks.Enter())return;
            MediaStreamSourceStartingRequestDeferral def=null;
            var ct=lifetime.Token;
            try
            {
                var request=args.Request;
                if(ct.IsCancellationRequested || !request.StartPosition.HasValue)return;
                def=request.GetDeferral();
                int serial=Interlocked.Increment(ref seek);
                await starting.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if(serial!=seek)return;
                    // Retire the entire epoch, including pulls waiting on the low
                    // memory throttle and sample deferrals outside the reader gates.
                    var idle=samples.Close();
                    epoch.Cancel();
                    await idle.ConfigureAwait(false);
                    await Task.WhenAll(video.Drain(),audio.Drain()).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if(serial!=seek)return;
                    long requested=request.StartPosition.Value.Ticks;
                    if(serial==1 && requested==0)requested=initial;
                    video.Index=video.Track.Locate(requested);
                    long actual=video.Index==0?0:video.Track.Position(video.Index);
                    Interlocked.Exchange(ref cursor,actual);
                    audio.Index=audio.Track.Locate(actual);
                    lock(sync)
                    {
                        epoch.Dispose();
                        epoch=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        samples=new CallbackFence();
                    }
                    request.SetActualStartPosition(TimeSpan.FromTicks(actual));
                }
                finally { starting.Release(); }
            }
            catch(Exception e) { if(!ct.IsCancellationRequested)Fail(e); }
            finally
            {
                try { def?.Complete(); }
                catch(Exception e) { if(!ct.IsCancellationRequested)Fail(e); }
                finally { callbacks.Leave(); }
            }
        }
        internal static MediaStreamSample Make(Unit u)
        {
            var sample=MediaStreamSample.CreateFromBuffer(u.Bytes.AsBuffer(),TimeSpan.FromTicks(u.Pts));
            sample.KeyFrame=u.Key;
            sample.DecodeTimestamp=TimeSpan.FromTicks(u.Dts);
            if(u.Duration>0) sample.Duration=TimeSpan.FromTicks(u.Duration);
            return sample;
        }
        async void Pull(MediaStreamSource sender,MediaStreamSourceSampleRequestedEventArgs args)
        {
            if(!callbacks.Enter())return;
            MediaStreamSourceSampleRequestDeferral def=null;
            CallbackFence lease=null;
            var ct=lifetime.Token;
            try
            {
                lock(sync)
                {
                    if(!samples.Enter())return;
                    lease=samples;ct=epoch.Token;
                }
                if(ct.IsCancellationRequested)return;
                var request=args.Request;
                def=request.GetDeferral();
                var reader=request.StreamDescriptor is VideoStreamDescriptor?video:audio;
                while(limited && Interlocked.Read(ref reader.Last)>Interlocked.Read(ref cursor)+150000000L)
                    await Task.Delay(120,ct).ConfigureAwait(false);
                var u=await reader.Read(ct).ConfigureAwait(false);
                if(u!=null && !ct.IsCancellationRequested)
                {
                    var sample=Make(u);
                    if(!ct.IsCancellationRequested)request.Sample=sample;
                }
            }
            catch(Exception e) { if(!ct.IsCancellationRequested)Fail(e); }
            finally
            {
                try { def?.Complete(); }
                catch(Exception e) { if(!ct.IsCancellationRequested)Fail(e); }
                finally { lease?.Leave();callbacks.Leave(); }
            }
        }
        void Fail(Exception e)
        {
            lock(sync)
            {
                if(lifetime.IsCancellationRequested || failure!=null)return;
                failure=e.GetType().Name;
            }
            PlaybackLog.Write("dash",e);
            try { Source.NotifyError(MediaStreamSourceErrorStatus.Other); }
            catch(Exception error) { PlaybackLog.Write("dash-notify",error); }
        }
        public async Task CloseAsync()
        {
            var drained=callbacks.Close();
            Source.SampleRequested-=Pull;
            Source.Starting-=Start;
            lifetime.Cancel();
            await drained.ConfigureAwait(false);
            await Task.WhenAll(video.Drain(),audio.Drain()).ConfigureAwait(false);
            video.Gate.Dispose();audio.Gate.Dispose();starting.Dispose();
            epoch.Dispose();lifetime.Dispose();
        }
    }
}
