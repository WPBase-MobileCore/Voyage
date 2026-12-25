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
            string fail=null;
            player.MediaFailed+=(s,e)=>fail=e.ErrorMessage;
            try
            {
                await FileIO.AppendTextAsync(log,test+" started\r\n");
                if(test=="journey" || test=="compat" || test=="soak")
                {
                    await shell.Journey(log,test=="compat",test=="soak");return true;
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
                                else player.SetMediaStreamSource(await Hls.Open(url,ct));
                                attached=true;break;
                            }
                            catch(Exception e){flv?.Dispose();flv=null;await FileIO.AppendTextAsync(log,e.GetType().Name+"\r\n");}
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
            finally{source?.Dispose();flv?.Dispose();}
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
        internal async Task Journey(StorageFile log,bool compat,bool soak)
        {
            if(api.Account!="")throw new InvalidOperationException("guest only");
            try
            {
                oldSystem=compat;simulateFailure=!compat;
                var window=Windows.UI.ViewManagement.ApplicationView.GetForCurrentView();
                window.SetPreferredMinSize(new Windows.Foundation.Size(320,320));
                window.TryResizeView(new Windows.Foundation.Size(380,660));
                await Task.Delay(500);
                await FileIO.AppendTextAsync(log,"window "+ActualWidth+" x "+ActualHeight+"\r\n");
                await Video("2");
                await WaitFor(()=>confirmed && Playing && paged && pageWidth>0);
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
                var initial=Player;
                var start=initial.Position.TotalSeconds;
                await FileIO.AppendTextAsync(log,"decoded "+format+" "+codec+" "+initial.NaturalVideoWidth+" speed="+initial.PlaybackRate+"\r\n");
                int frames=0;
                double maxError=0,leak=0;
                EventHandler<ScrollViewerViewChangedEventArgs> inspect=(s,e)=>{
                    var x=Stage.TransformToVisual(DetailScroll).TransformPoint(new Windows.Foundation.Point()).X;
                    double offset=DetailScroll.HorizontalOffset;
                    if(offset>1 && offset<pageWidth-1)frames++;
                    maxError=Math.Max(maxError,Math.Abs(x+offset));
                    if(offset>=pageWidth)leak=Math.Max(leak,x+Stage.ActualWidth);
                };
                DetailScroll.ViewChanged+=inspect;
                // A desktop can have system animations disabled. Drive intermediate viewport
                // positions explicitly, including a cancelled swipe and a reversal.
                var snap=DetailScroll.HorizontalSnapPointsType;
                DetailScroll.HorizontalSnapPointsType=SnapPointsType.None;
                foreach(int step in new[]{2,4,3,1,0,2,4,6,8,10,12,14,16,14,12,10,8,6,4,2,0})
                {
                    double x=pageWidth*step/8;
                    DetailScroll.ChangeView(x,null,null,true);
                    await WaitFor(()=>Math.Abs(DetailScroll.HorizontalOffset-x)<1);
                    await Task.Delay(35);
                }
                DetailScroll.HorizontalSnapPointsType=snap;
                foreach(int target in new[]{1,2,1,0,1,0})
                {
                    DetailScroll.ChangeView(target*pageWidth,null,null,false);
                    await WaitFor(()=>view.Tab==target && Math.Abs(DetailScroll.HorizontalOffset-target*pageWidth)<1);
                    await FileIO.AppendTextAsync(log,"tab "+target+" offset="+DetailScroll.HorizontalOffset+" hit="+Stage.IsHitTestVisible+"\r\n");
                    if(Player!=initial || Stage.IsHitTestVisible!=(target==0))throw new Exception("stage lifecycle");
                }
                DetailScroll.ChangeView(pageWidth,null,null,false);await Task.Delay(70);
                DetailScroll.ChangeView(0,null,null,false);
                await Task.Delay(750);
                DetailScroll.ViewChanged-=inspect;
                await FileIO.AppendTextAsync(log,"frames="+frames+" maxError="+maxError+" leak="+leak+" elapsed="+(Player.Position.TotalSeconds-start)+"\r\n");
                if(frames==0 || leak>1 || maxError>2 || Player!=initial || Player.Position.TotalSeconds<=start || view.Tab!=0)throw new Exception("swipe");
                SeekTo(35);await WaitFor(()=>Playing && Player.Position.TotalSeconds>25);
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
                await WaitFor(()=>aid==2 && cid==62131 && Playing && confirmed);
                await FileIO.AppendTextAsync(log,"rapid navigation OK\r\n");
                var beforeResize=Player;
                oldSystem=false;
                window.TryResizeView(new Windows.Foundation.Size(880,590));
                await WaitFor(()=>!paged && !full && DetailRegion.Visibility==On && Stage.ActualWidth>300);
                if(Player!=beforeResize)throw new Exception("wide player");
                await FileIO.AppendTextAsync(log,"wide "+ActualWidth+" x "+ActualHeight+"\r\n");
                SetFull(true);await Task.Delay(550);
                GoHome(null,null);
                await WaitFor(()=>!full && view==null && Stage.Visibility==Off && source==null && !clock.IsEnabled && history.Count==0);
                await FileIO.AppendTextAsync(log,"home OK memory="+Windows.System.MemoryManager.AppMemoryUsage+"\r\nPASS\r\n");
            }
            finally{if(Stage.Visibility==On)await StopMedia();SaveTrace();}
        }
    }
}
