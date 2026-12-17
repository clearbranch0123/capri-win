using System.IO.Pipes;
using System.Text.Json;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Ipc;

public readonly record struct DesktopCommandResult(bool Ok, string? Error = null);

public sealed record DesktopCommand(
    int Version,
    string Cmd,
    string? AvatarLayer = null,
    double? Seconds = null,
    string? Mode = null,
    bool? Override = null);

/// <summary>
/// Fail-closed Win32 Named Pipe server for `\\.\pipe\capri-cyberdeck-&lt;user&gt;`
/// implementing contracts/schemas/desktop_ipc.v1.schema.json plus legacy unversioned commands
/// from Rust avatar during v0.2 -> v0.3 transition.
/// </summary>
public sealed class DesktopIpcServer : IAsyncDisposable
{
    public const int MaxLineBytes = 65_536;

    private static readonly HashSet<string> AllowedCommands = new(StringComparer.Ordinal)
    {
        "toggle",
        "show",
        "hide",
        "ask",
        "relic",
        "open_dashboard",
        "voice_toggle",
        "voice_stop",
        "look_region",
        "set_avatar_layer",
        "focus_gate",
        "set_mode",
        "set_game_mode",
        "quit",
        "ping",
    };

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "v",
        "cmd",
        "avatar_layer",
        "seconds",
        "mode",
        "override",
    };

    private static readonly HashSet<string> AllowedLayers = new(StringComparer.Ordinal)
    {
        "topmost",
        "normal",
        "desktop",
    };

    private static readonly HashSet<string> AllowedModes = new(StringComparer.Ordinal)
    {
        "normal",
        "focus",
        "quiet",
        "playful",
    };

    private readonly string _pipeName;
    private readonly string? _sddlOverride;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private bool _disposed;

    public string PipeName => _pipeName;

    public event Func<DesktopCommand, Task<DesktopCommandResult>>? CommandReceived;

    public DesktopIpcServer(string? pipeName = null, string? sddlOverride = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? Win32PipeNames.DefaultDesktopPipeName() : pipeName.Trim();
        _sddlOverride = sddlOverride;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_acceptTask is not null)
        {
            return;
        }

        // Fail-closed preflight: verify SDDL & pipe creation synchronously on Start so invalid ACL fails fast.
        using var testPipe = Win32PipeSecurity.CreateFailClosedServerPipe(
            _pipeName,
            maxInstances: 8,
            outBufferSize: MaxLineBytes,
            inBufferSize: MaxLineBytes,
            sddlOverride: _sddlOverride);
        testPipe.Dispose();

        _cts = new CancellationTokenSource();
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = Win32PipeSecurity.CreateFailClosedServerPipe(
                    _pipeName,
                    maxInstances: 8,
                    outBufferSize: MaxLineBytes,
                    inBufferSize: MaxLineBytes,
                    sddlOverride: _sddlOverride);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var connectedPipe = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(connectedPipe, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch (Exception)
            {
                server?.Dispose();
                try
                {
                    await Task.Delay(50, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        try
        {
            await using (pipe.ConfigureAwait(false))
            {
                var reader = new NdjsonLineReader();
                var lineRes = await reader.ReadLineBytesAsync(pipe, MaxLineBytes, ct).ConfigureAwait(false);
                if (lineRes.Status == NdjsonReadStatus.EndOfStream)
                {
                    return;
                }
                if (lineRes.Status == NdjsonReadStatus.Oversized || lineRes.LineBytes is null)
                {
                    await WriteReplyAsync(pipe, false, null, $"Frame exceeds {MaxLineBytes} byte limit.", ct).ConfigureAwait(false);
                    return;
                }

                if (!TryValidateCommand(lineRes.LineBytes, out var parsed, out var validationError))
                {
                    await WriteReplyAsync(pipe, false, null, validationError ?? "Invalid command frame.", ct).ConfigureAwait(false);
                    return;
                }

                var result = new DesktopCommandResult(true);
                if (CommandReceived is not null)
                {
                    result = await CommandReceived.Invoke(parsed!).ConfigureAwait(false);
                }
                await WriteReplyAsync(
                    pipe,
                    result.Ok,
                    parsed!.Cmd,
                    result.Ok ? null : (result.Error ?? "Command rejected by host."),
                    ct).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
        }
    }

    public static bool TryValidateCommand(byte[] lineBytes, out DesktopCommand? command, out string? error)
    {
        command = null;
        error = null;

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(lineBytes);
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Desktop command frame must be a JSON object.";
                return false;
            }

            foreach (var prop in root.EnumerateObject())
            {
                if (!AllowedFields.Contains(prop.Name))
                {
                    error = $"Unexpected property '{prop.Name}'.";
                    return false;
                }
            }

            int version = 1;
            if (root.TryGetProperty("v", out var vProp))
            {
                if (vProp.ValueKind != JsonValueKind.Number || !vProp.TryGetInt32(out version) || version != 1)
                {
                    error = "Unsupported protocol version 'v' (must be 1).";
                    return false;
                }
            }

            if (!root.TryGetProperty("cmd", out var cmdProp) || cmdProp.ValueKind != JsonValueKind.String)
            {
                error = "Missing or non-string 'cmd'.";
                return false;
            }

            var cmd = cmdProp.GetString() ?? string.Empty;
            if (!AllowedCommands.Contains(cmd))
            {
                error = $"Unknown desktop command '{cmd}'.";
                return false;
            }

            string? avatarLayer = null;
            if (root.TryGetProperty("avatar_layer", out var layerProp))
            {
                if (layerProp.ValueKind != JsonValueKind.String || !AllowedLayers.Contains(layerProp.GetString() ?? string.Empty))
                {
                    error = "Invalid 'avatar_layer'.";
                    return false;
                }
                avatarLayer = layerProp.GetString();
            }

            double? seconds = null;
            if (root.TryGetProperty("seconds", out var secProp))
            {
                if (secProp.ValueKind != JsonValueKind.Number || !secProp.TryGetDouble(out var secVal) || secVal < 0.0 || double.IsNaN(secVal) || double.IsInfinity(secVal))
                {
                    error = "Invalid 'seconds' (must be >= 0).";
                    return false;
                }
                seconds = secVal;
            }

            string? mode = null;
            if (root.TryGetProperty("mode", out var modeProp))
            {
                if (modeProp.ValueKind != JsonValueKind.String || !AllowedModes.Contains(modeProp.GetString() ?? string.Empty))
                {
                    error = "Invalid 'mode'.";
                    return false;
                }
                mode = modeProp.GetString();
            }

            bool hasOverride = root.TryGetProperty("override", out var ovProp);
            bool? overrideVal = null;
            if (hasOverride)
            {
                if (ovProp.ValueKind == JsonValueKind.True)
                {
                    overrideVal = true;
                }
                else if (ovProp.ValueKind == JsonValueKind.False)
                {
                    overrideVal = false;
                }
                else if (ovProp.ValueKind == JsonValueKind.Null)
                {
                    overrideVal = null;
                }
                else
                {
                    error = "Invalid 'override' (must be boolean or null).";
                    return false;
                }
            }

            if (cmd == "set_avatar_layer" && avatarLayer is null)
            {
                error = "'set_avatar_layer' requires 'avatar_layer'.";
                return false;
            }
            if (cmd == "set_mode" && mode is null)
            {
                error = "'set_mode' requires 'mode'.";
                return false;
            }
            if (cmd == "focus_gate" && seconds is null)
            {
                error = "'focus_gate' requires 'seconds'.";
                return false;
            }
            if (cmd == "set_game_mode" && !hasOverride)
            {
                error = "'set_game_mode' requires 'override'.";
                return false;
            }

            command = new DesktopCommand(version, cmd, avatarLayer, seconds, mode, overrideVal);
            return true;
        }
    }

    private static async Task WriteReplyAsync(
        NamedPipeServerStream pipe,
        bool ok,
        string? cmd,
        string? error,
        CancellationToken ct)
    {
        object reply = ok
            ? new { v = 1, ok = true, cmd = cmd ?? string.Empty }
            : new { v = 1, ok = false, error = error ?? "error" };

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(reply);
        byte[] framed = new byte[json.Length + 1];
        Buffer.BlockCopy(json, 0, framed, 0, json.Length);
        framed[json.Length] = (byte)'\n';

        await pipe.WriteAsync(framed, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_cts is not null)
        {
            try
            {
                await _cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
            _cts.Dispose();
            _cts = null;
        }

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch
            {
            }
            _acceptTask = null;
        }
    }
}
