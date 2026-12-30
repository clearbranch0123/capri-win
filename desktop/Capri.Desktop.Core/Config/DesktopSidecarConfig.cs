using System.Text.Json;
using System.Text.Json.Serialization;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Config;

public sealed class DesktopSidecarConfig
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("theme_backdrop")]
    public string ThemeBackdrop { get; set; } = "mica";

    [JsonPropertyName("window_width")]
    public double WindowWidth { get; set; } = 980;

    [JsonPropertyName("window_height")]
    public double WindowHeight { get; set; } = 680;

    [JsonPropertyName("window_left")]
    public double? WindowLeft { get; set; }

    [JsonPropertyName("window_top")]
    public double? WindowTop { get; set; }

    [JsonPropertyName("start_minimized")]
    public bool StartMinimized { get; set; }

    [JsonPropertyName("heartbeat_ms")]
    public int HeartbeatMs { get; set; } = 5000;

    [JsonPropertyName("max_restarts_per_minute")]
    public int MaxRestartsPerMinute { get; set; } = 5;

    [JsonPropertyName("auto_start_avatar")]
    public bool AutoStartAvatar { get; set; } = true;

    [JsonPropertyName("open_cyberdeck_on_startup")]
    public bool OpenCyberdeckOnStartup { get; set; }

    [JsonPropertyName("global_hotkeys_enabled")]
    public bool GlobalHotkeysEnabled { get; set; }

    [JsonPropertyName("ui_language")]
    public string? UiLanguage { get; set; }

    [JsonPropertyName("onboarding_completed")]
    public bool OnboardingCompleted { get; set; }

    [JsonPropertyName("ui_sounds_enabled")]
    public bool UiSoundsEnabled { get; set; } = true;

    [JsonPropertyName("last_update_check_utc")]
    public string? LastUpdateCheckUtc { get; set; }

    [JsonPropertyName("last_known_latest_version")]
    public string? LastKnownLatestVersion { get; set; }
}

/// <summary>
/// Persists v0.3-exclusive Desktop Host settings in %APPDATA%\Capri\desktop_v03.json so
/// config.yaml stays strictly rollback-compatible with shipped v0.2.0-beta binaries.
/// </summary>
public static class DesktopSidecarStore
{
    public const string FileName = "desktop_v03.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public static string GetSidecarPath(string? profileDir = null)
    {
        var dir = string.IsNullOrWhiteSpace(profileDir) ? Win32PipeNames.ResolveProfileDir() : profileDir;
        return Path.Combine(dir, FileName);
    }

    public static DesktopSidecarConfig Load(string? profileDir = null)
    {
        var path = GetSidecarPath(profileDir);
        if (!File.Exists(path))
        {
            return new DesktopSidecarConfig();
        }

        try
        {
            var raw = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new DesktopSidecarConfig();
            }
            return JsonSerializer.Deserialize<DesktopSidecarConfig>(raw, JsonOptions) ?? new DesktopSidecarConfig();
        }
        catch (Exception)
        {
            return new DesktopSidecarConfig();
        }
    }

    public static void Save(DesktopSidecarConfig config, string? profileDir = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var path = GetSidecarPath(profileDir);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tmpPath, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmpPath, path, overwrite: true);
    }
}
