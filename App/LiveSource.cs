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
    public static class Hls
    {
        public static async Task<AdaptiveMediaSource> Open(Uri uri,CancellationToken ct)
        {
            var h=new Windows.Web.Http.HttpClient();
            h.DefaultRequestHeaders.Referer=new Uri("https://live.bilibili.com/");
            h.DefaultRequestHeaders.TryAppendWithoutValidation("User-Agent",Bili.Agent);
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                stop.CancelAfter(9500);
                var result=await AdaptiveMediaSource.CreateFromUriAsync(uri,h).AsTask(stop.Token);
                if(result.Status!=AdaptiveMediaSourceCreationStatus.Success) throw new IOException(uri.Host+" "+result.Status);
                return result.MediaSource;
            }
        }
    }

    // HTTP-FLV AVC/AAC. Read exactly one tag at a time and keep both queues bounded.
    sealed class FlvSource : IDisposable
    {
        readonly CancellationTokenSource stop;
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
        public FlvSource(CancellationToken ct) {stop=CancellationTokenSource.CreateLinkedTokenSource(ct);}
        public async Task Open(Uri url)
        {
            response=await http.GetAsync(url,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,stop.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            stop.Token.Register(input.Dispose);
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
                    int index=(b[2]&7)*2+(b[3]>>7);
                    rate=Rates[index];channels=(b[3]>>3)&15;
                }
                else if(b[1]==1)
                {
                    var buff=new byte[n-2];Buffer.BlockCopy(b,2,buff,0,n-2);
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
                    picture.Enqueue(new Unit {Bytes=AnnexB(b,5,n-5,prefix,key?config:null),Dts=dts,Pts=Math.Max(0,pts),Key=key});
                }
            }
            if(sound.Count>420 || picture.Count>200) throw new InvalidDataException("直播轨道不同步");
        }
        async void Pull(MediaStreamSource src,MediaStreamSourceSampleRequestedEventArgs args)
        {
            var req=args.Request;
            var done=req.GetDeferral();
            try
            {
                var queue=req.StreamDescriptor is VideoStreamDescriptor?picture:sound;
                await gate.WaitAsync(stop.Token);
                try
                {
                    while(queue.Count==0) await Tag();
                    req.Sample=DashSource.Make(queue.Dequeue());
                }
                finally {gate.Release();}
            }
            catch {if(!disposed)try{src.NotifyError(MediaStreamSourceErrorStatus.Other);}catch{}}
            finally {done.Complete();}
        }
        volatile bool disposed;
        public void Dispose()
        {
            disposed=true;
            if(Source!=null) Source.SampleRequested-=Pull;
            stop.Cancel();http.Dispose();input?.Dispose();response?.Dispose();
        }
    }
}
