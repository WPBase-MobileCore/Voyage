using System;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed partial class MainPage
    {
        const string VoyageId="mobilecore-voyage-uwp",ReturnUrl="voyage://auth/callback";
        readonly MegaClient social=new MegaClient(new MegaClientOptions{ClientId=VoyageId,RedirectUri=ReturnUrl},
            new WindowsMegaApiTransport(),new PasswordVaultTokenStore(VoyageId),new WindowsOAuthBrowserLauncher(),new PasswordVaultAuthorizationStore(VoyageId));
        readonly SemaphoreSlim watchGate=new SemaphoreSlim(1);
        readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(35)};
        VideoShare watchSource,reported;
        Guid liveId;
        string watchState,device;
        bool SharingWatch=>
#if VOYAGE_TEST
            !Smoke.Automated &&
#endif
            settings["watch.enabled"] as bool? == true;
        void InitWatching()
        {
            settings.Remove("Voyage.WatchingVideo.v1");
            device=settings["watch.device"] as string??Guid.NewGuid().ToString("N");
            settings["watch.device"]=device;
            pulse.Tick+=(s,e)=>ReportWatching(watchState,true);
            Application.Current.Suspending+=async(s,e)=>{
                var def=e.SuspendingOperation.GetDeferral();
                try{await UpdateWatching("ended",false);}finally{def.Complete();}
            };
            Application.Current.Resuming+=(s,e)=>{if(aid!=0 || room!=0)watchSource=CurrentVideoShare;if(Playing)ReportWatching("active");};
        }
        internal async Task OpenVoyage(Uri uri)
        {
            var url=uri.AbsoluteUri;
            if(url.StartsWith(ReturnUrl+"?",StringComparison.Ordinal)){
                await social.CompleteSignInAsync(uri);
                settings["watch.login"]=true;
                await ConfigureWatching();
                return;
            }
            var m=Regex.Match(url,@"\Avoyage://(?:live/([1-9][0-9]{0,17})|(?:video/|episode/([1-9][0-9]{0,17})/)(BV[A-Za-z0-9]{10})/([1-9][0-9]{0,3}))\z");
            if(!m.Success){Toast("无法识别分享链接");return;}
            if(m.Groups[1].Success)await OpenRoom(long.Parse(m.Groups[1].Value));
            else await Video(m.Groups[3].Value,m.Groups[2].Success?long.Parse(m.Groups[2].Value):0,0,int.Parse(m.Groups[4].Value));
        }
        async Task ConfigureWatching()
        {
            var choices=new ComboBox{ItemsSource=new[]{"关闭上报","仅自己","好友可见","公开"},SelectedIndex=0};
            var dialog=new ContentDialog{Title="观看状态 · 不保存观看历史",Content=choices,PrimaryButtonText="应用",SecondaryButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            settings["watch.enabled"]=false;
            await UpdateWatching("ended",false);
            if(choices.SelectedIndex<=0){Toast("已停止上报");return;}
            if(settings["watch.login"] as bool? !=true){
                await social.LaunchSignInAsync(new[]{"profile.read","offline_access","activity.write","content.share"});
                return;
            }
            try {
                var cfg=await social.GetAppSharingAsync(CancellationToken.None);
                foreach(var kind in new[]{"video","episode","live"})
                    cfg=await social.UpdateActivityAudienceAsync(cfg,"bilibili."+kind+".watching",new[]{"","self","friends","public"}[choices.SelectedIndex],true,false);
                if(!cfg.Account.ActivitySharingEnabled){Toast("请先在 Social 隐私设置中开启活动共享");return;}
                settings["watch.enabled"]=true;
                if(Playing)ReportWatching("active");
                Toast("已设置观看状态");
            } catch { settings.Remove("watch.login");Toast("设置失败，请检查授权后重试"); }
        }
        async void ReportWatching(string state,bool heartbeat=false){await UpdateWatching(state,heartbeat);}
        async Task UpdateWatching(string state,bool heartbeat)
        {
            if(state=="ended"){pulse.Stop();}
            var source=watchSource;
            if(state!="ended" && (!SharingWatch || source==null))return;
            await watchGate.WaitAsync();
            try {
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
                    var ct=timeout.Token;
                    if(state=="ended" || reported!=source){
                        var old=liveId;liveId=Guid.Empty;reported=null;
                        SetWatchingVideo(null,"ended");
                        if(old!=Guid.Empty)await social.EndActivityAsync(old,ct);
                        if(state=="ended")return;
                    }
                    if(!SharingWatch||source!=watchSource)return;
                    watchState=state;pulse.Start();
                    if(liveId==Guid.Empty){
                        var started=await social.StartActivityAsync(new MegaActivityStartRequest{
                            ActivityTypeId=source.Type+".watching",ClientActivityId=Guid.NewGuid().ToString("N"),DeviceId=device,
                            ContentRef=new MegaContentRef(VoyageId,source.Type,source.Key),StartedAtUtc=DateTimeOffset.UtcNow,
                            Payload=new JObject{["title"]=source.Title}
                        },false,ct);
                        liveId=started.ActivityId;reported=source;
                        heartbeat=false;
                    }
                    if(heartbeat)await social.HeartbeatActivityAsync(liveId,new MegaActivityHeartbeatRequest{OccurredAtUtc=DateTimeOffset.UtcNow},ct);
                    else await social.UpdateActivityAsync(liveId,new MegaActivityUpdateRequest{OccurredAtUtc=DateTimeOffset.UtcNow,State=state,Payload=new JObject{["title"]=source.Title}},ct);
                    SetWatchingVideo(source,state);
                }
            }catch{liveId=Guid.Empty;reported=null;}
            finally{watchGate.Release();}
        }
    }
}
