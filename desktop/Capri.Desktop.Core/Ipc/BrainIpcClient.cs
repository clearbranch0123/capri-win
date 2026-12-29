using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Ipc;

/// <summary>
/// Full-duplex concurrent Named Pipe client for Capri Brain (`\\.\pipe\capri-brain-&lt;user&gt;`).
/// Enforces v=1 framing, 256 KiB line limit, per-request correlation, and idle timeout resets on streaming events.
/// </summary>
public sealed class BrainIpcClient : IAsyncDisposable
{
    public const int ProtocolVersion = 1;
    public const int MaxLineBytes = 262_144;
    public const int DefaultConnectTimeoutMs = 500;
    public const int DefaultRequestTimeoutMs = 15_000;
    public const int DefaultStreamIdleTimeoutMs = 60_000;
    public const int DefaultShutdownGraceMs = 3_000;

    private sealed class PendingRequest
    {
        public TaskCompletionSource<BrainResponse> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<BrainEvent>? OnEvent { get; init; }
        public CancellationTokenSource? IdleTimerCts { get; init; }
        public int IdleTimeoutMs { get; init; }

        public void Touch()
        {
            if (IdleTimerCts is not null && IdleTimeoutMs > 0)
            {
                try
                {
                    IdleTimerCts.CancelAfter(IdleTimeoutMs);
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private readonly string _pipeName;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly ConcurrentDictionary<string, PendingRequest> _pending = new(StringComparer.Ordinal);
    private NamedPipeClientStream? _stream;
    private CancellationTokenSource? _readerCts;
    private Task? _readerTask;
    private bool _disposed;

    public bool IsConnected => _stream is { IsConnected: true } && !_disposed;
    public string PipeName => _pipeName;

    public event Action<BrainEvent>? UnsolicitedEventReceived;
    public event Action<string>? Disconnected;

    public BrainIpcClient(string? pipeName = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? Win32PipeNames.DefaultBrainPipeName() : pipeName.Trim();
    }

    public async Task ConnectAsync(int connectTimeoutMs = DefaultConnectTimeoutMs, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _connectLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsConnected)
            {
                return;
            }

            await DisconnectInternalAsync(reason: null).ConfigureAwait(false);

            var shortName = Win32PipeNames.NormalizeShortPipeName(_pipeName);
            var stream = new NamedPipeClientStream(
                ".",
                shortName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            try
            {
                await stream.ConnectAsync(connectTimeoutMs, ct).ConfigureAwait(false);
            }
            catch
            {
                await stream.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            _stream = stream;
            _readerCts = new CancellationTokenSource();
            _readerTask = Task.Run(() => ReadLoopAsync(stream, _readerCts.Token));
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task ReconnectAsync(int connectTimeoutMs = DefaultConnectTimeoutMs, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _connectLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await DisconnectInternalAsync(reason: "reconnect").ConfigureAwait(false);

            var shortName = Win32PipeNames.NormalizeShortPipeName(_pipeName);
            var stream = new NamedPipeClientStream(
                ".",
                shortName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            try
            {
                await stream.ConnectAsync(connectTimeoutMs, ct).ConfigureAwait(false);
            }
            catch
            {
                await stream.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            _stream = stream;
            _readerCts = new CancellationTokenSource();
            _readerTask = Task.Run(() => ReadLoopAsync(stream, _readerCts.Token));
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private async Task ReadLoopAsync(NamedPipeClientStream stream, CancellationToken ct)
    {
        var reader = new NdjsonLineReader();
        string? disconnectReason = "eof";
        try
        {
            while (!ct.IsCancellationRequested && stream.IsConnected)
            {
                var res = await reader.ReadLineBytesAsync(stream, MaxLineBytes, ct).ConfigureAwait(false);
                if (res.Status == NdjsonReadStatus.EndOfStream)
                {
                    break;
                }
                if (res.Status == NdjsonReadStatus.Oversized || res.LineBytes is null || res.LineBytes.Length == 0)
                {
                    continue;
                }

                HandleIncomingFrame(res.LineBytes);
            }
        }
        catch (OperationCanceledException)
        {
            disconnectReason = null;
        }
        catch (Exception ex)
        {
            disconnectReason = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_stream, stream))
            {
                _stream = null;
            }
            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
            FailAllPending(new IOException($"Brain IPC disconnected ({disconnectReason ?? "closed"})."));
            if (disconnectReason is not null)
            {
                Disconnected?.Invoke(disconnectReason);
            }
        }
    }

    private void HandleIncomingFrame(byte[] lineBytes)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(lineBytes);
        }
        catch (JsonException)
        {
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            if (!root.TryGetProperty("v", out var vProp) || vProp.ValueKind != JsonValueKind.Number || vProp.GetInt32() != ProtocolVersion)
            {
                return;
            }
            if (!root.TryGetProperty("kind", out var kindProp) || kindProp.ValueKind != JsonValueKind.String)
            {
                return;
            }
            if (!root.TryGetProperty("request_id", out var ridProp) || ridProp.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var kind = kindProp.GetString();
            var requestId = ridProp.GetString() ?? string.Empty;

            if (kind == "event")
            {
                var evType = root.TryGetProperty("event_type", out var etProp) && etProp.ValueKind == JsonValueKind.String
                    ? etProp.GetString() ?? string.Empty
                    : string.Empty;
                var data = root.TryGetProperty("data", out var dataProp)
                    ? dataProp.Clone()
                    : default;

                var ev = new BrainEvent(requestId, evType, data);
                if (requestId == "__event__")
                {
                    UnsolicitedEventReceived?.Invoke(ev);
                    return;
                }

                if (_pending.TryGetValue(requestId, out var pending))
                {
                    pending.Touch();
                    pending.OnEvent?.Invoke(ev);
                }
                return;
            }

            if (kind == "response")
            {
                if (_pending.TryRemove(requestId, out var pending))
                {
                    var result = root.TryGetProperty("result", out var resProp) ? resProp.Clone() : default;
                    pending.Completion.TrySetResult(new BrainResponse(requestId, true, result));
                }
                return;
            }

            if (kind == "error")
            {
                if (_pending.TryRemove(requestId, out var pending))
                {
                    string code = "internal_error";
                    string message = "Brain returned an error";
                    bool retryable = false;

                    if (root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.Object)
                    {
                        if (errProp.TryGetProperty("code", out var cProp) && cProp.ValueKind == JsonValueKind.String)
                        {
                            code = cProp.GetString() ?? code;
                        }
                        if (errProp.TryGetProperty("message", out var mProp) && mProp.ValueKind == JsonValueKind.String)
                        {
                            message = mProp.GetString() ?? message;
                        }
                        if (errProp.TryGetProperty("retryable", out var rProp) && (rProp.ValueKind == JsonValueKind.True || rProp.ValueKind == JsonValueKind.False))
                        {
                            retryable = rProp.GetBoolean();
                        }
                    }

                    pending.Completion.TrySetException(new BrainRpcException(code, message, retryable));
                }
            }
        }
    }

    private void FailAllPending(Exception ex)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var pending))
            {
                pending.Completion.TrySetException(ex);
            }
        }
    }

    public async Task<BrainResponse> CallAsync(
        string method,
        object? parameters = null,
        int? timeoutMs = null,
        Action<BrainEvent>? onEvent = null,
        Action<string>? onRequestIdAssigned = null,
        bool isStreaming = false,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var stream = _stream;
        if (stream is null || !stream.IsConnected)
        {
            throw new IOException("Brain IPC client is not connected.");
        }

        var requestId = Guid.NewGuid().ToString("N");
        int effectiveTimeout = timeoutMs ?? (isStreaming ? DefaultStreamIdleTimeoutMs : DefaultRequestTimeoutMs);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(effectiveTimeout);

        var pending = new PendingRequest
        {
            OnEvent = onEvent,
            IdleTimerCts = isStreaming ? timeoutCts : null,
            IdleTimeoutMs = isStreaming ? effectiveTimeout : 0,
        };

        if (!_pending.TryAdd(requestId, pending))
        {
            throw new InvalidOperationException("Duplicate generated request_id.");
        }

        onRequestIdAssigned?.Invoke(requestId);

        try
        {
            var payloadObj = new Dictionary<string, object?>
            {
                ["v"] = ProtocolVersion,
                ["request_id"] = requestId,
                ["method"] = method,
            };
            if (parameters is not null)
            {
                payloadObj["params"] = parameters;
            }
            if (!isStreaming && effectiveTimeout is >= 50 and <= 300_000)
            {
                payloadObj["timeout_ms"] = effectiveTimeout;
            }

            byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(payloadObj);
            if (serialized.Length + 1 > MaxLineBytes)
            {
                throw new InvalidOperationException($"Serialized frame exceeds {MaxLineBytes} bytes.");
            }

            byte[] framed = new byte[serialized.Length + 1];
            Buffer.BlockCopy(serialized, 0, framed, 0, serialized.Length);
            framed[serialized.Length] = (byte)'\n';

            await _writeLock.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            try
            {
                await stream.WriteAsync(framed, timeoutCts.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }

            using var reg = timeoutCts.Token.Register(() =>
            {
                if (_pending.TryRemove(requestId, out var p))
                {
                    if (ct.IsCancellationRequested)
                    {
                        p.Completion.TrySetCanceled(ct);
                    }
                    else
                    {
                        p.Completion.TrySetException(
                            new TimeoutException($"Brain RPC '{method}' timed out after {effectiveTimeout} ms."));
                    }
                }
            });

            return await pending.Completion.Task.ConfigureAwait(false);
        }
        catch
        {
            _pending.TryRemove(requestId, out _);
            throw;
        }
    }

    public Task<BrainResponse> PingAsync(int timeoutMs = 2000, CancellationToken ct = default) =>
        CallAsync("ping", timeoutMs: timeoutMs, ct: ct);

    public Task<BrainResponse> ShutdownAsync(int timeoutMs = DefaultShutdownGraceMs, CancellationToken ct = default) =>
        CallAsync("shutdown", timeoutMs: timeoutMs, ct: ct);

    public Task<BrainResponse> SendChatAsync(
        string text,
        string? sessionId = null,
        string source = "cyberdeck",
        IReadOnlyList<ChatAttachment>? attachments = null,
        Action<BrainEvent>? onEvent = null,
        Action<string>? onRequestIdAssigned = null,
        int streamIdleTimeoutMs = DefaultStreamIdleTimeoutMs,
        CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?>
        {
            ["text"] = text,
            ["source"] = source,
        };
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            p["session_id"] = sessionId;
        }
        if (attachments is { Count: > 0 })
        {
            p["attachments"] = attachments.Select(a =>
            {
                var d = new Dictionary<string, object?> { ["path"] = a.Path };
                if (!string.IsNullOrWhiteSpace(a.Kind))
                {
                    d["kind"] = a.Kind;
                }
                return d;
            }).ToArray();
        }
        return CallAsync(
            "chat.send",
            p,
            timeoutMs: streamIdleTimeoutMs,
            onEvent: onEvent,
            onRequestIdAssigned: onRequestIdAssigned,
            isStreaming: true,
            ct: ct);
    }

    public Task<BrainResponse> CancelChatAsync(string targetRequestId, CancellationToken ct = default) =>
        CallAsync("chat.cancel", new { target_request_id = targetRequestId }, timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> RespondApprovalAsync(
        string approvalId,
        bool approved,
        bool rememberForSession = false,
        CancellationToken ct = default) =>
        CallAsync(
            "approval.respond",
            new { approval_id = approvalId, approved, remember_for_session = rememberForSession },
            timeoutMs: 5000,
            ct: ct);

    public Task<BrainResponse> ListSessionsAsync(int limit = 30, string? query = null, CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["limit"] = limit };
        if (!string.IsNullOrEmpty(query))
        {
            p["query"] = query;
        }
        return CallAsync("session.list", p, ct: ct);
    }

    public Task<BrainResponse> CreateSessionAsync(string? title = null, CancellationToken ct = default) =>
        CallAsync("session.create", title is null ? null : new { title }, ct: ct);

    public Task<BrainResponse> LoadSessionAsync(string sessionId, CancellationToken ct = default) =>
        CallAsync("session.load", new { session_id = sessionId }, ct: ct);

    public Task<BrainResponse> DeleteSessionAsync(string sessionId, CancellationToken ct = default) =>
        CallAsync("session.delete", new { session_id = sessionId }, ct: ct);

    public Task<BrainResponse> RenameSessionAsync(string sessionId, string title, CancellationToken ct = default) =>
        CallAsync("session.rename", new { session_id = sessionId, title }, ct: ct);

    public Task<BrainResponse> DeleteTurnAsync(string sessionId, string turnId, CancellationToken ct = default) =>
        CallAsync("session.delete_turn", new { session_id = sessionId, turn_id = turnId }, ct: ct);

    public Task<BrainResponse> RewindSessionAsync(string sessionId, string turnId, bool inclusive = true, CancellationToken ct = default) =>
        CallAsync("session.rewind", new { session_id = sessionId, turn_id = turnId, inclusive }, ct: ct);

    public Task<BrainResponse> GetConfigAsync(CancellationToken ct = default) =>
        CallAsync("config.get", ct: ct);

    public Task<BrainResponse> UpdateConfigAsync(Dictionary<string, object?> patch, CancellationToken ct = default) =>
        CallAsync("config.update", new { patch }, ct: ct);

    public Task<BrainResponse> SetSecretAsync(string key, string value, CancellationToken ct = default) =>
        CallAsync("secrets.set", new { key, value }, ct: ct);

    public Task<BrainResponse> RunCommandAsync(string command, string? sessionId = null, CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["command"] = command };
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            p["session_id"] = sessionId;
        }
        return CallAsync("command.run", p, ct: ct);
    }

