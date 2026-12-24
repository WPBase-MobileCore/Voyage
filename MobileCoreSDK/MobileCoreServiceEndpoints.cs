using System;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// MobileCore-branded service endpoints. The underlying implementation remains
    /// <see cref="MegaServiceEndpoints"/> so existing SDK consumers keep binary compatibility.
    /// </summary>
    public static class MobileCoreServiceEndpoints
    {
        public const string ProductionApiBaseUrl = MegaServiceEndpoints.ProductionApiBaseUrl;
        public const string LegacyTestApiBaseUrl = MegaServiceEndpoints.LegacyTestApiBaseUrl;
        public const string DevelopmentLoopbackBaseUrl = MegaServiceEndpoints.DevelopmentLoopbackBaseUrl;

        public static bool IsLegacyEndpoint(string address) => MegaServiceEndpoints.IsLegacyEndpoint(address);

        public static string MigrateLegacyApiBaseUrl(string configuredBaseUrl) =>
            MegaServiceEndpoints.MigrateLegacyApiBaseUrl(configuredBaseUrl);

        public static string ResolveApiBaseUrl(string configuredBaseUrl, bool allowInsecureTransport = false) =>
            MegaServiceEndpoints.ResolveApiBaseUrl(configuredBaseUrl, allowInsecureTransport);
    }
}
