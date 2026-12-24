using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    public enum AccountPage { Overview, Login, Register, Recovery, Security, Devices, Apps, Privacy, Profile, History, Verify }
    public enum AccountOpenResult { Opened, NotPublished, Unavailable, BrowserUnavailable }

    /// <summary>Opens sensitive account operations in the system browser without passing a token.</summary>
    public sealed class AccountCenter
    {
        private readonly IOAuthBrowserLauncher _browser;
        private readonly string _origin;
        private readonly HttpClient _probe;
        private static readonly Lazy<HttpClient> Anonymous = new Lazy<HttpClient>(() =>
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(8) });

        public AccountCenter(IOAuthBrowserLauncher browser, string apiBaseUrl = null)
            : this(browser, apiBaseUrl, null) { }

        internal AccountCenter(IOAuthBrowserLauncher browser, string apiBaseUrl, HttpClient probe)
        {
            _browser = browser ?? throw new ArgumentNullException(nameof(browser));
            _origin = ServiceDirectory.Current.Origin(MobileService.Identity, MobileCoreServiceEndpoints.ResolveApiBaseUrl(apiBaseUrl));
            _probe = probe;
        }

        public Uri GetUri(AccountPage page)
        {
            var suffix = "";
            switch (page)
            {
                case AccountPage.Overview: break;
                case AccountPage.Login: suffix = "/login"; break;
                case AccountPage.Register: suffix = "/register"; break;
                case AccountPage.Recovery: suffix = "/recovery"; break;
                case AccountPage.Security: suffix = "/security"; break;
                case AccountPage.Devices: suffix = "/devices"; break;
                case AccountPage.Apps: suffix = "/apps"; break;
                case AccountPage.Privacy: suffix = "/privacy"; break;
                case AccountPage.Profile: suffix = "/profile"; break;
                case AccountPage.History: suffix = "/history"; break;
                case AccountPage.Verify: suffix = "/verify"; break;
                default: throw new ArgumentOutOfRangeException(nameof(page));
            }
            return new Uri(_origin + "/account" + suffix);
        }

        public async Task<bool> OpenAsync(AccountPage page) =>
            await TryOpenAsync(page) == AccountOpenResult.Opened;

        // The gateway and the identity application can be deployed independently. Check the
        // actual page, without a cookie or access token. Never launch a URL from a response.
        public async Task<AccountOpenResult> TryOpenAsync(AccountPage page, CancellationToken cancellationToken = default(CancellationToken))
        {
            var uri = GetUri(page);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var isPublic = page == AccountPage.Login || page == AccountPage.Register || page == AccountPage.Recovery;
                var status = await InspectAsync(uri, isPublic, cancellationToken);
                if (status.HasValue) return status.Value;
                if (!isPublic)
                {
                    // An upstream may know the protected route but lack its sign-in form.
                    status = await InspectAsync(GetUri(AccountPage.Login), true, cancellationToken);
                    if (status.HasValue) return status.Value;
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return AccountOpenResult.Unavailable;
            }
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await _browser.LaunchAsync(uri) ? AccountOpenResult.Opened : AccountOpenResult.BrowserUnavailable;
            }
            catch (Exception) { return AccountOpenResult.BrowserUnavailable; }
        }

        private async Task<AccountOpenResult?> InspectAsync(Uri uri, bool isPublic, CancellationToken ct)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
            {
                request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache, no-store");
                request.Headers.TryAddWithoutValidation("Accept", "text/html");
                using (var result = await (_probe ?? Anonymous.Value).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    var status = (int)result.StatusCode;
                    if (status == 404 || status == 410) return AccountOpenResult.NotPublished;
                    if (result.RequestMessage?.RequestUri != uri) return AccountOpenResult.Unavailable;
                    if (isPublic)
                    {
                        IEnumerable<string> values;
                        if (status == 200 && string.Equals(result.Content?.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase)
                            && result.Headers.TryGetValues("X-MobileCore-Account", out values) && values.SequenceEqual(new[] { "1" }))
                            return null;
                    }
                    else if (status == 302)
                    {
                        var expected = GetUri(AccountPage.Login).AbsoluteUri + "?returnUrl=" + Uri.EscapeDataString(uri.AbsolutePath);
                        var location = result.Headers.Location;
                        if (location != null && string.Equals(new Uri(uri, location).AbsoluteUri, expected, StringComparison.Ordinal))
                            return null;
                    }
                    return AccountOpenResult.Unavailable;
                }
            }
        }
    }
}
