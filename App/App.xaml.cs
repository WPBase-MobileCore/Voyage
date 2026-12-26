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
            UnhandledException+=(sender,e)=>{
                PlaybackLog.Write("unhandled",e.Exception);
#if VOYAGE_TEST
                try{System.IO.File.WriteAllText(System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path,"crash.txt"),e.Exception.GetType().Name);}catch(System.IO.IOException){}
#endif
            };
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
        static void Report(System.Exception ex)
        {
            PlaybackLog.Write("launch",ex);
            Window.Current.Content = new Windows.UI.Xaml.Controls.TextBlock {Text="启动失败，请重新打开应用"};
        }
    }
}
