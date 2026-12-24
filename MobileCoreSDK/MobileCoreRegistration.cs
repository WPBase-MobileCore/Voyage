using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>A public capability. Discovery does not confer an OAuth grant.</summary>
    public sealed class MobileCoreScope
    {
        internal MobileCoreScope(string name, bool sensitive)
        {
            Name = name;
            Sensitive = sensitive;
        }

        public string Name { get; private set; }
        public bool Sensitive { get; private set; }
    }

    /// <summary>Configure a public PKCE client registered in the Store developer center.</summary>
    public static class MobileCoreRegistration
    {
        private const string ScopePath = "/api/v2/apps/scopes";
        private const int ResponseLimit = 16384;

        public static OAuthSdkOptions CreateOptions(string clientId, string callback, string authority)
        {
            if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > 64 || InvalidCharacters(clientId))
                throw new ArgumentException("Use the exact registered client ID.", nameof(clientId));
            Uri uri;
            if (string.IsNullOrWhiteSpace(callback) || callback.Length > 2048 || InvalidCharacters(callback) ||
                !Uri.TryCreate(callback, UriKind.Absolute, out uri) || uri.Host.Length == 0 ||
                !callback.StartsWith(uri.Scheme + "://", StringComparison.Ordinal) ||
                callback.IndexOfAny(new[] { '?', '#', '@', '*', '%' }) >= 0 ||
                uri.Scheme == "http" && !uri.IsLoopback || UnsafeScheme(uri.Scheme))
                throw new ArgumentException("Use the exact registered HTTPS or native callback URI.", nameof(callback));

            var origin = Resolve(authority, MobileService.OAuth);
            return new OAuthSdkOptions
            {
                ClientId = clientId,
                RedirectUri = callback,
                AuthorizationEndpoint = origin + "/api/v2/oauth/authorize",
                TokenEndpoint = origin + "/api/v2/oauth/token",
                RevokeEndpoint = origin + "/api/v2/oauth/revoke",
                UserInfoEndpoint = origin + "/api/v2/oauth/userinfo"
            };
        }

        /// <summary>Requests public scopes anonymously. No cookies, bearer or redirects are allowed.</summary>
        public static async Task<MobileCoreScope[]> GetScopesAsync(string authority,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var endpoint = Resolve(authority, MobileService.Identity) + ScopePath;
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
            {
                http.MaxResponseContentBufferSize = ResponseLimit;
                http.Timeout = TimeSpan.FromSeconds(10);
                using (var response = await http.GetAsync(endpoint, cancellationToken).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode != 200)
                        throw new HttpRequestException("Scope discovery returned HTTP " + (int)response.StatusCode + ".");
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    return ParseScopes(payload);
                }
            }
        }

        internal static MobileCoreScope[] ParseScopes(string payload)
        {
            if (string.IsNullOrWhiteSpace(payload) || payload.Length > ResponseLimit)
                throw new JsonSerializationException("Invalid scope document size.");
            var entries = JArray.Parse(payload);
            if (entries.Count > 128) throw new JsonSerializationException("Too many advertised scopes.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            var scopes = new List<MobileCoreScope>();
            foreach (var entry in entries)
            {
                var item = entry as JObject;
                if (item == null || item["name"]?.Type != JTokenType.String || item["sensitive"]?.Type != JTokenType.Boolean)
                    throw new JsonSerializationException("Invalid scope entry.");
                var name = (string)item["name"];
                if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || InvalidCharacters(name) || !names.Add(name))
                    throw new JsonSerializationException("Invalid or duplicate scope name.");
                foreach (var c in name)
                    if (c > 126 || c == '"') throw new JsonSerializationException("Invalid scope character.");
                scopes.Add(new MobileCoreScope(name, (bool)item["sensitive"]));
            }
            return scopes.ToArray();
        }

        private static bool InvalidCharacters(string value)
        {
            foreach (var c in value)
                if (char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\') return true;
            return false;
        }

        private static bool UnsafeScheme(string scheme)
        {
            switch (scheme)
            {
                case "file": case "javascript": case "vbscript": case "data": case "about":
                case "blob": case "ftp": case "tel": case "sms": case "mailto": case "shell":
                case "intent": case "ws": case "wss": return true;
                default: return scheme.StartsWith("ms-", StringComparison.Ordinal) ||
                    scheme.StartsWith("windows.", StringComparison.Ordinal);
            }
        }

        private static string Resolve(string authority, MobileService service)
        {
            Uri origin;
            if (string.IsNullOrWhiteSpace(authority) || InvalidCharacters(authority) ||
                !Uri.TryCreate(authority, UriKind.Absolute, out origin) || origin.Scheme != "https" ||
                origin.Host.Length == 0 || origin.UserInfo.Length > 0 ||
                authority.IndexOfAny(new[] { '?', '#', '@', '*' }) >= 0 ||
                !string.Equals(authority.TrimEnd('/'), "https://" + origin.Authority, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The authority must be a trusted HTTPS origin without a path.", nameof(authority));
            return ServiceDirectory.Current.Origin(service, "https://" + origin.Authority);
        }
    }
}
