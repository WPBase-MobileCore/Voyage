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
        const string Resource="WPBase.Voyage.Bili";
        PasswordVault vault=new PasswordVault();
        bool switching;
        CancellationTokenSource login;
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
                    api.Dispose();api=new Bili(c.Password);
                }
            }
            catch {settings.Remove("active");}
            UpdateList();
            Accounts.SelectionChanged+=async(s,e)=>{
                if(!switching && Accounts.SelectedItem!=null)
                    await Guard(()=>Switch((string)Accounts.SelectedItem));
            };
            Theme.SelectedIndex=(int)Setting("theme",0);
            Root.RequestedTheme=(ElementTheme)Theme.SelectedIndex;
            Theme.SelectionChanged+=(s,e)=>{Root.RequestedTheme=(ElementTheme)Theme.SelectedIndex;settings["theme"]=(double)Theme.SelectedIndex;};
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
            else {var c=vault.Retrieve(Resource,id);c.RetrievePassword();next=new Bili(c.Password);}
            page.Cancel();await StopMedia();
            api.Dispose();api=next;settings["active"]=api.Account;
            UpdateList();CloseSettings();await Channel("热门");
        }
        void Settings(object sender,RoutedEventArgs e)
        {
            Prefs.Visibility=On;
            LoginState.Text=api.Account==""?"游客 · 登录后可访问个人内容":"当前 UID "+api.Account;
        }
        void CloseSettings()
        {
            login?.Cancel();QR.Source=null;QR.Visibility=Off;Prefs.Visibility=Off;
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
            await Guard(async()=>{vault.Remove(vault.Retrieve(Resource,api.Account));await Switch("游客");});
        }
        async void Login(object sender,RoutedEventArgs e)
        {
            login?.Cancel();login=new CancellationTokenSource();
            var ct=login.Token;
            try
            {
                using(var guest=new Bili())
                {
                    LoginState.Text="正在获取登录码…";
                    var q=await guest.Qr(ct);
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
                        var state=await guest.Poll((string)q["qrcode_key"],ct);
                        ct.ThrowIfCancellationRequested();
                        int code=(int)state["code"];
                        if(code==86101)continue;
                        if(code==86090){LoginState.Text="请在手机上确认";continue;}
                        if(code!=0){LoginState.Text="登录码已失效，请重新扫码";QR.Visibility=Off;break;}
                        var me=await guest.Me(ct);
                        if(guest.Account=="" || guest.Account!=Field(me,"mid"))throw new Fault(Failure.Auth,"会话校验失败");
                        vault.Add(new PasswordCredential(Resource,guest.Account,guest.Session));
                        await Switch(guest.Account);break;
                    }
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){LoginState.Text=ex.Message;}
        }
    }
}
