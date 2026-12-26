using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;
using QRCoder;

namespace Voyage
{
    public sealed partial class MainPage
    {
        const string Resource="WPBase.Voyage.Bili",TokenResource="WPBase.Voyage.App";
        // Accounts signed in before 1.4.1 have no token until they scan again.
        string Token(string account)
        {
            try {var c=vault.Retrieve(TokenResource,account);c.RetrievePassword();return c.Password;}
            catch(Exception){return "";}
        }
        PasswordVault vault=new PasswordVault();
        bool switching;
        CancellationTokenSource login,identity;
        double Setting(string key,double fallback)=>settings.ContainsKey(key)?(double)settings[key]:fallback;
        void InitAccounts()
        {
            var current=(string)settings["active"]??"";
            api=new Bili();
            try
            {
                if(current!="")
                {
                    var c=vault.Retrieve(Resource,current);c.RetrievePassword();
                    api.Dispose();api=new Bili(c.Password){AccessToken=Token(current)};
                }
            }
            catch {settings.Remove("active");}
            _=Identify(api);
            UpdateList();
            Accounts.SelectionChanged+=async(s,e)=>{
                if(!switching && Accounts.SelectedItem!=null)
                    await Guard(()=>Switch((string)Accounts.SelectedItem));
            };
            Theme.SelectedIndex=(int)Setting("theme",0);
            Root.RequestedTheme=(ElementTheme)Theme.SelectedIndex;
            Theme.SelectionChanged+=(s,e)=>{Root.RequestedTheme=(ElementTheme)Theme.SelectedIndex;settings["theme"]=(double)Theme.SelectedIndex;};
        }
        async Task Identify(Bili client)
        {
            client.RestoreDevice(settings["device"] as string);
            try
            {
                await client.Device(CancellationToken.None);
                settings["device"]=client.DeviceSession;
            }
            // Writes ask for the identifiers again, so a failure here only delays them.
            catch(Exception){}
        }
        void UpdateList()
        {
            switching=true;
            var names=vault.RetrieveAll().Where(c=>c.Resource==Resource).Select(c=>c.UserName).ToList();
            names.Insert(0,"游客");
            Accounts.ItemsSource=names;Accounts.SelectedIndex=Math.Max(0,names.IndexOf(api.Account));
            switching=false;
        }
        async Task Switch(string id)
        {
            Bili next;
            if(id=="游客")next=new Bili();
            else {var c=vault.Retrieve(Resource,id);c.RetrievePassword();next=new Bili(c.Password){AccessToken=Token(id)};}
            page.Cancel();await StopMedia();
            api.Dispose();api=next;settings["active"]=api.Account;
            LoadProgress();
            _=Identify(api);_=RefreshTile();
            UpdateList();CloseSettings();await Navigate(current??Home,true,HomeSection);
        }
        internal async void Settings(object sender,RoutedEventArgs e)
        {
            if(DrawerOpen)Shell.IsPaneOpen=false;
            SocialPrefs.Visibility=Off;PrefsHome.Visibility=On;Prefs.Visibility=On;ShowTileState();
            identity?.Cancel();identity=new CancellationTokenSource();
            var ct=identity.Token;
            MyPhoto.ImageSource=null;
            RemoveButton.Visibility=api.Account==""?Off:On;
            MyName.Text=api.Account==""?"游客":"我的主页";
            LoginState.Text=api.Account==""?"登录后可访问个人内容":"UID "+api.Account+"  ·  个人主页";
            if(api.Account=="")return;
            try
            {
                var data=await api.Me(ct);
                if(ct.IsCancellationRequested || Field(data,"mid")!=api.Account)return;
                MyName.Text=Field(data,"uname","name");
                MyPhoto.ImageSource=Make("","",null,Field(data,"face")).Cover;
            }
            catch(OperationCanceledException){}
            catch(Exception){if(!ct.IsCancellationRequested)LoginState.Text="资料暂不可用 · 点按查看个人主页";}
        }
        void ShowSocialAccountPage()
        {
            Prefs.Visibility=On;PrefsHome.Visibility=Off;SocialPrefs.Visibility=On;
        }
        void CloseSocialAccountPage()
        {
            SocialPrefs.Visibility=Off;PrefsHome.Visibility=On;
        }
        async void OpenSocialAccount(object sender,RoutedEventArgs e)
        {
            ShowSocialAccountPage();
            await RefreshSocialAccountAsync();
        }
        async void RefreshSocialAccount(object sender,RoutedEventArgs e)=>await RefreshSocialAccountAsync();
        async Task RefreshSocialAccountAsync()
        {
            if(!SocialRefreshButton.IsEnabled)return;
            SocialRefreshButton.IsEnabled=false;
            try { await TryRestoreSocialAsync(); }
            finally { SocialRefreshButton.IsEnabled=true; }
        }
        void CloseSettings()
        {
            if(BarragePrefs.Visibility==On)CloseBarrage();
            identity?.Cancel();login?.Cancel();QR.Source=null;QR.Visibility=Off;
            CloseSocialAccountPage();Prefs.Visibility=Off;
        }
        async void MyProfile(object sender,RoutedEventArgs e)
        {
            long id;if(!long.TryParse(api.Account,out id)){LoginState.Text="请先登录";return;}
            CloseSettings();await Guard(()=>User(id));
        }
        async void RemoveAccount(object sender,RoutedEventArgs e)
        {
            if(api.Account=="")return;
            var d=new Windows.UI.Xaml.Controls.ContentDialog {Title="从本机移除 "+api.Account+"？",PrimaryButtonText="移除",SecondaryButtonText="取消"};
            if(await d.ShowAsync()!=Windows.UI.Xaml.Controls.ContentDialogResult.Primary)return;
            await Guard(async()=>{vault.Remove(vault.Retrieve(Resource,api.Account));
                if(api.AccessToken!="")vault.Remove(vault.Retrieve(TokenResource,api.Account));
                await Switch("游客");});
        }
        async void Login(object sender,RoutedEventArgs e)
        {
            identity?.Cancel();login?.Cancel();login=new CancellationTokenSource();
            var ct=login.Token;
            try
            {
                using(var guest=new Bili())
                {
                    // The session is bound to the device that requested the code; later writes must present the same one.
                    guest.RestoreDevice(settings["device"] as string);
                    await guest.Device(ct);
                    LoginState.Text="正在获取登录码…";
                    var q=await guest.LoginCode(ct);
                    using(var gen=new QRCodeGenerator())
                    using(var matrix=gen.CreateQrCode((string)q["url"],QRCodeGenerator.ECCLevel.M))
                    using(var png=new PngByteQRCode(matrix))
                    using(var ms=new InMemoryRandomAccessStream())
                    {
                        using(var writer=new DataWriter(ms)){writer.WriteBytes(png.GetGraphic(5));await writer.StoreAsync();writer.DetachStream();}
                        ms.Seek(0);var bitmap=new BitmapImage();await bitmap.SetSourceAsync(ms);
                        ct.ThrowIfCancellationRequested();QR.Source=bitmap;QR.Visibility=On;
                    }
                    LoginState.Text="请用哔哩哔哩客户端扫码";
                    while(!ct.IsCancellationRequested)
                    {
                        await Task.Delay(2500,ct);
                        int code=await guest.LoginState((string)q["auth_code"],ct);
                        ct.ThrowIfCancellationRequested();
                        if(code==86039)continue;
                        if(code==86090){LoginState.Text="请在手机上确认";continue;}
                        if(code!=0){LoginState.Text="登录码已失效，请重新扫码";QR.Visibility=Off;break;}
                        var me=await guest.Me(ct);
                        if(guest.Account=="" || guest.Account!=Field(me,"mid"))throw new Fault(Failure.Auth,"会话校验失败");
                        vault.Add(new PasswordCredential(Resource,guest.Account,guest.Session));
                        vault.Add(new PasswordCredential(TokenResource,guest.Account,guest.AccessToken));
                        await Switch(guest.Account);break;
                    }
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){LoginState.Text=ex.Message;}
        }
    }
}
