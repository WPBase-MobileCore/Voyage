using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// Activity realtime v2 client. Snapshots replace local state, deltas merge
    /// with sequence deduplication, and reconnects carry streamId/since so the
    /// server can replay missed changes.
    /// </summary>
    public sealed class ActivityRealtimeClient : IDisposable
    {
        private readonly ActivityRealtimeOptions _options;
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly ActivityFeedState _feed = new ActivityFeedState();
        private MessageWebSocket _socket;
        private CancellationTokenSource _cts;
        private Task _runTask;
        private TaskCompletionSource<bool> _closed;
        private int _state;
        private int _authRevoked;

        public ActivityRealtimeClient(ActivityRealtimeOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            ValidateOptions(options);
            _options = options;
            if (!string.IsNullOrEmpty(options.StreamId))
            {
                _feed.SetStream(options.StreamId);
            }

            if (options.Since.HasValue)
            {
                _feed.SetSequence(options.Since.Value);
            }
        }

        public event EventHandler<ActivitySnapshotEventArgs> SnapshotReceived;
        public event EventHandler<ActivityDeltaEventArgs> DeltaReceived;
        public event EventHandler<ActivityFeedChange> FeedChanged;
        public event EventHandler<ActivityUpToDateEventArgs> UpToDateReceived;
        public event EventHandler<ActivityRealtimeErrorEventArgs> ErrorReceived;
        public event EventHandler<ActivityRealtimeStateEventArgs> StateChanged;

        public ActivityRealtimeState State => (ActivityRealtimeState)Volatile.Read(ref _state);

        public ActivityFeedState Feed => _feed;

        public Task StartAsync()
        {
            if (_runTask != null)
            {
                return _runTask;
            }

            Interlocked.Exchange(ref _authRevoked, 0);
            _cts = new CancellationTokenSource();
            _runTask = RunAsync(_cts.Token);
            return _runTask;
        }

        public async Task StopAsync()
        {
            _cts?.Cancel();
            if (_runTask != null)
            {
                await _runTask;
            }
        }

        public async Task RefreshAsync()
        {
            if (_socket == null || State != ActivityRealtimeState.Connected)
            {
                return;
            }

            await SendAsync(new
            {
                v = 2,
                type = "refresh",
                requestId = Guid.NewGuid().ToString("N"),
                payload = (object)null
            });
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            var backoff = Math.Max(100, _options.InitialBackoffMilliseconds);
            while (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _authRevoked) == 0)
            {
                try
                {
                    SetState(ActivityRealtimeState.Connecting);
                    await ConnectOnceAsync(cancellationToken);
                    backoff = Math.Max(100, _options.InitialBackoffMilliseconds);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception exception)
                {
                    ErrorReceived?.Invoke(this, new ActivityRealtimeErrorEventArgs("ACTIVITY_WS_CONNECT_FAILED", exception.Message));
                }

                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _authRevoked) != 0)
                {
                    break;
                }

                SetState(ActivityRealtimeState.Reconnecting);
                try
                {
                    await Task.Delay(backoff, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                backoff = Math.Min(_options.MaxBackoffMilliseconds, backoff * 2);
            }

            SetState(ActivityRealtimeState.Stopped);
        }

        private async Task ConnectOnceAsync(CancellationToken cancellationToken)
        {
            var token = _options.AccessTokenProvider != null
                ? await _options.AccessTokenProvider()
                : _options.AccessToken;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("No access token is available for Activity realtime.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var socket = new MessageWebSocket();
            _socket = socket;
            _closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                socket.MessageReceived += OnMessageReceived;
                socket.Closed += OnClosed;
                socket.SetRequestHeader("Authorization", "Bearer " + token);
                await socket.ConnectAsync(new Uri(_options.ServerUri)).AsTask(cancellationToken);
                SetState(ActivityRealtimeState.Connected);
                await SendAsync(new
                {
                    v = 2,
                    type = "hello",
                    requestId = Guid.NewGuid().ToString("N"),
                    payload = new
                    {
                        deviceId = _options.DeviceId,
                        streamId = _feed.StreamId,
                        since = _feed.LastSequence > 0 ? (long?)_feed.LastSequence : null
                    }
                });

                using (cancellationToken.Register(() => _closed.TrySetResult(true)))
                {
                    await _closed.Task;
                }
            }
            finally
            {
                // Only the connection loop owns the WinRT socket. Cancellation
                // wakes the waiter above, including when Stop and Dispose race.
                _socket = null;
                socket.Dispose();
            }
        }

        private async void OnMessageReceived(MessageWebSocket sender, MessageWebSocketMessageReceivedEventArgs args)
        {
            try
            {
                if (sender != _socket || args.MessageType != SocketMessageType.Utf8)
                {
                    return;
                }

                using (var reader = args.GetDataReader())
                {
                    reader.UnicodeEncoding = UnicodeEncoding.Utf8;
                    var json = reader.ReadString(reader.UnconsumedBufferLength);
                    if (!ActivityRealtimeProtocol.TryParseFrame(json, out var frame))
                    {
                        ErrorReceived?.Invoke(this, new ActivityRealtimeErrorEventArgs("ACTIVITY_INVALID_FRAME", "The server frame is invalid."));
                        return;
                    }

                    var type = frame.Value<string>("type");
                    var payload = frame["payload"] as JObject;
                    if (type == "hello_ack")
                    {
                        var streamId = payload?.Value<string>("streamId");
                        if (!string.IsNullOrEmpty(streamId))
                        {
                            _feed.SetStream(streamId);
                        }

                        var sequence = payload?.Value<long?>("sequence");
                        if (sequence.HasValue)
                        {
                            _feed.SetSequence(sequence.Value);
                        }
                    }
                    else if (type == "snapshot")
                    {
                        if (payload != null)
                        {
                            _feed.ApplySnapshot(payload);
                            SnapshotReceived?.Invoke(this, new ActivitySnapshotEventArgs(payload));
                            UpToDateReceived?.Invoke(this, new ActivityUpToDateEventArgs(_feed.LastSequence));
                        }
                    }
                    else if (type == "delta")
                    {
                        if (payload != null)
                        {
                            List<ActivityFeedChange> applied;
                            _feed.ApplyDelta(payload, out applied);
                            var sequence = payload.Value<long?>("seq") ?? _feed.LastSequence;
                            var replayed = payload.Value<bool?>("replayed") ?? false;
                            DeltaReceived?.Invoke(this, new ActivityDeltaEventArgs(sequence, applied, replayed));
                            if (FeedChanged != null)
                            {
                                foreach (var change in applied)
                                {
                                    FeedChanged(this, change);
                                }
                            }
                        }
                    }
                    else if (type == "up_to_date")
                    {
                        var sequence = payload?.Value<long?>("seq");
                        if (sequence.HasValue)
                        {
                            _feed.SetSequence(sequence.Value);
                            UpToDateReceived?.Invoke(this, new ActivityUpToDateEventArgs(sequence.Value));
                        }
                    }
                    else if (type == "ping")
                    {
                        await SendAsync(new
                        {
                            v = 2,
                            type = "pong",
                            requestId = frame.Value<string>("requestId"),
                            payload = (object)null
                        });
                    }
                    else if (type == "error")
                    {
                        ErrorReceived?.Invoke(this, new ActivityRealtimeErrorEventArgs(
                            payload?.Value<string>("code") ?? "ACTIVITY_ERROR",
                            payload?.Value<string>("message") ?? "Activity realtime error."));
                    }
                }
            }
            catch (Exception exception)
            {
                ErrorReceived?.Invoke(this, new ActivityRealtimeErrorEventArgs("ACTIVITY_FRAME_ERROR", exception.Message));
            }
        }

        private void OnClosed(IWebSocket sender, WebSocketClosedEventArgs args)
        {
            if (sender != _socket) return;
            if (args.Reason == "ACTIVITY_AUTH_REVOKED" ||
                args.Reason == "ACTIVITY_SERVER_SHUTDOWN")
            {
                Interlocked.Exchange(ref _authRevoked, 1);
                ErrorReceived?.Invoke(this, new ActivityRealtimeErrorEventArgs(
                    args.Reason,
                    "The realtime connection is no longer authorized."));
            }

            _closed?.TrySetResult(true);
        }

        private async Task SendAsync(object frame)
        {
            var socket = _socket;
            if (socket == null)
            {
                return;
            }

            var json = JsonConvert.SerializeObject(frame);
            await _sendLock.WaitAsync();
            try
            {
                if (socket != _socket) return;
                using (var writer = new DataWriter(socket.OutputStream))
                {
                    try
                    {
                        writer.WriteString(json);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                    }
                    finally
                    {
                        // Disposing a writer must not close the shared socket stream.
                        writer.DetachStream();
                    }
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private void SetState(ActivityRealtimeState state)
        {
            Volatile.Write(ref _state, (int)state);
            StateChanged?.Invoke(this, new ActivityRealtimeStateEventArgs(state));
        }

        private static void ValidateOptions(ActivityRealtimeOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.ServerUri) ||
                (!options.ServerUri.StartsWith("ws://", StringComparison.Ordinal) &&
                 !options.ServerUri.StartsWith("wss://", StringComparison.Ordinal)))
            {
                throw new ArgumentException("Activity realtime requires an explicit ws:// (development) or wss:// endpoint.");
            }

            if (options.AccessTokenProvider == null && string.IsNullOrWhiteSpace(options.AccessToken))
            {
                throw new ArgumentException("Activity realtime requires an access token or token provider.");
            }
        }

        public void Dispose()
        {
            _cts?.Cancel();
            // A write can still release the semaphore after cancellation.
            // No wait handle is allocated for this async-only semaphore.
        }
    }
}
