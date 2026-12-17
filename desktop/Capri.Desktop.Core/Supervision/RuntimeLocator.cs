namespace Capri.Desktop.Core.Supervision;

public sealed record RuntimeLaunchSpec(
    string FileName,
    string[] Arguments,
    string WorkingDirectory);

public static class RuntimeLocator
{
    public static string? FindRepoRoot(string? startDir = null)
    {
        var dir = new DirectoryInfo(startDir ?? AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "pyproject.toml")) &&
                Directory.Exists(Path.Combine(dir.FullName, "capri")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }

    public static RuntimeLaunchSpec ResolveBrain(
        string pipeName,
        string? repoRoot = null,
        bool includeParentPid = false,
        string? baseDirOverride = null)
    {
        var baseDir = baseDirOverride ?? AppContext.BaseDirectory;
        var pidArgs = includeParentPid ? new[] { "--parent-pid", Environment.ProcessId.ToString() } : Array.Empty<string>();
        var brainArgs = new[] { "--pipe", pipeName }.Concat(pidArgs).ToArray();

        var adjacentExe = Path.Combine(baseDir, "capri-brain.exe");
        if (File.Exists(adjacentExe))
        {
            return new RuntimeLaunchSpec(adjacentExe, brainArgs, baseDir);
        }

        var nestedExe = Path.Combine(baseDir, "brain", "capri-brain.exe");
        if (File.Exists(nestedExe))
        {
            return new RuntimeLaunchSpec(nestedExe, brainArgs, Path.GetDirectoryName(nestedExe) ?? baseDir);
        }

        var root = repoRoot ?? FindRepoRoot(baseDir) ?? Environment.CurrentDirectory;
        var venvPython = Path.Combine(root, ".venv", "Scripts", "python.exe");
        var pyExe = File.Exists(venvPython) ? venvPython : "python.exe";

        return new RuntimeLaunchSpec(
            pyExe,
            new[] { "-m", "capri.brain.server" }.Concat(brainArgs).ToArray(),
            root);
    }

    public static RuntimeLaunchSpec? ResolveAvatar(
        string avatarPipeName,
        string desktopPipeName,
        bool headlessIpc = false,
        string? repoRoot = null,
        string? baseDirOverride = null,
        bool includeParentPid = false)
    {
        var baseDir = baseDirOverride ?? AppContext.BaseDirectory;
        var root = repoRoot ?? FindRepoRoot(baseDir);

        var candidates = new List<string>
        {
            Path.Combine(baseDir, "capri-avatar-win.exe"),
        };
        if (root is not null)
        {
            candidates.Add(Path.Combine(root, "rust", "capri-avatar-win", "target", "release", "capri-avatar-win.exe"));
            candidates.Add(Path.Combine(root, "rust", "capri-avatar-win", "target", "debug", "capri-avatar-win.exe"));
        }

        var exe = candidates.FirstOrDefault(File.Exists);
        if (exe is null)
        {
            return null;
        }

        var args = new List<string>
        {
            "--pipe", avatarPipeName,
            "--cyberdeck-pipe", desktopPipeName,
        };
        if (includeParentPid)
        {
            args.Add("--parent-pid");
            args.Add(Environment.ProcessId.ToString());
        }
        if (headlessIpc)
        {
            args.Add("--headless-ipc");
        }

        string? spritesDir = null;
        var packagedSprites = Path.Combine(baseDir, "assets", "sprites_v2");
        if (Directory.Exists(packagedSprites))
        {
            spritesDir = packagedSprites;
        }
        else if (root is not null)
        {
            var devSprites = Path.Combine(root, "capri", "assets", "sprites_v2");
            if (Directory.Exists(devSprites))
            {
                spritesDir = devSprites;
            }
        }

        if (spritesDir is not null)
        {
            args.Add("--sprites-dir");
            args.Add(spritesDir);
        }

        return new RuntimeLaunchSpec(exe, args.ToArray(), Path.GetDirectoryName(exe) ?? baseDir);
    }
}
