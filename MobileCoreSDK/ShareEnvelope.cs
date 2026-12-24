using System;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class ShareEnvelope
    {
        public string SchemaVersion { get; private set; }
        public string ShareRef { get; private set; }
        public string SourceAppId { get; private set; }
        public string FallbackTitle { get; private set; }
        public string FallbackUrl { get; private set; }

        public static bool TryParse(string json, out ShareEnvelope envelope)
        {
            envelope = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                var root = JObject.Parse(json);
                var schemaVersion = root.Value<string>("schema_version");
                var shareRef = root.Value<string>("share_ref");
                var sourceAppId = root.Value<string>("source_app_id");
                var fallbackTitle = root.Value<string>("fallback_title");
                var fallbackUrl = root.Value<string>("fallback_url");

                if (schemaVersion != "2.0" ||
                    string.IsNullOrEmpty(shareRef) ||
                    !Regex.IsMatch(shareRef, "^[A-Za-z0-9_-]{32,128}$", RegexOptions.CultureInvariant) ||
                    string.IsNullOrEmpty(sourceAppId) ||
                    !Regex.IsMatch(sourceAppId, "^[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant) ||
                    string.IsNullOrWhiteSpace(fallbackTitle) ||
                    fallbackTitle.Length > 200 ||
                    (!string.IsNullOrEmpty(fallbackUrl) && !DeepLinkValidator.TryValidate(fallbackUrl, out _)))
                {
                    return false;
                }

                envelope = new ShareEnvelope
                {
                    SchemaVersion = schemaVersion,
                    ShareRef = shareRef,
                    SourceAppId = sourceAppId,
                    FallbackTitle = fallbackTitle,
                    FallbackUrl = fallbackUrl
                };
                return true;
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                return false;
            }
        }

        public string ToJson()
        {
            return new JObject
            {
                ["schema_version"] = SchemaVersion,
                ["share_ref"] = ShareRef,
                ["source_app_id"] = SourceAppId,
                ["fallback_title"] = FallbackTitle,
                ["fallback_url"] = FallbackUrl
            }.ToString(Newtonsoft.Json.Formatting.None);
        }
    }
}
