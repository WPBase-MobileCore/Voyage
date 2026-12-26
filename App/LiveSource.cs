using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Streaming.Adaptive;
using Windows.UI.Xaml.Controls;
using static Voyage.Iso;

namespace Voyage
{
    sealed class Hls : IPlaybackSource
    {
        readonly Windows.Web.Http.HttpClient client=new Windows.Web.Http.HttpClient();
        public AdaptiveMediaSource Source {get;private set;}
        public async Task Open(Uri uri,CancellationToken ct)
        {
            client.DefaultRequestHeaders.Referer=new Uri("https://live.bilibili.com/");
            client.DefaultRequestHeaders.TryAppendWithoutValidation("User-Agent",Bili.Agent);
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                stop.CancelAfter(9500);
                var result=await AdaptiveMediaSource.CreateFromUriAsync(uri,client).AsTask(stop.Token);
                Source=result.MediaSource;
                if(result.Status!=AdaptiveMediaSourceCreationStatus.Success)throw new IOException(result.Status.ToString());
            }
        }
        public Task CloseAsync()
        {
            try { ((object)Source as IDisposable)?.Dispose(); }
            finally { client.Dispose(); }
            return Task.CompletedTask;
        }
    }

    // HTTP-FLV AVC/AAC. Read exactly one tag at a time and keep both queues bounded.
    sealed class FlvSource : IPlaybackSource
    {
        readonly CancellationTokenSource stop;
        readonly CancellationToken session;
        readonly CallbackFence callbacks=new CallbackFence();
        int failed,buffered;
        volatile bool closing;
        CancellationTokenRegistration abort;
        readonly System.Net.Http.HttpClient http=Cdn.Client(true);
        readonly Queue<Unit> sound=new Queue<Unit>(),picture=new Queue<Unit>();
        readonly SemaphoreSlim gate=new SemaphoreSlim(1);
        System.Net.Http.HttpResponseMessage response;
        Stream input;
        byte[] config;
        int prefix,rate,channels;
        long origin=-1;
        static readonly int[] Rates={96000,88200,64000,48000,44100,32000,24000,22050,16000,12000,11025,8000,7350};
        public MediaStreamSource Source {get;private set;}
        public FlvSource(CancellationToken ct) {session=ct;stop=CancellationTokenSource.CreateLinkedTokenSource(ct);}
        public async Task Open(Uri url)
        {
            response=await http.GetAsync(url,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,stop.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            // Interrupt an outstanding read on UWP streams which ignore ReadAsync cancellation.
            abort=stop.Token.Register(()=>{
                try {input.Dispose();}
                catch(Exception e) {PlaybackLog.Write("flv-abort",e);}
            });
            var header=await Bytes(9);
            if(header[0]!=70 || header[1]!=76 || header[2]!=86) throw new InvalidDataException("非 FLV 流");
            await Bytes((int)U32(header,5)-9+4);
            for(int i=0;i<150 && (rate==0 || config==null);i++) await Tag();
            if(rate==0 || config==null) throw new InvalidDataException("直播缺少 AVC/AAC 配置");
            Source=new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateH264()),
                new AudioStreamDescriptor(AudioEncodingProperties.CreateAac((uint)rate,(uint)channels,128000))) {CanSeek=false,BufferTime=TimeSpan.FromSeconds(1)};
            Source.SampleRequested+=Pull;
        }
        async Task<byte[]> Bytes(int n)
        {
            if(n<0 || n>4194304) throw new InvalidDataException("FLV 标签超限");
            var bytes=new byte[n];
            for(int p=0;p<n;)
            {
                stop.CancelAfter(12000);
                int read=await input.ReadAsync(bytes,p,n-p,stop.Token).ConfigureAwait(false);
                stop.CancelAfter(Timeout.Infinite);
                if(read==0) throw new EndOfStreamException();
                p+=read;
            }
            return bytes;
        }
        async Task Tag()
        {
            var h=await Bytes(11).ConfigureAwait(false);
            int n=U24(h,1);
            var b=await Bytes(n+4).ConfigureAwait(false);
            if(U32(b,n)!=11+n || n<2) throw new InvalidDataException("FLV 包长错误");
            long dts=U24(h,4)+((long)h[7]<<24);
            if(h[0]!=8 && h[0]!=9) return;
            if(b[1]==1 && origin<0) origin=dts;
            dts=Math.Max(0,dts-origin)*10000;
            if(h[0]==8 && b[0]>>4==10)
            {
                if(b[1]==0)
                {
                    if(n<4)throw new InvalidDataException("AAC 配置过短");
                    int index=(b[2]&7)*2+(b[3]>>7);
                    if(index>=Rates.Length)throw new InvalidDataException("AAC 采样率无效");
                    rate=Rates[index];channels=(b[3]>>3)&15;
                }
                else if(b[1]==1)
                {
                    var buff=new byte[n-2];Buffer.BlockCopy(b,2,buff,0,n-2);
                    buffered+=buff.Length;
                    sound.Enqueue(new Unit {Bytes=buff,Pts=dts,Dts=dts,Key=true});
                }
            }
            else if(h[0]==9 && (b[0]&15)==7 && n>=5)
            {
                if(b[1]==0) config=AvcConfig(b,5,out prefix);
                else if(b[1]==1 && config!=null)
                {
                    bool key=b[0]>>4==1;
                    long pts=dts+((U24(b,2)<<8)>>8)*10000L;
                    var frame=AnnexB(b,5,n-5,prefix,key?config:null);
                    buffered+=frame.Length;
                    picture.Enqueue(new Unit {Bytes=frame,Dts=dts,Pts=Math.Max(0,pts),Key=key});
                }
            }
            if(buffered>8*1024*1024 || sound.Count>420 || picture.Count>200) throw new InvalidDataException("直播轨道不同步");
        }
        async void Pull(MediaStreamSource src,MediaStreamSourceSampleRequestedEventArgs args)
        {
            if(!callbacks.Enter())return;
            MediaStreamSourceSampleRequestDeferral done=null;
            try
            {
                if(session.IsCancellationRequested)return;
                var req=args.Request;
                done=req.GetDeferral();
                var queue=req.StreamDescriptor is VideoStreamDescriptor?picture:sound;
                await gate.WaitAsync(stop.Token).ConfigureAwait(false);
                try
                {
                    while(queue.Count==0)await Tag().ConfigureAwait(false);
                    var unit=queue.Dequeue();
                    buffered-=unit.Bytes.Length;
                    if(!stop.IsCancellationRequested)req.Sample=DashSource.Make(unit);
                }
                finally {gate.Release();}
            }
            catch(Exception e){Fail(e);}
            finally
            {
                try { done?.Complete(); }
                catch(Exception e){Fail(e);}
                finally {callbacks.Leave();}
            }
        }
        void Fail(Exception e)
        {
            if(closing || session.IsCancellationRequested || Interlocked.Exchange(ref failed,1)!=0)return;
            PlaybackLog.Write("flv",e);
            try{Source.NotifyError(MediaStreamSourceErrorStatus.Other);}
            catch(Exception error){PlaybackLog.Write("flv-notify",error);}
        }
        public async Task CloseAsync()
        {
            closing=true;
            var drained=callbacks.Close();
            if(Source!=null)Source.SampleRequested-=Pull;
            stop.Cancel();
            await drained.ConfigureAwait(false);
            sound.Clear();picture.Clear();
            abort.Dispose();response?.Dispose();http.Dispose();gate.Dispose();stop.Dispose();
        }
    }
}
