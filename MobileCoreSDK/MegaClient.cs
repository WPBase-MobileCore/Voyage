using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// Public MobileCore SDK facade. Apps define their own triggers and call these
    /// methods after the user grants the corresponding consent. The MegaClient name
    /// remains as a binary-compatible alias for existing developers.
    /// </summary>
    public partial class MegaClient : IDisposable
    {
        private readonly MegaClientOptions _options;
        private readonly IMegaApiTransport _transport;
        private readonly string _apiBase;

        public MegaClient(
            MegaClientOptions options,
            IMegaApiTransport transport,
            IOAuthTokenStore tokenStore,
            IOAuthBrowserLauncher browser,
            IOAuthAuthorizationStore authorizationStore = null,
            IActivityQueueStore queueStore = null)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            options.Validate();
            _options = options;
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _apiBase = options.GetApiBase();
            Account = new AccountCenter(browser, new Uri(_apiBase).IsLoopback ? null : ServiceDirectory.Current.Origin(MobileService.Identity, _apiBase));
            OAuth = new OAuthClient(
                new OAuthSdkOptions
                {
                    AuthorizationEndpoint = ServiceDirectory.Current.Origin(MobileService.OAuth, _apiBase) + "/api/v2/oauth/authorize",
                    TokenEndpoint = ServiceDirectory.Current.Origin(MobileService.OAuth, _apiBase) + "/api/v2/oauth/token",
                    RevokeEndpoint = ServiceDirectory.Current.Origin(MobileService.OAuth, _apiBase) + "/api/v2/oauth/revoke",
                    UserInfoEndpoint = ServiceDirectory.Current.Origin(MobileService.OAuth, _apiBase) + "/api/v2/oauth/userinfo",
                    ClientId = options.ClientId,
                    RedirectUri = options.RedirectUri
                },
                new OAuthTransportAdapter(transport),
                tokenStore,
                browser,
                authorizationStore);
            Queue = new ActivityUploadQueue(
                queueStore ?? new InMemoryActivityQueueStore(),
                options.ActivityQueueCapacity);
        }

        public AccountCenter Account { get; private set; }

        public OAuthClient OAuth { get; private set; }

        public ActivityUploadQueue Queue { get; private set; }

        public Task<OAuthAuthorizationRequest> LaunchSignInAsync(IEnumerable<string> scopes) =>
            OAuth.LaunchAuthorizationAsync(scopes);

        public Task<OAuthTokenSet> CompleteSignInAsync(Uri callback) =>
            OAuth.CompleteAuthorizationAsync(callback);

        public async Task SignOutAsync()
        {
            try { await OAuth.RevokeAsync(); }
            finally { await Queue.ClearAsync(CancellationToken.None); }
        }

        /// <summary>Creates an explicit, account-scoped preference client. Recreate it after signing in again.</summary>
        public async Task<SyncClient> CreateSyncClientAsync(string deviceName, ISyncStateStore store,
            IEnumerable<string> allowedSettings, bool enableLibrary = false)
        {
            var account = await GetUserInfoAsync();
            return new SyncClient(account.Subject, _options.ClientId, deviceName, async (method, path, body, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                var active = await GetUserInfoAsync();
                if (active.Subject != account.Subject || active.ConsentId != account.ConsentId)
                    throw new OAuthClientException("account_changed", "The sync account has changed.");
                return await SendRawAsync(method, path, body, ct);
            }, store, allowedSettings, enableLibrary);
        }

        public Task<OAuthUserInfo> GetUserInfoAsync() => OAuth.GetUserInfoAsync();

        public async Task<MegaPresenceResponse> SetPresenceAsync(
            string state,
            int ttlSeconds,
            string deviceId,
            CancellationToken cancellationToken)
        {
            var body = new JObject
            {
                ["state"] = state,
                ["ttl_seconds"] = ttlSeconds,
                ["device_id"] = string.IsNullOrWhiteSpace(deviceId) ? _options.DeviceId : deviceId
            };
            return await SendAsync<MegaPresenceResponse>(
                "PUT", "/api/v2/presence", body, cancellationToken);
        }

        public Task<MegaPresenceResponse> GetOwnPresenceAsync(CancellationToken cancellationToken) =>
            SendAsync<MegaPresenceResponse>("GET", "/api/v2/presence", null, cancellationToken);

        public Task<MegaPresenceResponse> GetPersonPresenceAsync(Guid userId, CancellationToken cancellationToken) =>
            SendAsync<MegaPresenceResponse>(
                "GET", "/api/v2/people/" + userId.ToString("D") + "/presence", null, cancellationToken);

        public Task<MegaPrivacySettings> GetPrivacyAsync(CancellationToken cancellationToken) =>
            SendAsync<MegaPrivacySettings>("GET", "/api/v2/activity/privacy", null, cancellationToken);

        public async Task<MegaPrivacySettings> UpdatePrivacyAsync(
            MegaPrivacySettingsUpdate update,
            CancellationToken cancellationToken)
        {
            var result = await SendAsync<MegaPrivacySettings>(
                "PATCH",
                "/api/v2/activity/privacy",
                MegaPrivacyUpdate.Create(update.PresenceSharingEnabled, update.ActivitySharingEnabled, update.HistorySharingEnabled),
                cancellationToken);
            if (update.ActivitySharingEnabled == false)
            {
                await Queue.ClearAsync(cancellationToken);
            }

            return result;
        }

        public Task<JObject> DeleteHistoryAsync(
            string appId,
            string activityTypeId,
            CancellationToken cancellationToken)
        {
            var query = "?";
            if (!string.IsNullOrWhiteSpace(appId))
            {
                query += "app_id=" + Uri.EscapeDataString(appId) + "&";
            }

            if (!string.IsNullOrWhiteSpace(activityTypeId))
            {
                query += "activity_type_id=" + Uri.EscapeDataString(activityTypeId) + "&";
            }

            return SendAsync<JObject>("DELETE", "/api/v2/activity/history" + query.TrimEnd('?', '&'), null, cancellationToken);
        }

        public Task<MegaActivityResponse> StartActivityAsync(
            MegaActivityStartRequest request,
            bool queueIfOffline,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return SendOrQueueAsync<MegaActivityResponse>(
                "POST",
                "/api/v2/activities/live",
                request,
                request.ClientActivityId,
                queueIfOffline,
                cancellationToken);
        }

        public Task<MegaActivityResponse> UpdateActivityAsync(
            Guid activityId,
            MegaActivityUpdateRequest request,
            CancellationToken cancellationToken) =>
            SendAsync<MegaActivityResponse>(
                "PATCH",
                "/api/v2/activities/live/" + activityId.ToString("D"),
                request,
                cancellationToken);

        public Task<MegaActivityResponse> HeartbeatActivityAsync(
            Guid activityId,
            MegaActivityHeartbeatRequest request,
            CancellationToken cancellationToken) =>
            SendAsync<MegaActivityResponse>(
                "POST",
                "/api/v2/activities/live/" + activityId.ToString("D") + "/heartbeat",
                request,
                cancellationToken);

        public Task EndActivityAsync(Guid activityId, CancellationToken cancellationToken) =>
            SendRawAsync("DELETE", "/api/v2/activities/live/" + activityId.ToString("D"), null, cancellationToken);

        public Task<MegaActivityEventResponse> PublishEventAsync(
            MegaActivityEventRequest request,
            bool queueIfOffline,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            return SendOrQueueAsync<MegaActivityEventResponse>(
                "POST",
                "/api/v2/activities/events",
                request,
                request.ClientEventId,
                queueIfOffline,
                cancellationToken);
        }

        public Task<JObject> GetPeopleAsync(int limit, CancellationToken cancellationToken) =>
            SendAsync<JObject>("GET", "/api/v2/people?limit=" + limit, null, cancellationToken);

        public Task<JObject> GetTimelineAsync(
            string appId,
            string activityTypeId,
            int limit,
            string cursor,
            CancellationToken cancellationToken)
        {
            var query = new List<string> { "limit=" + limit };
            if (!string.IsNullOrWhiteSpace(appId))
            {
                query.Add("app_id=" + Uri.EscapeDataString(appId));
            }

            if (!string.IsNullOrWhiteSpace(activityTypeId))
            {
                query.Add("activity_type_id=" + Uri.EscapeDataString(activityTypeId));
            }

            if (!string.IsNullOrWhiteSpace(cursor))
            {
                query.Add("cursor=" + Uri.EscapeDataString(cursor));
            }

            return SendAsync<JObject>("GET", "/api/v2/activity/timeline?" + string.Join("&", query), null, cancellationToken);
        }

        public Task<JObject> RegisterContentAsync(
            MegaContentRegistration registration,
            CancellationToken cancellationToken) =>
            SendAsync<JObject>("PUT", "/api/v2/content", registration, cancellationToken);

        public Task<MegaShareRecord> CreateShareAsync(
            MegaShareCreateRequest request,
            CancellationToken cancellationToken) =>
            SendAsync<MegaShareRecord>("POST", "/api/v2/shares", request, cancellationToken);

        public Task<MegaShareEnvelope> ResolveShareAsync(
            string shareRef,
            CancellationToken cancellationToken) =>
            SendAsync<MegaShareEnvelope>(
                "GET",
                "/api/v2/shares/" + Uri.EscapeDataString(shareRef),
                null,
                cancellationToken);

        public Task RevokeContentAsync(MegaContentRef contentRef, CancellationToken cancellationToken) =>
            SendRawAsync("DELETE", "/api/v2/content", JsonConvert.SerializeObject(contentRef), cancellationToken);

        public Task RevokeShareAsync(string shareRef, CancellationToken cancellationToken) =>
            SendRawAsync("DELETE", "/api/v2/shares/" + Uri.EscapeDataString(shareRef), null, cancellationToken);

        public Task<MegaCardType> GetCardTypeAsync(
            string appId,
            string cardTypeId,
            CancellationToken cancellationToken) =>
            SendAsync<MegaCardType>(
                "GET",
                "/api/v2/cards/" + Uri.EscapeDataString(appId) + "/" + Uri.EscapeDataString(cardTypeId),
                null,
                cancellationToken);

