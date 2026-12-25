using System;

namespace MegaApp.Sdk.Uwp
{
    public static class DeepLinkValidator
    {
        public static bool TryValidate(string uri, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(uri) || uri.Length > 2048 ||
                !Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ||
                parsed.IsFile || !uri.StartsWith(parsed.Scheme + ":", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(parsed.UserInfo))
                return false;

            // On Unix a leading slash can be interpreted as an absolute file URI.
            // Validate the literal input and its decoded form before URI normalization.
            string decoded;
            try { decoded = Uri.UnescapeDataString(uri); }
            catch (UriFormatException) { return false; }

            if (decoded.IndexOf("..", StringComparison.Ordinal) >= 0 ||
                decoded.IndexOf('@') >= 0 || decoded.IndexOf('#') >= 0 ||
                decoded.IndexOf('\\') >= 0)
                return false;
            foreach (char c in decoded)
                if (char.IsControl(c)) return false;
            if (uri != uri.Trim()) return false;
            normalized = uri;
            return true;
        }
    }
}
