using System;
using Windows.ApplicationModel.Background;
using Windows.Security.Credentials;
using Windows.Storage;

namespace Voyage.Background
{
    public sealed class TileTask : IBackgroundTask
    {
        public async void Run(IBackgroundTaskInstance taskInstance)
        {
            var work=taskInstance.GetDeferral();
            var settings=ApplicationData.Current.LocalSettings.Values;
            try
            {
                int channel=settings.ContainsKey("tileTheme")?Convert.ToInt32(settings["tileTheme"]):TileFeed.Default;
                await TileFeed.Refresh(channel,Session(settings["active"] as string),settings["device"] as string,true);
            }
            catch(Exception){}
            finally {work.Complete();}
        }
        static string Session(string account)
        {
            if(string.IsNullOrEmpty(account))return "";
            try
            {
                var saved=new PasswordVault().Retrieve("WPBase.Voyage.Bili",account);
                saved.RetrievePassword();
                return saved.Password;
            }
            catch(Exception){return "";}
        }
    }
}
