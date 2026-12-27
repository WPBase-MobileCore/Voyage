using Windows.UI.Xaml.Media;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml.Controls;
using Windows.Media.Streaming.Adaptive;
using Windows.Web.Http;

namespace Voyage
{
    static class Smoke
    {
        // Desktop stand-in for a phone: create LocalState\phone.txt, then size the window like one.
        public static readonly bool Phone=System.IO.File.Exists(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path,"phone.txt"));

        public static readonly bool Automated=System.IO.File.Exists(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path,"test.txt"));
        static async Task<DashTrack> Local(string name,bool sound)
        {
            var folder=ApplicationData.Current.LocalFolder;
            var data=Newtonsoft.Json.Linq.JObject.Parse(await FileIO.ReadTextAsync(await folder.GetFileAsync(name+".json")));
            var buff=await FileIO.ReadBufferAsync(await folder.GetFileAsync(name+".bin"));
            byte[] bytes;
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(buff,out bytes);
            var index=new byte[(int)data["end"]];
            Array.Copy(bytes,index,index.Length);
            var track=DashTrack.FromIndex(data,sound,index);
            track.Replay=(pos,n)=>{var segment=new byte[n]; Array.Copy(bytes,(int)pos,segment,0,n); return Task.FromResult(segment);};
            return track;
        }
        public static async Task<bool> Run(MediaElement player,MainPage shell)
        {
            var folder=ApplicationData.Current.LocalFolder;
            var file=await folder.TryGetItemAsync("test.txt") as StorageFile;
            if(file==null) return false;
            string test=(await FileIO.ReadTextAsync(file)).Trim();
            await file.DeleteAsync();
            var log=await folder.CreateFileAsync("result.txt",CreationCollisionOption.ReplaceExisting);
            DashSource source=null;
            FlvSource flv=null;
            Hls hls=null;
            string fail=null;
            player.MediaFailed+=(s,e)=>fail=e.ErrorMessage;
            try
            {
                await FileIO.AppendTextAsync(log,test+" started\r\n");
                if(test=="touch")
                {
                    await shell.CheckPivotTouch(log);
                    return true;
                }
                if(test=="journey" || test=="compat" || test=="soak")
                {
                    await shell.Journey(log,test=="compat",test=="soak");return true;
                }
                if(test=="parts")
                {
                    await shell.Parts(log);return true;
                }
                if(test=="hour")
                {
                    await shell.Hour(log,await Local("hour-picture",false),await Local("hour-sound",true));
                    return true;
                }
                player.MediaOpened+=(s,e)=>player.Play();
                var ct=new CancellationTokenSource(90000).Token;
                var api=new Bili();
                player.IsMuted=true;
                if(test=="account-read")
                {
                    await shell.CheckSession(log,ct);return true;
                }
                if(test=="search")
                {
                    foreach(var kind in new[]{"video","bili_user","live_room","media_bangumi"})
                    {
                        try
                        {
                            var results=await api.Search(kind,kind=="live_room"?"游戏":kind=="media_bangumi"?"三体":"Windows",1,ct);
                            await FileIO.AppendTextAsync(log,kind+" "+results.Count+"\r\n");
                        }
                        catch(Exception err){await FileIO.AppendTextAsync(log,kind+" "+err.Message+"\r\n");}
                    }
                    return true;
                }
                if(test=="net")
                {
                    foreach(bool use in new[]{false,true})
                    {
                        try
                        {
                            var h=new HttpClient(new Windows.Web.Http.Filters.HttpBaseProtocolFilter{UseProxy=use});
                            var res=await h.GetAsync(new Uri("https://api.bilibili.com/x/web-interface/nav")).AsTask(new CancellationTokenSource(33000).Token);
                            await FileIO.AppendTextAsync(log,DateTime.Now+" "+use+" "+res.StatusCode+"\r\n");
                        }
                        catch(Exception e) {await FileIO.AppendTextAsync(log,DateTime.Now+" "+use+" "+e.Message+" "+e.HResult+"\r\n");}
                    }
                    return true;
                }
                if(test=="post")
                {
                    // A made-up token never reaches an account: accepted requests end in -101, blocked ones in HTTP 403.
                    using(var guest=new Bili("bili_jct=00000000000000000000000000000000"))
                    {
                        var calls=new System.Collections.Generic.Dictionary<string,Func<Task>>{
                            {"coin",()=>guest.Coin(2,1,false,ct)},{"like",()=>guest.Like(2,ct)},{"follow",()=>guest.Follow(2,ct)},
                            {"later",()=>guest.Later(2,ct)},{"say",()=>guest.Say(1,"test",ct)}
                        };
                        foreach(var call in calls)
                        {
                            try{await call.Value();await FileIO.AppendTextAsync(log,call.Key+" accepted\r\n");}
                            catch(Fault e){await FileIO.AppendTextAsync(log,call.Key+" "+e.Kind+" "+e.Code+" "+e.Message+"\r\n");}
                        }
                    }
                    return true;
                }
                if(test=="chat")
                {
                    var id=(long)(await api.Feed("直播",1,"",ct))["recommend_room_list"][0]["roomid"];
                    var c=new Chat(api);
                    int n=0;
                    var stop=new CancellationTokenSource(45000);
                    string state="";
                    c.State+=s=>state=s;
                    c.Message+=s=>{if(++n>=3) stop.Cancel();};
                    await c.Run(id,stop.Token);
                    await FileIO.AppendTextAsync(log,id+" "+state+" DANMU_MSG="+n);
                    return true;
                }
                if(test=="local")
                {
                    source=new DashSource(await Local("picture",false),await Local("sound",true),ct);
                    player.SetMediaStreamSource(source.Source);
                }
                else if(test=="live" || test=="flv")
                {
                    var rooms=(await api.Feed("直播",1,"",ct))["recommend_room_list"];
                    bool attached=false;
                    foreach(var room in rooms.Take(5))
                    {
                        var id=(long)room["roomid"];
                        foreach(var url in await api.LiveUrls(id,400,ct))
                        {
                            if((test=="flv")!=url.AbsolutePath.EndsWith(".flv"))continue;
                            await FileIO.AppendTextAsync(log,"room "+id+" "+url.Host+"\r\n");
                            try
                            {
                                if(test=="flv")
                                {
                                    flv=new FlvSource(ct);
                                    await flv.Open(url);
                                    player.SetMediaStreamSource(flv.Source);
                                }
                                else {hls=new Hls();await hls.Open(url,ct);player.SetMediaStreamSource(hls.Source);}
                                attached=true;break;
                            }
                            catch(Exception e){if(flv!=null)await flv.CloseAsync();flv=null;if(hls!=null)await hls.CloseAsync();hls=null;await FileIO.AppendTextAsync(log,e.GetType().Name+"\r\n");}
                        }
                        if(attached)break;
                    }
                    if(!attached)throw new Exception("No eligible source for "+test);
                }
                else
                {
                    var data=await api.Player(2,62131,64,test=="dash",ct);
                    await FileIO.AppendTextAsync(log,"sources\r\n");
                    if(test=="dash")
                    {
                        var v=await DashTrack.Open(Cdn.Select(data,false,64),false,ct);
                        var a=await DashTrack.Open(Cdn.Select(data,true,64),true,ct);
                        source=new DashSource(v,a,ct);
                        player.SetMediaStreamSource(source.Source);
                    }
                    else
                    {
                        var item=data["durl"][0];
                        var url=Cdn.Urls(item)[0];
                        await Cdn.CheckMp4(url,(long?)item["size"]??0,ct);
                        await FileIO.AppendTextAsync(log,"checked AVC/AAC\r\n");
                        player.Source=url;
                    }
                }
                player.Play();
                for(int i=0;i<(test=="live" || test=="flv"?35:18);i++)
                {
                    await Task.Delay(1000);
                    await FileIO.AppendTextAsync(log,player.CurrentState+" "+player.Position.TotalMilliseconds+" "+player.NaturalVideoWidth+"x"+player.NaturalVideoHeight+" "+source?.Times+" "+source?.Error+" "+fail+"\r\n");
                    if(fail!=null)break;
                    if((test=="live" || test=="flv") && player.Position.TotalSeconds>14)break;
                    if(i==7 && test!="live" && test!="flv") player.Position=TimeSpan.FromSeconds(90);

                }
                player.Stop();
            }
            catch(Exception ex) { await FileIO.AppendTextAsync(log,ex.ToString()); }
            finally
            {
                if(source!=null || flv!=null || hls!=null)player.Source=null;
                if(source!=null)await source.CloseAsync();
                if(flv!=null)await flv.CloseAsync();
                if(hls!=null)await hls.CloseAsync();
            }
            return true;
        }
    }
    public sealed partial class MainPage
    {
        internal async Task CheckSession(StorageFile log,CancellationToken ct)
        {
            var id=settings["active"] as string;
            if(string.IsNullOrEmpty(id)){await FileIO.AppendTextAsync(log,"no active session");return;}
            var credential=vault.Retrieve(Resource,id);
            credential.RetrievePassword();
            using(var client=new Bili(credential.Password))
            {
                if(client.Account!=id || (string)(await client.Me(ct))["mid"]!=id)throw new InvalidOperationException("session");
                var reads=new System.Collections.Generic.Dictionary<string,Func<Task>>{
                    {"liked",()=>client.Liked(2,ct)},{"coined",()=>client.Coined(2,ct)},
                    {"favoured",()=>client.Saved(2,ct)},{"folders",()=>client.VideoFolders(2,ct)},
                    {"watch-later",()=>client.Queued(2,ct)},{"following",()=>client.Following(2,ct)},
                    {"history",()=>client.Recent(2,0,ct)}
                };
                foreach(var read in reads)
                {
                    try{await read.Value();await FileIO.AppendTextAsync(log,read.Key+" OK\r\n");}
                    catch(Fault f){await FileIO.AppendTextAsync(log,read.Key+" "+f.Kind+" "+f.Code+"\r\n");}
                }
            }
        }
        bool simulateFailure,oldSystem,simulateOffline;
        async Task WaitFor(Func<bool> condition)
        {
            for(int i=0;i<250 && !condition();i++)await Task.Delay(100);
            if(!condition())throw new TimeoutException("state="+Player.CurrentState+" "+StageText.Text);
        }
        bool testHistory;
        internal async Task Parts(StorageFile log)
        {
            if(api.Account!="" || Windows.ApplicationModel.Package.Current.Id.Name!="WPBase.Voyage.Preview")
                throw new InvalidOperationException("Preview guest only");
            const string video="BV1qW4y1a7fU";
            var info=await api.View(video,page.Token);
            var ids=info["pages"].Take(2).Select(p=>(long)p["cid"]).ToArray();
            if(ids.Length!=2 || ids[0]==ids[1])throw new Exception("multi-part fixture");
            var prefix=historyPrefix;
            historyPrefix="smoke.parts.";
            testHistory=true;
            try
            {
                points.Clear();
                await Video(video,selectedPage:1);
                await WaitFor(()=>Playing && confirmed && cid==ids[0]);
                var first=Player;
                var second=view.Rows.First(r=>r.Title.StartsWith("P2 "));
                await second.Open();
                await WaitFor(()=>Playing && confirmed && cid==ids[1] && Player!=first);
                SeekTo(45);
                await WaitFor(()=>!seeking && Playing && advanced && watchedSecond>=36 && watchedSecond<55);
                await FileIO.AppendTextAsync(log,"P1 to P2, seek "+watchedSecond+"\r\n");
                await view.Rows.First(r=>r.Title.StartsWith("P1 ")).Open();
                await WaitFor(()=>Playing && confirmed && cid==ids[0]);
                var saved=Newtonsoft.Json.JsonConvert.DeserializeObject<WatchPoint>((string)settings[historyPrefix+ids[1]]);
                if(saved.Page!=2 || saved.Seconds<36 || saved.Pending)throw new Exception("part history");
                points[ids[1]]=saved;
                await second.Open();
                await WaitFor(()=>Playing && confirmed && cid==ids[1] && Player.Position.TotalSeconds>=saved.Seconds-10);
                await FileIO.AppendTextAsync(log,"P1 back to P2, saved="+saved.Seconds+" resumed="+Player.Position.TotalSeconds+"\r\n");
            }
            finally
            {
                await StopMedia();
                testHistory=false;
                foreach(var id in ids)settings.Remove(historyPrefix+id);
                historyPrefix=prefix;LoadProgress();
            }
            await FileIO.AppendTextAsync(log,"PASS\r\n");
        }
        Func<CancellationToken,Task> localPlan;
        internal async Task Hour(StorageFile log,DashTrack picture,DashTrack sound)
        {
            if(picture.Length<3610L*10000000 || sound.Length<3610L*10000000)
                throw new InvalidOperationException("Provide 61 minutes of local DASH");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            localPlan=token=>{
                var dash=new DashSource(picture,sound,token,true,null,resume);
                source=dash;format="DASH";codec="AVC";
                BindPlayer(token).SetMediaStreamSource(dash.Source);
                return Task.CompletedTask;
            };
            barrage.Load(new System.Collections.Generic.List<Cue>(),true);
            try
            {
                await Restart(0);
                await WaitFor(()=>confirmed && Playing);
                var initial=Player;
                int ticks=0;
                double last=0;
                while(initial.Position.TotalSeconds<3600 || timer.Elapsed.TotalSeconds<3600)
                {
                    await Task.Delay(200);
                    if(initial!=Player || ended || (source as DashSource)?.Error!=null || !clock.IsEnabled)
                        throw new InvalidOperationException("session interrupted at "+timer.Elapsed.TotalSeconds);
                    for(int i=0;i<3;i++)barrage.Receive(new Cue{
                        Text="斜角 Aa 字幕 "+ticks+" / "+i,Size=18+ticks%14,
                        Mode=ticks%29==0?4:ticks%31==0?5:1,Color=i==0?0:i==1?0xffffff:0x1fe9be});
                    if(ticks++%150!=0)continue;
                    double pos=initial.Position.TotalSeconds;
                    await FileIO.AppendTextAsync(log,"elapsed="+(int)timer.Elapsed.TotalSeconds+" pos="+pos+
                        " "+initial.CurrentState+" mem="+Windows.System.MemoryManager.AppMemoryUsage+" "+barrage.Metrics()+"\r\n");
                    if(pos<=last || timer.Elapsed.TotalSeconds-pos>20)throw new InvalidOperationException("timeline stalled");
                    last=pos;
                }
                await FileIO.AppendTextAsync(log,"elapsed="+timer.Elapsed.TotalSeconds+" pos="+initial.Position.TotalSeconds+
                    " mem="+Windows.System.MemoryManager.AppMemoryUsage+" "+barrage.Metrics()+"\r\n");
            }
            finally {localPlan=null;await StopMedia();}
            await FileIO.AppendTextAsync(log,"PASS\r\n");
        }
        // Render only the isolated settings grid. Never capture video, comments,
        // account data, or the screen outside the app.
        async Task SaveSample()
        {
            if(Windows.ApplicationModel.Package.Current.Id.Name!="WPBase.Voyage.Preview" ||
                api.Account!="" || Filter.Text.Length!=0)return;
            var image=new Windows.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await image.RenderAsync(Prefs);
            var pixels=await image.GetPixelsAsync();
            byte[] bytes;
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(pixels,out bytes);
            var file=await ApplicationData.Current.LocalFolder.CreateFileAsync("barrage-preview.png",CreationCollisionOption.ReplaceExisting);
            using(var stream=await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder=await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,stream);
                encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    (uint)image.PixelWidth,(uint)image.PixelHeight,96,96,bytes);
                await encoder.FlushAsync();
            }
        }
        // Optional interactive Preview check. Use system touch input, never drive the viewer.
        internal async Task CheckPivotTouch(StorageFile log)
        {
            if(api.Account!="" || Windows.ApplicationModel.Package.Current.Id.Name!="WPBase.Voyage.Preview")
                throw new InvalidOperationException("Preview guest only");
            try
            {
                var window=Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                window.SetPreferredMinSize(new Windows.Foundation.Size(320,320));
                window.TryResizeView(new Windows.Foundation.Size(380,660));
                await Video("2");
                await WaitFor(()=>confirmed && Playing && paged && pager!=null && Stage.IsHitTestVisible);
                var initial=Player;
                var position=initial.Position;
                int pans=0,moving=0,errors=0;
                bool dragging=false;
                var tabs="0";
                EventHandler<object> frame=(s,e)=>{
                    if(Player!=initial || !paged)errors++;
                    if(tracking)
                    {
                        if(Stage.Opacity>0 && Math.Abs(StageSlide.X)>1) moving++;
                        if(originTab!=0 && ((originTab==1 && StageSlide.X<=-Body.ActualWidth) ||
                            (originTab==2 && StageSlide.X>=Body.ActualWidth)) && Stage.Opacity>0)errors++;
                    }
                    else
                    {
                        bool intro=DetailPivot.SelectedItem==VideoTab;
                        if(Stage.IsHitTestVisible!=intro || (Stage.Opacity>0)!=intro || StageSlide.X!=0)errors++;
                        if(dragging){pans++;tabs+=DetailPivot.SelectedIndex;}
                    }
                    dragging=tracking;
                };
                await FileIO.AppendTextAsync(log,"ready "+ActualWidth+" "+ActualHeight+"\r\n");
                CompositionTarget.Rendering+=frame;
                try {await WaitFor(()=>pans>=5);}
                finally {CompositionTarget.Rendering-=frame;}
                await FileIO.AppendTextAsync(log,"tabs="+tabs+" moving="+moving+" errors="+errors+"\r\n");
                if(tabs!="001210" || moving==0 || errors!=0 || Player.Position<=position || !Playing)
                    throw new Exception("native Pivot touch");
                await FileIO.AppendTextAsync(log,"PASS\r\n");
            }
            finally {if(Stage.Visibility==On)await StopMedia();}
        }
        internal async Task Journey(StorageFile log,bool compat,bool soak)
        {
            if(api.Account!="")throw new InvalidOperationException("guest only");
            try
            {
                oldSystem=compat;simulateFailure=!compat;
                var window=Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                window.SetPreferredMinSize(new Windows.Foundation.Size(320,320));
                if(!window.TryResizeView(new Windows.Foundation.Size(380,660)))window.TryResizeView(new Windows.Foundation.Size(320,345));
                await Task.Delay(500);
                await FileIO.AppendTextAsync(log,"window "+ActualWidth+" x "+ActualHeight+"\r\n");
                await Video("2");
                await WaitFor(()=>confirmed && Playing && paged && Body.ActualWidth>0);
                if(Actions.Children.Count!=5 || VideoOwner.Visibility!=On || UploaderFollow.Children.Count!=1)
                    throw new Exception("detail action layout");
                var shareButton=Actions.Children[4] as Button;
                var shareMenu=shareButton?.Flyout as MenuFlyout;
                if(shareMenu==null || shareMenu.Items.Count!=3)
                    throw new Exception("share menu entries");
                await FileIO.AppendTextAsync(log,"compact detail actions and owner follow OK\r\n");
                var originalPlayer=Player;
                OpenBarrage(null,null);
                try
                {
                    await Task.Delay(450);
                    if(sample==null || sample.ActualWidth<1 || BarrageFont.Items.Count<2)throw new Exception("sample host");
                    await SaveSample();
                    BarrageFont.SelectedIndex=1;
                    BarrageBold.IsChecked=AutoDensity.IsChecked=true;
                    RimColor.SelectedIndex=3;RimSize.Value=150;RollingArea.Value=50;
                    RollingGap.Value=35;StillTime.Value=7;SubtitleSize.Value=22;
                    RollOn.IsChecked=BottomOn.IsChecked=TopOn.IsChecked=ColorOn.IsChecked=false;
                    ReadStyle(false);
                    barrage.ReserveCaption(60);barrage.VerifyOptions();
                    await Task.Delay(500);
                    if(Caption.FontSize!=22 || Density.IsEnabled)throw new Exception("custom caption or rows");
                }
                finally
                {
                    ResetBarrage(null,null);GoBack(null,null);
                }
                if(sample!=null || SampleHost.Child!=null || Prefs.Visibility==On || Player!=originalPlayer || !Playing)
                    throw new Exception("barrage settings lifecycle");
                await FileIO.AppendTextAsync(log,"barrage preview, custom font, bold, stroke, layers, reverse, density, captions and reset OK\r\n");
                barrage.VerifyOutlines();
                await FileIO.AppendTextAsync(log,"Win2D light/dark/colour, 96/144/192/288 DPI edges and reuse OK\r\n");
                var playerBeforeSettings=Player;
                ShowSocialAccountPage();
                if(Prefs.Visibility!=On || SocialPrefs.Visibility!=On || PrefsHome.Visibility!=Off)
                    throw new Exception("Social settings page");
                GoBack(null,null);
                if(Prefs.Visibility!=On || SocialPrefs.Visibility!=Off || PrefsHome.Visibility!=On)
                    throw new Exception("Social settings back");
                GoBack(null,null);
                if(Prefs.Visibility!=Off || Player!=playerBeforeSettings)
                    throw new Exception("settings changed active player");
                await FileIO.AppendTextAsync(log,"Social account page and return OK\r\n");
                lock(traceLock)
                    if(!compat && (codec!="AVC" || !events.Any(x=>x.Contains("disabled HEVC"))))throw new Exception("decoder fallback");
                if(soak)
                {
                    for(int i=0;i<12;i++)
                    {
                        await Task.Delay(15000);
                        await FileIO.AppendTextAsync(log,"sample "+i+" "+Player.CurrentState+" "+(int)Player.Position.TotalSeconds+" mem="+Windows.System.MemoryManager.AppMemoryUsage+"\r\n");
                        if((i==1 || i==6 || i==10) && Player.Position.TotalSeconds<25)throw new Exception("timeline drift");
                        if(i==4 || i==8){await Video("2");await WaitFor(()=>Playing && confirmed);}
                    }
                }
                if(Touch.ManipulationMode!=Windows.UI.Xaml.Input.ManipulationModes.System || Touch.IsDoubleTapEnabled)
                    throw new Exception("compact touch layer");
                var initial=Player;
                var start=initial.Position.TotalSeconds;
                await FileIO.AppendTextAsync(log,"decoded "+format+" "+codec+" "+initial.NaturalVideoWidth+" speed="+initial.PlaybackRate+"\r\n");
                await WaitFor(()=>pager!=null && VideoTap.ActualHeight>0 && Stage.IsHitTestVisible && Stage.Opacity==1);
                if(VideoTab.Content!=VideoPage || Shelf.Parent!=VideoPage ||
                    CommentTab.Content!=CommentFeed || RelatedTab.Content!=RelatedFeed ||
                    Touch.IsHitTestVisible || VideoTap.IsDoubleTapEnabled ||
                    VideoTap.ManipulationMode!=Windows.UI.Xaml.Input.ManipulationModes.System)
                    throw new Exception("native Pivot content or touch routing");
                foreach(int target in new[]{1,2,1,0,1,0})
                {
                    DetailPivot.SelectedIndex=target;
                    await WaitFor(()=>view.Tab==target && DetailPivot.SelectedIndex==target && !tracking &&
                        ((PivotItem)DetailPivot.SelectedItem).ActualWidth>0 &&
                        (VideoTab.Opacity>0)==(target==0));
                    if(Player!=initial || Stage.Parent!=Body || Player.CurrentState!=MediaElementState.Playing ||
                        Stage.IsHitTestVisible!=(target==0) || (Stage.Opacity>0)!=(target==0) || StageSlide.X!=0)
                        throw new Exception("native pivot stage lifecycle");
                    await FileIO.AppendTextAsync(log,"native pivot tab "+target+" hit="+Stage.IsHitTestVisible+"\r\n");
                }
                if(Player!=initial || view.Tab!=0 || Player.Position.TotalSeconds<=start)throw new Exception("pivot playback continuity");
                // In-flight programmatic navigation must land on the last request.
                DetailPivot.SelectedIndex=1;DetailPivot.SelectedIndex=2;DetailPivot.SelectedIndex=0;
                await WaitFor(()=>view.Tab==0 && DetailPivot.SelectedItem==VideoTab && !tracking && Stage.IsHitTestVisible);
                if(Player!=initial || Stage.Parent!=Body || Shelf.Parent!=VideoPage || VideoTab.Content!=VideoPage || Stage.ActualWidth<1)
                    throw new Exception("stage moved during reversal");
                await FileIO.AppendTextAsync(log,"reversal OK "+barrage.Metrics()+"\r\n");
                SeekTo(85);SeekTo(12);SeekTo(35);
                await WaitFor(()=>Playing && Player.Position.TotalSeconds>25 && Player.Position.TotalSeconds<48);
                Toggle(null,null);await WaitFor(()=>Player.CurrentState==MediaElementState.Paused);
                await PickSpeed(3);
                await PickQuality(0);
                await WaitFor(()=>!opening && Player.CurrentState==MediaElementState.Paused && Player.Position.TotalSeconds>20);
                await FileIO.AppendTextAsync(log,"switched paused "+Player.Position.TotalSeconds+" source="+format+"\r\n");
                Toggle(null,null);
                await WaitFor(()=>Playing && confirmed);
                await FileIO.AppendTextAsync(log,"resumed "+Player.Position.TotalSeconds+" rate="+Player.PlaybackRate+"\r\n");
                if(Math.Abs(Player.PlaybackRate-1.25)>.01)throw new Exception("rate lost");
                var stale=Restart();await Restart();await stale;
                await WaitFor(()=>Playing && confirmed);
                simulateOffline=true;
                await Recover("播放连接停滞");
                if(!waitingNetwork || clock.IsEnabled || source!=null)throw new Exception("offline");
                simulateOffline=false;NetworkRestored();
                await WaitFor(()=>Playing && confirmed && !waitingNetwork);
                await FileIO.AppendTextAsync(log,"reconnected "+format+" "+(int)Player.Position.TotalSeconds+"\r\n");
                var previousVideo=Video("170001");
                await Video("2");await previousVideo;
                await WaitFor(()=>aid==2 && cid==62131 && Playing && confirmed && pager!=null &&
                    DetailPivot.SelectedItem==VideoTab && Stage.IsHitTestVisible && Stage.Opacity==1);
                await FileIO.AppendTextAsync(log,"rapid navigation OK\r\n");
                var beforeResize=Player;
                oldSystem=false;
                if(!window.TryResizeView(new Windows.Foundation.Size(880,590)))window.TryResizeView(new Windows.Foundation.Size(670,320));
                await FileIO.AppendTextAsync(log,"resize requested "+ActualWidth+"x"+ActualHeight+"\r\n");
                await WaitFor(()=>!paged && !full && DetailRegion.Visibility==On && Stage.ActualWidth>300);
                if(Player!=beforeResize || !Touch.IsHitTestVisible || VideoTap.Height!=0 || Stage.Opacity!=1)throw new Exception("wide player");
                await FileIO.AppendTextAsync(log,"wide "+ActualWidth+" x "+ActualHeight+"\r\n");
                SetFull(true);await Task.Delay(550);
                if(!full || Player!=beforeResize || (ActualWidth>ActualHeight && !Touch.IsDoubleTapEnabled))
                    throw new Exception("landscape gesture state");
                if(ActualWidth>ActualHeight)
                {
                    GesturePreference.IsChecked=false;
                    if(Touch.IsDoubleTapEnabled || Touch.ManipulationMode!=Windows.UI.Xaml.Input.ManipulationModes.System)
                        throw new Exception("disabled landscape gestures");
                    GesturePreference.IsChecked=true;
                    if(!Touch.IsDoubleTapEnabled)throw new Exception("restored landscape gestures");
                    gesturing=true;gestureStart=Player.Position.TotalSeconds;
                    Drag(60,0,0);
                    if(!drag || gestureSeek<0)throw new Exception("landscape drag state");
                }
                SetFull(false);
                if(gesturing || drag || Touch.IsDoubleTapEnabled || GestureHint.Visibility==On)
                    throw new Exception("gesture cleanup");
                SetFull(true);
                GoHome(null,null);
                try { await WaitFor(()=>!full && view==null && Stage.Visibility==Off && source==null && !clock.IsEnabled && history.Count==0); }
                catch(TimeoutException e)
                {
                    throw new TimeoutException("home cleanup full="+full+" detail="+(view!=null)+" stage="+Stage.Visibility+
                        " source="+(source!=null)+" clock="+clock.IsEnabled+" history="+history.Count,e);
                }
                await FileIO.AppendTextAsync(log,"home OK memory="+Windows.System.MemoryManager.AppMemoryUsage+"\r\nPASS\r\n");
            }
            finally{if(Stage.Visibility==On)await StopMedia();SaveTrace();}
        }
    }
}

