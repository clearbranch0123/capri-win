using System.Text.RegularExpressions;
using Capri.Desktop.Core.Ipc;

namespace Capri.Desktop.Core.Formatting;

/// <summary>
/// Pure, testable parser and cache manager for `[IMG: filename.png]` inline chat image tags.
/// Ensures path-traversal safety (`Path.GetFileName`), preserves unresolved tags when files are absent,
/// reconstructs image attachments for Regenerate / Inline Edit, and safely purges cached media on reset.
/// </summary>
public static class ChatMediaTagParser
{
    private static readonly Regex ImgTagRegex = new(@"\[IMG:\s*([^\]]+?)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static (string CleanedText, IReadOnlyList<string> ResolvedImagePaths) ExtractExistingImages(
        string? rawText,
        string mediaDir)
    {
        if (string.IsNullOrEmpty(rawText) || !rawText.Contains("[IMG:", StringComparison.OrdinalIgnoreCase))
        {
            return (rawText ?? string.Empty, Array.Empty<string>());
        }

        var paths = new List<string>();
        var cleaned = ImgTagRegex.Replace(rawText, m =>
        {
            var rawName = m.Groups[1].Value.Trim();
            var safeName = Path.GetFileName(rawName);
            if (!string.IsNullOrWhiteSpace(safeName) && !string.IsNullOrWhiteSpace(mediaDir))
            {
                var candidate = Path.Combine(mediaDir, safeName);
                if (File.Exists(candidate))
                {
                    paths.Add(candidate);
                    return string.Empty;
                }
            }
            return m.Value;
        });

        if (paths.Count == 0)
        {
            return (rawText, Array.Empty<string>());
        }

        return (NormalizeRemainingLines(cleaned), paths);
    }

    public static (string CleanPrompt, IReadOnlyList<ChatAttachment> Attachments) SplitUserTextAndMediaAttachments(
        string? rawText,
        string mediaDir)
    {
        var (cleaned, paths) = ExtractExistingImages(rawText, mediaDir);
        if (paths.Count == 0)
        {
            return ((rawText ?? string.Empty).Trim(), Array.Empty<ChatAttachment>());
        }
        var atts = paths.Select(p => new ChatAttachment(p, "image")).ToArray();
        return (cleaned.Trim(), atts);
    }

    public static void PurgeMediaDirectory(string mediaDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(mediaDir) || !Directory.Exists(mediaDir)) return;
            var di = new DirectoryInfo(mediaDir);
            if (di.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var file in di.EnumerateFiles())
            {
                try
                {
                    file.Delete();
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static string NormalizeRemainingLines(string cleaned)
    {
        var lines = cleaned
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
            .Select(l => Regex.Replace(l, @"(?:\s*·\s*)+", " · ").Trim(' ', '·', '\t'))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToArray();
        return string.Join("\n", lines);
    }
}