    public Task<BrainResponse> RunDoctorAsync(CancellationToken ct = default) =>
        CallAsync("diagnostics.doctor", ct: ct);

    public Task<BrainResponse> RunBugReportAsync(CancellationToken ct = default) =>
        CallAsync("diagnostics.bugreport", ct: ct);

    public Task<BrainResponse> ProbeOnboardingAsync(CancellationToken ct = default) =>
        CallAsync("onboarding.probe", timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> VerifyOnboardingAsync(
        string provider,
        string? baseUrl = null,
        string? model = null,
        string? apiKey = null,
        CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["provider"] = provider };
        if (!string.IsNullOrWhiteSpace(baseUrl)) p["base_url"] = baseUrl.Trim();
        if (!string.IsNullOrWhiteSpace(model)) p["model"] = model.Trim();
        if (!string.IsNullOrWhiteSpace(apiKey)) p["api_key"] = apiKey.Trim();
        return CallAsync("onboarding.verify", p, timeoutMs: 12_000, ct: ct);
    }

    public Task<BrainResponse> GetCapabilitiesSnapshotAsync(CancellationToken ct = default) =>
        CallAsync("capabilities.snapshot", timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> GetOrganizerSnapshotAsync(bool includeDone = false, CancellationToken ct = default) =>
        CallAsync("organizer.snapshot", new { include_done = includeDone }, timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> MutateOrganizerAsync(Dictionary<string, object?> payload, CancellationToken ct = default) =>
        CallAsync("organizer.mutate", payload, timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> StartVoiceAsync(
        string mode = "ptt",
        Action<BrainEvent>? onEvent = null,
        Action<string>? onRequestIdAssigned = null,
        CancellationToken ct = default) =>
        CallAsync(
            "voice.start",
            new { mode },
            timeoutMs: 30_000,
            onEvent: onEvent,
            onRequestIdAssigned: onRequestIdAssigned,
            isStreaming: true,
            ct: ct);

    public Task<BrainResponse> StopVoiceAsync(CancellationToken ct = default) =>
        CallAsync("voice.stop", timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> ToggleWakeWordAsync(bool enabled, CancellationToken ct = default) =>
        CallAsync("voice.wake_toggle", new { enabled }, timeoutMs: 5000, ct: ct);

    public Task<BrainResponse> DownloadVoiceModelAsync(
        string? modelId = null,
        Action<BrainEvent>? onEvent = null,
        CancellationToken ct = default)
    {
        object? p = string.IsNullOrWhiteSpace(modelId) ? null : new { model_id = modelId.Trim() };
        return CallAsync(
            "voice.model_download",
            p,
            timeoutMs: 300_000,
            onEvent: onEvent,
            isStreaming: true,
            ct: ct);
    }

    public Task<BrainResponse> GetMemorySnapshotAsync(CancellationToken ct = default) =>
        CallAsync("memory.snapshot", ct: ct);

    public Task<BrainResponse> UpsertMemoryAsync(
        string fact,
        string? category = null,
        int? importance = null,
        string? key = null,
        CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["fact"] = fact };
        if (!string.IsNullOrWhiteSpace(category)) p["category"] = category;
        if (importance is { } imp) p["importance"] = Math.Clamp(imp, 1, 5);
        if (!string.IsNullOrWhiteSpace(key)) p["key"] = key;
        return CallAsync("memory.upsert", p, ct: ct);
    }

    public Task<BrainResponse> DeleteMemoryAsync(string key, CancellationToken ct = default) =>
        CallAsync("memory.delete", new { key }, ct: ct);

    public Task<BrainResponse> DecidePendingMemoryAsync(string candidateId, bool approve, CancellationToken ct = default) =>
        CallAsync("memory.pending_decide", new { candidate_id = candidateId, approve }, ct: ct);

    public Task<BrainResponse> ResetCompanionAsync(string scope, CancellationToken ct = default) =>
        CallAsync("companion.reset", new { scope }, ct: ct);

    public Task<BrainResponse> ExportProfileBackupAsync(
        string? outputPath = null,
        bool includeSecrets = false,
        CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["include_secrets"] = includeSecrets };
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            p["output_path"] = outputPath;
        }
        return CallAsync("profile.export", p, timeoutMs: 30000, ct: ct);
    }

    public Task<BrainResponse> ImportProfileBackupAsync(
        string archivePath,
        bool restoreSecrets = false,
        CancellationToken ct = default) =>
        CallAsync("profile.import", new { archive_path = archivePath, restore_secrets = restoreSecrets }, timeoutMs: 30000, ct: ct);

    public Task<BrainResponse> SendCompanionEventAsync(
        string eventType,
        string? interaction = null,
        double? intensity = null,
        string? avatarState = null,
        bool? perched = null,
        bool? musicPlaying = null,
        string? musicTitle = null,
        CancellationToken ct = default)
    {
        var p = new Dictionary<string, object?> { ["event_type"] = eventType };
        if (!string.IsNullOrWhiteSpace(interaction)) p["interaction"] = interaction;
        if (intensity is { } iv && double.IsFinite(iv) && iv >= 0.0) p["intensity"] = iv;
        if (!string.IsNullOrWhiteSpace(avatarState)) p["avatar_state"] = avatarState;
        if (perched is { } pv) p["perched"] = pv;
        if (musicPlaying is { } mp) p["music_playing"] = mp;
        if (!string.IsNullOrWhiteSpace(musicTitle))
        {
            p["music_title"] = musicTitle.Length > 200 ? musicTitle[..200] : musicTitle;
        }
        return CallAsync("companion.event", p, timeoutMs: 5000, ct: ct);
    }

    private async Task DisconnectInternalAsync(string? reason)
    {
        var cts = _readerCts;
        _readerCts = null;
        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
            cts.Dispose();
        }

        var stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }

        var task = _readerTask;
        _readerTask = null;
        if (task is not null)
        {
            try
            {
                await task.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        FailAllPending(new IOException($"Brain IPC client closed ({reason ?? "dispose"})."));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        await DisconnectInternalAsync(null).ConfigureAwait(false);
        _writeLock.Dispose();
        _connectLock.Dispose();
    }
}
