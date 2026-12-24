using System;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// MobileCore-branded SDK entry point. All behavior is inherited from the
    /// existing <see cref="MegaClient"/> implementation; no second SDK fork is introduced.
    /// </summary>
    public sealed class MobileCoreClient : MegaClient
    {
        public MobileCoreClient(
            MobileCoreClientOptions options,
            IMegaApiTransport transport,
            IOAuthTokenStore tokenStore,
            IOAuthBrowserLauncher browser,
            IOAuthAuthorizationStore authorizationStore = null,
            IActivityQueueStore queueStore = null)
            : base(options, transport, tokenStore, browser, authorizationStore, queueStore)
        {
        }
    }
}
