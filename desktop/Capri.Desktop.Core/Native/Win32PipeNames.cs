using System.Text;

namespace Capri.Desktop.Core.Native;

public static class Win32PipeNames
{
    public const string PipePrefix = @"\\.\pipe\";

    public static string SafeUserSlug()
    {
        var raw = Environment.GetEnvironmentVariable("USERNAME")
                  ?? Environment.GetEnvironmentVariable("USER")
                  ?? "user";

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '-')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        var trimmed = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(trimmed) ? "user" : trimmed;
    }

    public static string DefaultBrainPipeName()
    {
        var overrideVal = Environment.GetEnvironmentVariable("CAPRI_BRAIN_SOCKET")?.Trim();
        return !string.IsNullOrEmpty(overrideVal) ? overrideVal : $"capri-brain-{SafeUserSlug()}";
    }

    public static string DefaultAvatarPipeName()
    {
        var overrideVal = Environment.GetEnvironmentVariable("CAPRI_AVATAR_SOCKET")?.Trim();
        return !string.IsNullOrEmpty(overrideVal) ? overrideVal : $"capri-avatar-{SafeUserSlug()}";
    }

    public static string DefaultDesktopPipeName()
    {
        var overrideVal = Environment.GetEnvironmentVariable("CAPRI_CYBERDECK_SOCKET")?.Trim();
        return !string.IsNullOrEmpty(overrideVal) ? overrideVal : $"capri-cyberdeck-{SafeUserSlug()}";
    }

    public static string NormalizeShortPipeName(string pipeName)
    {
        var trimmed = pipeName.Trim();
        if (trimmed.StartsWith(PipePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[PipePrefix.Length..];
        }
        return trimmed.TrimStart('\\', '/');
    }

    public static string FormatWin32PipePath(string pipeName)
    {
        var shortName = NormalizeShortPipeName(pipeName);
        return $"{PipePrefix}{shortName}";
    }

    public static string ResolveProfileDir()
    {
        var envDir = Environment.GetEnvironmentVariable("CAPRI_CONFIG_DIR")?.Trim();
        if (!string.IsNullOrEmpty(envDir))
        {
            return envDir;
        }
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "Capri");
    }

    public static string ResolveRuntimeDir()
    {
        var envDir = Environment.GetEnvironmentVariable("CAPRI_RUNTIME_DIR")?.Trim();
        if (!string.IsNullOrEmpty(envDir))
        {
            return envDir;
        }
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Capri", "runtime");
    }
}
