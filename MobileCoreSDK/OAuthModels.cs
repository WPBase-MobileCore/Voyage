using System;

namespace MegaApp.Sdk.Uwp
{
    public sealed class OAuthSdkOptions
    {
        public string AuthorizationEndpoint { get; set; }

        public string TokenEndpoint { get; set; }

        public string RevokeEndpoint { get; set; }

        public string UserInfoEndpoint { get; set; }

        public string ClientId { get; set; }

        public string RedirectUri { get; set; }
    }

    public sealed class OAuthAuthorizationRequest
    {
        public OAuthAuthorizationRequest(string authorizationUri, string state, string codeVerifier)
        {
            AuthorizationUri = authorizationUri;
            State = state;
            CodeVerifier = codeVerifier;
        }

        public string AuthorizationUri { get; private set; }

        public string State { get; private set; }

        public string CodeVerifier { get; private set; }
    }

    public sealed class OAuthTokenSet
    {
        public OAuthTokenSet(
            string accessToken,
            string tokenType,
            int expiresIn,
            string refreshToken,
            string scope,
            string consentId,
            DateTimeOffset? expiresAtUtc = null)
        {
            AccessToken = accessToken;
            TokenType = tokenType;
            ExpiresIn = expiresIn;
            RefreshToken = refreshToken;
            Scope = scope;
            ConsentId = consentId;
            ExpiresAtUtc = expiresAtUtc ?? DateTimeOffset.UtcNow.AddSeconds(expiresIn);
        }

        public string AccessToken { get; private set; }

        public string TokenType { get; private set; }

        public int ExpiresIn { get; private set; }

        public string RefreshToken { get; private set; }

        public string Scope { get; private set; }

        public string ConsentId { get; private set; }

        public DateTimeOffset ExpiresAtUtc { get; private set; }
    }

    public sealed class OAuthUserInfo
    {
        // Existing deployments return "subject". OIDC-compatible endpoints return "sub".
        [Newtonsoft.Json.JsonProperty("subject")] public string Subject { get; set; }
        [Newtonsoft.Json.JsonProperty("sub")] private string Sub { set { if (string.IsNullOrEmpty(Subject)) Subject = value; } }
        [Newtonsoft.Json.JsonProperty("username")] public string Username { get; set; }
        [Newtonsoft.Json.JsonProperty("display_name")] public string DisplayName { get; set; }
        [Newtonsoft.Json.JsonProperty("avatar_url")] public string AvatarUrl { get; set; }

        [Newtonsoft.Json.JsonProperty("app_id")]
        public string AppId { get; set; }

        [Newtonsoft.Json.JsonProperty("consent_id")]
        public string ConsentId { get; set; }

        public string Scope { get; set; }
    }
}
