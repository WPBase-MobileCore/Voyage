using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public static class ActivityRealtimeProtocol
    {
        public static bool TryParseFrame(string json, out JObject frame)
        {
            frame = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                var parsed = JObject.Parse(json);
                if (parsed["v"] == null || parsed["v"].Type != JTokenType.Integer ||
                    parsed["type"] == null || parsed["type"].Type != JTokenType.String)
                {
                    return false;
                }

                frame = parsed;
                return true;
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                return false;
            }
        }
    }

    public sealed class ActivityRealtimeOptions
    {
        public string ServerUri { get; set; }
        public string AccessToken { get; set; } = string.Empty;
        public Func<System.Threading.Tasks.Task<string>> AccessTokenProvider { get; set; }
        public string DeviceId { get; set; } = "uwp";
        public string StreamId { get; set; }
        public long? Since { get; set; }
        public int InitialBackoffMilliseconds { get; set; } = 1000;
        public int MaxBackoffMilliseconds { get; set; } = 30000;
    }

    public enum ActivityRealtimeState
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting,
        Stopped
    }

    public sealed class ActivityFeedChange
    {
        public long Sequence { get; set; }
        public string Action { get; set; }
        public string ActivityId { get; set; }
        public JObject Item { get; set; }
    }

    /// <summary>
    /// Local projection with explicit replacement/merge semantics. A snapshot
    /// always replaces the collection; deltas merge by activity id and are
    /// ignored when their sequence is not newer.
    /// </summary>
    public sealed class ActivityFeedState
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, JObject> _items = new Dictionary<string, JObject>(StringComparer.Ordinal);

        public long LastSequence { get; private set; }
        public string StreamId { get; private set; }

        public IReadOnlyList<JObject> Snapshot()
        {
            lock (_gate)
            {
                var result = new List<JObject>(_items.Count);
                foreach (var item in _items.Values)
                {
                    result.Add((JObject)item.DeepClone());
                }

                return result;
            }
        }

        public void ApplySnapshot(JObject payload)
        {
            lock (_gate)
            {
                _items.Clear();
                var sequence = payload.Value<long?>("seq") ?? LastSequence;
                if (sequence > LastSequence)
                {
                    LastSequence = sequence;
                }

                var items = payload["items"] as JArray;
                if (items != null)
                {
                    foreach (var token in items)
                    {
                        var item = token as JObject;
                        var id = item?.Value<string>("id");
                        if (!string.IsNullOrEmpty(id))
                        {
                            _items[id] = (JObject)item.DeepClone();
                        }
                    }
                }
            }
        }

        public void ApplyDelta(JObject payload, out List<ActivityFeedChange> applied)
        {
            applied = new List<ActivityFeedChange>();
            lock (_gate)
            {
                var streamSequence = payload.Value<long?>("seq");
                var changes = payload["changes"] as JArray;
                if (changes == null)
                {
                    return;
                }

                foreach (var token in changes)
                {
                    var change = token as JObject;
                    if (change == null)
                    {
                        continue;
                    }

                    var changeSequence = change.Value<long?>("seq") ?? 0;
                    if (changeSequence > 0 && changeSequence <= LastSequence)
                    {
                        continue;
                    }

                    var activityId = change.Value<string>("activityId");
                    var action = change.Value<string>("action");
                    if (string.IsNullOrEmpty(activityId))
                    {
                        continue;
                    }

                    if (string.Equals(action, "remove", StringComparison.Ordinal))
                    {
                        _items.Remove(activityId);
                    }
                    else if (string.Equals(action, "upsert", StringComparison.Ordinal))
                    {
                        var item = change["item"] as JObject;
                        if (item != null)
                        {
                            _items[activityId] = (JObject)item.DeepClone();
                        }
                    }

                    if (changeSequence > LastSequence)
                    {
                        LastSequence = changeSequence;
                    }

                    applied.Add(new ActivityFeedChange
                    {
                        Sequence = changeSequence,
                        Action = action,
                        ActivityId = activityId,
                        Item = change["item"] as JObject
                    });
                }

                if (streamSequence.HasValue && streamSequence.Value > LastSequence)
                {
                    LastSequence = streamSequence.Value;
                }
            }
        }

        public void SetStream(string streamId)
        {
            StreamId = streamId;
        }

        public void SetSequence(long sequence)
        {
            lock (_gate)
            {
                if (sequence > LastSequence)
                {
                    LastSequence = sequence;
                }
            }
        }
    }

    public sealed class ActivitySnapshotEventArgs : EventArgs
    {
        public ActivitySnapshotEventArgs(JObject payload)
        {
            Payload = payload;
        }

        public JObject Payload { get; private set; }
    }

    public sealed class ActivityDeltaEventArgs : EventArgs
    {
        public ActivityDeltaEventArgs(long sequence, IReadOnlyList<ActivityFeedChange> changes, bool replayed)
        {
            Sequence = sequence;
            Changes = changes;
            Replayed = replayed;
        }

        public long Sequence { get; private set; }
        public IReadOnlyList<ActivityFeedChange> Changes { get; private set; }
        public bool Replayed { get; private set; }
    }

    public sealed class ActivityUpToDateEventArgs : EventArgs
    {
        public ActivityUpToDateEventArgs(long sequence)
        {
            Sequence = sequence;
        }

        public long Sequence { get; private set; }
    }

    public sealed class ActivityRealtimeErrorEventArgs : EventArgs
    {
        public ActivityRealtimeErrorEventArgs(string code, string message)
        {
            Code = code;
            Message = message;
        }

        public string Code { get; private set; }
        public string Message { get; private set; }
    }

    public sealed class ActivityRealtimeStateEventArgs : EventArgs
    {
        public ActivityRealtimeStateEventArgs(ActivityRealtimeState state)
        {
            State = state;
        }

        public ActivityRealtimeState State { get; private set; }
    }
}
