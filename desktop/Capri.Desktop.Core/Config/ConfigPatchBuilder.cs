using System.Text.Json;

namespace Capri.Desktop.Core.Config;

public sealed class McpServerSnapshot
{
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public List<string> Args { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

public sealed class SharedSettingsSnapshot
{
    public string LlmProvider { get; set; } = "groq";
    public string LlmBaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string LlmModel { get; set; } = "openai/gpt-oss-120b";
    public double LlmTemperature { get; set; } = 0.75;
    public int LlmMaxTokens { get; set; } = 2048;

    public bool TtsEnabled { get; set; } = true;
    public string TtsEngine { get; set; } = "fish";
    public string SttMode { get; set; } = "groq";
    public string SttLanguage { get; set; } = "ru";
    public bool WakeWordEnabled { get; set; } = true;
    public bool BargeInEnabled { get; set; } = true;

    public bool VisionEnabled { get; set; } = true;
    public string VisionProvider { get; set; } = "gemini";
    public string VisionModel { get; set; } = "gemini-3.1-flash-lite";

    public string CompanionName { get; set; } = "Капри";
    public string UserName { get; set; } = "User";
    public string CompanionMode { get; set; } = "normal";
    public bool ProactiveEnabled { get; set; } = true;
    public bool CareCheckInsEnabled { get; set; } = true;

    public string UiLanguage { get; set; } = "ru";
    public string AvatarLayer { get; set; } = "topmost";
    public int AvatarSize { get; set; } = 100;
    public string AvatarSkin { get; set; } = "default";
    public bool PhysicsEnabled { get; set; } = true;
    public bool GameModeEnabled { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool AutoAvatarPoses { get; set; } = true;
    public bool AutonomousLife { get; set; } = true;

    public string ToolPolicy { get; set; } = "ask";
    public bool AllowShellReadOnly { get; set; } = true;

    public bool McpEnabled { get; set; }
    public List<McpServerSnapshot> McpServers { get; set; } = new();
}

/// <summary>
/// Builds strictly scoped v0.2-compatible patches for `config.update` so v0.3 Desktop Host
/// preferences never leak into config.yaml, and resolves canonical .env secret variable names.
/// </summary>
public static class ConfigPatchBuilder
{
    public static string ProviderSecretKey(string? provider)
    {
        var p = (provider ?? "groq").Trim().ToLowerInvariant();
        return p switch
        {
            "deepseek" => "DEEPSEEK_API_KEY",
            "groq" => "GROQ_API_KEY",
            "sambanova" => "SAMBANOVA_API_KEY",
            "gemini" => "GEMINI_API_KEY",
            "openrouter" => "OPENROUTER_API_KEY",
            "openai" => "OPENAI_API_KEY",
            "ollama" => "OLLAMA_API_KEY",
            "lmstudio" => "LMSTUDIO_API_KEY",
            _ => "CAPRI_API_KEY",
        };
    }

    public static SharedSettingsSnapshot FromBrainConfig(JsonElement cfgObj)
    {
        var snap = new SharedSettingsSnapshot();
        if (cfgObj.ValueKind != JsonValueKind.Object)
        {
            return snap;
        }

        if (cfgObj.TryGetProperty("llm", out var llm) && llm.ValueKind == JsonValueKind.Object)
        {
            snap.LlmProvider = GetStr(llm, "provider", snap.LlmProvider);
            snap.LlmBaseUrl = GetStr(llm, "base_url", snap.LlmBaseUrl);
            snap.LlmModel = GetStr(llm, "model", snap.LlmModel);
            snap.LlmTemperature = GetDouble(llm, "temperature", snap.LlmTemperature);
            snap.LlmMaxTokens = GetInt(llm, "max_tokens", snap.LlmMaxTokens);
        }

        if (cfgObj.TryGetProperty("voice", out var voice) && voice.ValueKind == JsonValueKind.Object)
        {
            snap.TtsEnabled = GetBool(voice, "tts_enabled", snap.TtsEnabled);
            snap.TtsEngine = GetStr(voice, "tts_engine", snap.TtsEngine);
            snap.SttMode = GetStr(voice, "stt_mode", snap.SttMode);
            snap.SttLanguage = GetStr(voice, "stt_language", snap.SttLanguage);
            snap.WakeWordEnabled = GetBool(voice, "wake_word_enabled", snap.WakeWordEnabled);
            snap.BargeInEnabled = GetBool(voice, "hands_free_barge_in", snap.BargeInEnabled);
        }

        if (cfgObj.TryGetProperty("vision", out var vision) && vision.ValueKind == JsonValueKind.Object)
        {
            snap.VisionEnabled = GetBool(vision, "enabled", snap.VisionEnabled);
            snap.VisionProvider = GetStr(vision, "provider", snap.VisionProvider);
            snap.VisionModel = GetStr(vision, "model", snap.VisionModel);
        }

        if (cfgObj.TryGetProperty("companion", out var comp) && comp.ValueKind == JsonValueKind.Object)
        {
            snap.CompanionName = GetStr(comp, "name", snap.CompanionName);
            snap.UserName = GetStr(comp, "user_name", snap.UserName);
            snap.CompanionMode = GetStr(comp, "mode", snap.CompanionMode);
            snap.ProactiveEnabled = GetBool(comp, "proactive_enabled", snap.ProactiveEnabled);
            snap.CareCheckInsEnabled = GetBool(comp, "care_checkins_enabled", snap.CareCheckInsEnabled);
        }

        if (cfgObj.TryGetProperty("ui", out var ui) && ui.ValueKind == JsonValueKind.Object)
        {
            snap.UiLanguage = GetStr(ui, "language", snap.UiLanguage);
            snap.AvatarLayer = GetStr(ui, "avatar_layer", snap.AvatarLayer);
            int rawSize = GetInt(ui, "avatar_size", 100);
            snap.AvatarSize = rawSize switch
            {
                <= 85 => 75,
                <= 112 => 100,
                <= 170 => 125,
                _ => 100, // legacy default 240px -> 100%
            };
            snap.AvatarSkin = AvatarSkinManager.SanitizeSkinId(GetStr(ui, "avatar_skin", snap.AvatarSkin));
            snap.PhysicsEnabled = GetBool(ui, "avatar_physics_enabled", snap.PhysicsEnabled);
            snap.GameModeEnabled = GetBool(ui, "game_mode_enabled", snap.GameModeEnabled);
            snap.ReducedMotion = GetBool(ui, "reduced_motion", snap.ReducedMotion);
            snap.AutoAvatarPoses = GetBool(ui, "auto_avatar_poses", snap.AutoAvatarPoses);
            snap.AutonomousLife = GetBool(ui, "avatar_autonomous_life", snap.AutonomousLife);
        }

        if (cfgObj.TryGetProperty("safety", out var safety) && safety.ValueKind == JsonValueKind.Object)
        {
            snap.ToolPolicy = GetStr(safety, "tool_policy", snap.ToolPolicy);
            snap.AllowShellReadOnly = GetBool(safety, "allow_shell_read_only", snap.AllowShellReadOnly);
        }

        if (cfgObj.TryGetProperty("mcp", out var mcp) && mcp.ValueKind == JsonValueKind.Object)
        {
            snap.McpEnabled = GetBool(mcp, "enabled", false);
            snap.McpServers.Clear();
            if (mcp.TryGetProperty("servers", out var srvArr) && srvArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in srvArr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var entry = new McpServerSnapshot
                    {
                        Name = GetStr(item, "name", string.Empty),
                        Command = GetStr(item, "command", string.Empty),
                        Enabled = GetBool(item, "enabled", true),
                    };
                    if (item.TryGetProperty("args", out var argsEl) && argsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var a in argsEl.EnumerateArray())
                        {
                            if (a.ValueKind == JsonValueKind.String)
                            {
                                var sv = a.GetString();
                                if (!string.IsNullOrEmpty(sv)) entry.Args.Add(sv);
                            }
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(entry.Name) && !string.IsNullOrWhiteSpace(entry.Command))
                    {
                        snap.McpServers.Add(entry);
                    }
                }
            }
        }

        return snap;
    }

    public static Dictionary<string, object?> BuildPatch(SharedSettingsSnapshot snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return new Dictionary<string, object?>
        {
            ["llm"] = new Dictionary<string, object?>
            {
                ["provider"] = snap.LlmProvider,
                ["base_url"] = snap.LlmBaseUrl,
                ["model"] = snap.LlmModel,
                ["temperature"] = snap.LlmTemperature,
                ["max_tokens"] = snap.LlmMaxTokens,
            },
            ["voice"] = new Dictionary<string, object?>
            {
                ["tts_enabled"] = snap.TtsEnabled,
                ["tts_engine"] = snap.TtsEngine,
                ["stt_mode"] = snap.SttMode,
                ["stt_language"] = snap.SttLanguage,
                ["wake_word_enabled"] = snap.WakeWordEnabled,
                ["hands_free_barge_in"] = snap.BargeInEnabled,
            },
            ["vision"] = new Dictionary<string, object?>
            {
                ["enabled"] = snap.VisionEnabled,
                ["provider"] = snap.VisionProvider,
                ["model"] = snap.VisionModel,
            },
            ["companion"] = new Dictionary<string, object?>
            {
                ["name"] = snap.CompanionName,
                ["user_name"] = snap.UserName,
                ["mode"] = snap.CompanionMode,
                ["proactive_enabled"] = snap.ProactiveEnabled,
                ["care_checkins_enabled"] = snap.CareCheckInsEnabled,
            },
            ["ui"] = new Dictionary<string, object?>
            {
                ["language"] = snap.UiLanguage,
                ["avatar_layer"] = snap.AvatarLayer,
                ["avatar_size"] = snap.AvatarSize,
                ["avatar_skin"] = snap.AvatarSkin,
                ["avatar_physics_enabled"] = snap.PhysicsEnabled,
                ["game_mode_enabled"] = snap.GameModeEnabled,
                ["reduced_motion"] = snap.ReducedMotion,
                ["auto_avatar_poses"] = snap.AutoAvatarPoses,
                ["avatar_autonomous_life"] = snap.AutonomousLife,
            },
            ["safety"] = new Dictionary<string, object?>
            {
                ["tool_policy"] = snap.ToolPolicy,
                ["allow_shell_read_only"] = snap.AllowShellReadOnly,
            },
        };
    }

    private static string GetStr(JsonElement obj, string prop, string fallback) =>
        obj.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() ?? fallback
            : fallback;

    private static bool GetBool(JsonElement obj, string prop, bool fallback) =>
        obj.TryGetProperty(prop, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False)
            ? p.GetBoolean()
            : fallback;

    private static int GetInt(JsonElement obj, string prop, int fallback) =>
        obj.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v)
            ? v
            : fallback;

    private static double GetDouble(JsonElement obj, string prop, double fallback) =>
        obj.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out double v)
            ? v
            : fallback;
}
