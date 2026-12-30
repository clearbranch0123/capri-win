using System.IO.Compression;
using System.Text;
using Capri.Desktop.Core.Native;

namespace Capri.Desktop.Core.Config;

/// <summary>
/// Manages local Capri 2D avatar sprite-pack skins stored in `%APPDATA%\Capri\skins\<skin_id>\`.
/// Strictly validates ZIP imports (size bounds, entry count, PNG magic header, zero path traversal).
/// </summary>
public static class AvatarSkinManager
{
    public const string DefaultSkinId = "default";
    private const long MaxArchiveUncompressedBytes = 64L * 1024 * 1024;
    private const int MaxArchiveEntries = 32;

    private static readonly HashSet<string> AllowedSkinFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "manifest.json",
        "idle.png",
        "blink.png",
        "blink_glitch.png",
        "mouth.png",
        "glitch.png",
        "sleep.png",
        "wake.png",
        "perch.png",
        "perch_music.png",
        "drag.png",
        "fall.png",
        "splat.png",
        "lounge.png",
        "walk.png",
    };

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private const uint MaxPngWidth = 32768;
    private const uint MaxPngHeight = 2048;
    private const ulong MaxPngPixels = 33_554_432UL;

    private static void ValidatePngDimensions(string fileName, byte[] data)
    {
        // PNG signature (8 bytes) + IHDR length/type (8 bytes) + width/height (8 bytes) = 24 bytes minimum
        if (data.Length < 24 || !data.AsSpan(0, PngMagic.Length).SequenceEqual(PngMagic))
        {
            throw new InvalidDataException($"Invalid PNG header in '{fileName}'.");
        }
        if (data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
        {
            throw new InvalidDataException($"Missing PNG IHDR chunk in '{fileName}'.");
        }
        uint width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4));
        uint height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20, 4));
        if (width == 0 || height == 0 || width > MaxPngWidth || height > MaxPngHeight || (ulong)width * height > MaxPngPixels)
        {
            throw new InvalidDataException($"PNG dimensions ({width}x{height}) in '{fileName}' exceed safety limits.");
        }
    }

    public static string GetSkinsRoot(string? profileDir = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(profileDir)
            ? Win32PipeNames.ResolveProfileDir()
            : profileDir;
        return Path.Combine(baseDir, "skins");
    }

    public static string SanitizeSkinId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DefaultSkinId;
        var sb = new StringBuilder();
        foreach (char ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (ch is ' ' or '.')
            {
                sb.Append('-');
            }
            if (sb.Length >= 48) break;
        }
        var clean = sb.ToString().Trim('-', '_');
        return string.IsNullOrEmpty(clean) ? DefaultSkinId : clean;
    }

    public static IReadOnlyList<string> ListSkins(string? profileDir = null)
    {
        var result = new List<string> { DefaultSkinId };
        var root = GetSkinsRoot(profileDir);
        if (!Directory.Exists(root))
        {
            return result;
        }

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name) || string.Equals(name, DefaultSkinId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!string.Equals(SanitizeSkinId(name), name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (File.Exists(Path.Combine(dir, "idle.png")) || File.Exists(Path.Combine(dir, "perch.png")))
                {
                    result.Add(name);
                }
            }
        }
        catch
        {
        }

        return result;
    }

    public static string ImportSkinZip(string zipPath, string? profileDir = null)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            throw new FileNotFoundException("Skin archive not found.", zipPath);
        }

        var rawStem = Path.GetFileNameWithoutExtension(zipPath);
        var skinId = SanitizeSkinId(rawStem);
        if (string.Equals(skinId, DefaultSkinId, StringComparison.OrdinalIgnoreCase))
        {
            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(rawStem ?? string.Empty));
            skinId = $"custom-{Convert.ToHexString(hash)[..8].ToLowerInvariant()}";
        }

        var staged = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long totalRead = 0;

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxArchiveEntries)
            {
                throw new InvalidDataException($"Skin ZIP must contain 1..{MaxArchiveEntries} entries.");
            }

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry
                var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (normalized.Contains("..", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Unsafe path in skin archive: {entry.FullName}");
                }
                var fileName = Path.GetFileName(normalized);
                if (!AllowedSkinFiles.Contains(fileName))
                {
                    continue; // ignore README/preview metadata files safely
                }

                int initCap = (int)Math.Clamp(entry.Length, 0, 16L * 1024 * 1024);
                using var ms = new MemoryStream(initCap);
                using (var s = entry.Open())
                {
                    var buf = new byte[65536];
                    int read;
                    while ((read = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        totalRead += read;
                        if (totalRead > MaxArchiveUncompressedBytes)
                        {
                            throw new InvalidDataException("Skin archive exceeds 64 MB uncompressed safety limit.");
                        }
                        ms.Write(buf, 0, read);
                    }
                }

                var data = ms.ToArray();
                if (fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    ValidatePngDimensions(fileName, data);
                }
                else if (fileName.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                {
                    using var _ = System.Text.Json.JsonDocument.Parse(data);
                }

                staged[fileName.ToLowerInvariant()] = data;
            }
        }

        if (!staged.ContainsKey("idle.png") && !staged.ContainsKey("perch.png"))
        {
            throw new InvalidDataException("Skin archive must include at least 'idle.png' or 'perch.png'.");
        }

        var root = Path.GetFullPath(GetSkinsRoot(profileDir));
        Directory.CreateDirectory(root);
        var destDir = Path.GetFullPath(Path.Combine(root, skinId));
        if (!destDir.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Resolved skin directory escapes skins root.");
        }
        Directory.CreateDirectory(destDir);
        // Clear stale allowed files before writing the new skin pack so old manifests/sheets never mix
        foreach (var oldName in AllowedSkinFiles)
        {
            var oldPath = Path.Combine(destDir, oldName);
            if (File.Exists(oldPath))
            {
                try { File.Delete(oldPath); } catch { }
            }
        }

        foreach (var (fname, bytes) in staged)
        {
            File.WriteAllBytes(Path.Combine(destDir, fname), bytes);
        }

        return skinId;
    }

    public static void ExportSkinTemplateZip(string outputZipPath)
    {
        var dir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        if (File.Exists(outputZipPath))
        {
            File.Delete(outputZipPath);
        }

        using var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);
        var manifestEntry = archive.CreateEntry("manifest.json");
        using (var w = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false)))
        {
            w.Write("""
                {
                  "name": "My Custom Capri Skin",
                  "author": "Your Name",
                  "poses": {
                    "idle": { "file": "idle.png", "frames": 24, "fps": 10 },
                    "perch": { "file": "perch.png", "frames": 60, "fps": 12 },
                    "drag": { "file": "drag.png", "frames": 12, "fps": 12 },
                    "sleep": { "file": "sleep.png", "frames": 16, "fps": 8 }
                  }
                }
                """);
        }

        var readmeEntry = archive.CreateEntry("README.txt");
        using (var w = new StreamWriter(readmeEntry.Open(), new UTF8Encoding(false)))
        {
            w.WriteLine("Capri-Win 2D Avatar Skin Template");
            w.WriteLine("==================================");
            w.WriteLine("Each sprite sheet is a horizontal RGBA PNG strip where each frame is 240x384 px.");
            w.WriteLine("Static 1-frame skin: drop a single 240x384 PNG as idle.png with \"frames\": 1 (or even without editing manifest.json).");
            w.WriteLine("Required: at least idle.png (or perch.png). Missing sheets (even if left in manifest.json) automatically fall back to default Capri.");
            w.WriteLine("Supported files: idle.png, blink.png, blink_glitch.png, perch.png, perch_music.png, drag.png, sleep.png, wake.png, glitch.png, manifest.json.");
            w.WriteLine("Zip your files (or right-click your folder -> Compress to ZIP; a single subfolder inside the ZIP is supported automatically)");
            w.WriteLine("and import via Cyberdeck -> Settings -> Interface & Host -> Import Skin (.zip).");
        }
    }
}
