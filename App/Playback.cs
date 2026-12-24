using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.Foundation.Metadata;
using Windows.Media.Core;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed partial class MainPage
    {
        CancellationTokenSource media=new CancellationTokenSource(),attempt;
        readonly Queue<Func<CancellationToken,Task>> plans=new Queue<Func<CancellationToken,Task>>();
        Task chat;
        IDisposable source;
        long aid,cid,ep,room;
        bool drag,opening,ended,looping;
        int generation;
        bool recovering;
        bool live=>room!=0;
        string positionKey=>"p"+api.Account+"-"+cid;
        int refreshed;
        double resume;
        readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        DateTime progress,save;
        double previous;
        static readonly int[] videoQ={16,32,64,80,112,116,120};
        static readonly int[] liveQ={80,150,250,400,10000};
        static readonly string[] videoNames={"360P","480P","720P","1080P","1080P+","高帧率","4K"};
        static readonly string[] liveNames={"流畅","高清","超清","蓝光","原画"};
        static readonly double[] rates={.5,.75,1,1.25,1.5,2};
        int quality,rate=2,subtitle=-1;
        bool Playing=>Player.CurrentState==MediaElementState.Playing;
        double Length=>Player.NaturalDuration.HasTimeSpan?Player.NaturalDuration.TimeSpan.TotalSeconds:0;

        void InitPlayback()
        {
            InitOverlay();
            InitControls();
            looping=Setting("loopPlayback",0)!=0;
            Volume.Value=Setting("volume",62);Player.Volume=Volume.Value/100;
            Volume.ValueChanged+=(s,e)=>{Player.Volume=Volume.Value/100;settings["volume"]=Volume.Value;};
            Player.MediaOpened+=(s,e)=>{
                opening=false;progress=DateTime.UtcNow;
                if(!live && Player.CanSeek && resume>1 && resume<Length-3)
                    Player.Position=TimeSpan.FromSeconds(resume);
                Note(null);
                Layout();SlideStage();
            };
            Player.CurrentStateChanged+=(s,e)=>{if(Playing){Rate();ReportWatching("active");}else if(Player.CurrentState==MediaElementState.Paused)ReportWatching("paused");ShowState();};
            Player.MediaFailed+=async(s,e)=>{
                if(media.IsCancellationRequested || Stage.Visibility!=On)return;
                await Guard(()=>Recover((source as DashSource)?.Error??e.ErrorMessage));
            };
            Player.MediaEnded+=async(s,e)=>{
                if(live)await Guard(()=>Recover("直播流结束"));
                else if(looping)await Guard(()=>Restart(0));
                else {ReportWatching("ended");ended=true;settings.Remove(positionKey);clock.Stop();barrage.Sync(0,1,false);barrage.Clear();ShowState();Reveal();}
            };
            clock.Tick+=Tick;
            Application.Current.Suspending+=(s,e)=>Remember();
        }
        void Rate()
        {
            if(live || Player.PlaybackRate==rates[rate])return;
            try {Player.PlaybackRate=rates[rate];}
            catch {Toast("当前播放源不支持此倍速");}
        }
        void Remember()
        {
            if(cid>0 && !live && !ended && Player.Position.TotalSeconds>2)settings[positionKey]=Player.Position.TotalSeconds;
        }
        async void Tick(object sender,object args)
        {
            double pos=Player.Position.TotalSeconds;
            barrage.Sync(pos,rates[rate],Playing);
            if(Playing)
            {
                if(captions.Count>0)Caption.Text=captions.FirstOrDefault(c=>c.At<=pos && pos<c.End)?.Text??"";
            }
            var now=DateTime.UtcNow;
            if(Math.Abs(pos-previous)>.15)
            {
                previous=pos;progress=now;
                if(!drag && !live && Length>0)
                {
                    Seek.Maximum=Length;Seek.Value=pos;
                    Elapsed.Text=Clock(pos);Total.Text=Clock(Length);
                }
                if((now-save).TotalSeconds>7){save=now;Remember();}
            }
            if(!recovering && (opening || Playing || Player.CurrentState==MediaElementState.Buffering)
                && (now-progress).TotalSeconds>17)await Guard(()=>Recover("播放连接停滞"));
        }
        async void Toggle(object sender,RoutedEventArgs e)
        {
            if(ended){await Guard(()=>Restart(0));return;}
            if(Playing)Player.Pause();
            else {clock.Start();progress=DateTime.UtcNow;Player.Play();}
        }
        void SeekTo(double seconds)
        {
            if(live || !Player.CanSeek || Length<=0)return;
            seconds=Math.Max(0,Math.Min(Length-.5,seconds));
            Seek.Value=seconds;Elapsed.Text=Clock(seconds);
            progress=DateTime.UtcNow;
            if(ended){_=Guard(()=>Restart(seconds));return;}
            Player.Position=TimeSpan.FromSeconds(seconds);
        }
        async Task PickSpeed(int index)
        {
            rate=index;ShowChoices();
            // Older systems can only change speed on single-file sources, so switch over to one.
            if(source is DashSource && !DashSource.Adjustable && rates[rate]!=1)await Restart();
            else Rate();
        }
        async Task PickQuality(int index)
        {
            quality=index;settings[live?"liveQuality":"videoQuality"]=(double)index;
            ShowChoices();
            await Restart();
        }
        async void Retry(object sender,RoutedEventArgs e)=>await Guard(()=>Restart());
        async Task StopMedia()
        {
            watchSource=null;ReportWatching("ended");Remember();clock.Stop();generation++;recovering=false;media.Cancel();attempt?.Cancel();
            LeaveStage();
            Stage.Visibility=Off;Composer.Visibility=Off;
            Player.Source=null;source?.Dispose();source=null;plans.Clear();
            cid=room=aid=ep=0;opening=ended=false;
            barrage.Sync(0,1,false);barrage.Load(new List<Cue>());captions.Clear();Caption.Text="";
            subtitles.Clear();subtitle=-1;
            KeepAwake();
            var old=chat;chat=null;if(old!=null)await old;
            Layout();
        }
        async Task Begin(long video,long part,long episode,long channel)
        {
            await StopMedia();
            media=new CancellationTokenSource();
            var ct=media.Token;
            aid=video;cid=part;ep=episode;room=channel;watchSource=CurrentVideoShare;
            quality=(int)Setting(live?"liveQuality":"videoQuality",live?1:2);
            Seek.Value=0;Elapsed.Text=Total.Text=Clock(0);
            Timeline.Visibility=live?Off:On;LiveLabel.Visibility=live?On:Off;LiveLabel.Text="直播中";
            Composer.Visibility=On;
            Draft.PlaceholderText=ShotDraft.PlaceholderText=live?"发送直播弹幕":"发个弹幕吧";
            Draft.MaxLength=ShotDraft.MaxLength=live?30:100;
            Stage.Visibility=On;ShowChoices();
            EnterStage();
            Layout();
            Note("正在获取播放源…",true);
            barrage.Load(new List<Cue>(),live);
            if(live)
            {
                var wire=new Chat(api);
                int received=0;
                wire.Message+=m=>{
                    if(ct.IsCancellationRequested)return;
                    barrage.Receive(new Cue{Text=m.Text,Mode=m.Mode,Size=m.Size,Color=m.Color});
                    LiveLabel.Text="直播中 · 弹幕 "+(++received);
                };
                wire.State+=text=>{if(!ct.IsCancellationRequested && received==0)LiveLabel.Text="直播中 · "+text;};
                chat=wire.Run(room,ct);
            }
            else _=Extras(aid,cid,ct);
            await Restart(live?0:Setting(positionKey,0));
        }
        Task Restart()=>Restart(!live && Player.Position.TotalSeconds>1?Player.Position.TotalSeconds:resume);
        async Task Restart(double from)
        {
            if(media.IsCancellationRequested)return;
            // Clearing the source first keeps Recover from reading the old position back as the resume point.
            Player.Source=null;
            resume=from;ended=false;
            refreshed=0;plans.Clear();clock.Start();await Recover(null);
        }
        // MFVideoFormat_HEVC and AV01 FOURCC GUIDs. Keep WinRT types inside the gated call.
        static async Task<JToken> Extension(JToken data,int q)
        {
            foreach(var rep in (data.SelectToken("dash.video") as JArray??new JArray()).OrderByDescending(r=>(int)r["id"]))
            {
                if((int)rep["id"]>q)continue;
                var codec=(string)rep["codecs"]??"";
                var guid=codec.StartsWith("av01")?"31305641":codec.StartsWith("hev") || codec.StartsWith("hvc")?"43564548":null;
                if(guid==null)continue;
                var decoders=await new CodecQuery().FindAllAsync(CodecKind.Video,CodecCategory.Decoder,guid+"-0000-0010-8000-00AA00389B71");
                if(decoders.Count>0)return rep;
            }
            return null;
        }
        async Task Plans(CancellationToken ct)
        {
            if(live)
            {
                var list=await api.LiveUrls(room,liveQ[quality],ct);
                ct.ThrowIfCancellationRequested();
                foreach(var url in list)
                {
                    plans.Enqueue(async token=>{
                        if(url.AbsolutePath.EndsWith(".flv"))
                        {
                            var flv=new FlvSource(token);source=flv;
                            await flv.Open(url);token.ThrowIfCancellationRequested();
                            Player.SetMediaStreamSource(flv.Source);
                        }
                        else
                        {
                            var hls=await Hls.Open(url,token);token.ThrowIfCancellationRequested();
                            Player.SetMediaStreamSource(hls);
                        }
                    });
                }
                return;
            }
            int q=videoQ[quality];
            var a=aid;var c=cid;var episode=ep;
            JToken data=null;
            Func<bool,CancellationToken,Task> open=async(extended,token)=>{
                if(data==null)data=await api.Player(a,c,q,true,token,episode);
                var video=extended?await Extension(data,q):Cdn.Select(data,false,q);
                if(video==null)throw new Fault(Failure.Media,"没有匹配的解码器");
                var audio=Cdn.Select(data,true,q);
                var v=await DashTrack.Open(video,false,token);
                var sound=await DashTrack.Open(audio,true,token);
                token.ThrowIfCancellationRequested();
                var dash=new DashSource(v,sound,token);source=dash;
                Player.SetMediaStreamSource(dash.Source);
            };
            if(DashSource.Adjustable || rates[rate]==1)
            {
                if(ApiInformation.IsMethodPresent("Windows.Media.Core.CodecQuery","FindAllAsync"))
                    plans.Enqueue(t=>open(true,t));
                plans.Enqueue(t=>open(false,t));
            }
            plans.Enqueue(async token=>{
                var progressive=await api.Player(a,c,q,false,token,episode);
                token.ThrowIfCancellationRequested();
                var item=progressive.SelectToken("durl[0]");
                if(item==null)throw new Fault(Failure.Media,"当前清晰度没有兼容的单文件地址");
                foreach(var url in Cdn.Urls(item))
                    plans.Enqueue(t=>{Player.Source=url;return Task.CompletedTask;});
                if(plans.Count==0)throw new Fault(Failure.Media,"无备用地址");
                await plans.Dequeue()(token);
            });
        }
        async Task Recover(string reason)
        {
            if(recovering || media.IsCancellationRequested)return;
            var run=++generation;
            recovering=true;var ct=media.Token;
            try
            {
                if(!live && Player.Position.TotalSeconds>1)resume=Player.Position.TotalSeconds;
                while(!ct.IsCancellationRequested)
                {
                    attempt?.Cancel();source?.Dispose();source=null;
                    Player.Source=null;
                    if(plans.Count==0 && refreshed>=2)
                    {
                        opening=false;clock.Stop();
                        Note("暂时无法播放，可以换个清晰度或重试\n"+reason,false);return;
                    }
                    Note(reason==null?"正在获取播放源…":"正在切换播放源…",true);
                    try
                    {
                        if(plans.Count==0){refreshed++;await Plans(ct);}
                        ct.ThrowIfCancellationRequested();
                        if(plans.Count==0)throw new Fault(Failure.Media,"没有可用直播源");
                        attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        attempt.CancelAfter(25000);
                        opening=true;progress=DateTime.UtcNow;
                        await plans.Dequeue()(attempt.Token);
                        ct.ThrowIfCancellationRequested();attempt.CancelAfter(Timeout.Infinite);
                        Player.Play();return;
                    }
                    catch(Exception ex) when(!ct.IsCancellationRequested){reason=ex.Message;}
                }
            }
            finally {if(generation==run)recovering=false;}
        }
        async void Send(object sender,RoutedEventArgs e)=>await SendDanmaku(Draft);
        bool sending;
        async Task<bool> SendDanmaku(TextBox box)
        {
            var text=box.Text.Trim();
            if(sending || text=="" || (!live && cid==0))return false;
            if(api.Account==""){Toast("登录后才能发弹幕");return false;}
            bool sent=false;
            sending=true;SendButton.IsEnabled=false;
            try
            {
                await Guard(async()=>{
                    // Live messages come back through the chat connection; a video only shows them after a reload.
                    if(live)await api.Say(room,text,media.Token);
                    else {await api.Danmaku(aid,cid,Player.Position.TotalSeconds,text,media.Token);barrage.Receive(new Cue{Text=text});}
                    box.Text="";sent=true;Toast("弹幕已发送");
                });
            }
            finally {sending=false;SendButton.IsEnabled=true;}
            return sent;
        }
    }
}
