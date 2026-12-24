using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace MegaApp.Sdk.Uwp
{
    // Each save replaces the entire snapshot atomically. The key is an opaque SHA-256
    // partition, never a user name, token, device identifier or caller supplied path.
    public interface ISyncStateStore
    {
        Task<string> LoadAsync(string key, CancellationToken ct);
        Task SaveAsync(string key, string json, CancellationToken ct);
    }

    public sealed class SyncItem
    {
        [JsonProperty("kind")] public string Kind { get; set; }
        [JsonProperty("key")] public string Key { get; set; }
        [JsonProperty("deviceId")] public Guid DeviceId { get; set; }
        [JsonProperty("version")] public long Version { get; set; }
        [JsonProperty("value")] public string Value { get; set; }
        [JsonProperty("origin")] public string Origin { get; set; }
        [JsonProperty("updatedAtUtc")] public DateTimeOffset UpdatedAtUtc { get; set; }
    }

    public sealed class SyncChange
    {
        [JsonProperty("mutationId")] public Guid MutationId { get; set; }
        [JsonProperty("kind")] public string Kind { get; set; }
        [JsonProperty("key")] public string Key { get; set; }
        [JsonProperty("baseVersion")] public long BaseVersion { get; set; }
        [JsonProperty("value")] public string Value { get; set; }
        [JsonProperty("origin")] public string Origin { get; set; }
        [JsonProperty("attempted")] internal bool Attempted { get; set; }
    }

    public sealed class SyncConflict
    {
        [JsonProperty("mutationId")] public Guid MutationId { get; set; }
        [JsonProperty("current")] public SyncItem Current { get; set; }
        [JsonProperty("local")] public SyncChange Local { get; set; }
    }

    public sealed class SyncDevice
    {
        [JsonProperty("deviceId")] public Guid DeviceId { get; set; }
        [JsonProperty("deviceName")] public string DeviceName { get; set; }
        [JsonProperty("lastSeenAtUtc")] public DateTimeOffset LastSeenAtUtc { get; set; }
        [JsonProperty("revokedAtUtc")] public DateTimeOffset? RevokedAtUtc { get; set; }
    }

    public sealed class SyncSnapshot
    {
        [JsonProperty("deviceId")] public Guid DeviceId { get; set; }
        [JsonProperty("cursor")] public long Cursor { get; set; }
        [JsonProperty("items")] public List<SyncItem> Items { get; set; } = new List<SyncItem>();
        [JsonProperty("pending")] public List<SyncChange> Pending { get; set; } = new List<SyncChange>();
        [JsonProperty("conflicts")] public List<SyncConflict> Conflicts { get; set; } = new List<SyncConflict>();
        [JsonProperty("scope")] internal string Scope { get; set; }
    }

    /// <summary>
    /// Explicit, per-account sync. No settings are shared by default. The host owns
    /// bearer authentication and must stop using this instance when the subject changes.
    /// </summary>
    public sealed class SyncClient
    {
        private const string Route = "/api/v1/sync";
        private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 32)
            .Select(_ => new SemaphoreSlim(1, 1)).ToArray();
        private readonly SemaphoreSlim _gate;
        private readonly Func<string, string, string, CancellationToken, Task<string>> _send;
        private readonly ISyncStateStore _store;
        private readonly string _partition;
        private readonly string _deviceName;
        private readonly HashSet<string> _settings;
        private readonly bool _library;
        private readonly string _scope;
        private static readonly JsonSerializerSettings JsonOptions = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None, MaxDepth = 16, DateParseHandling = DateParseHandling.None
        };

        public SyncClient(string subject, string clientId, string deviceName,
            Func<string, string, string, CancellationToken, Task<string>> sendAsync,
            ISyncStateStore store, IEnumerable<string> allowedSettings = null, bool enableLibrary = false)
        {
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(clientId))
                throw new ArgumentException("The authenticated subject and client ID are required.");
            if (string.IsNullOrWhiteSpace(deviceName) || deviceName.Length > 64 || deviceName.Any(char.IsControl))
                throw new ArgumentException("A short device label is required.", nameof(deviceName));
            _send = sendAsync ?? throw new ArgumentNullException(nameof(sendAsync));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settings = new HashSet<string>(allowedSettings ?? new string[0], StringComparer.Ordinal);
            if (_settings.Any(key => !SafeSettingName(key)))
                throw new ArgumentException("Only explicitly named non-sensitive preferences may be synced.", nameof(allowedSettings));
            _scope = (enableLibrary ? "1:" : "0:") + string.Join(",", _settings.OrderBy(s => s, StringComparer.Ordinal));
            _library = enableLibrary;
            _deviceName = deviceName;
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new[] { clientId, subject })));
                _partition = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
                _gate = Gates[bytes[0] % Gates.Length];
            }
        }

        public Task<SyncSnapshot> ReadAsync(CancellationToken ct) =>
            WithStateAsync((state, token) => Task.CompletedTask, false, ct);

        public Task QueueAsync(string kind, string key, string value, CancellationToken ct, string origin = null) =>
            QueueBatchAsync(new[] { new SyncChange { Kind = kind, Key = key, Value = value, Origin = origin } }, ct);

        public Task QueueBatchAsync(IEnumerable<SyncChange> changes, CancellationToken ct)
        {
            if (changes == null) throw new ArgumentNullException(nameof(changes));
            return WithStateAsync((state, token) =>
            {
                foreach (var change in changes)
                {
                    token.ThrowIfCancellationRequested();
                    if (change == null || !Allowed(change.Kind, change.Key) ||
                        !ValidValue(change.Kind, change.Key, change.Value, change.Origin))
                        throw new ArgumentException("The change is not an allowed preference or library record.", nameof(changes));

                    var conflict = state.Conflicts.FirstOrDefault(c => Same(c.Local, change));
                    if (conflict != null)
                    {
                        // Editing a conflicting value does not grant permission to overwrite the server.
                        conflict.Local.Value = change.Value;
                        conflict.Local.Origin = change.Origin;
                        continue;
                    }
                    var queued = state.Pending.LastOrDefault(c => Same(c, change));
                    if (queued != null && queued.Value == change.Value && queued.Origin == change.Origin) continue;
                    if (queued != null && !queued.Attempted)
                    {
                        queued.Value = change.Value;
                        queued.Origin = change.Origin;
                        continue;
                    }
                    // An in-flight operation may already have committed on the server.
                    // Keep its exact payload until acknowledged, then send the new edit.
                    var item = Current(state, change);
                    if (queued == null && item != null && item.Value == change.Value &&
                        (change.Kind != "installed" || (item.Origin ?? "unknown") == (change.Origin ?? "unknown"))) continue;
                    state.Pending.Add(new SyncChange
                    {
                        MutationId = Guid.NewGuid(), Kind = change.Kind, Key = change.Key,
                        Value = change.Value, Origin = change.Origin, BaseVersion = item?.Version ?? 0
                    });
                }
                return Task.CompletedTask;
            }, true, ct);
        }

        public Task ResolveAsync(Guid mutationId, bool keepLocal, CancellationToken ct) =>
            WithStateAsync((state, token) =>
            {
                var conflict = state.Conflicts.SingleOrDefault(c => c.MutationId == mutationId);
                if (conflict == null) throw new ArgumentException("The conflict no longer exists.", nameof(mutationId));
                if (keepLocal)
                {
                    var retry = conflict.Local;
                    retry.BaseVersion = Current(state, retry)?.Version ?? 0;
                    retry.MutationId = Guid.NewGuid();
                    retry.Attempted = false;
                    state.Pending.Add(retry);
                }
                state.Conflicts.Remove(conflict);
                return Task.CompletedTask;
            }, true, ct);

        public async Task<IReadOnlyList<SyncDevice>> GetDevicesAsync(CancellationToken ct)
        {
            var body = await _send("GET", Route + "/devices", null, ct);
            var devices = JsonConvert.DeserializeObject<DevicePage>(body, JsonOptions);
            if (devices?.Items == null || devices.Items.Any(d => d == null || d.DeviceId == Guid.Empty))
                throw InvalidResponse();
            return devices.Items;
        }

        public async Task RevokeDeviceAsync(Guid deviceId, CancellationToken ct)
        {
            if (deviceId == Guid.Empty) throw new ArgumentException("A device ID is required.", nameof(deviceId));
            await _send("DELETE", Route + "/devices/" + deviceId.ToString("D"), null, ct);
        }

        public Task<SyncSnapshot> SynchronizeAsync(CancellationToken ct) =>
            WithStateAsync(async (state, token) =>
            {
                if (!_library && _settings.Count == 0)
                    throw new InvalidOperationException("Enable library sync or explicitly allow a preference before syncing.");
                bool more;
                do
                {
                    token.ThrowIfCancellationRequested();
                    var batch = state.Pending.GroupBy(p => new { p.Kind, p.Key }).Select(g => g.First()).Take(50).ToList();
                    foreach (var change in batch) change.Attempted = true;
                    if (batch.Count > 0) await SaveAsync(state, token);
                    var request = new
                    {
                        deviceId = state.DeviceId, deviceName = _deviceName, cursor = state.Cursor,
                        changes = batch.Select(p => new
                        {
                            mutationId = p.MutationId, kind = p.Kind, key = p.Key,
                            baseVersion = p.BaseVersion, value = p.Value, origin = p.Origin
                        })
                    };
                    var body = await _send("POST", Route, JsonConvert.SerializeObject(request), token);
                    var page = JsonConvert.DeserializeObject<SyncPage>(body, JsonOptions);
                    ApplyPage(state, batch, page);
                    await SaveAsync(state, token);
                    more = page.HasMore || state.Pending.Count > 0;
                } while (more);
            }, false, ct);

        private void ApplyPage(SyncSnapshot state, List<SyncChange> batch, SyncPage page)
        {
            if (page == null || page.Cursor < state.Cursor || (page.HasMore && page.Cursor <= state.Cursor) ||
                page.Items == null || page.Conflicts == null || page.Accepted == null ||
                page.Conflicts.Count + page.Accepted.Count != batch.Count)
                throw InvalidResponse();

            var acknowledgements = new HashSet<Guid>();
            foreach (var ack in page.Accepted.Concat(page.Conflicts))
            {
                var local = ack == null ? null : batch.SingleOrDefault(p => p.MutationId == ack.MutationId);
                if (local == null || !acknowledgements.Add(ack.MutationId)) throw InvalidResponse();
                var accepted = page.Accepted.Contains(ack);
                var remote = ack.Current;
                // Idempotent retries can return a newer record written by another device.
                if (accepted && (remote == null || remote.Version <= local.BaseVersion)) throw InvalidResponse();
                if (remote != null)
                {
                    if (!Same(remote, local.Kind, local.Key, state.DeviceId)) throw InvalidResponse();
                    Merge(state, remote);
                }
                state.Pending.Remove(local);
                var next = state.Pending.FirstOrDefault(c => Same(c, local));
                if (accepted)
                {
                    if (next != null)
                    {
                        if (remote.DeviceId == state.DeviceId && remote.Value == local.Value)
                            next.BaseVersion = remote.Version;
                        else
                        {
                            state.Pending.Remove(next);
                            state.Conflicts.Add(new SyncConflict { MutationId = next.MutationId, Local = next, Current = remote });
                        }
                    }
                    continue;
                }
                if (next != null) state.Pending.Remove(next);
                ack.Local = next ?? local;
                state.Conflicts.Add(ack);
            }
            foreach (var item in page.Items)
            {
                if (item == null || item.Version <= state.Cursor || item.Version > page.Cursor) throw InvalidResponse();
                if (Allowed(item.Kind, item.Key)) Merge(state, item);
            }
            foreach (var conflict in state.Conflicts) conflict.Current = Current(state, conflict.Local);
            state.Cursor = page.Cursor;
        }

        private static void Merge(SyncSnapshot state, SyncItem incoming)
        {
            if (incoming.DeviceId == Guid.Empty || incoming.Version <= 0 ||
                !ValidValue(incoming.Kind, incoming.Key, incoming.Value, incoming.Origin)) throw InvalidResponse();
            var index = state.Items.FindIndex(i => Same(i, incoming.Kind, incoming.Key, incoming.DeviceId));
            if (index < 0) state.Items.Add(incoming);
            else if (state.Items[index].Version < incoming.Version) state.Items[index] = incoming;
        }

        private static SyncItem Current(SyncSnapshot state, SyncChange change) =>
            state.Items.FirstOrDefault(i => Same(i, change.Kind, change.Key, state.DeviceId));

        private static bool Same(SyncChange left, SyncChange right) =>
            left.Kind == right.Kind && left.Key == right.Key;

        private static bool Same(SyncItem item, string kind, string key, Guid deviceId) =>
            item.Kind == kind && item.Key == key &&
            (kind == "setting" || kind == "favorite" || item.DeviceId == deviceId);

        private static bool SafeSettingName(string key) =>
            key != null && Regex.IsMatch(key, @"\A[a-z0-9._-]{1,64}\z") &&
            !Regex.IsMatch(key, @"password|passwd|token|cookie|secret|credential|bearer|authorization|api[._-]?key|private[._-]?key|session");

        private bool Allowed(string kind, string key)
        {
            if (kind == "setting") return _settings.Contains(key);
            return _library && (kind == "favorite" || kind == "download" || kind == "update" || kind == "installed") &&
                key != null && Regex.IsMatch(key, @"\A[a-z0-9][a-z0-9_-]{0,79}\z");
        }

        private static bool ValidValue(string kind, string key, string value, string origin)
        {
            if (origin != null && (kind != "installed" ||
                !new[] { "store", "manual", "preinstalled", "sideload", "unknown" }.Contains(origin))) return false;
            if (value == null) return true; // Delete, including offline deletes.
            if (kind == "favorite") return value == "true";
            if (kind == "setting")
            {
                if (value.Length > 128 || value.Any(char.IsControl)) return false;
                if (key == "theme") return value == "System" || value == "Dark" || value == "Light";
                if (key == "notifications.enabled") return value == "true" || value == "false";
                if (key == "reading.font-size") return int.TryParse(value, out var size) && size >= 8 && size <= 96;
                return !Regex.IsMatch(value, @"(?i)\bbearer\s|(?:password|token|secret|cookie|authorization)\s*[:=]|eyJ[\w-]+\.[\w-]+\.[\w-]+");
            }
            return Regex.IsMatch(value, @"\A[0-9]{1,5}(?:\.[0-9]{1,5}){3}\z") &&
                value.Split('.').All(part => int.Parse(part) <= ushort.MaxValue);
        }

        private async Task<SyncSnapshot> WithStateAsync(Func<SyncSnapshot, CancellationToken, Task> action,
            bool save, CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            try
            {
                var existing = await _store.LoadAsync(_partition, ct);
                var state = existing == null
                    ? new SyncSnapshot { DeviceId = Guid.NewGuid() }
                    : JsonConvert.DeserializeObject<SyncSnapshot>(existing, JsonOptions);
                if (state == null || state.DeviceId == Guid.Empty || state.Cursor < 0 || state.Items == null ||
                    state.Pending == null || state.Conflicts == null)
                    throw new InvalidOperationException("The local sync snapshot is incomplete.");
                if (_scope != state.Scope)
                {
                    // Re-read from the beginning when consent changes. Never upload
                    // queued preferences which have since been removed from the allowlist.
                    state.Cursor = 0;
                    state.Scope = _scope;
                    state.Pending.RemoveAll(c => !Allowed(c.Kind, c.Key));
                    state.Conflicts.RemoveAll(c => !Allowed(c.Local.Kind, c.Local.Key));
                    state.Items.RemoveAll(i => !Allowed(i.Kind, i.Key));
                    await SaveAsync(state, ct);
                }
                await action(state, ct);
                if (save) await SaveAsync(state, ct);
                return state;
            }
            finally { _gate.Release(); }
        }

        private Task SaveAsync(SyncSnapshot state, CancellationToken ct) =>
            _store.SaveAsync(_partition, JsonConvert.SerializeObject(state, JsonOptions), ct);

        private static InvalidOperationException InvalidResponse() =>
            new InvalidOperationException("The sync response is incomplete or inconsistent. Pending changes have been retained.");

        private sealed class DevicePage
        {
            [JsonProperty("items", Required = Required.Always)] public List<SyncDevice> Items { get; set; }
        }

        private sealed class SyncPage
        {
            [JsonProperty("cursor", Required = Required.Always)] public long Cursor { get; set; }
            [JsonProperty("hasMore", Required = Required.Always)] public bool HasMore { get; set; }
            [JsonProperty("items", Required = Required.Always)] public List<SyncItem> Items { get; set; }
            [JsonProperty("accepted", Required = Required.Always)] public List<SyncConflict> Accepted { get; set; }
            [JsonProperty("conflicts", Required = Required.Always)] public List<SyncConflict> Conflicts { get; set; }
        }
    }
}
