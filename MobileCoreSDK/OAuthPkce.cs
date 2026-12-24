using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace MegaApp.Sdk.Uwp
{
    public static class OAuthPkce
    {
        public static string NewVerifier()
        {
            var bytes = new byte[32];
            using (var generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(bytes);
            }

            return Base64Url(bytes);
        }

        public static string NewState()
        {
            var bytes = new byte[32];
            using (var generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(bytes);
            }

            return Base64Url(bytes);
        }

        public static string CreateChallenge(string verifier)
        {
            if (!IsValidVerifier(verifier))
            {
                throw new ArgumentException("The PKCE verifier is invalid.", nameof(verifier));
            }

            using (var sha = SHA256.Create())
                return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        public static bool IsValidVerifier(string verifier)
        {
            if (verifier == null || verifier.Length < 43 || verifier.Length > 128)
            {
                return false;
            }

            foreach (var character in verifier)
            {
                if (!((character >= 'A' && character <= 'Z') ||
                    (character >= 'a' && character <= 'z') ||
                    (character >= '0' && character <= '9') ||
                    character == '-' || character == '.' || character == '_' || character == '~'))
                {
                    return false;
                }
            }

            return true;
        }

        public static OAuthCallbackResult ParseCallback(Uri callback, string expectedState)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            if (string.IsNullOrEmpty(expectedState))
            {
                throw new ArgumentException("A state value is required.", nameof(expectedState));
            }

            var values = ParseQuery(callback.Query);
            if (values.ContainsKey("duplicate_parameter"))
            {
                return OAuthCallbackResult.Fail("invalid_response");
            }

            string state;
            if (!values.TryGetValue("state", out state) ||
                !string.Equals(state, expectedState, StringComparison.Ordinal))
            {
                return OAuthCallbackResult.StateMismatch();
            }

            string error;
            if (values.TryGetValue("error", out error))
            {
                return OAuthCallbackResult.Fail(error);
            }

            string code;
            if (!values.TryGetValue("code", out code) || string.IsNullOrEmpty(code))
            {
                return OAuthCallbackResult.Fail("invalid_response");
            }

            return OAuthCallbackResult.Succeed(code);
        }

        public static bool IsMatchingRedirect(Uri callback, string expectedRedirectUri)
        {
            if (callback == null || !callback.IsAbsoluteUri || callback.UserInfo.Length != 0 || callback.Fragment.Length != 0 ||
                !Uri.TryCreate(expectedRedirectUri, UriKind.Absolute, out var expected))
            {
                return false;
            }

            return string.Equals(callback.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(callback.Host, expected.Host, StringComparison.OrdinalIgnoreCase) &&
                callback.Port == expected.Port &&
                string.Equals(callback.AbsolutePath, expected.AbsolutePath, StringComparison.Ordinal);
        }

        public static string BuildAuthorizationUri(
            string authorizationEndpoint,
            string clientId,
            string redirectUri,
            string state,
            string codeChallenge,
            IEnumerable<string> scopes)
        {
            if (string.IsNullOrWhiteSpace(authorizationEndpoint) ||
                string.IsNullOrWhiteSpace(clientId) ||
                string.IsNullOrWhiteSpace(redirectUri) ||
                string.IsNullOrWhiteSpace(state) ||
                string.IsNullOrWhiteSpace(codeChallenge))
            {
                throw new ArgumentException("Authorization parameters are incomplete.");
            }

            var scopeList = new List<string>(scopes ?? new string[0]);
            scopeList.RemoveAll(string.IsNullOrWhiteSpace);
            if (scopeList.Count == 0)
            {
                throw new ArgumentException("At least one scope is required.", nameof(scopes));
            }

            var query = new List<string>
            {
                "response_type=code",
                "client_id=" + Uri.EscapeDataString(clientId),
                "redirect_uri=" + Uri.EscapeDataString(redirectUri),
                "state=" + Uri.EscapeDataString(state),
                "code_challenge=" + Uri.EscapeDataString(codeChallenge),
                "code_challenge_method=S256",
                "scope=" + Uri.EscapeDataString(string.Join(" ", scopeList.ToArray()))
            };

            return authorizationEndpoint + (authorizationEndpoint.Contains("?") ? "&" : "?") +
                string.Join("&", query.ToArray());
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query))
            {
                return result;
            }

            var parts = query.TrimStart('?').Split('&');
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part))
                {
                    continue;
                }

                var separator = part.IndexOf('=');
                var rawKey = separator < 0 ? part : part.Substring(0, separator);
                var rawValue = separator < 0 ? string.Empty : part.Substring(separator + 1);
                var key = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
                var value = Uri.UnescapeDataString(rawValue.Replace('+', ' '));
                if (result.ContainsKey(key))
                {
                    result["duplicate_parameter"] = key;
                    return result;
                }

                result[key] = value;
            }

            return result;
        }

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
    }

    public sealed class OAuthCallbackResult
    {
        private OAuthCallbackResult(bool success, string code, string error)
        {
            Success = success;
            Code = code;
            Error = error;
        }

        public bool Success { get; private set; }

        public string Code { get; private set; }

        public string Error { get; private set; }

        public static OAuthCallbackResult Succeed(string code)
        {
            return new OAuthCallbackResult(true, code, null);
        }

        public static OAuthCallbackResult Fail(string error)
        {
            return new OAuthCallbackResult(false, null, error);
        }

        public static OAuthCallbackResult StateMismatch()
        {
            return new OAuthCallbackResult(false, null, "state_mismatch");
        }
    }
}
