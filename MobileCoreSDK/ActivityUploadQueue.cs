using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
#if WINDOWS_UWP
using Windows.Storage;
#endif

namespace MegaApp.Sdk.Uwp
{
    public sealed class QueuedActivityOperation
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("method")] public string Method { get; set; }
        [JsonProperty("path")] public string Path { get; set; }
        [JsonProperty("body")] public string Body { get; set; }
        [JsonProperty("created_at")] public DateTimeOffset CreatedAtUtc { get; set; }
    }

    public interface IActivityQueueStore
    {
        Task<List<QueuedActivityOperation>> LoadAsync(CancellationToken cancellationToken);

        Task SaveAsync(List<QueuedActivityOperation> operations, CancellationToken cancellationToken);

        Task ClearAsync(CancellationToken cancellationToken);
    }

    public sealed class InMemoryActivityQueueStore : IActivityQueueStore
    {
        private readonly object _gate = new object();
        private List<QueuedActivityOperation> _operations = new List<QueuedActivityOperation>();

        public Task<List<QueuedActivityOperation>> LoadAsync(CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_operations.Select(Clone).ToList());
            }
        }

        public Task SaveAsync(List<QueuedActivityOperation> operations, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _operations = operations.Select(Clone).ToList();
            }

            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _operations.Clear();
            }

            return Task.CompletedTask;
        }

        private static QueuedActivityOperation Clone(QueuedActivityOperation operation) =>
            new QueuedActivityOperation
            {
                Id = operation.Id,
                Method = operation.Method,
                Path = operation.Path,
                Body = operation.Body,
                CreatedAtUtc = operation.CreatedAtUtc
            };
    }

#if WINDOWS_UWP
    /// <summary>
    /// Bounded, persisted outbox for Activity/Presence writes. It is intentionally
    /// application-scoped, never a global device scanner.
    /// </summary>
    public sealed class ApplicationDataActivityQueueStore : IActivityQueueStore
    {
        private const string FileName = "mega-activity-queue.json";
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        public async Task<List<QueuedActivityOperation>> LoadAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName) as StorageFile;
                if (file == null)
                {
                    return new List<QueuedActivityOperation>();
                }

                var json = await FileIO.ReadTextAsync(file);
                return string.IsNullOrWhiteSpace(json)
                    ? new List<QueuedActivityOperation>()
                    : JsonConvert.DeserializeObject<List<QueuedActivityOperation>>(json) ?? new List<QueuedActivityOperation>();
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is JsonException)
            {
                return new List<QueuedActivityOperation>();
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task SaveAsync(List<QueuedActivityOperation> operations, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    FileName,
                    CreationCollisionOption.OpenIfExists);
                await FileIO.WriteTextAsync(file, JsonConvert.SerializeObject(operations));
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task ClearAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName) as StorageFile;
                if (file != null)
                {
                    await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

#endif

    public sealed class ActivityUploadQueue
    {
        private readonly IActivityQueueStore _store;
        private readonly int _capacity;
        private readonly SemaphoreSlim _flushGate = new SemaphoreSlim(1, 1);
        private int _dropped;

        public ActivityUploadQueue(IActivityQueueStore store, int capacity)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _capacity = Math.Max(1, capacity);
        }

        public event EventHandler<ActivityQueueDroppedEventArgs> Dropped;

        public int DroppedCount => Volatile.Read(ref _dropped);

        public async Task<int> CountAsync(CancellationToken cancellationToken)
        {
            var items = await _store.LoadAsync(cancellationToken);
            return items.Count;
        }

        public async Task<bool> EnqueueAsync(
            string method,
            string path,
            string body,
            string clientOperationId,
            CancellationToken cancellationToken)
        {
            await _flushGate.WaitAsync(cancellationToken);
            try
            {
                var items = await _store.LoadAsync(cancellationToken);
                if (items.Any(item => string.Equals(item.Id, clientOperationId, StringComparison.Ordinal))) return true;
                if (items.Count >= _capacity)
                {
                    var dropped = items[0];
                    items.RemoveAt(0);
                    Interlocked.Increment(ref _dropped);
                    Dropped?.Invoke(this, new ActivityQueueDroppedEventArgs(dropped.Id, "queue_capacity"));
                }

                items.Add(new QueuedActivityOperation
                {
                    Id = clientOperationId ?? Guid.NewGuid().ToString("N"),
                    Method = method,
                    Path = path,
                    Body = body,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });
                await _store.SaveAsync(items, cancellationToken);
                return true;
            }
            finally { _flushGate.Release(); }
        }

        /// <summary>
        /// Sends queued operations in order. Authorization/privacy failures are
        /// removed because the app may no longer upload them; transient failures
        /// stop the flush and remain queued.
        /// </summary>
        public async Task FlushAsync(MegaClient client, CancellationToken cancellationToken)
        {
            await _flushGate.WaitAsync(cancellationToken);
            try
            {
                var items = await _store.LoadAsync(cancellationToken);
                if (items.Count == 0)
                {
                    return;
                }

                var remaining = new List<QueuedActivityOperation>();
                var stop = false;
                foreach (var item in items)
                {
                    if (stop)
                    {
                        remaining.Add(item);
                        continue;
                    }

                    try
                    {
                        await client.SendRawAsync(item.Method, item.Path, item.Body, cancellationToken);
                    }
                    catch (MegaApiException exception)
                    {
                        if (exception.IsAuthorizationFailure)
                        {
                            Interlocked.Increment(ref _dropped);
                            Dropped?.Invoke(this, new ActivityQueueDroppedEventArgs(item.Id, exception.Code));
                            continue;
                        }

                        if (exception.IsTransient)
                        {
                            remaining.Add(item);
                            stop = true;
                            continue;
                        }

                        Interlocked.Increment(ref _dropped);
                        Dropped?.Invoke(this, new ActivityQueueDroppedEventArgs(item.Id, exception.Code));
                    }
                    catch (Exception)
                    {
                        remaining.Add(item);
                        stop = true;
                    }
                }

                await _store.SaveAsync(remaining, cancellationToken);
            }
            finally
            {
                _flushGate.Release();
            }
        }

        public async Task ClearAsync(CancellationToken cancellationToken)
        {
            await _flushGate.WaitAsync(cancellationToken);
            try { await _store.ClearAsync(cancellationToken); }
            finally { _flushGate.Release(); }
        }
    }

    public sealed class ActivityQueueDroppedEventArgs : EventArgs
    {
        public ActivityQueueDroppedEventArgs(string operationId, string reason)
        {
            OperationId = operationId;
            Reason = reason;
        }

        public string OperationId { get; private set; }
        public string Reason { get; private set; }
    }
}
