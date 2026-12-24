using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation.Metadata;
using Windows.Storage.Streams;
using Windows.System;
using Windows.System.Profile;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>Checks a single application. Does not download or install packages.</summary>
    public static class UpdateCheckService
    {
        public static string SystemVersion()
        {
            if (!ulong.TryParse(AnalyticsInfo.VersionInfo.DeviceFamilyVersion, out var value))
                throw new NotSupportedException("System version is unavailable.");
            return new Version((int)(value >> 48), (int)((value >> 32) & 65535),
                (int)((value >> 16) & 65535), (int)(value & 65535)).ToString();
        }

        public static Task<UpdateResult> CurrentAsync(CancellationToken ct) =>
            CurrentAsync(UpdateChannel.Stable, ct);

        public static Task<UpdateResult> CurrentAsync(UpdateChannel channel, CancellationToken ct,
            Guid? deviceId = null, string apiBaseUrl = null)
        {
            var id = Package.Current.Id;
            var v = id.Version;
            return CheckAsync(id.Name, new Version(v.Major, v.Minor, v.Build, v.Revision),
                id.Architecture.ToString(), SystemVersion(), id.Publisher, channel, ct, deviceId, apiBaseUrl);
        }

        public static Task<UpdateResult> CheckAsync(string name, Version version, string arch, string system,
            string publisher, CancellationToken ct) =>
            CheckAsync(name, version, arch, system, publisher, UpdateChannel.Stable, ct);

        public static async Task<UpdateResult> CheckAsync(string name, Version version, string arch, string system,
            string publisher, UpdateChannel channel, CancellationToken ct, Guid? deviceId = null, string apiBaseUrl = null)
        {
            var endpoint = new Uri(ServiceDirectory.Current.Origin(MobileService.Updates, MobileCoreServiceEndpoints.ResolveApiBaseUrl(apiBaseUrl)) + "/api/v1/updates/check");
            var family = AnalyticsInfo.VersionInfo.DeviceFamily;
            if (!UpdateProtocol.KnownDeviceFamily(family)) family = "Windows.Universal";
            var body = UpdateProtocol.CreateRequest(name, version, arch, system, publisher, channel, deviceId, family);
            using (var filter = new HttpBaseProtocolFilter { AllowAutoRedirect = false })
            using (var http = new HttpClient(filter))
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(16));
                request.Content = new HttpStringContent(body, UnicodeEncoding.Utf8, "application/json");
                using (var response = await http.SendRequestAsync(request, HttpCompletionOption.ResponseHeadersRead).AsTask(timeout.Token))
                {
                    var status = (int)response.StatusCode;
                    if (status == 404 || status == 405 || status == 501)
                        throw new NotSupportedException("This deployment does not offer the unified Store API.");
                    response.EnsureSuccessStatusCode();
                    if (response.Content == null || response.Content.Headers.ContentLength > 262144)
                        throw new InvalidDataException("Unexpected Store response size.");
                    var json = await response.Content.ReadAsStringAsync().AsTask(timeout.Token);
                    return UpdateProtocol.Select(json, name, version, arch, system, publisher, channel, family);
                }
            }
        }
    }

    public static class StoreLauncher
    {
        public static async Task<bool> OpenAsync(string slug, UpdatePresentationPolicy policy = UpdatePresentationPolicy.Automatic)
        {
            if (!UpdateProtocol.ValidSlug(slug)) return false;
            if (policy != UpdatePresentationPolicy.Web)
            {
                try
                {
                    var target = UpdateProtocol.StoreUri(slug, false);
                    if (ApiInformation.IsMethodPresent("Windows.System.Launcher", "QueryUriSupportAsync") &&
                        await Launcher.QueryUriSupportAsync(target, LaunchQuerySupportType.Uri) == LaunchQuerySupportStatus.Available &&
                        await Launcher.LaunchUriAsync(target)) return true;
                }
                catch (Exception) { /* Fall through to the browser if the native handler is unavailable. */ }
            }
            try { return await Launcher.LaunchUriAsync(UpdateProtocol.StoreUri(slug, true)); }
            catch (Exception) { return false; }
        }
    }
}
