using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace Voyage
{
    sealed class DashSource : IDisposable
    {
        sealed class Reader
        {
            public readonly DashTrack Track;
            public readonly SemaphoreSlim Gate=new SemaphoreSlim(1);
            public Queue<Unit> Samples=new Queue<Unit>();
            Task<Queue<Unit>> next;
            readonly Action<string> trace;
            readonly int budget;
            public void Reset()
            {
                Interlocked.Exchange(ref Last,0);
                Samples.Clear();
                next=null;
            }
            public int Index;
            public long Last;
            public Reader(DashTrack t,int budget,Action<string> trace)
            {
                Track=t;this.budget=budget;this.trace=trace;
            }
            public async Task<Unit> Read(CancellationToken ct)
            {
                await Gate.WaitAsync(ct);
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
                    if(next==null && Index<Track.Count && Track.Size(Index)<=budget &&
                        Samples.Count<=(Track.Audio?80:48))
                    {
                        next=Track.Fetch(Index,ct,trace);
                        // A seek can discard an in-flight task before the next read.
                        _=next.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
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
        CancellationTokenSource epoch;
        public MediaStreamSource Source {get;}
        public string Error {get;private set;}
        long cursor,initial;
        readonly bool limited;
        public bool VideoSupplied=>video.Last>0;
        public void Progress(double seconds)=>Interlocked.Exchange(ref cursor,(long)(seconds*10000000));
        public string Times => " V="+video.Last/10000+" A="+audio.Last/10000;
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
            var request=args.Request;
            if(!request.StartPosition.HasValue) return;
            var def=request.GetDeferral();
            try
            {
                int serial=Interlocked.Increment(ref seek);
                lock(sync) epoch.Cancel();
                await video.Gate.WaitAsync();
                await audio.Gate.WaitAsync();
                try
                {
                    lock(sync)
                    {
                        if(lifetime.IsCancellationRequested || serial!=seek) return;
                        epoch.Dispose();
                        epoch=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                        video.Reset(); audio.Reset();
                        // Apply resume in the initial Starting deferral. Seeking from
                        // MediaOpened could cancel the first in-flight sample and signal EOS.
                        long requested=request.StartPosition.Value.Ticks;
                        if(serial==1 && requested==0)requested=initial;
                        video.Index=video.Track.Locate(requested);
                        long actual=video.Index==0?0:video.Track.Position(video.Index);
                        Interlocked.Exchange(ref cursor,actual);
                        audio.Index=audio.Track.Locate(actual);
                        request.SetActualStartPosition(TimeSpan.FromTicks(actual));
                    }
                }
                finally { audio.Gate.Release(); video.Gate.Release(); }
            }
            catch(Exception e) { Fail(e); }
            finally { def.Complete(); }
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
            var request=args.Request;
            var def=request.GetDeferral();
            var ct=CancellationToken.None;
            try
            {
                lock(sync) ct=epoch.Token;
                var reader=request.StreamDescriptor is VideoStreamDescriptor?video:audio;
                while(limited && Interlocked.Read(ref reader.Last)>Interlocked.Read(ref cursor)+150000000L)
                    await Task.Delay(120,ct).ConfigureAwait(false);
                var u=await reader.Read(ct);
                if(u!=null && !ct.IsCancellationRequested) request.Sample=Make(u);
            }
            catch(Exception e) { if(!ct.IsCancellationRequested)Fail(e); }
            finally { def.Complete(); }
        }
        void Fail(Exception e)
        {
            if(lifetime.IsCancellationRequested) return;
            Error=e.Message;
            try { Source.NotifyError(MediaStreamSourceErrorStatus.Other); } catch { }
        }
        public void Dispose()
        {
            Source.SampleRequested-=Pull;
            Source.Starting-=Start;
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}
