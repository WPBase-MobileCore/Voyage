using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class MegaPresenceResponse
    {
        [JsonProperty("user_id")] public Guid UserId { get; set; }
        [JsonProperty("state")] public string State { get; set; }
        [JsonProperty("visible")] public bool Visible { get; set; }
        [JsonProperty("expires_at")] public DateTimeOffset? ExpiresAtUtc { get; set; }
        [JsonProperty("devices")] public List<MegaPresenceDevice> Devices { get; set; }
    }

    public sealed class MegaPresenceDevice
    {
        [JsonProperty("device_id")] public string DeviceId { get; set; }
        [JsonProperty("state")] public string State { get; set; }
        [JsonProperty("visible")] public bool Visible { get; set; }
        [JsonProperty("expires_at")] public DateTimeOffset ExpiresAtUtc { get; set; }
        [JsonProperty("updated_at")] public DateTimeOffset UpdatedAtUtc { get; set; }
    }

    public sealed class MegaPrivacySettings
    {
        [JsonProperty("user_id")] public Guid UserId { get; set; }
        [JsonProperty("presence_sharing_enabled")] public bool PresenceSharingEnabled { get; set; }
        [JsonProperty("activity_sharing_enabled")] public bool ActivitySharingEnabled { get; set; }
        [JsonProperty("history_sharing_enabled")] public bool HistorySharingEnabled { get; set; }
        [JsonProperty("updated_at")] public DateTimeOffset UpdatedAtUtc { get; set; }
    }

    public sealed class MegaContentRef
    {
        public MegaContentRef()
        {
        }

        public MegaContentRef(string appId, string contentTypeId, string providerContentId, Guid? ownerUserId = null)
        {
            AppId = appId;
            ContentTypeId = contentTypeId;
            ProviderContentId = providerContentId;
            OwnerUserId = ownerUserId;
        }

        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("content_type_id")] public string ContentTypeId { get; set; }
        [JsonProperty("provider_content_id")] public string ProviderContentId { get; set; }
        [JsonProperty("owner_user_id", NullValueHandling = NullValueHandling.Ignore)] public Guid? OwnerUserId { get; set; }
    }

    public sealed class MegaActivityStartRequest
    {
        [JsonProperty("activity_type_id")] public string ActivityTypeId { get; set; }
        [JsonProperty("client_activity_id")] public string ClientActivityId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("started_at")] public DateTimeOffset StartedAtUtc { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("device_id")] public string DeviceId { get; set; }
    }

    public sealed class MegaActivityUpdateRequest
    {
        [JsonProperty("state")] public string State { get; set; }
        [JsonProperty("occurred_at")] public DateTimeOffset OccurredAtUtc { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
    }

    public sealed class MegaActivityHeartbeatRequest
    {
        [JsonProperty("occurred_at", NullValueHandling = NullValueHandling.Ignore)] public DateTimeOffset? OccurredAtUtc { get; set; }
        [JsonProperty("payload", NullValueHandling = NullValueHandling.Ignore)] public JObject Payload { get; set; }
    }

    public sealed class MegaActivityEventRequest
    {
        [JsonProperty("activity_type_id")] public string ActivityTypeId { get; set; }
        [JsonProperty("client_event_id")] public string ClientEventId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("occurred_at")] public DateTimeOffset OccurredAtUtc { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("device_id")] public string DeviceId { get; set; }
    }

    public sealed class MegaActivityResponse
    {
        [JsonProperty("activity_id")] public Guid ActivityId { get; set; }
        [JsonProperty("user_id")] public Guid UserId { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("activity_type_id")] public string ActivityTypeId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("state")] public string State { get; set; }
        [JsonProperty("started_at")] public DateTimeOffset StartedAtUtc { get; set; }
        [JsonProperty("updated_at")] public DateTimeOffset UpdatedAtUtc { get; set; }
        [JsonProperty("expires_at")] public DateTimeOffset ExpiresAtUtc { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
    }

    public sealed class MegaActivityEventResponse
    {
        [JsonProperty("event_id")] public Guid EventId { get; set; }
        [JsonProperty("user_id")] public Guid UserId { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("activity_type_id")] public string ActivityTypeId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("occurred_at")] public DateTimeOffset OccurredAtUtc { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
    }

    public sealed class MegaContentRegistration
    {
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("fallback_title")] public string FallbackTitle { get; set; }
        [JsonProperty("fallback_url")] public string FallbackUrl { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
    }

    public sealed class MegaCardAction
    {
        [JsonProperty("action_id")] public string ActionId { get; set; }
        [JsonProperty("label")] public string Label { get; set; }
        [JsonProperty("uri")] public string Uri { get; set; }
        [JsonProperty("requires_installed_app")] public bool RequiresInstalledApp { get; set; }
    }

    public sealed class MegaCardEnvelope
    {
        [JsonProperty("schema_version")] public string SchemaVersion { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("template_version")] public string TemplateVersion { get; set; }
        [JsonProperty("template_hash")] public string TemplateHash { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("fallback_title")] public string FallbackTitle { get; set; }
        [JsonProperty("fallback_url")] public string FallbackUrl { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
        [JsonProperty("issued_at")] public DateTimeOffset IssuedAtUtc { get; set; }
        [JsonProperty("expires_at")] public DateTimeOffset? ExpiresAtUtc { get; set; }
    }

    public sealed class MegaCardFallback
    {
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("source_app_id")] public string SourceAppId { get; set; }
        [JsonProperty("available")] public bool Available { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public sealed class MegaShareCreateRequest
    {
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("channel")] public string Channel { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("recipient_user_ids", NullValueHandling = NullValueHandling.Ignore)] public Guid[] RecipientUserIds { get; set; }
        [JsonProperty("message", NullValueHandling = NullValueHandling.Ignore)] public string Message { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
    }

    public sealed class MegaShareRecord
    {
        [JsonProperty("share_ref")] public string ShareRef { get; set; }
        [JsonProperty("owner_user_id")] public Guid OwnerUserId { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("channel")] public string Channel { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("created_at")] public DateTimeOffset CreatedAtUtc { get; set; }
        [JsonProperty("revoked_at")] public DateTimeOffset? RevokedAtUtc { get; set; }
    }

    public sealed class MegaShareDeepLink
    {
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("app_name")] public string AppName { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("protocol_uris")] public string[] ProtocolUris { get; set; }
        [JsonProperty("uri")] public string Uri { get; set; }
    }

    public sealed class MegaShareEnvelope
    {
        [JsonProperty("available")] public bool Available { get; set; }
        [JsonProperty("share")] public MegaShareRecord Share { get; set; }
        [JsonProperty("card")] public MegaCardEnvelope Card { get; set; }
        [JsonProperty("fallback")] public MegaCardFallback Fallback { get; set; }
        [JsonProperty("deep_link")] public MegaShareDeepLink DeepLink { get; set; }
    }

    public sealed class MegaCardType
    {
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("content_type_id")] public string ContentTypeId { get; set; }
        [JsonProperty("display_name")] public string DisplayName { get; set; }
        [JsonProperty("template_version")] public string TemplateVersion { get; set; }
        [JsonProperty("template_hash")] public string TemplateHash { get; set; }
        [JsonProperty("template")] public JObject Template { get; set; }
        [JsonProperty("cache_ttl_seconds")] public int CacheTtlSeconds { get; set; }
    }

    public static class MegaPrivacyUpdate
    {
        public static JObject Create(bool? presence = null, bool? activity = null, bool? history = null)
        {
            var body = new JObject();
            if (presence.HasValue)
            {
                body["presence_sharing_enabled"] = presence.Value;
            }

            if (activity.HasValue)
            {
                body["activity_sharing_enabled"] = activity.Value;
            }

            if (history.HasValue)
            {
                body["history_sharing_enabled"] = history.Value;
            }

            return body;
        }
    }
}
