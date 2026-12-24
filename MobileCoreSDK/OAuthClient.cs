using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace MegaApp.Sdk.Uwp
{
    public sealed class OAuthClient
    {
        private readonly OAuthSdkOptions _options;
        private readonly IOAuthHttpTransport _transport;
        private readonly IOAuthTokenStore _tokenStore;
        private readonly IOAuthBrowserLauncher _browser;
        private readonly IOAuthAuthorizationStore _authorizationStore;
        private readonly SemaphoreSlim _refreshGate = new SemaphoreSlim(1, 1);
        private DateTimeOffset _pendingAtUtc;
        private string _pendingState;
        private string _pendingVerifier;

        public OAuthClient(
            OAuthSdkOptions options,
            IOAuthHttpTransport transport,
            IOAuthTokenStore tokenStore,
            IOAuthBrowserLauncher browser,
            IOAuthAuthorizationStore authorizationStore = null)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            ValidateOptions(options);
            _options = options;
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _tokenStore = tokenStore ?? throw new ArgumentNullException(nameof(tokenStore));
            _browser = browser ?? throw new ArgumentNullException(nameof(browser));
            _authorizationStore = authorizationStore;
        }

        public OAuthAuthorizationRequest CreateAuthorizationRequest(IEnumerable<string> scopes)
        {
            var state = OAuthPkce.NewState();
            var verifier = OAuthPkce.NewVerifier();
            var challenge = OAuthPkce.CreateChallenge(verifier);
            var uri = OAuthPkce.BuildAuthorizationUri(
                _options.AuthorizationEndpoint,
                _options.ClientId,
                _options.RedirectUri,
                state,
                challenge,
                scopes);

            _pendingAtUtc = DateTimeOffset.UtcNow;
            _pendingState = state;
            _pendingVerifier = verifier;
            return new OAuthAuthorizationRequest(uri, state, verifier);
        }

        public Task<OAuthAuthorizationRequest> LaunchAuthorizationAsync(IEnumerable<string> scopes) =>
            LaunchCoreAsync(scopes, false);

        // Older deployments only accept /api/v2/oauth/authorize?... as a registration return path.
        public Task<OAuthAuthorizationRequest> LaunchRegistrationAsync(IEnumerable<string> scopes) =>
            LaunchCoreAsync(scopes, true);

        private async Task<OAuthAuthorizationRequest> LaunchCoreAsync(IEnumerable<string> scopes, bool register)
        {
            var request = CreateAuthorizationRequest(scopes);
            try
            {
                var uri = new Uri(request.AuthorizationUri);
                if (register)
                {
                    if (uri.Scheme != "https" || uri.AbsolutePath != "/api/v2/oauth/authorize" ||
                        uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
                        throw new ArgumentException("Registration requires the MobileCore HTTPS authorization endpoint.");
                    uri = new Uri(uri, "/api/v2/oauth/register?returnUrl=" + Uri.EscapeDataString(uri.PathAndQuery));
                }
                if (_authorizationStore != null)
                    await _authorizationStore.SaveAsync(new PendingAuthorization(request.State,
                        request.CodeVerifier, _options.RedirectUri, _pendingAtUtc));
                if (!await _browser.LaunchAsync(uri))
                    throw new OAuthClientException("browser_launch_failed", "The system browser could not be opened.");
                return request;
            }
            catch
            {
                await CancelAuthorizationAsync();
                throw;
            }
        }

        public Task<OAuthTokenSet> CompleteAuthorizationAsync(Uri callback) =>
            WithLeaseAsync(() => CompleteCoreAsync(callback));

        private async Task<OAuthTokenSet> CompleteCoreAsync(Uri callback)
        {
            if (string.IsNullOrEmpty(_pendingState) || string.IsNullOrEmpty(_pendingVerifier))
            {
                var pending = _authorizationStore == null ? null : await _authorizationStore.LoadAsync();
                if (pending == null || pending.RedirectUri != _options.RedirectUri || !OAuthPkce.IsValidVerifier(pending.CodeVerifier))
                {
                    throw new OAuthClientException("no_pending_authorization", "No authorization request is pending.");
                }

                _pendingAtUtc = pending.CreatedAtUtc;
                _pendingState = pending.State;
                _pendingVerifier = pending.CodeVerifier;
            }

            try
            {
                var age = DateTimeOffset.UtcNow - _pendingAtUtc;
                if (age < TimeSpan.FromMinutes(-1) || age > TimeSpan.FromMinutes(10))
                    throw new OAuthClientException("no_pending_authorization", "The authorization request has expired.");
                if (!OAuthPkce.IsMatchingRedirect(callback, _options.RedirectUri))
                {
                    throw new OAuthClientException("invalid_redirect", "The authorization callback URI did not match.");
                }

                var result = OAuthPkce.ParseCallback(callback, _pendingState);
                if (!result.Success)
                {
                    throw new OAuthClientException(result.Error, "The authorization callback was rejected.");
                }

                var json = JsonConvert.SerializeObject(new
                {
                    grant_type = "authorization_code",
                    code = result.Code,
                    redirect_uri = _options.RedirectUri,
                    code_verifier = _pendingVerifier,
                    client_id = _options.ClientId
                });
                var response = await _transport.PostJsonAsync(_options.TokenEndpoint, json);
                var tokens = ParseTokens(response, null);
                await _tokenStore.SaveAsync(tokens);
                return tokens;
            }
            finally
            {
                _pendingState = null;
                _pendingVerifier = null;
                if (_authorizationStore != null)
                {
                    await _authorizationStore.ClearAsync();
                }
            }
        }

        public Task CancelAuthorizationAsync()
        {
            _pendingState = null;
            _pendingVerifier = null;
            return _authorizationStore == null ? Task.CompletedTask : _authorizationStore.ClearAsync();
        }

        private async Task<T> WithLeaseAsync<T>(Func<Task<T>> action)
        {
            await _refreshGate.WaitAsync();
            try
            {
                var lockStore = _tokenStore as IOAuthTokenStoreLock;
                using (lockStore == null ? null : await lockStore.AcquireAsync())
                    return await action();
            }
            finally { _refreshGate.Release(); }
        }

        public async Task<OAuthTokenSet> RefreshAsync()
        {
            var observed = await _tokenStore.LoadAsync();
            if (observed == null) throw new OAuthClientException("no_refresh_token", "No refresh token is available.");
            return await RefreshObservedAsync(observed.AccessToken);
        }

        public async Task<string> GetValidAccessTokenAsync(bool forceRefresh = false)
        {
            var current = await RequireTokensAsync();
            if (!forceRefresh && current.ExpiresAtUtc > DateTimeOffset.UtcNow.AddSeconds(60))
                return current.AccessToken;
            return (await RefreshObservedAsync(current.AccessToken)).AccessToken;
        }

        public async Task<string> RetryUnauthorizedAsync(string rejectedAccessToken)
        {
            if (string.IsNullOrEmpty(rejectedAccessToken)) throw new ArgumentNullException(nameof(rejectedAccessToken));
            return (await RefreshObservedAsync(rejectedAccessToken)).AccessToken;
        }

        private async Task<OAuthTokenSet> RequireTokensAsync()
        {
            var current = await _tokenStore.LoadAsync();
            if (current == null || string.IsNullOrEmpty(current.AccessToken))
                throw new OAuthClientException("not_authenticated", "The user is not authenticated.");
            return current;
        }

        private Task<OAuthTokenSet> RefreshObservedAsync(string rejected) => WithLeaseAsync(async () =>
        {
            var current = await RequireTokensAsync();
            // A different caller or background host may already have rotated this token.
            if (current.AccessToken != rejected) return current;
            if (string.IsNullOrEmpty(current.RefreshToken))
                throw new OAuthClientException("no_refresh_token", "No refresh token is available.");
            var json = JsonConvert.SerializeObject(new
            {
                grant_type = "refresh_token", refresh_token = current.RefreshToken, client_id = _options.ClientId
            });
            try
            {
                var response = await _transport.PostJsonAsync(_options.TokenEndpoint, json);
                var tokens = ParseTokens(response, current);
                await _tokenStore.SaveAsync(tokens);
                return tokens;
            }
            catch (Exception error) when (PermanentFailure(error))
            {
                await _tokenStore.ClearAsync();
                throw;
            }
        });

        private static OAuthTokenSet ParseTokens(string body, OAuthTokenSet previous)
        {
            var payload = JsonConvert.DeserializeObject<TokenResponse>(body);
            if (payload == null || string.IsNullOrWhiteSpace(payload.AccessToken) || payload.ExpiresIn <= 0 ||
                !string.Equals(payload.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
                throw new OAuthClientException("invalid_token_response", "The authorization server returned incomplete tokens.");
            if (previous != null)
            {
                if (string.IsNullOrEmpty(payload.RefreshToken)) payload.RefreshToken = previous.RefreshToken;
                if (string.IsNullOrEmpty(payload.Scope)) payload.Scope = previous.Scope;
                if (string.IsNullOrEmpty(payload.ConsentId)) payload.ConsentId = previous.ConsentId;
            }
            return payload.ToTokenSet();
        }

        private static bool Unauthorized(Exception error) =>
            (error as MegaApiException)?.StatusCode == 401 ||
            ((error as OAuthClientException)?.Code ?? "").StartsWith("oauth_http_error:401:", StringComparison.Ordinal);

        internal static bool PermanentFailure(Exception error)
        {
            var code = (error as MegaApiException)?.Code ?? (error as OAuthClientException)?.Code ?? "";
            switch (code.Substring(code.LastIndexOf(':') + 1).ToUpperInvariant())
            {
                case "INVALID_GRANT": case "OAUTH_INVALID_GRANT": case "AUTH_SESSION_REVOKED":
                case "AUTH_REFRESH_INVALID": case "AUTH_REFRESH_REUSED": case "ACCOUNT_DISABLED":
                case "ACCOUNT_BANNED": case "PASSWORD_RESET": case "CONSENT_REVOKED":
                    return true;
                default: return false;
            }
        }

        public Task RevokeAsync() => WithLeaseAsync(async () =>
        {
            try
            {
                var current = await _tokenStore.LoadAsync();
                if (current != null)
                {
                    var refresh = !string.IsNullOrEmpty(current.RefreshToken);
                    var json = JsonConvert.SerializeObject(new
                    {
                        token = refresh ? current.RefreshToken : current.AccessToken,
                        client_id = _options.ClientId,
                        token_type_hint = refresh ? "refresh_token" : "access_token"
                    });
                    await _transport.PostJsonAsync(_options.RevokeEndpoint, json);
                }
                return true;
            }
            finally
            {
                try { await _tokenStore.ClearAsync(); }
                finally { await CancelAuthorizationAsync(); }
            }
        });

        public async Task<OAuthUserInfo> GetUserInfoAsync()
        {
            var token = await GetValidAccessTokenAsync();
            string response;
            try { response = await _transport.GetJsonAsync(_options.UserInfoEndpoint, token); }
            catch (Exception error) when (Unauthorized(error))
            {
                token = await RetryUnauthorizedAsync(token);
                response = await _transport.GetJsonAsync(_options.UserInfoEndpoint, token);
            }
            var user = JsonConvert.DeserializeObject<OAuthUserInfo>(response);
            if (user == null || string.IsNullOrWhiteSpace(user.Subject))
                throw new OAuthClientException("invalid_user_info", "The account response is incomplete.");
            return user;
        }

        private static void ValidateOptions(OAuthSdkOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.AuthorizationEndpoint) ||
                string.IsNullOrWhiteSpace(options.TokenEndpoint) ||
                string.IsNullOrWhiteSpace(options.RevokeEndpoint) ||
                string.IsNullOrWhiteSpace(options.UserInfoEndpoint) ||
                string.IsNullOrWhiteSpace(options.ClientId) ||
                string.IsNullOrWhiteSpace(options.RedirectUri))
            {
                throw new ArgumentException("OAuth SDK options are incomplete.");
            }
        }

        private sealed class TokenResponse
        {
            [JsonProperty("access_token")]
            public string AccessToken { get; set; }

            [JsonProperty("token_type")]
            public string TokenType { get; set; }

            [JsonProperty("expires_in")]
            public int ExpiresIn { get; set; }

            [JsonProperty("refresh_token")]
            public string RefreshToken { get; set; }

            [JsonProperty("scope")]
            public string Scope { get; set; }

            [JsonProperty("consent_id")]
            public string ConsentId { get; set; }

            public OAuthTokenSet ToTokenSet()
            {
                return new OAuthTokenSet(
                    AccessToken,
                    TokenType,
                    ExpiresIn,
                    RefreshToken,
                    Scope,
                    ConsentId);
            }
        }
    }

    public sealed class OAuthClientException : Exception
    {
        public OAuthClientException(string code, string message)
            : base(message)
        {
            Code = code;
        }

        public string Code { get; private set; }
    }
}
