using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Native;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class DesktopIpcServerTests
{
    [Fact]
    public void FailClosedSecurity_Rejects_Invalid_Sddl()
    {
        var pipeName = $"capri-deck-bad-{Guid.NewGuid():N}";
        Assert.Throws<Win32Exception>(() =>
            Win32PipeSecurity.CreateFailClosedServerPipe(pipeName, sddlOverride: "INVALID_SDDL"));
    }

    [Fact]
    public async Task DesktopIpcServer_Validates_V1_Legacy_And_Invalid_Frames()
    {
        var pipeName = $"capri-deck-test-{Guid.NewGuid():N}";
        var received = new List<DesktopCommand>();

        await using var server = new DesktopIpcServer(pipeName);
        server.CommandReceived += cmd =>
        {
            received.Add(cmd);
            return Task.FromResult(new DesktopCommandResult(true));
        };
        server.Start();

        static async Task<JsonDocument> SendRawAsync(string pipe, byte[] raw)
        {
            using var client = new NamedPipeClientStream(".", Win32PipeNames.NormalizeShortPipeName(pipe), PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(1000);
            await client.WriteAsync(raw);
            await client.FlushAsync();

            var reader = new NdjsonLineReader();
            var reply = await reader.ReadLineBytesAsync(client, DesktopIpcServer.MaxLineBytes);
            Assert.Equal(NdjsonReadStatus.Line, reply.Status);
            return JsonDocument.Parse(reply.LineBytes!);
        }

        // Valid v1 commands + legacy unversioned command
        var validPayloads = new[]
        {
            "{\"v\":1,\"cmd\":\"ping\"}\n",
            "{\"v\":1,\"cmd\":\"ask\"}\n",
            "{\"v\":1,\"cmd\":\"look_region\"}\n",
            "{\"v\":1,\"cmd\":\"voice_toggle\"}\n",
            "{\"v\":1,\"cmd\":\"set_avatar_layer\",\"avatar_layer\":\"desktop\"}\n",
            "{\"v\":1,\"cmd\":\"focus_gate\",\"seconds\":15.5}\n",
            "{\"v\":1,\"cmd\":\"set_mode\",\"mode\":\"focus\"}\n",
            "{\"v\":1,\"cmd\":\"set_game_mode\",\"override\":null}\n",
            "{\"v\":1,\"cmd\":\"open_settings\"}\n",
            "{\"v\":1,\"cmd\":\"avatar_bounds\",\"x\":1420,\"y\":500,\"width\":300,\"height\":420,\"work_left\":0,\"work_top\":0,\"work_width\":1920,\"work_height\":1032,\"avatar_state\":\"idle\",\"perched\":true,\"dpi_scale\":1.5}\n",
            "{\"v\":1,\"cmd\":\"avatar_interaction\",\"interaction\":\"tap\",\"intensity\":1.0}\n",
            "{\"v\":1,\"cmd\":\"open_avatar_menu\",\"x\":500,\"y\":400,\"work_left\":0,\"work_top\":0,\"work_width\":1920,\"work_height\":1032,\"dpi_scale\":1.25,\"pinned\":true,\"physics_enabled\":true,\"autonomous_life\":true,\"game_mode\":false,\"peeking\":false,\"pose\":\"dance\",\"avatar_layer\":\"topmost\"}\n",
            "{\"cmd\":\"show\"}\n",
        };
        foreach (var p in validPayloads)
        {
            using var doc = await SendRawAsync(pipeName, Encoding.UTF8.GetBytes(p));
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), p);
        }
        Assert.Equal(validPayloads.Length, received.Count);
        Assert.Equal("desktop", received[4].AvatarLayer);
        Assert.Equal(15.5, received[5].Seconds);
        Assert.Equal("focus", received[6].Mode);
        Assert.NotNull(received[9].Bounds);
        Assert.True(received[9].Bounds!.Perched);
        Assert.Equal(1.5, received[9].Bounds!.DpiScale);
        Assert.Equal("tap", received[10].Interaction?.Interaction);
        Assert.NotNull(received[11].AvatarMenu);
        Assert.True(received[11].AvatarMenu!.Pinned);
        Assert.Equal("dance", received[11].AvatarMenu!.Pose);
        Assert.Equal(1.25, received[11].AvatarMenu!.DpiScale);

        // Invalid frames rejected safely without crashing server
        var invalidPayloads = new[]
        {
            "{\"v\":2,\"cmd\":\"ping\"}\n",
            "{\"v\":1,\"cmd\":\"unknown_cmd\"}\n",
            "{\"v\":1,\"cmd\":\"set_avatar_layer\"}\n",
            "{\"v\":1,\"cmd\":\"avatar_bounds\",\"x\":100}\n",
            "{\"v\":1,\"cmd\":\"open_avatar_menu\",\"x\":100}\n",
            "{\"v\":1,\"cmd\":\"open_avatar_menu\",\"x\":100,\"y\":200,\"pose\":\"bad_pose\"}\n",
            "{\"v\":1,\"cmd\":\"avatar_bounds\",\"x\":0,\"y\":0,\"width\":300,\"height\":420,\"work_left\":0,\"work_top\":0,\"work_width\":1920,\"work_height\":1032,\"dpi_scale\":0.1}\n",
            "{\"v\":1,\"cmd\":\"avatar_interaction\",\"interaction\":\"bad_event\"}\n",
            "{\"v\":1,\"cmd\":\"ping\",\"extra\":123}\n",
            "{not-json\n",
        };
        foreach (var p in invalidPayloads)
        {
            using var doc = await SendRawAsync(pipeName, Encoding.UTF8.GetBytes(p));
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean(), p);
        }

        // Oversized (> 64 KiB) line rejected cleanly
        var oversized = Encoding.UTF8.GetBytes("{\"v\":1,\"cmd\":\"" + new string('a', DesktopIpcServer.MaxLineBytes + 64) + "\"}\n");
        using (var overDoc = await SendRawAsync(pipeName, oversized))
        {
            Assert.False(overDoc.RootElement.GetProperty("ok").GetBoolean());
        }

        // Server still healthy after malformed & oversized inputs
        using var pingAfter = await SendRawAsync(pipeName, Encoding.UTF8.GetBytes("{\"v\":1,\"cmd\":\"ping\"}\n"));
        Assert.True(pingAfter.RootElement.GetProperty("ok").GetBoolean());
    }

    private sealed class StubHostActions : IDesktopHostActions
    {
        public int ShowCount { get; private set; }
        public int HideCount { get; private set; }
        public int ToggleCount { get; private set; }
        public int AskCount { get; private set; }
        public int QuitCount { get; private set; }
        public int LookCount { get; private set; }
        public int VoiceCount { get; private set; }
        public int SettingsCount { get; private set; }
        public int MenuCount { get; private set; }
        public AvatarBoundsSnapshot? LastBounds { get; private set; }
        public AvatarInteractionEvent? LastInteraction { get; private set; }
        public AvatarMenuSnapshot? LastMenu { get; private set; }
        public IReadOnlyList<string>? LastDroppedFiles { get; private set; }

        public void ShowMainWindow() => ShowCount++;
        public void HideMainWindow() => HideCount++;
        public void ToggleMainWindow() => ToggleCount++;
        public void OpenQuickAsk() => AskCount++;
        public void RequestQuit() => QuitCount++;
        public void TriggerLookRegion() => LookCount++;
        public void ToggleVoice() => VoiceCount++;
        public void OpenSettings() => SettingsCount++;
        public void OpenAvatarMenu(AvatarMenuSnapshot menu)
        {
            MenuCount++;
            LastMenu = menu;
        }
        public void OnAvatarBounds(AvatarBoundsSnapshot bounds) => LastBounds = bounds;
        public void OnAvatarInteraction(AvatarInteractionEvent interaction) => LastInteraction = interaction;
        public void OnAvatarFilesDropped(IReadOnlyList<string> files) => LastDroppedFiles = files;
    }

    [Fact]
    public async Task AvatarDropFiles_ValidatesLocalPathsAndRejectsUncOrOversized()
    {
        var ok = DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"avatar_drop_files","files":["C:\\temp\\notes.pdf","C:\\temp\\shot.png"]}"""u8.ToArray(),
            out var cmd,
            out var err);
        Assert.True(ok, err);
        Assert.NotNull(cmd?.Files);
        Assert.Equal(2, cmd!.Files!.Count);

        var host = new StubHostActions();
        var router = new DesktopCommandRouter(host, avatarClient: null, brainClient: null);
        var res = await router.HandleAsync(cmd);
        Assert.True(res.Ok);
        Assert.Equal(2, host.LastDroppedFiles?.Count);

        // Reject remote UNC, forward-slash UNC, and NT device paths
        Assert.False(DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"avatar_drop_files","files":["\\\\evil\\share\\payload.exe"]}"""u8.ToArray(),
            out _,
            out _));
        Assert.False(DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"avatar_drop_files","files":["//evil/share/payload.exe"]}"""u8.ToArray(),
            out _,
            out _));
        Assert.False(DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"avatar_drop_files","files":["\\??\\UNC\\evil\\share\\payload.exe"]}"""u8.ToArray(),
            out _,
            out _));
        // Reject invalid 'files' even on unrelated commands
        Assert.False(DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"ping","files":123}"""u8.ToArray(),
            out _,
            out _));

        // Reject > 8 files
        Assert.False(DesktopIpcServer.TryValidateCommand(
            """{"v":1,"cmd":"avatar_drop_files","files":["C:\\a","C:\\b","C:\\c","C:\\d","C:\\e","C:\\f","C:\\g","C:\\h","C:\\i"]}"""u8.ToArray(),
            out _,
            out _));
    }

    [Fact]
    public async Task DesktopCommandRouter_Handles_Ui_And_Fails_Closed_When_Offline_Or_Unimplemented()
    {
        var host = new StubHostActions();
        var missingAvatar = new AvatarIpcClient($"capri-avatar-missing-{Guid.NewGuid():N}");
        await using var offlineBrain = new BrainIpcClient($"capri-brain-missing-{Guid.NewGuid():N}");
        var router = new DesktopCommandRouter(host, missingAvatar, offlineBrain);

        Assert.True((await router.HandleAsync(new DesktopCommand(1, "show"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "hide"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "toggle"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "ask"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "quit"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "look_region"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "voice_toggle"))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "open_settings"))).Ok);
        var boundsSnap = new AvatarBoundsSnapshot(100, 200, 300, 420, 0, 0, 1920, 1032, "idle", false);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "avatar_bounds", Bounds: boundsSnap))).Ok);
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "avatar_interaction", Interaction: new AvatarInteractionEvent("wall_hit", 0.75)))).Ok);
        Assert.Equal((1, 1, 1, 1, 1, 1, 1, 1), (host.ShowCount, host.HideCount, host.ToggleCount, host.AskCount, host.QuitCount, host.LookCount, host.VoiceCount, host.SettingsCount));
        Assert.Equal(boundsSnap, host.LastBounds);
        Assert.Equal("wall_hit", host.LastInteraction?.Interaction);

        var menuSnap = new AvatarMenuSnapshot(300, 200, 0, 0, 1920, 1032, 1.0, false, true, true, false, false, "normal", "topmost");
        Assert.True((await router.HandleAsync(new DesktopCommand(1, "open_avatar_menu", AvatarMenu: menuSnap))).Ok);
        Assert.Equal(1, host.MenuCount);
        Assert.False((await router.HandleAsync(new DesktopCommand(1, "open_avatar_menu"))).Ok);

        var modeRes = await router.HandleAsync(new DesktopCommand(1, "set_mode", Mode: "focus"));
        Assert.False(modeRes.Ok);
        Assert.Equal("avatar_unavailable", modeRes.Error);

        var focusRes = await router.HandleAsync(new DesktopCommand(1, "focus_gate", Seconds: 30));
        Assert.False(focusRes.Ok);
        Assert.Equal("avatar_unavailable", focusRes.Error);

        var gameRes = await router.HandleAsync(new DesktopCommand(1, "set_game_mode", Override: true));
        Assert.False(gameRes.Ok);
        Assert.Equal("avatar_unavailable", gameRes.Error);

        var voiceStopRes = await router.HandleAsync(new DesktopCommand(1, "voice_stop"));
        Assert.False(voiceStopRes.Ok);
        Assert.Equal("brain_unavailable", voiceStopRes.Error);

        var unknownRes = await router.HandleAsync(new DesktopCommand(1, "unhandled_future_cmd"));
        Assert.False(unknownRes.Ok);
        Assert.Contains("not_implemented", unknownRes.Error);
    }
}
