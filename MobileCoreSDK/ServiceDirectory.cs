using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    public enum MobileService { Identity, OAuth, Social, Store, Activity, Storage, Sync, Updates }

    // A process pins one validated map. Refresh only affects the next launch, never an in-flight
    // OAuth exchange, transfer journal, cache key or WebSocket reconnect.
    public sealed class ServiceDirectory
    {
        public const string Bootstrap = "https://api.mobilecore.win";
        public const string Discovery = Bootstrap + "/.well-known/mobilecore/v1";
        private const string Key = "MobileCore.Endpoints.v1";
        private static readonly string[] Names = { "Identity", "OAuth", "Social", "Store", "Activity", "Storage", "Sync", "Updates" };
        private readonly string[] origins;
        public int Revision { get; private set; }
        private ServiceDirectory(string[] values, int revision) { origins = values; Revision = revision; }
        public static readonly ServiceDirectory Default = new ServiceDirectory(null, 0);
        private static readonly Lazy<ServiceDirectory> Active = new Lazy<ServiceDirectory>(() => Cached(DateTime.UtcNow.Ticks));
        public static ServiceDirectory Current { get { return Active.Value; } }

        public string Origin(MobileService service, string configured = null)
        {
            if ((uint)service >= (uint)Names.Length) throw new ArgumentOutOfRangeException(nameof(service));
            if (!string.IsNullOrWhiteSpace(configured) &&
                !string.Equals(configured.TrimEnd('/'), Bootstrap, StringComparison.OrdinalIgnoreCase))
                return configured;
            return origins == null ? Bootstrap : origins[(int)service];
        }

        public static MobileService Route(string path)
        {
            var p = (path ?? "").Split('?')[0] + "/";
            // Only the profile and directory endpoints belong to Account.
            // Nested resources such as /users/{id}/posts stay on Social.
            const string users = "/api/v1/users/";
            if (p == users + "search/" || (p.StartsWith(users, StringComparison.Ordinal) &&
                p.Length == users.Length + 37 && Guid.TryParseExact(p.Substring(users.Length, 36), "D", out _)))
                return MobileService.Identity;
            if (p.StartsWith("/api/v2/oauth/", StringComparison.Ordinal)) return MobileService.OAuth;
            if (p.StartsWith("/api/v1/sync/", StringComparison.Ordinal)) return MobileService.Sync;
            if (p.StartsWith("/api/v1/updates/", StringComparison.Ordinal)) return MobileService.Updates;
            if (p.StartsWith("/api/v1/media/", StringComparison.Ordinal) ||
                (p.StartsWith("/api/v1/packages/", StringComparison.Ordinal) && p.EndsWith("/download/", StringComparison.Ordinal))) return MobileService.Storage;
            foreach (var prefix in new[] { "/account/", "/api/v1/auth/", "/api/v1/users/me/", "/api/v2/apps/", "/api/v2/developer/apps/", "/api/v2/consents/", "/api/v2/activity/privacy/app/" })
                if (p.StartsWith(prefix, StringComparison.Ordinal)) return MobileService.Identity;
            foreach (var prefix in new[] { "/api/v2/activities/", "/api/v2/activity/", "/api/v2/presence/", "/api/v2/people/" })
                if (p.StartsWith(prefix, StringComparison.Ordinal)) return MobileService.Activity;
            foreach (var prefix in new[] { "/api/v1/apps/", "/api/v1/me/", "/api/v1/orders/", "/api/v1/packages/", "/api/v1/catalog/", "/api/v1/store/" })
                if (p.StartsWith(prefix, StringComparison.Ordinal)) return MobileService.Store;
            return MobileService.Social;
        }

        internal static ServiceDirectory Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 2048) return null;
            var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            int revision;
            if (lines.Length != Names.Length + 2 || lines[0] != "MobileCore/1" ||
                !lines[1].StartsWith("revision=", StringComparison.Ordinal) ||
                !int.TryParse(lines[1].Substring(9), NumberStyles.None, CultureInfo.InvariantCulture, out revision) ||
                revision < 1) return null;
            var result = new string[Names.Length];
            for (var i = 0; i < result.Length; i++)
            {
                var prefix = Names[i] + "=";
                if (!lines[i + 2].StartsWith(prefix, StringComparison.Ordinal)) return null;
                var value = lines[i + 2].Substring(prefix.Length);
                // No wildcard subdomains, ports, paths, credentials, redirects or arbitrary token recipients.
                if (value != Bootstrap && value != "https://" + Names[i].ToLowerInvariant() + ".mobilecore.win") return null;
                result[i] = value;
            }
            return new ServiceDirectory(result, revision);
        }

        internal static ServiceDirectory Restore(string record, long now)
        {
            if (record == null || record.Length > 2100) return Default;
            int i = record.IndexOf('\n');
            long stamp;
            if (i < 1 || !long.TryParse(record.Substring(0, i), NumberStyles.None, CultureInfo.InvariantCulture, out stamp) ||
                stamp > now || now - stamp >= TimeSpan.FromDays(7).Ticks) return Default;
            return Parse(record.Substring(i + 1)) ?? Default;
        }

        private static ServiceDirectory Cached(long now)
        {
#if NETFX_CORE || WINDOWS_UWP || MC_UWP
            try { return Restore(Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] as string, now); }
            catch (Exception) { }
#endif
            return Default;
        }

        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        public static async Task<bool> RefreshAsync(CancellationToken token = default(CancellationToken))
        {
            if (!await Gate.WaitAsync(0, token).ConfigureAwait(false)) return false;
            try
            {
                var pinned = Current;
                using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
                {
                    http.Timeout = TimeSpan.FromSeconds(5);
                    http.MaxResponseContentBufferSize = 2048;
                    using (var response = await http.GetAsync(Discovery, token).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode != 200) return false;
                        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var parsed = Parse(text);
                        var now = DateTime.UtcNow.Ticks;
                        if (parsed == null || parsed.Revision < Math.Max(pinned.Revision, Cached(now).Revision)) return false;
                        token.ThrowIfCancellationRequested();
#if NETFX_CORE || WINDOWS_UWP || MC_UWP
                        Windows.Storage.ApplicationData.Current.LocalSettings.Values[Key] =
                            now.ToString(CultureInfo.InvariantCulture) + "\n" + text;
                        return true;
#else
                        return false;
#endif
                    }
                }
            }
            catch (Exception) when (!token.IsCancellationRequested) { return false; }
            finally { Gate.Release(); }
        }
    }
}
