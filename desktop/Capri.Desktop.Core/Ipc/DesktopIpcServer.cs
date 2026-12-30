using System.IO.Pipes;
using System.Text.Json;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Ipc;

public readonly record struct DesktopCommandResult(bool Ok, string? Error = null);

public sealed record AvatarBoundsSnapshot(
    double X,
    double Y,
    double Width,
    double Height,
    double WorkLeft,
    double WorkTop,
    double WorkWidth,
    double WorkHeight,
    string? AvatarState = null,
    bool Perched = false,
    double? DpiScale = null);

public sealed record AvatarInteractionEvent(
    string Interaction,
    double? Intensity = null);

public sealed record AvatarMenuSnapshot(
    double X,
    double Y,
    double WorkLeft,
    double WorkTop,
    double WorkWidth,
    double WorkHeight,
    double DpiScale,
    bool Pinned,
    bool PhysicsEnabled,
    bool AutonomousLife,
    bool GameMode,
    bool Peeking,
    string Pose,
    string AvatarLayer);

public sealed record DesktopCommand(
    int Version,
    string Cmd,
    string? AvatarLayer = null,
    double? Seconds = null,
    string? Mode = null,
    bool? Override = null,
    AvatarBoundsSnapshot? Bounds = null,
    AvatarInteractionEvent? Interaction = null,
    AvatarMenuSnapshot? AvatarMenu = null,
    IReadOnlyList<string>? Files = null);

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
        "open_settings",
        "voice_toggle",
        "voice_stop",
        "look_region",
        "set_avatar_layer",
        "focus_gate",
        "set_mode",
        "set_game_mode",
        "open_avatar_menu",
        "avatar_bounds",
        "avatar_interaction",
        "avatar_drop_files",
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
        "x",
        "y",
        "width",
        "height",
        "work_left",
        "work_top",
        "work_width",
        "work_height",
        "avatar_state",
        "perched",
        "interaction",
        "intensity",
        "dpi_scale",
        "pinned",
        "physics_enabled",
        "autonomous_life",
        "game_mode",
        "peeking",
        "pose",
        "files",
    };

    private static readonly HashSet<string> AllowedAvatarStates = new(StringComparer.Ordinal)
    {
        "idle",
        "grabbed",
        "falling",
        "landing",
        "wall_splat",
        "gliding",
        "teleporting",
        "peeking",
    };

    private static readonly HashSet<string> AllowedInteractions = new(StringComparer.Ordinal)
    {
        "tap",
        "grab",
        "throw",
        "wall_hit",
        "land",
        "teleport",
        "peek_in",
        "peek_out",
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

    private static readonly HashSet<string> AllowedPoses = new(StringComparer.Ordinal)
    {
        "normal",
        "perch",
        "perch_music",
        "dance",
        "sleep",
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

            if (!TryReadFiniteDouble(root, "x", positiveOnly: false, nonNegativeOnly: false, out double? bx, out error)
                || !TryReadFiniteDouble(root, "y", positiveOnly: false, nonNegativeOnly: false, out double? by, out error)
                || !TryReadFiniteDouble(root, "width", positiveOnly: true, nonNegativeOnly: false, out double? bw, out error)
                || !TryReadFiniteDouble(root, "height", positiveOnly: true, nonNegativeOnly: false, out double? bh, out error)
                || !TryReadFiniteDouble(root, "work_left", positiveOnly: false, nonNegativeOnly: false, out double? wl, out error)
                || !TryReadFiniteDouble(root, "work_top", positiveOnly: false, nonNegativeOnly: false, out double? wt, out error)
                || !TryReadFiniteDouble(root, "work_width", positiveOnly: true, nonNegativeOnly: false, out double? ww, out error)
                || !TryReadFiniteDouble(root, "work_height", positiveOnly: true, nonNegativeOnly: false, out double? wh, out error)
                || !TryReadFiniteDouble(root, "intensity", positiveOnly: false, nonNegativeOnly: true, out double? intensity, out error)
                || !TryReadFiniteDouble(root, "dpi_scale", positiveOnly: true, nonNegativeOnly: false, out double? dpiScale, out error))
            {
                return false;
            }
            if (dpiScale is < 0.5 or > 5.0)
            {
                error = "Invalid 'dpi_scale' (must be between 0.5 and 5.0).";
                return false;
            }

            string? avatarState = null;
            if (root.TryGetProperty("avatar_state", out var stateProp))
            {
                if (stateProp.ValueKind != JsonValueKind.String || !AllowedAvatarStates.Contains(stateProp.GetString() ?? string.Empty))
                {
                    error = "Invalid 'avatar_state'.";
                    return false;
                }
                avatarState = stateProp.GetString();
            }

            if (!TryReadOptionalBool(root, "perched", false, out bool perched, out error)
                || !TryReadOptionalBool(root, "pinned", false, out bool pinned, out error)
                || !TryReadOptionalBool(root, "physics_enabled", true, out bool physicsEnabled, out error)
                || !TryReadOptionalBool(root, "autonomous_life", true, out bool autonomousLife, out error)
                || !TryReadOptionalBool(root, "game_mode", false, out bool gameMode, out error)
                || !TryReadOptionalBool(root, "peeking", false, out bool peeking, out error))
            {
                return false;
            }

            string pose = "normal";
            if (root.TryGetProperty("pose", out var poseProp))
            {
                if (poseProp.ValueKind != JsonValueKind.String || !AllowedPoses.Contains(poseProp.GetString() ?? string.Empty))
                {
                    error = "Invalid 'pose'.";
                    return false;
                }
                pose = poseProp.GetString()!;
            }

            string? interactionKind = null;
            if (root.TryGetProperty("interaction", out var interProp))
            {
                if (interProp.ValueKind != JsonValueKind.String || !AllowedInteractions.Contains(interProp.GetString() ?? string.Empty))
                {
                    error = "Invalid 'interaction'.";
                    return false;
                }
                interactionKind = interProp.GetString();
            }

            AvatarBoundsSnapshot? bounds = null;
            if (cmd == "avatar_bounds")
            {
                if (bx is null || by is null || bw is null || bh is null || wl is null || wt is null || ww is null || wh is null)
                {
                    error = "'avatar_bounds' requires x, y, width, height, work_left, work_top, work_width, work_height.";
                    return false;
                }
                bounds = new AvatarBoundsSnapshot(bx.Value, by.Value, bw.Value, bh.Value, wl.Value, wt.Value, ww.Value, wh.Value, avatarState, perched, dpiScale);
            }

            AvatarInteractionEvent? interaction = null;
            if (cmd == "avatar_interaction")
            {
                if (interactionKind is null)
                {
                    error = "'avatar_interaction' requires 'interaction'.";
                    return false;
                }
                interaction = new AvatarInteractionEvent(interactionKind, intensity);
            }

            AvatarMenuSnapshot? avatarMenu = null;
            if (cmd == "open_avatar_menu")
            {
                if (bx is null || by is null)
                {
                    error = "'open_avatar_menu' requires x and y.";
                    return false;
                }
                avatarMenu = new AvatarMenuSnapshot(
                    bx.Value,
                    by.Value,
                    wl ?? 0.0,
                    wt ?? 0.0,
                    ww ?? 1920.0,
                    wh ?? 1080.0,
                    dpiScale ?? 1.0,
                    pinned,
                    physicsEnabled,
                    autonomousLife,
                    gameMode,
                    peeking,
                    pose,
                    avatarLayer ?? "topmost");
            }

            IReadOnlyList<string>? droppedFiles = null;
            if (root.TryGetProperty("files", out var filesProp))
            {
                if (filesProp.ValueKind != JsonValueKind.Array)
                {
                    error = "'files' must be a non-empty array of strings.";
                    return false;
                }
                var list = new List<string>();
                foreach (var item in filesProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        error = "Every entry in 'files' must be a string.";
                        return false;
                    }
                    var path = (item.GetString() ?? string.Empty).Trim();
                    bool isLocalDrivePath = path.Length >= 3
                        && char.IsAsciiLetter(path[0])
                        && path[1] == ':'
                        && (path[2] is '\\' or '/');
                    if (string.IsNullOrEmpty(path) || !isLocalDrivePath)
                    {
                        error = "Invalid or non-local path in 'files'.";
                        return false;
                    }
                    list.Add(path);
                    if (list.Count > 8)
                    {
                        error = "'files' exceeds maximum of 8 items.";
                        return false;
                    }
                }
                if (list.Count == 0)
                {
                    error = "'files' requires at least one file.";
                    return false;
                }
                droppedFiles = list;
            }
            if (cmd == "avatar_drop_files" && droppedFiles is null)
            {
                error = "'avatar_drop_files' requires a non-empty 'files' array.";
                return false;
            }

            command = new DesktopCommand(version, cmd, avatarLayer, seconds, mode, overrideVal, bounds, interaction, avatarMenu, droppedFiles);
            return true;
        }
    }

    private static bool TryReadOptionalBool(
        JsonElement root,
        string propertyName,
        bool defaultValue,
        out bool value,
        out string? error)
    {
        value = defaultValue;
        error = null;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            return true;
        }
        if (prop.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            error = $"Invalid '{propertyName}' (must be boolean).";
            return false;
        }
        value = prop.GetBoolean();
        return true;
    }

    private static bool TryReadFiniteDouble(
        JsonElement root,
        string propertyName,
        bool positiveOnly,
        bool nonNegativeOnly,
        out double? value,
        out string? error)
    {
        value = null;
        error = null;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            return true;
        }
        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetDouble(out var d) || double.IsNaN(d) || double.IsInfinity(d))
        {
            error = $"Invalid '{propertyName}' (must be a finite number).";
            return false;
        }
        if (positiveOnly && d <= 0.0)
        {
            error = $"Invalid '{propertyName}' (must be > 0).";
            return false;
        }
        if (nonNegativeOnly && d < 0.0)
        {
            error = $"Invalid '{propertyName}' (must be >= 0).";
            return false;
        }
        value = d;
        return true;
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
