using System;
using System.Threading.Tasks;
using Windows.System;

namespace MegaApp.Sdk.Uwp
{
    public sealed class WindowsOAuthBrowserLauncher : IOAuthBrowserLauncher
    {
        public async Task<bool> LaunchAsync(Uri authorizationUri)
        {
            if (authorizationUri == null)
            {
                throw new ArgumentNullException(nameof(authorizationUri));
            }

            return await Launcher.LaunchUriAsync(authorizationUri);
        }
    }
}
