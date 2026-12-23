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
            public int Index;
            public long Last;
            public Reader(DashTrack t) { Track=t; }
            public async Task<Unit> Read(CancellationToken ct)
            {
                await Gate.WaitAsync(ct);
                try
                {
                    if(Samples.Count==0)
                    {
                        if(Index>=Track.Count) return null;
                        var queue=await Track.Fetch(Index,ct);
                        ct.ThrowIfCancellationRequested();
                        Samples=queue;Index++;
                    }
                    var unit=Samples.Dequeue();
                    Last=unit.Pts;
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
        public string Times => " V="+video.Last/10000+" A="+audio.Last/10000;
        public DashSource(DashTrack v,DashTrack a,CancellationToken ct)
        {
            video=new Reader(v);audio=new Reader(a);
            lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
            epoch=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var props=VideoEncodingProperties.CreateH264();
            if(v.Codec!="H264")props.Subtype=v.Codec;
            props.Width=(uint)v.Width; props.Height=(uint)v.Height;
            picture=new VideoStreamDescriptor(props);
            var sound=new AudioStreamDescriptor(AudioEncodingProperties.CreateAac((uint)a.Rate,(uint)a.Channels,128000));
            Source=new MediaStreamSource(picture,sound){Duration=TimeSpan.FromTicks(Math.Max(v.Length,a.Length)),CanSeek=true,BufferTime=TimeSpan.FromSeconds(2)};
            if(Adjustable)AllowSpeed(Source);
            Source.Starting+=Start;
            Source.SampleRequested+=Pull;
        }
        // Without this declaration (added in 15063) the system accepts a playback rate but keeps playing at normal speed.
        internal static readonly bool Adjustable=Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Media.Core.MediaStreamSource","MaxSupportedPlaybackRate");
        static void AllowSpeed(MediaStreamSource source){source.MaxSupportedPlaybackRate=2;}
        async void Start(MediaStreamSource sender,MediaStreamSourceStartingEventArgs args)
        {
            var request=args.Request;
            if(!request.StartPosition.HasValue) return;
            var def=request.GetDeferral();
            try
            {
                lock(sync) epoch.Cancel();
                await video.Gate.WaitAsync();
                await audio.Gate.WaitAsync();
                try
                {
                    lock(sync)
                    {
                        if(lifetime.IsCancellationRequested) return;
                        epoch.Dispose();
                        epoch=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                        video.Samples.Clear(); audio.Samples.Clear();
                        video.Index=video.Track.Locate(request.StartPosition.Value.Ticks);
                        long actual=video.Index==0?0:video.Track.Position(video.Index);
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
            try
            {
                CancellationToken ct;
                lock(sync) ct=epoch.Token;
                var u=await (request.StreamDescriptor is VideoStreamDescriptor?video:audio).Read(ct);
                if(u!=null && !ct.IsCancellationRequested) request.Sample=Make(u);
            }
            catch(OperationCanceledException) { }
            catch(Exception e) { Fail(e); }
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
        }
    }
}
