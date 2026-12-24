using System;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// Centralized service entry points for MobileCore platform clients and SDK consumers.
    /// Production builds default to https://api.mobilecore.win while development builds
    /// may explicitly supply loopback HTTP/WS endpoints with AllowInsecureTransport = true.
    /// </summary>
    public static class MegaServiceEndpoints
    {
        public const string ProductionApiBaseUrl = "https://api.mobilecore.win";
        public const string LegacyTestApiBaseUrl = "https://103.236.91.136:6680";
        public const string DevelopmentLoopbackBaseUrl = "http://127.0.0.1:5312";

        public static bool IsLegacyEndpoint(string address)
        {
            var normalized = NormalizeOrigin(address);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
            {
                return false;
            }

            return string.Equals(uri.Host, "103.236.91.136", StringComparison.OrdinalIgnoreCase) &&
                   uri.Port == 6680;
        }

        public static string MigrateLegacyApiBaseUrl(string configuredBaseUrl)
        {
            var normalized = NormalizeOrigin(configuredBaseUrl);
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            return IsLegacyEndpoint(normalized) ? ProductionApiBaseUrl : normalized;
        }

        public static string ResolveApiBaseUrl(string configuredBaseUrl, bool allowInsecureTransport = false)
        {
            var normalized = NormalizeOrigin(configuredBaseUrl);
            if (string.IsNullOrEmpty(normalized) || IsLegacyEndpoint(normalized))
            {
                normalized = ProductionApiBaseUrl;
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment) ||
                (uri.Scheme != "https" && !(allowInsecureTransport && uri.Scheme == "http" && uri.IsLoopback)))
            {
                throw new ArgumentException("ApiBaseUrl must be an absolute HTTPS URL (loopback HTTP is allowed only when AllowInsecureTransport=true).");
            }

            return normalized;
        }

        private static string NormalizeOrigin(string address)
        {
            return (address ?? string.Empty).Trim().TrimEnd('/');
        }
    }
}
