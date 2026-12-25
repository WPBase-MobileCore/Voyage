using System;
using System.Threading;
using System.Linq;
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
            new WindowsMegaApiTransport(),new DurableTokenStore(VoyageId),new WindowsOAuthBrowserLauncher(),new DurableAuthorizationStore(VoyageId));
        readonly SemaphoreSlim socialGate=new SemaphoreSlim(1);
        string socialSubject;
        bool watchAuthorized;
        string[] watchAllowedTypes=new string[0];
        bool socialDialog;
        static readonly string[] WatchTypes={"bilibili.video.watching","bilibili.episode.watching","bilibili.live.watching"};
        static readonly string[] WatchAudiences={"","self","friends","public"};
        static bool NeedsLogin(OAuthClientException ex)
        {
            string code=ex.Code??"";
            return code=="not_authenticated" || code=="no_refresh_token" || code.IndexOf("invalid_grant",StringComparison.OrdinalIgnoreCase)>=0 || code.IndexOf("AUTH_REFRESH_INVALID",StringComparison.OrdinalIgnoreCase)>=0 || code.IndexOf("AUTH_SESSION_REVOKED",StringComparison.OrdinalIgnoreCase)>=0 || code.IndexOf("CONSENT_REVOKED",StringComparison.OrdinalIgnoreCase)>=0;
        }
        void ShowSocialLoggedOut()
        {
            SocialLoginText.Text="未登录";
            SocialAccountSummary.Text="未登录 MobileCore";
            SocialSessionStatus.Text="登录后可管理 Social 共享权限";
            SocialIdentityText.Text="";SocialIdentityText.Visibility=Off;SocialPhoto.ImageSource=null;
            SocialSignInButton.Content="登录";SocialSignOutButton.Visibility=Off;
            SocialConfigureButton.IsEnabled=false;SocialWatchStatus.Text="关闭 · 未登录";
            watchAuthorized=false;watchAllowedTypes=new string[0];
            pulse.Stop();liveId=Guid.Empty;reported=null;SetWatchingVideo(null,"ended");
        }
        void ShowWatchPrivacy(AppSharing cfg)
        {
            if(cfg==null){SocialWatchStatus.Text="暂时无法验证共享权限";return;}
            var supported=WatchTypes.Where(t=>cfg.Find(t)!=null).Select(t=>cfg.Find(t)).ToArray();
            if(supported.Length==0){SocialWatchStatus.Text="服务端尚未注册观看状态类型";return;}
            if(!cfg.Account.ActivitySharingEnabled){SocialWatchStatus.Text="关闭 · Social 账户活动共享未启用";return;}
            if(!watchAuthorized){SocialWatchStatus.Text="关闭 · 本机未启用观看状态共享";return;}
            var audiences=supported.Where(t=>t.RealtimeEnabled).Select(t=>t.Audience).Distinct().ToArray();
            int index=audiences.Length==1?Array.IndexOf(WatchAudiences,audiences[0]):-1;
            string audience=index==1?"仅自己":index==2?"好友可见":index==3?"公开":"按类型设置";
            SocialWatchStatus.Text="已开启 · "+audience+(watchAllowedTypes.Length<supported.Length?" · 部分类型":"");
        }
        async Task<bool> RestoreSocialAsync()
        {
            await socialGate.WaitAsync();
            try
            {
                var user=await social.GetUserInfoAsync();
                if (socialSubject!=null && socialSubject!=user.Subject) { liveId=Guid.Empty;reported=null;pulse.Stop(); }
                socialSubject=user.Subject;
                SocialLoginText.Text=string.IsNullOrWhiteSpace(user.DisplayName)?"MobileCore 已登录":user.DisplayName;
                SocialAccountSummary.Text=SocialLoginText.Text;
                SocialSessionStatus.Text="已登录 · 授权已验证";
                SocialIdentityText.Text="账户 ID："+user.Subject;SocialIdentityText.Visibility=On;
                SocialPhoto.ImageSource=Make("","",null,user.AvatarUrl).Cover;
                SocialSignInButton.Content="重新授权";SocialSignOutButton.Visibility=On;
                SocialConfigureButton.IsEnabled=true;
                try
                {
                    var cfg=await social.GetAppSharingAsync(CancellationToken.None);
                    watchAllowedTypes=WatchTypes.Where(t=>cfg.Find(t)?.RealtimeEnabled==true).ToArray();
                    watchAuthorized=settings["watch.enabled"] as bool? == true &&
                        (string)settings["watch.subject"]==socialSubject && cfg.Account.ActivitySharingEnabled &&
                        watchAllowedTypes.Length>0;
                    ShowWatchPrivacy(cfg);
                }
                catch { watchAuthorized=false;watchAllowedTypes=new string[0];ShowWatchPrivacy(null); }
                return true;
            }
            catch(OAuthClientException ex) when(NeedsLogin(ex))
            {
                socialSubject=null;ShowSocialLoggedOut();
                return false;
            }
            catch(Exception)
            {
                watchAuthorized=false;watchAllowedTypes=new string[0];
                if(socialSubject==null)SocialLoginText.Text="账户暂未验证";
                SocialAccountSummary.Text="账户暂未验证";
                SocialSessionStatus.Text="暂时无法验证会话，未主动删除本地凭据";
                SocialConfigureButton.IsEnabled=false;
                SocialWatchStatus.Text="暂停上报 · 等待授权验证";
                try
                {
                    if(await new DurableTokenStore(VoyageId).LoadAsync()!=null)
                    {SocialSignInButton.Content="重新授权";SocialSignOutButton.Visibility=On;}
                }
                catch(Exception) { }
                throw;
            }
            finally { socialGate.Release(); }
        }
        async Task TryRestoreSocialAsync()
        {
            try { if(await RestoreSocialAsync() && Playing)ReportWatching("active"); }
            catch(Exception) { }
        }
        async Task LaunchSocialAsync()
        {
            await social.LaunchSignInAsync(new[]{"profile.read","offline_access","activity.write","content.share"});
        }
        async void SocialSignIn(object sender,RoutedEventArgs e)=>await Guard(LaunchSocialAsync);
        async void SocialSignOut(object sender,RoutedEventArgs e)=>await Guard(async()=>{
            if(!SocialSignOutButton.IsEnabled || socialDialog)return;
            SocialSignOutButton.IsEnabled=false;
            await socialGate.WaitAsync();
            try
            {
                watchAuthorized=false;settings["watch.enabled"]=false;
                await UpdateWatching("ended",false);
                try { await social.SignOutAsync(); }
                finally
                {
                    pulse.Stop();liveId=Guid.Empty;reported=null;socialSubject=null;
                    settings.Remove("watch.subject");settings.Remove("watch.login");settings.Remove("watch.configurePending");
                    ShowSocialLoggedOut();
                }
            }
            finally { socialGate.Release();SocialSignOutButton.IsEnabled=true; }
        });
        async void SocialConfigure(object sender,RoutedEventArgs e)=>await Guard(ConfigureWatching);
        readonly SemaphoreSlim watchGate=new SemaphoreSlim(1);
        readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(35)};
        VideoShare watchSource,reported;
        Guid liveId;
        string watchState,device;
        bool SharingWatch=>