#if WINDOWS_UWP
        public ActivityRealtimeClient CreateActivityRealtimeClient()
        {
            return new ActivityRealtimeClient(new ActivityRealtimeOptions
            {
                ServerUri = _options.GetActivityWebSocketUri(),
                DeviceId = _options.DeviceId,
                AccessTokenProvider = () => OAuth.GetValidAccessTokenAsync()
            });
        }

#endif

        /// <summary>Sends one already-serialized API operation with automatic refresh.</summary>
        public async Task<string> SendRawAsync(
            string method,
            string path,
            string body,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(path) || path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal) ||
                path.IndexOf('\\') >= 0 || path.IndexOf('#') >= 0 || path.IndexOf('\r') >= 0 || path.IndexOf('\n') >= 0)
                throw new ArgumentException("Use a relative platform API path.", nameof(path));
            var token = await OAuth.GetValidAccessTokenAsync();
            var response = await _transport.SendAsync(method, ServiceDirectory.Current.Origin(ServiceDirectory.Route(path), _apiBase) + path, token, body, cancellationToken);
            if (response.StatusCode == 401)
            {
                token = await OAuth.RetryUnauthorizedAsync(token);
                response = await _transport.SendAsync(method, ServiceDirectory.Current.Origin(ServiceDirectory.Route(path), _apiBase) + path, token, body, cancellationToken);
            }

            if (!response.IsSuccess)
            {
                ThrowApiException(response);
            }

            return response.Body;
        }

        private async Task<T> SendAsync<T>(
            string method,
            string path,
            object body,
            CancellationToken cancellationToken)
        {
            var json = body == null ? null : JsonConvert.SerializeObject(body);
            var response = await SendRawAsync(method, path, json, cancellationToken);
            return string.IsNullOrWhiteSpace(response)
                ? default(T)
                : JsonConvert.DeserializeObject<T>(response);
        }

        private async Task<T> SendOrQueueAsync<T>(
            string method,
            string path,
            object body,
            string operationId,
            bool queueIfOffline,
            CancellationToken cancellationToken)
        {
            var json = JsonConvert.SerializeObject(body);
            try
            {
                var response = await SendRawAsync(method, path, json, cancellationToken);
                return string.IsNullOrWhiteSpace(response)
                    ? default(T)
                    : JsonConvert.DeserializeObject<T>(response);
            }
            catch (Exception exception) when (queueIfOffline && !cancellationToken.IsCancellationRequested && IsOffline(exception))
            {
                await Queue.EnqueueAsync(method, path, json, operationId, cancellationToken);
                return default(T);
            }
        }

        private static bool IsOffline(Exception exception) =>
            exception is System.Net.Http.HttpRequestException ||
            exception is System.Net.WebException ||
            exception is TaskCanceledException ||
            (exception is MegaApiException api && api.IsTransient) ||
            ((uint)exception.HResult & 0xffff0000u) == 0x80070000u &&
            ((exception.HResult & 0xffff) == 12007 || (exception.HResult & 0xffff) == 12029 || (exception.HResult & 0xffff) == 12002);

        private static void ThrowApiException(MegaApiResponse response)
        {
            var code = "HTTP_" + response.StatusCode;
            var message = "The MobileCore API rejected the request.";
            try
            {
                var json = JObject.Parse(response.Body);
                code = json.Value<string>("code") ?? json.Value<string>("error") ?? code;
                message = json.Value<string>("detail") ?? json.Value<string>("title") ?? message;
            }
            catch (JsonException)
            {
            }

            throw new MegaApiException(response.StatusCode, code, message);
        }

        public void Dispose()
        {
            if (_transport is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        private sealed class OAuthTransportAdapter : IOAuthHttpTransport
        {
            private readonly IMegaApiTransport _inner;

            public OAuthTransportAdapter(IMegaApiTransport inner)
            {
                _inner = inner;
            }

            public async Task<string> PostJsonAsync(string url, string json)
            {
                var response = await _inner.SendAsync("POST", url, null, json, CancellationToken.None);
                if (!response.IsSuccess)
                {
                    ThrowApiException(response);
                }

                return response.Body;
            }

            public async Task<string> GetJsonAsync(string url, string accessToken)
            {
                var response = await _inner.SendAsync("GET", url, accessToken, null, CancellationToken.None);
                if (!response.IsSuccess)
                {
                    ThrowApiException(response);
                }

                return response.Body;
            }
        }
    }

    public sealed class MegaPrivacySettingsUpdate
    {
        public bool? PresenceSharingEnabled { get; set; }
        public bool? ActivitySharingEnabled { get; set; }
        public bool? HistorySharingEnabled { get; set; }
    }
}
