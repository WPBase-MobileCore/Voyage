using System;
using System.Globalization;

namespace MegaApp.Sdk.Uwp
{
    // First-party Social endpoints. These paths confer no additional OAuth scopes.
    public static class SocialRoutes
    {
        public const string Root = "/api/v2/social/";
        public const string Uploads = "/api/v1/media/uploads";
        public static string Draft(Guid id) => Conversation(id) + "/draft";
        public const string Movement = Root + "movement/";
        public const string TrackSharing = Movement + "sharing";
        public static string SharedTrack(Guid friend, string day)
        {
            if (friend == Guid.Empty) throw new ArgumentException(nameof(friend));
            DateTime parsed;
            if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                throw new ArgumentException(nameof(day));
            return Movement + "tracks/friends/" + friend.ToString("D") + "?day=" + day;
        }
        public const string Calls = Root + "calls";
        public const string Conversations = Root + "conversations";
        public static string Conversation(Guid id)
        {
            if (id == Guid.Empty) throw new ArgumentException("A conversation is required.", nameof(id));
            return Conversations + "/" + id.ToString("D");
        }

        public static string HistorySearch(Guid id, string text, string kind, long? before = null)
        {
            if (text != null && text.Length > 128) throw new ArgumentOutOfRangeException(nameof(text));
            if (!string.IsNullOrEmpty(kind) && kind != "image" && kind != "video" && kind != "file" && kind != "voice")
                throw new ArgumentException("Unsupported media filter.", nameof(kind));
            if (before.HasValue && before.Value <= 0) throw new ArgumentOutOfRangeException(nameof(before));
            return Conversation(id) + "/search?q=" + Uri.EscapeDataString(text ?? "") +
                (string.IsNullOrEmpty(kind) ? "" : "&kind=" + kind) +
                (before.HasValue ? "&before=" + before.Value.ToString(CultureInfo.InvariantCulture) : "");
        }

        public static Uri CallMedia(string origin, Guid call)
        {
            var uri = new Uri(origin, UriKind.Absolute);
            if (call == Guid.Empty || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
                (uri.Scheme != "https" && !(uri.IsLoopback && uri.Scheme == "http")))
                throw new ArgumentException("Invalid call origin or identifier.");
            return new UriBuilder(uri) { Scheme = uri.Scheme == "https" ? "wss" : "ws",
                Path = Calls + "/" + call.ToString("D") + "/media" }.Uri;
        }
    }
}
