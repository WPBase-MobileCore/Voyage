using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class AppActivityChoice
    {
        [JsonProperty("activity_type_id", Required = Required.Always)] public string ActivityTypeId { get; private set; }
        [JsonProperty("realtime_enabled", Required = Required.Always)] public bool RealtimeEnabled { get; private set; }
        [JsonProperty("history_enabled", Required = Required.Always)] public bool HistoryEnabled { get; private set; }
        [JsonProperty("audience", Required = Required.Always)] public string Audience { get; private set; }
    }

    /// <summary>Snapshot for the authenticated account and OAuth application. No persistent permission cache.</summary>
    public sealed class AppSharing
    {
        [JsonProperty("app_id", Required = Required.Always)] public string AppId { get; private set; }
        [JsonProperty("app_name")] public string AppName { get; private set; }
        [JsonProperty("revision", Required = Required.Always)] public string Revision { get; private set; }
        [JsonProperty("presence_enabled")] public bool? PresenceEnabled { get; private set; }
        [JsonProperty("account", Required = Required.Always)] public MegaPrivacySettings Account { get; private set; }
        [JsonProperty("activity_choices", Required = Required.Always)] public AppActivityChoice[] Activities { get; private set; }

        public bool CanPublishPresence => PresenceEnabled == true && Account.PresenceSharingEnabled;
        public AppActivityChoice Find(string type) => Activities.FirstOrDefault(x => x.ActivityTypeId == type);
        public bool CanPublishLive(string type) => Account.ActivitySharingEnabled && Find(type)?.RealtimeEnabled == true;
        public bool CanPublishHistory(string type) => Account.ActivitySharingEnabled && Account.HistorySharingEnabled && Find(type)?.HistoryEnabled == true;

        internal void Check(string clientId)
        {
            if (AppId != clientId || string.IsNullOrWhiteSpace(Revision) || Account.UserId == Guid.Empty ||
                Activities.Any(x => x == null || string.IsNullOrWhiteSpace(x.ActivityTypeId)) ||
                Activities.Select(x => x.ActivityTypeId).Distinct(StringComparer.Ordinal).Count() != Activities.Length)
                throw new JsonSerializationException("Invalid application sharing snapshot.");
        }

        internal JObject Change(string activityType, bool? realtime, bool? history, bool? presence, string audience = null)
        {
            if (audience != null && audience != "self" && audience != "friends" && audience != "public")
                throw new ArgumentException("Invalid activity audience.", nameof(audience));
            bool activity = realtime.HasValue || history.HasValue || audience != null;
            if (presence.HasValue && !PresenceEnabled.HasValue ||
                !activity && (!presence.HasValue || activityType != null) ||
                activity && (string.IsNullOrWhiteSpace(activityType) || Find(activityType) == null))
                throw new ArgumentException("Choose an authorized activity or presence setting.");
            var body = new JObject { ["revision"] = Revision };
            if (activity) body["activity_type_id"] = activityType;
            if (audience != null) body["audience"] = audience;
            if (realtime.HasValue) body["realtime_enabled"] = realtime.Value;
            if (history.HasValue) body["history_enabled"] = history.Value;
            if (presence.HasValue) body["presence_enabled"] = presence.Value;
            return body;
        }
    }

    public partial class MegaClient
    {
        private const string SharingPath = "/api/v2/activity/privacy/app";

        public async Task<AppSharing> GetAppSharingAsync(CancellationToken cancellationToken)
        {
            var current = await SendAsync<AppSharing>("GET", SharingPath, null, cancellationToken);
            if (current == null) throw new JsonSerializationException("Missing sharing settings.");
            current.Check(_options.ClientId);
            return current;
        }

        /// <summary>Only submit a user's explicit edits. Refetch and redisplay on 409. Never replay a stale edit.</summary>
        public Task<AppSharing> UpdateAppSharingAsync(AppSharing snapshot,
            string activityType = null, bool? realtime = null, bool? history = null, bool? presence = null,
            CancellationToken cancellationToken = default(CancellationToken)) =>
            UpdateSharingCoreAsync(snapshot, activityType, realtime, history, presence, null, cancellationToken);

        /// <summary>Explicit user choice. Server validates application, scope and current revision.</summary>
        public Task<AppSharing> UpdateActivityAudienceAsync(AppSharing snapshot, string activityType, string audience,
            bool? realtime = null, bool? history = null, CancellationToken cancellationToken = default(CancellationToken)) =>
            UpdateSharingCoreAsync(snapshot, activityType, realtime, history, null,
                audience ?? throw new ArgumentNullException(nameof(audience)), cancellationToken);

        private async Task<AppSharing> UpdateSharingCoreAsync(AppSharing snapshot, string activityType,
            bool? realtime, bool? history, bool? presence, string audience, CancellationToken cancellationToken)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            snapshot.Check(_options.ClientId);
            var changes = snapshot.Change(activityType, realtime, history, presence, audience);
            if (realtime == false || history == false || audience != null) await Queue.ClearAsync(cancellationToken);
            var current = await SendAsync<AppSharing>("PATCH", SharingPath, changes, cancellationToken);
            if (current == null) throw new JsonSerializationException("Missing sharing settings.");
            current.Check(_options.ClientId);
            if (snapshot.Account.UserId != current.Account.UserId)
                throw new OAuthClientException("account_changed", "The sharing account has changed.");
            return current;
        }
    }
}
