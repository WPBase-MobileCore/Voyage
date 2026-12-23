using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.ViewManagement;
using Windows.Foundation.Metadata;
using Windows.Media.Core;
using Windows.System.Display;
using Windows.System.Profile;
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
        bool full,drag,initializing,opening;
        bool looping,screenLocked;
        bool mobile=>AnalyticsInfo.VersionInfo.DeviceFamily=="Windows.Mobile";
        bool fullscreenEntered;
        readonly DisplayRequest displayRequest=new DisplayRequest();
        int generation;
        bool recovering;
        bool live=>room!=0;
        string positionKey=>"p"+api.Account+"-"+cid;
        int refreshed;
        double resume;
        readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
        readonly DispatcherTimer controlTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
        DateTime progress,save;
        double previous;
        readonly int[] videoQ={16,32,64,80,112,116,120};
        readonly int[] liveQ={80,150,250,400,10000};
        void LayoutChanged(object sender,SizeChangedEventArgs e)=>Layout();
        void Layout()
        {
            if(Stage==null || Shelf==null)return;
            bool watching=Stage.Visibility==On;
            bool wide=watching && !full && !mobile && (ActualWidth>=720 || (ActualWidth>=600 && ActualHeight<480));
            ArrangeShell();
            Header.Visibility=full?Off:On;Notice.Visibility=full || view==null?Off:On;
            DetailRegion.Visibility=full?Off:On;
            Body.ColumnDefinitions[1].Width=new GridLength(wide?Math.Max(290,Math.Min(415,ActualWidth*.42)):0);
            Grid.SetRowSpan(Stage,full||wide?2:1);
            Grid.SetColumn(DetailRegion,wide?1:0);
            Grid.SetRow(DetailRegion,wide?0:1);
            Grid.SetRowSpan(DetailRegion,wide?2:1);
            if(full||wide)Stage.Height=double.NaN;
            else if(mobile && DetailPivot.SelectedIndex>0)Stage.Height=Math.Min(ActualWidth*.5625+52,Math.Max(145,ActualHeight*.37));
            else Stage.Height=Math.Min(ActualWidth*.5625+88,Math.Max(130,ActualHeight*(mobile ? .57 : .54)));
            bool landscape=ActualWidth>ActualHeight;
            bool showAdvanced=!mobile || landscape;
            QualityButton.Visibility=showAdvanced?On:Off;
            SpeedButton.Visibility=showAdvanced && !live?On:Off;
            SubsButton.Visibility=showAdvanced && !live?On:Off;
            Heading.MaxLines=watching && !wide?1:2;
        }
        void InitPlayback()
        {
            InitOverlay();
            controlTimer.Tick+=(s,e)=>HideTransport();
            Stage.AddHandler(PointerMovedEvent,new PointerEventHandler((s,e)=>{if(full)RevealTransport();}),true);
            Stage.AddHandler(PointerPressedEvent,new PointerEventHandler((s,e)=>{if(full)RevealTransport();}),true);
            Player.DoubleTapped+=(s,e)=>{
                if(Setting("videoGesture",1)!=0)Toggle(null,null);
            };
            Speed.ItemsSource=new[]{"0.5×","0.75×","1×","1.25×","1.5×","2×"};
            Speed.SelectedIndex=2;
            Speed.SelectionChanged+=(s,e)=>Rate();
            Volume.Value=Setting("volume",62);Player.Volume=Volume.Value/100;
            Volume.ValueChanged+=(s,e)=>{Player.Volume=Volume.Value/100;settings["volume"]=Volume.Value;};
            Quality.SelectionChanged+=async(s,e)=>{if(!initializing && Quality.SelectedIndex>=0)await Guard(Restart);};
            looping=Setting("loopPlayback",0)!=0;
            LoopButton.Content=looping?"循环：开":"循环：关";
            Seek.AddHandler(PointerPressedEvent,new PointerEventHandler((s,e)=>drag=true),true);
            Seek.AddHandler(PointerReleasedEvent,new PointerEventHandler((s,e)=>{
                drag=false;if(Player.CanSeek)Player.Position=TimeSpan.FromSeconds(Seek.Value);
            }),true);
            Seek.PointerCanceled+=(s,e)=>drag=false;
            Seek.KeyUp+=(s,e)=>{if(Player.CanSeek)Player.Position=TimeSpan.FromSeconds(Seek.Value);};
            Player.MediaOpened+=(s,e)=>{
                opening=false;progress=DateTime.UtcNow;
                if(!live && Player.CanSeek && resume>1 && Player.NaturalDuration.HasTimeSpan && resume<Player.NaturalDuration.TimeSpan.TotalSeconds-3)
                    Player.Position=TimeSpan.FromSeconds(resume);
                Rate();
                Status.Text=live?"直播中":"正在播放 · "+Player.NaturalVideoWidth+" × "+Player.NaturalVideoHeight;
            };
            Player.MediaFailed+=async(s,e)=>{
                if(media.IsCancellationRequested || Stage.Visibility!=On)return;
                await Guard(()=>Recover((source as DashSource)?.Error??e.ErrorMessage));
            };
            Player.MediaEnded+=async(s,e)=>{
                if(live)await Guard(()=>Recover("直播流结束"));
                else if(looping)await Guard(Restart);
                else {settings.Remove(positionKey);clock.Stop();PlayGlyph.Symbol=Symbol.Refresh;}
            };
            clock.Tick+=Tick;
            Application.Current.Suspending+=(s,e)=>Remember();
        }
        void Rate()
        {
            try {if(!live && Player.CurrentState==Windows.UI.Xaml.Media.MediaElementState.Playing)
                    Player.PlaybackRate=new[]{.5,.75,1,1.25,1.5,2}[Speed.SelectedIndex];}
            catch { Status.Text="当前播放源不支持此倍速"; }
        }
        void Remember()
        {
            if(cid>0 && !live && Player.Position.TotalSeconds>2)settings[positionKey]=Player.Position.TotalSeconds;
        }
        async void Tick(object sender,object args)
        {
            double pos=Player.Position.TotalSeconds;
            bool playing=Player.CurrentState==Windows.UI.Xaml.Media.MediaElementState.Playing;
            if(playing)
            {
                barrage.Time=pos;Overlay.Invalidate();
                if(captions.Count>0)Caption.Text=captions.FirstOrDefault(c=>c.At<=pos && pos<c.End)?.Text??"";
            }
            var now=DateTime.UtcNow;
            if(Math.Abs(pos-previous)>.15)
            {
                previous=pos;progress=now;
                if(!drag && !live && Player.NaturalDuration.HasTimeSpan)
                {
                    Seek.Maximum=Player.NaturalDuration.TimeSpan.TotalSeconds;Seek.Value=pos;
                    Time.Text=Clock(pos)+" / "+Clock(Seek.Maximum);
                }
                if((now-save).TotalSeconds>7){save=now;Remember();}
            }
            PlayGlyph.Symbol=playing?Symbol.Pause:Symbol.Play;
            if(!recovering && (opening || playing || Player.CurrentState==Windows.UI.Xaml.Media.MediaElementState.Buffering)
                && (now-progress).TotalSeconds>17)await Guard(()=>Recover("播放连接停滞"));
        }
        void Toggle(object sender,RoutedEventArgs e)
        {
            if(Player.CurrentState==Windows.UI.Xaml.Media.MediaElementState.Playing)Player.Pause();
            else {clock.Start();progress=DateTime.UtcNow;Player.Play();Rate();}
        }
        void Full(object sender,RoutedEventArgs e)
        {
            var window=ApplicationView.GetForCurrentView();
            if(!full)
            {
                try{fullscreenEntered=window.TryEnterFullScreenMode();}
                catch(Exception ex){Status.Text="系统未允许沉浸式全屏："+ex.Message;return;}
                if(!fullscreenEntered){Status.Text="系统未允许沉浸式全屏，请旋转设备或使用窗口最大化";return;}
                full=true;
            }
            else
            {
                if(fullscreenEntered && window.IsFullScreenMode)window.ExitFullScreenMode();
                fullscreenEntered=false;full=false;
            }
            ScreenGlyph.Symbol=full?Symbol.BackToWindow:Symbol.FullScreen;
            if(full)RevealTransport();else {controlTimer.Stop();Transport.IsHitTestVisible=true;Transport.Visibility=On;}
            Layout();
        }
        void RevealTransport()
        {
            if(!full)return;
            Transport.IsHitTestVisible=true;
            Transport.Visibility=On;
            controlTimer.Stop();controlTimer.Start();
        }
        void HideTransport()
        {
            controlTimer.Stop();
            if(!full)return;
            Transport.Visibility=Off;
            Transport.IsHitTestVisible=false;
        }
        void ToggleLoop(object sender,RoutedEventArgs e)
        {
            looping=!looping;settings["loopPlayback"]=looping?1.0:0.0;
            LoopGlyph.Opacity=looping?1:.58;
        }
        void ToggleScreenLock(object sender,RoutedEventArgs e)
        {
            try
            {
                if(screenLocked){displayRequest.RequestRelease();screenLocked=false;}
                else{displayRequest.RequestActive();screenLocked=true;}
                LockGlyph.Opacity=screenLocked?1:.58;
            }
            catch(Exception ex){Status.Text="无法保持屏幕常亮："+ex.Message;}
        }
        void ToggleLoop(object sender,RoutedEventArgs e)
        {
            looping=!looping;settings["loopPlayback"]=looping?1.0:0.0;
            LoopButton.Content=looping?"循环：开":"循环：关";
        }
        void ToggleScreenLock(object sender,RoutedEventArgs e)
        {
            try
            {
                if(screenLocked){displayRequest.RequestRelease();screenLocked=false;}
                else{displayRequest.RequestActive();screenLocked=true;}
                ScreenLockButton.Content=screenLocked?"常亮：开":"常亮：关";
            }
            catch(Exception ex){Status.Text="无法保持屏幕常亮："+ex.Message;}
        }
        async void Retry(object sender,RoutedEventArgs e)=>await Guard(Restart);
        async Task StopMedia()
        {
            if(screenLocked){try{displayRequest.RequestRelease();}catch{}screenLocked=false;LockGlyph.Opacity=.58;}
            Remember();clock.Stop();controlTimer.Stop();generation++;recovering=false;media.Cancel();attempt?.Cancel();
            if(full)Full(null,null);
            Stage.Visibility=Off;Composer.Visibility=Off;
            Player.Source=null;source?.Dispose();source=null;plans.Clear();
            cid=room=aid=ep=0;opening=false;
            barrage.Load(new List<Cue>());captions.Clear();Caption.Text="";
            Subs.Items.Clear();languages.Clear();
            var old=chat;chat=null;if(old!=null)await old;
            Layout();
        }
        async Task Begin(long video,long part,long episode,long channel)
        {
            await StopMedia();
            media=new CancellationTokenSource();
            var ct=media.Token;
            aid=video;cid=part;ep=episode;room=channel;
            Stage.Visibility=On;Layout();
            initializing=true;
            Quality.ItemsSource=live?new[]{"流畅","高清","超清","蓝光","原画"}:new[]{"最高 360P","最高 480P","最高 720P","最高 1080P","优先 1080P+","优先高帧率","最高 4K"};
            Quality.SelectedIndex=live?1:2;initializing=false;
            Subs.Items.Add("字幕关");Subs.SelectedIndex=0;
            Subs.Visibility=Speed.Visibility=Seek.Visibility=live?Off:On;
            Composer.Visibility=live?On:Off;
            Time.Text=live?"直播":"";
            barrage.Live=live;
            if(live)
            {
                var wire=new Chat(api);
                int received=0;
                wire.Message+=m=>{if(!ct.IsCancellationRequested){barrage.Receive(m);Time.Text="直播 · "+(++received);}};
                wire.State+=s=>{if(!ct.IsCancellationRequested)Status.Text=s;};
                chat=wire.Run(room,ct);
            }
            else _=Extras(aid,cid,ct);
            resume=live?0:Setting(positionKey,0);
            await Restart();
        }
        async Task Restart()
        {
            if(media.IsCancellationRequested)return;
            if(!live && Player.Position.TotalSeconds>1)resume=Player.Position.TotalSeconds;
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
                int quality=liveQ[Quality.SelectedIndex];
                var list=await api.LiveUrls(room,quality,ct);
                ct.ThrowIfCancellationRequested();
                foreach(var url in list)
                {
                    plans.Enqueue(async token=>{
                        Status.Text="直播 · "+url.Host;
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
            int q=videoQ[Quality.SelectedIndex];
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
            if(ApiInformation.IsMethodPresent("Windows.Media.Core.CodecQuery","FindAllAsync"))
                plans.Enqueue(t=>open(true,t));
            plans.Enqueue(t=>open(false,t));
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
                        Status.Text="所有播放源均无法使用，请换画质或重试 · "+reason;return;
                    }
                    Status.Text=reason==null?"正在获取播放源…":"切换播放源 · "+reason;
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
        async void Send(object sender,RoutedEventArgs e)
        {
            if(room==0 || string.IsNullOrWhiteSpace(Draft.Text))return;
            await Guard(async()=>{await api.Say(room,Draft.Text,media.Token);Draft.Text="";Status.Text="已发送";});
        }
    }
}