#if VOYAGE_TEST
            !Smoke.Automated &&
#endif
            watchAuthorized && settings["watch.enabled"] as bool? == true;
        void InitWatching()
        {
            settings.Remove("Voyage.WatchingVideo.v1");
            settings.Remove("watch.login");
            device=settings["watch.device"] as string??Guid.NewGuid().ToString("N");
            settings["watch.device"]=device;
            pulse.Tick+=(s,e)=>ReportWatching(watchState,true);
            Application.Current.Suspending+=async(s,e)=>{
                var def=e.SuspendingOperation.GetDeferral();
                try{await UpdateWatching("ended",false);}finally{def.Complete();}
            };
            Application.Current.Resuming+=(s,e)=>{if(aid!=0 || room!=0)watchSource=CurrentVideoShare;_=TryRestoreSocialAsync();};
#if VOYAGE_TEST
            if(!Smoke.Automated)
#endif
            _=TryRestoreSocialAsync();
        }
        internal async Task OpenVoyage(Uri uri)
        {
            var url=uri.AbsoluteUri;
            if(url.StartsWith(ReturnUrl+"?",StringComparison.Ordinal)){
                await social.CompleteSignInAsync(uri);
                ShowSocialAccountPage();
                await RestoreSocialAsync();
                bool configure=settings["watch.configurePending"] as bool? == true;
                settings.Remove("watch.configurePending");
                if(configure)await ConfigureWatching();
                else Toast("MobileCore 已登录");
                return;
            }
            var m=Regex.Match(url,@"\Avoyage://(?:live/([1-9][0-9]{0,17})|(?:video/|episode/([1-9][0-9]{0,17})/)(BV[A-Za-z0-9]{10})/([1-9][0-9]{0,3}))\z");
            if(!m.Success){Toast("无法识别分享链接");return;}
            if(m.Groups[1].Success)await OpenRoom(long.Parse(m.Groups[1].Value));
            else await Video(m.Groups[3].Value,m.Groups[2].Success?long.Parse(m.Groups[2].Value):0,0,int.Parse(m.Groups[4].Value));
        }
        async Task ConfigureWatching()
        {
            if(socialDialog)return;
            socialDialog=true;
            try
            {
                if(!await RestoreSocialAsync())
                {
                    settings["watch.configurePending"]=true;
                    await LaunchSocialAsync();return;
                }
                var cfg=await social.GetAppSharingAsync(CancellationToken.None);
                var types=WatchTypes.Where(t=>cfg.Find(t)!=null).ToArray();
                if(types.Length==0){Toast("服务端尚未注册观看状态类型");return;}
                var current=types.Select(t=>cfg.Find(t)).FirstOrDefault(t=>t.RealtimeEnabled);
                int initial=SharingWatch && current!=null?Array.IndexOf(WatchAudiences,current.Audience):0;
                var choices=new ComboBox{ItemsSource=new[]{"关闭上报","仅自己","好友可见","公开"},SelectedIndex=Math.Max(0,initial)};
                var dialog=new ContentDialog{Title="观看状态 · 不保存观看历史",Content=choices,PrimaryButtonText="应用",SecondaryButtonText="取消"};
                if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
                int selected=choices.SelectedIndex;
                if(selected<0)return;
                watchAuthorized=false;settings["watch.enabled"]=false;
                await UpdateWatching("ended",false);
                foreach(var kind in types)
                    cfg=selected==0?await social.UpdateAppSharingAsync(cfg,kind,false,false):
                        await social.UpdateActivityAudienceAsync(cfg,kind,WatchAudiences[selected],true,false);
                if(selected==0){ShowWatchPrivacy(cfg);Toast("已停止上报");return;}
                if(!cfg.Account.ActivitySharingEnabled){ShowWatchPrivacy(cfg);Toast("请先在 Social 隐私设置中开启活动共享");return;}
                settings["watch.enabled"]=true;settings["watch.subject"]=socialSubject;
                watchAllowedTypes=WatchTypes.Where(t=>cfg.Find(t)?.RealtimeEnabled==true).ToArray();
                watchAuthorized=watchAllowedTypes.Length>0;
                ShowWatchPrivacy(cfg);
                if(Playing)ReportWatching("active");
                Toast("已设置观看状态");
            }
            catch(Exception ex){ShowWatchPrivacy(null);Toast("观看状态设置未完成："+ex.Message);}
            finally { socialDialog=false; }
        }
        async void ReportWatching(string state,bool heartbeat=false){await UpdateWatching(state,heartbeat);}
        async Task UpdateWatching(string state,bool heartbeat)
        {
            if(state=="ended"){pulse.Stop();}
            if(heartbeat && watchGate.CurrentCount==0)return;
            var source=watchSource;
            if(state!="ended" && (!SharingWatch || source==null))return;
            await watchGate.WaitAsync();
            try {
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
                    var ct=timeout.Token;
                    if(state=="ended" || reported!=source){
                        var old=liveId;
                        SetWatchingVideo(null,"ended");
                        if(old!=Guid.Empty)await social.EndActivityAsync(old,ct);
                        liveId=Guid.Empty;reported=null;
                        if(state=="ended")return;
                    }
                    if(!SharingWatch||source!=watchSource||!watchAllowedTypes.Contains(source.Type+".watching"))return;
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
            }catch(MegaApiException ex) when(ex.StatusCode==404 || ex.StatusCode==410)
            {liveId=Guid.Empty;reported=null;if(state!="ended" && SharingWatch){watchState=state;pulse.Start();}}
            catch(Exception)
            {
                // Preserve the activity identifier on transient failures so the next heartbeat
                // can retry rather than creating duplicate live sessions.
                watchState=state;
                if(liveId!=Guid.Empty || (state!="ended" && SharingWatch))pulse.Start();
            }
            finally{watchGate.Release();}
        }
    }
}

