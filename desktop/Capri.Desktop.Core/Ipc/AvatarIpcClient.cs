using System.IO.Pipes;
using System.Text.Json;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Ipc;

/// <summary>
/// Client for Rust Win32 Native Avatar Runtime (`\\.\pipe\capri-avatar-&lt;user&gt;`).
/// Uses short-lived outbound pipe writes matching Rust `win32_ipc.rs` accept-drain loop.
/// </summary>
public sealed class AvatarIpcClient
{
    public const int ProtocolVersion = 1;
    public const int MaxLineBytes = 65_536;
    public const int DefaultConnectTimeoutMs = 150;

    private readonly string _pipeName;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public string PipeName => _pipeName;

    public AvatarIpcClient(string? pipeName = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? Win32PipeNames.DefaultAvatarPipeName() : pipeName.Trim();
    }

    public async Task<bool> SendRawObjectAsync(
        object payload,
        int connectTimeoutMs = DefaultConnectTimeoutMs,
        CancellationToken ct = default)
    {
        byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(payload);
        if (serialized.Length + 1 > MaxLineBytes)
        {
            return false;
        }

        byte[] framed = new byte[serialized.Length + 1];
        Buffer.BlockCopy(serialized, 0, framed, 0, serialized.Length);
        framed[serialized.Length] = (byte)'\n';

        var shortName = Win32PipeNames.NormalizeShortPipeName(_pipeName);
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var pipe = new NamedPipeClientStream(".", shortName, PipeDirection.Out, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(connectTimeoutMs, ct).ConfigureAwait(false);
            await pipe.WriteAsync(framed, ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public Task<bool> SendControlAsync(string command, int timeoutMs = DefaultConnectTimeoutMs, CancellationToken ct = default) =>
        SendRawObjectAsync(new { v = ProtocolVersion, type = "control", command }, timeoutMs, ct);

    public Task<bool> SendStateAsync(
        string state,
        string? text = null,
        string? pose = null,
        string? mood = null,
        int[]? mouthEnvelope = null,
        CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = ProtocolVersion,
            ["state"] = state,
        };
        if (text is not null) payload["text"] = text;
        if (pose is not null) payload["pose"] = pose;
        if (mood is not null) payload["mood"] = mood;
        if (mouthEnvelope is not null) payload["mouth_envelope"] = mouthEnvelope;
        return SendRawObjectAsync(payload, ct: ct);
    }

    public Task<bool> SendConfigSyncAsync(
        string? avatarLayer = null,
        string? uiLanguage = null,
        string? companionMode = null,
        bool? physicsEnabled = null,
        bool? gameModeEnabled = null,
        bool? reducedMotion = null,
        bool? autoAvatarPoses = null,
        bool? autonomousLifeEnabled = null,
        int? avatarSize = null,
        string? avatarSkin = null,
        CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = ProtocolVersion,
            ["type"] = "config_sync",
        };
        if (avatarLayer is not null) payload["avatar_layer"] = avatarLayer;
        if (uiLanguage is not null) payload["ui_language"] = uiLanguage;
        if (companionMode is not null) payload["companion_mode"] = companionMode;
        if (physicsEnabled is not null) payload["physics_enabled"] = physicsEnabled;
        if (gameModeEnabled is not null) payload["game_mode_enabled"] = gameModeEnabled;
        if (reducedMotion is not null) payload["reduced_motion"] = reducedMotion;
        if (autoAvatarPoses is not null) payload["auto_avatar_poses"] = autoAvatarPoses;
        if (autonomousLifeEnabled is not null) payload["autonomous_life_enabled"] = autonomousLifeEnabled;
        if (avatarSize is not null) payload["avatar_size"] = avatarSize;
        if (avatarSkin is not null) payload["avatar_skin"] = string.IsNullOrWhiteSpace(avatarSkin) ? "default" : avatarSkin.Trim();
        return SendRawObjectAsync(payload, ct: ct);
    }

    public Task<bool> SendPowerSaverAsync(bool? active = null, bool? overrideValue = null, string? reason = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = ProtocolVersion,
            ["type"] = "power_saver",
        };
        if (active is not null) payload["active"] = active;
        if (overrideValue is not null) payload["override"] = overrideValue;
        if (reason is not null) payload["reason"] = reason;
        return SendRawObjectAsync(payload, ct: ct);
    }

    public Task<bool> SendLocomotionAsync(
        string action,
        double? targetX = null,
        double? targetY = null,
        bool? enabled = null,
        CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = ProtocolVersion,
            ["type"] = "locomotion",
            ["action"] = action,
        };
        if (targetX is not null) payload["target_x"] = targetX;
        if (targetY is not null) payload["target_y"] = targetY;
        if (enabled is not null) payload["enabled"] = enabled;
        return SendRawObjectAsync(payload, ct: ct);
    }

    public Task<bool> SendFocusTimerAsync(string action, double? seconds = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = ProtocolVersion,
            ["type"] = "focus_timer",
            ["action"] = action,
        };
        if (seconds is not null) payload["seconds"] = seconds;
        return SendRawObjectAsync(payload, ct: ct);
    }
}
