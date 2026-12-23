using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
namespace Voyage
{
    sealed partial class App : Application
    {
        public App() { InitializeComponent(); }
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try { if (Window.Current.Content == null) Window.Current.Content = new MainPage(); }
            catch(System.Exception ex) { Report(ex); }
            Window.Current.Activate();
        }
        static async void Report(System.Exception ex)
        {
            Window.Current.Content = new Windows.UI.Xaml.Controls.TextBlock {Text=ex.Message};
            var f=await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("result.txt",Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await Windows.Storage.FileIO.WriteTextAsync(f,ex.ToString());
        }
    }
}
