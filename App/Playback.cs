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

        MediaElement Player=>(MediaElement)VideoSurface.Child;
        bool paused,waitingNetwork,confirmed;
        string codec="",format="";
        int actual=-1;
        double samplePosition;
        DateTime sent;
        readonly Dictionary<int,string> offered=new Dictionary<int,string>();
        readonly HashSet<int> failedQuality=new HashSet<int>();
        readonly Queue<string> events=new Queue<string>();
        readonly object traceLock=new object();
        void Trace(string line)
        {
            lock(traceLock)
            {
                if(events.Count>=120)events.Dequeue();
                events.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss.fff")+" "+line);
            }
        }
        bool writing;
        async void SaveTrace()
        {
            if(writing)return;
            writing=true;
            try
            {
                string[] lines;
                lock(traceLock)lines=events.ToArray();
                var file=await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("player.log",Windows.Storage.CreationCollisionOption.ReplaceExisting);
                await Windows.Storage.FileIO.WriteLinesAsync(file,lines);
            }
            catch(Exception){}
            finally{writing=false;}
        }
        string FailureKey(string name)=>"decode."+Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamilyVersion+"."+name;
        bool Blocked(string name)=>Setting(FailureKey(name),0)>Bili.Now;
        void InitPlayback()
        {
            InitOverlay();InitControls();InitProgress();
            looping=Setting("loopPlayback",0)!=0;
            Volume.Value=Setting("volume",62);Player.Volume=Volume.Value/100;
            Volume.ValueChanged+=(s,e)=>{Player.Volume=Volume.Value/100;settings["volume"]=Volume.Value;};
            clock.Tick+=Tick;
        }
        // MediaElement events carry no source identity. Bind a surface to exactly one
        // attempt. Paging, resizing and entering full screen never change the surface.
        Action detach;
        void ClearSource()
        {
            detach?.Invoke();detach=null;
            Player.Source=null;
            source?.Dispose();source=null;
        }
        MediaElement BindPlayer(CancellationToken token)
        {
            var p=new MediaElement{AutoPlay=false,Stretch=Stretch.Uniform,Volume=Volume.Value/100};
#if VOYAGE_TEST
            if(Smoke.Automated)p.IsMuted=true;
#endif
            VideoSurface.Child=p;
            Func<bool> valid=()=>!token.IsCancellationRequested && p==Player && !ended;
            RoutedEventHandler opened=(s,e)=>{
                if(!valid() || !opening)return;
                opening=false;progress=DateTime.UtcNow;
                if(!live && !(source is DashSource) && p.CanSeek && resume>0 && resume<Length)p.Position=TimeSpan.FromSeconds(resume);
                previous=samplePosition=p.Position.TotalSeconds;
                Trace("opened "+format+" "+codec+" "+p.NaturalVideoWidth+"x"+p.NaturalVideoHeight);
                if(paused)p.Pause();else p.Play();
                Rate();Note(null);Layout();ShowChoices();SaveTrace();
            };
            RoutedEventHandler changed=(s,e)=>{
                if(!valid())return;
                Trace("state "+p.CurrentState);
                if(Playing && paused)p.Pause();
                else if(Playing){Rate();ReportWatching("active");}
                else if(p.CurrentState==MediaElementState.Paused && paused)ReportWatching("paused");
                ShowState();
            };
            ExceptionRoutedEventHandler failed=async(s,e)=>{
                if(!valid())return;
                await Task.Yield();
                if(!valid())return;
                var dash=source as DashSource;
                var error=e.ErrorMessage??"";
                bool decode=dash!=null && dash.Error==null && Online();
#if VOYAGE_TEST
                if(Smoke.Automated && format=="DASH" && codec=="HEVC" && dash==null)decode=true;
#endif
                Trace((decode?"decoder ":"source ")+System.Text.RegularExpressions.Regex.Match(error,@"0x[0-9a-fA-F]+").Value);
                if(decode)RejectDecoder();
                await Guard(()=>Recover(decode?"系统解码失败":"媒体连接失败"));
            };
            RoutedEventHandler finished=async(s,e)=>{
                if(!valid() || opening)return;
                if(live){await Guard(()=>Recover("直播流结束"));return;}
                if((source as DashSource)?.Error!=null || (Length>0 && p.Position.TotalSeconds<Length-3 && previous<Length-3))
                {await Guard(()=>Recover("播放提前中断"));return;}
                if(confirmed)
                {
                    watchedSecond=(int)Math.Max(previous,Math.Max(p.Position.TotalSeconds,Length));
                    watchedAt=Bili.Now;advanced=true;Remember(true);
                }
                ended=true;ReportWatching("ended");clock.Stop();Trace("ended");SaveTrace();
                barrage.Sync(0,1,false);barrage.Clear();ShowState();Reveal();
                if(looping)await Guard(()=>Restart(0));
            };
            p.MediaOpened+=opened;p.CurrentStateChanged+=changed;
            p.MediaFailed+=failed;p.MediaEnded+=finished;
            detach=()=>{
                p.MediaOpened-=opened;p.CurrentStateChanged-=changed;
                p.MediaFailed-=failed;p.MediaEnded-=finished;
            };
            return p;
        }
        void RejectDecoder()
        {
            if(codec=="HEVC" || codec=="AV1")
            {
#if VOYAGE_TEST
                if(!Smoke.Automated)
#endif
                settings[FailureKey(codec)]=(double)(Bili.Now+7*86400);
                Trace("disabled "+codec);
            }
            else if(actual>=0 && format=="DASH")failedQuality.Add(actual);
            SaveTrace();
        }
        void Rate()
        {
            if(live || Player.PlaybackRate==rates[rate])return;
            try {Player.PlaybackRate=rates[rate];}
            catch {Toast("当前播放源不支持此倍速");}
        }
        async void Tick(object sender,object args)
        {
            if(recovering || ended || media.IsCancellationRequested || waitingNetwork || !clock.IsEnabled)return;
            double pos=Player.Position.TotalSeconds;
            var now=DateTime.UtcNow;
            (source as DashSource)?.Progress(pos);
            barrage.Sync(pos,rates[rate],Playing);
            if(Playing && !opening && !paused)
            {
                if(captions.Count>0)Caption.Text=captions.FirstOrDefault(c=>c.At<=pos && pos<c.End)?.Text??"";
                double delta=pos-samplePosition;
                if(delta>0 && delta<2 && Player.NaturalVideoWidth>0)
                {
                    if(!confirmed)
                    {
                        confirmed=true;Trace("decoded "+codec+" q="+actual);
                        if(!live && actual>=0)offered[actual]=codec;
                        ShowChoices();SaveTrace();
                    }
                    if(!live && pos>=1)
                    {
                        advanced=true;watchedSecond=(int)pos;watchedAt=Bili.Now;
                    }
                }
                if(!live && !confirmed && pos>samplePosition && Player.NaturalVideoWidth==0 && (now-progress).TotalSeconds>5)
                {RejectDecoder();await Guard(()=>Recover("视频解码失败"));return;}
            }
            samplePosition=pos;
            if(Math.Abs(pos-previous)>.15)
            {
                previous=pos;if(Player.NaturalVideoWidth>0)progress=now;
                if(!drag && !live && Length>0)
                {
                    Seek.Maximum=Length;Seek.Value=pos;
                    Elapsed.Text=Clock(pos);Total.Text=Clock(Length);
                }
                if((now-save).TotalSeconds>7){save=now;Remember(false,false);}
            }
            if((now-sent).TotalSeconds>=30){sent=now;Remember();_=SyncHistory();SaveTrace();}
            if(!drag && (opening || !paused) && (now-progress).TotalSeconds>17)
                await Guard(()=>Recover("播放连接停滞"));
        }
        async void Toggle(object sender,RoutedEventArgs e)
        {
            if(ended){paused=false;await Guard(()=>Restart(0));return;}
            paused=!paused;
            Trace(paused?"user pause":"user play");
            if(paused){Remember();_=SyncHistory();if(!opening && !recovering)Player.Pause();}
            else if(!clock.IsEnabled)await Guard(()=>Restart());
            else {progress=DateTime.UtcNow;if(!opening && !recovering)Player.Play();}
            ShowState();
        }
        void SeekTo(double seconds)
        {
            if(live || !Player.CanSeek || Length<=0)return;
            seconds=Math.Max(0,Math.Min(Length-.5,seconds));
            Seek.Value=seconds;Elapsed.Text=Clock(seconds);
            progress=DateTime.UtcNow;
            if(ended){_=Guard(()=>Restart(seconds));return;}
            Trace("seek "+(int)seconds);samplePosition=resume=seconds;
            Player.Position=TimeSpan.FromSeconds(seconds);
        }
        async Task PickSpeed(int index)
        {
            Trace("rate "+index);rate=index;ShowChoices();
            // Older systems can only change speed on single-file sources, so switch over to one.
            if(source is DashSource && !CanAdjust && rates[rate]!=1)await Restart();
            else Rate();
        }
        async Task PickQuality(int index)
        {
            Trace("quality "+index);quality=index;
#if VOYAGE_TEST
            if(!Smoke.Automated)
#endif
            settings[live?"liveQuality":"videoQuality"]=(double)index;
            ShowChoices();
            await Restart();
        }
        async void Retry(object sender,RoutedEventArgs e)=>await Guard(()=>Restart());
        async Task StopMedia()
        {
            watchSource=null;ReportWatching("ended");
            Remember();_=SyncHistory();Trace("stop");SaveTrace();
            clock.Stop();generation++;recovering=false;media.Cancel();attempt?.Cancel();
            waitingNetwork=false;drag=false;gestureSeek=gestureVolume=-1;GestureHint.Visibility=Off;
            LeaveStage();
            Stage.Visibility=Off;Composer.Visibility=Off;
            ClearSource();plans.Clear();
            attempt?.Dispose();attempt=null;
            cid=room=aid=ep=0;opening=ended=paused=confirmed=advanced=false;
            watchedAt=watchedSecond=0;actual=-1;offered.Clear();failedQuality.Clear();
            barrage.Sync(0,1,false);barrage.Load(new List<Cue>());captions.Clear();Caption.Text="";
            subtitles.Clear();subtitle=-1;
            KeepAwake();
            var old=chat;chat=null;
            if(videoShareHandler!=null)
            {
                Windows.ApplicationModel.DataTransfer.DataTransferManager.GetForCurrentView().DataRequested-=videoShareHandler;
                videoShareHandler=null;
            }
            Layout();
            if(old!=null)try{await old;}catch(OperationCanceledException){}
        }
        async Task Begin(long video,long part,long episode,long channel,int number=1,string name=null,string image=null,double hint=0)
        {
            int ticket=navigation,serial=generation+1;
            await StopMedia();
            if(ticket!=navigation || generation!=serial || page.IsCancellationRequested)return;
            partNumber=number;partName=name;cover=image;sent=save=DateTime.UtcNow;
            media.Dispose();media=new CancellationTokenSource();
            var ct=media.Token;
            aid=video;cid=part;ep=episode;room=channel;watchSource=CurrentVideoShare;
            quality=(int)Setting(live?"liveQuality":"videoQuality",live?1:2);
#if VOYAGE_TEST
            if(Smoke.Automated)quality=live?1:2;
#endif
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
            WatchPoint item;
            Trace("start "+(live?"live":"video")+" mobile="+mobile+" adjustable="+DashSource.Adjustable);
#if VOYAGE_TEST
            if(Smoke.Automated){await Restart(0);return;}
#endif
            await Restart(live?0:points.TryGetValue(cid,out item)?item.Resume:hint>0?hint:Setting(positionKey,0));
        }
        double Position=>!live && !opening && !ended && Player.Position.TotalSeconds>0?Player.Position.TotalSeconds:resume;
        Task Restart()=>Restart(ended?0:Position);
        async Task Restart(double from)
        {
            if(media.IsCancellationRequested)return;
            generation++;recovering=false;waitingNetwork=false;
            resume=from;ended=false;refreshed=0;plans.Clear();
            clock.Start();await Recover(null);
        }
        static async Task<bool> Installed(string name)
        {
            var guid=name=="AV1"?"31305641":"43564548";
            var list=await new CodecQuery().FindAllAsync(CodecKind.Video,CodecCategory.Decoder,guid+"-0000-0010-8000-00AA00389B71");
            return list.Count>0;
        }
        bool CanAdjust
        {
            get
            {
#if VOYAGE_TEST
                if(oldSystem)return false;
#endif
                return DashSource.Adjustable;
            }
        }
        async Task Plans(CancellationToken ct)
        {
            if(live)
            {
                var options=new Dictionary<int,string>();
                int selected=-1;
                var list=await api.LiveUrls(room,liveQ[quality],ct,(now,available)=>{
                    if(selected<0)selected=Array.IndexOf(liveQ,now);
                    foreach(int n in available)
                    {
                        int index=Array.IndexOf(liveQ,n);
                        if(index>=0)options[index]="AVC";
                    }
                });
                ct.ThrowIfCancellationRequested();
                offered.Clear();actual=selected;codec="AVC";
                foreach(var option in options)offered.Add(option.Key,option.Value);
                if(actual>=0)offered[actual]=codec;
                foreach(var url in list.Take(8))
                {
                    plans.Enqueue(async token=>{
                        Trace("live "+url.Host);
                        if(url.AbsolutePath.EndsWith(".flv"))
                        {
                            format="FLV";
                            var flv=new FlvSource(token);source=flv;
                            await flv.Open(url);token.ThrowIfCancellationRequested();
                            BindPlayer(token).SetMediaStreamSource(flv.Source);
                        }
                        else
                        {
                            format="HLS";
                            var hls=await Hls.Open(url,token);token.ThrowIfCancellationRequested();
                            source=(object)hls as IDisposable;
                            BindPlayer(token).SetMediaStreamSource(hls);
                        }
                    });
                }
                return;
            }
            int q=videoQ[quality];
            var a=aid;var c=cid;var episode=ep;
            if(CanAdjust || rates[rate]==1)
            {
                try
                {
                    var data=await api.Player(a,c,q,true,ct,episode);
                    ct.ThrowIfCancellationRequested();
                    var audio=Cdn.Select(data,true,q);
                    var candidates=new HashSet<string>();
                    if(CanAdjust && ApiInformation.IsMethodPresent("Windows.Media.Core.CodecQuery","FindAllAsync"))
                    {
                        foreach(var name in new[]{"HEVC","AV1"})
                        {
                            if(Blocked(name) || !data.SelectTokens("dash.video[*]").Any(v=>Cdn.Codec(v)==name))continue;
                            try{if(await Installed(name))candidates.Add(name);}
                            catch(Exception){Trace("codec query unavailable");}
                            ct.ThrowIfCancellationRequested();
                        }
                    }
                    offered.Clear();
                    if(audio!=null)
                    {
#if VOYAGE_TEST
                        if(simulateFailure)
                        {
                            simulateFailure=false;
                            plans.Enqueue(t=>{
                                format="DASH";codec="HEVC";Trace("simulated HEVC failure");
                                // Exercise the actual MediaFailed callback with an absent
                                // local file. No network or account write is made by the trial.
                                BindPlayer(t).Source=new Uri("ms-appx:///Assets/absent-hevc-test.mp4");
                                return Task.CompletedTask;
                            });
                        }
#endif
                        foreach(var v in data.SelectTokens("dash.video[*]").Where(v=>Cdn.Codec(v)=="AVC"))
                        {
                            int i=Array.IndexOf(videoQ,(int)v["id"]);
                            if(i>=0 && !failedQuality.Contains(i))offered[i]="AVC";
                        }
                        foreach(var v in Cdn.Ladder(data,q,mobile,candidates.Contains))
                        {
                            var index=Array.IndexOf(videoQ,(int)v["id"]);
                            if(index<0 || failedQuality.Contains(index))continue;
                            plans.Enqueue(async token=>{
                                format="DASH";codec=Cdn.Codec(v);actual=index;
                                Trace(format+" "+codec+" q="+videoQ[index]);
                                var picture=await DashTrack.Open(v,false,token,Trace);
                                token.ThrowIfCancellationRequested();
                                var sound=await DashTrack.Open(audio,true,token,Trace);
                                token.ThrowIfCancellationRequested();
                                var dash=new DashSource(picture,sound,token,mobile,Trace,resume,CanAdjust);
                                source=dash;
                                BindPlayer(token).SetMediaStreamSource(dash.Source);
                            });
                        }
                    }
                }
                catch(Exception) when(!ct.IsCancellationRequested){Trace("DASH metadata unavailable");}
            }
            ct.ThrowIfCancellationRequested();
            var tried=new HashSet<string>();
            foreach(int request in new[]{q,Math.Min(q,32),16}.Distinct())
            {
                plans.Enqueue(async token=>{
                    var data=await api.Player(a,c,request,false,token,episode);
                    token.ThrowIfCancellationRequested();
                    var files=data["durl"] as JArray;
                    if(files==null || files.Count!=1)throw new Fault(Failure.Media,"缺少单文件地址");
                    var file=files[0];
                    var urls=Cdn.Urls(file).Where(u=>tried.Add(u.Host+u.AbsolutePath)).ToList();
                    if(urls.Count==0)throw new Fault(Failure.Media,"没有可用的备用文件");
                    var rest=plans.ToArray();plans.Clear();
                    foreach(var url in urls)
                    {
                        plans.Enqueue(async t=>{
                            format="MP4";codec="";actual=Array.IndexOf(videoQ,(int?)data["quality"]??-1);
                            await Cdn.CheckMp4(url,(long?)file["size"]??0,t,Trace);
                            t.ThrowIfCancellationRequested();
                            codec="AVC";Trace("MP4 AVC "+url.Host);
                            BindPlayer(t).Source=url;
                        });
                    }
                    foreach(var next in rest)plans.Enqueue(next);
                    await plans.Dequeue()(token);
                });
            }
        }
        async Task Recover(string reason)
        {
            if(recovering || media.IsCancellationRequested || ended)return;
            int run=++generation;
            recovering=true;
            var ct=media.Token;
            if(reason!=null)
            {
                if(confirmed && previous>0)resume=previous;
                if(!live && confirmed && !paused && Player.Position.TotalSeconds>0)resume=Player.Position.TotalSeconds;
                if(!confirmed && (codec=="AV1" || codec=="HEVC") && reason=="播放连接停滞" &&
                    (source as DashSource)?.VideoSupplied==true && Online())RejectDecoder();
                Trace(reason+" at "+(int)resume);
                Remember();
            }
            try
            {
                while(!ct.IsCancellationRequested && run==generation)
                {
                    attempt?.Cancel();attempt?.Dispose();attempt=null;
                    ClearSource();
                    opening=false;confirmed=false;
                    bool offline=!Online();
                    if(offline || (plans.Count==0 && refreshed>=2))
                    {
                        waitingNetwork=offline;
                        clock.Stop();SaveTrace();
                        Note(waitingNetwork?"网络已断开，联网后自动重试":"暂时无法播放，请重试\n"+reason,false);
                        return;
                    }
                    attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var active=attempt;
                    var token=active.Token;
                    Note(reason==null?"正在获取播放源…":"正在切换播放源…",true);
                    try
                    {
                        active.CancelAfter(25000);
                        if(plans.Count==0)
                        {
                            if(refreshed++>0)await Task.Delay(1200,token);
                            await Plans(token);
                        }
                        token.ThrowIfCancellationRequested();
                        if(plans.Count==0)throw new Fault(Failure.Media,"没有可用直播源");
                        opening=true;progress=DateTime.UtcNow;
                        await plans.Dequeue()(token);
                        token.ThrowIfCancellationRequested();
                        active.CancelAfter(Timeout.Infinite);
                        progress=DateTime.UtcNow;recovering=false;
                        // MediaOpened applies the desired playback state once the source is ready.
                        return;
                    }
                    catch(Exception ex) when(run==generation && !ct.IsCancellationRequested)
                    {
                        Trace("failed "+format+" "+ex.GetType().Name);
                        reason=ex is OperationCanceledException?"连接超时":"播放源不可用";
                    }
                }
            }
            catch(Exception) when(ct.IsCancellationRequested || generation!=run){}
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
