using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Ipc;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class ConfigPatchBuilderTests
{
    [Fact]
    public void FromBrainConfig_And_BuildPatch_RoundTrip_Excludes_HostKeys_And_Secrets()
    {
        using var doc = JsonDocument.Parse("""
        {
          "llm": { "provider": "deepseek", "base_url": "https://api.deepseek.com/v1", "model": "deepseek-chat", "temperature": 0.6, "max_tokens": 4096 },
          "voice": { "tts_enabled": false, "tts_engine": "edge", "stt_mode": "local", "stt_language": "en", "wake_word_enabled": false, "hands_free_barge_in": false },
          "vision": { "enabled": false, "provider": "ocr", "model": "gemini-3.1-flash-lite" },
          "companion": { "name": "Capri", "user_name": "Alex", "mode": "focus", "proactive_enabled": false },
          "ui": { "language": "en", "avatar_layer": "desktop", "avatar_physics_enabled": false, "game_mode_enabled": false, "reduced_motion": true, "auto_avatar_poses": false, "avatar_autonomous_life": false },
          "safety": { "tool_policy": "safe", "allow_shell_read_only": false }
        }
        """);

        var snap = ConfigPatchBuilder.FromBrainConfig(doc.RootElement);
        Assert.Equal("deepseek", snap.LlmProvider);
        Assert.Equal(4096, snap.LlmMaxTokens);
        Assert.False(snap.TtsEnabled);
        Assert.Equal("focus", snap.CompanionMode);
        Assert.Equal("desktop", snap.AvatarLayer);
        Assert.Equal("safe", snap.ToolPolicy);

        var patch = ConfigPatchBuilder.BuildPatch(snap);
        Assert.Equal(new[] { "llm", "voice", "vision", "companion", "ui", "safety" }, patch.Keys);

        var serialized = JsonSerializer.Serialize(patch);
        Assert.DoesNotContain("theme_backdrop", serialized);
        Assert.DoesNotContain("heartbeat_ms", serialized);
        Assert.DoesNotContain("api_key", serialized);

        Assert.Equal("DEEPSEEK_API_KEY", ConfigPatchBuilder.ProviderSecretKey("deepseek"));
        Assert.Equal("GROQ_API_KEY", ConfigPatchBuilder.ProviderSecretKey("groq"));
        Assert.Equal("GEMINI_API_KEY", ConfigPatchBuilder.ProviderSecretKey("gemini"));
    }

    [Fact]
    public async Task AvatarIpcClient_SendConfigSyncAsync_Serializes_AutoPoses_And_AutonomousLife()
    {
        var pipeName = $"capri-avatar-test-{Guid.NewGuid():N}";
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.In,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        var acceptTask = server.WaitForConnectionAsync();
        var client = new AvatarIpcClient(pipeName);

        var sendTask = client.SendConfigSyncAsync(
            avatarLayer: "topmost",
            autoAvatarPoses: false,
            autonomousLifeEnabled: false);

        await acceptTask;
        using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
        var line = await reader.ReadLineAsync();
        var ok = await sendTask;
        Assert.True(ok);
        Assert.False(string.IsNullOrWhiteSpace(line));

        using var doc = JsonDocument.Parse(line!);
        Assert.Equal("config_sync", doc.RootElement.GetProperty("type").GetString());
        Assert.False(doc.RootElement.GetProperty("auto_avatar_poses").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("autonomous_life_enabled").GetBoolean());
    }
}
