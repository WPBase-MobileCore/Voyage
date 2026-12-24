using System;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    public interface IOAuthBrowserLauncher
    {
        Task<bool> LaunchAsync(Uri authorizationUri);
    }
}
