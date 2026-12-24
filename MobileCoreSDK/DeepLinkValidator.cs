using System;

namespace MegaApp.Sdk.Uwp
{
    public static class DeepLinkValidator
    {
        public static bool TryValidate(string uri, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(uri) || uri.Length > 2048 || uri.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                return false;
            }

            if (uri.IndexOf("..", StringComparison.Ordinal) >= 0 || uri.IndexOf('@') >= 0 || uri.IndexOf('#') >= 0)
            {
                return false;
            }

            if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || string.IsNullOrEmpty(parsed.Scheme))
            {
                return false;
            }

            normalized = uri;
            return true;
        }
    }
}
