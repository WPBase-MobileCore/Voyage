using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
namespace Voyage
{
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();
#if VOYAGE_TEST
            UnhandledException+=(s,e)=>{
                try{System.IO.File.WriteAllText(System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path,"crash.txt"),e.Exception.ToString());}catch{}
            };
#endif
        }
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try { if (Window.Current.Content == null) Window.Current.Content = new MainPage(); }
            catch(System.Exception ex) { Report(ex); }
            Window.Current.Activate();
        }
        protected override async void OnActivated(IActivatedEventArgs e)
        {
            if(!(e is ProtocolActivatedEventArgs p))return;
            var page=Window.Current.Content as MainPage;
            if(page==null) Window.Current.Content=page=new MainPage();
            Window.Current.Activate();
            await page.Guard(()=>page.OpenVoyage(p.Uri));
        }
        static async void Report(System.Exception ex)
        {
            Window.Current.Content = new Windows.UI.Xaml.Controls.TextBlock {Text=ex.Message};
            var f=await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("result.txt",Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await Windows.Storage.FileIO.WriteTextAsync(f,ex.ToString());
        }
    }
}
