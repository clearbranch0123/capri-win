using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Formatting;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Capri.Desktop.Core.Localization;
using Capri.Desktop.Core.Native;
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Native;

namespace Capri.Desktop;

public static class ChatImageHelper
{
    public static string GetMediaDir() =>
        Path.Combine(Win32PipeNames.ResolveProfileDir(), "media");

    public static void ClearMediaCache() =>
        ChatMediaTagParser.PurgeMediaDirectory(GetMediaDir());

    public static (string CleanPrompt, IReadOnlyList<ChatAttachment> Attachments) SplitUserTextAndMediaAttachments(string? rawText) =>
        ChatMediaTagParser.SplitUserTextAndMediaAttachments(rawText, GetMediaDir());

    public static string PersistThumbnailCopy(string sourcePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return sourcePath;
            var fi = new FileInfo(sourcePath);
            if (fi.Length <= 0 || fi.Length > 15 * 1024 * 1024) return sourcePath;
            var dir = GetMediaDir();
            Directory.CreateDirectory(dir);
            var safeName = Path.GetFileName(sourcePath);
            if (string.IsNullOrWhiteSpace(safeName)) return sourcePath;
            var dst = Path.Combine(dir, safeName);
            if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
            {
                return dst;
            }
            if (File.Exists(dst))
            {
                // Avoid overwriting or colliding with a different previously sent image sharing the same filename (e.g. screenshot.png)
                if (new FileInfo(dst).Length == fi.Length && FilesHaveSameSha256(sourcePath, dst))
                {
                    return dst;
                }
                var uniqueName = $"{Guid.NewGuid():N}"[..8] + "_" + safeName;
                dst = Path.Combine(dir, uniqueName);
            }
            File.Copy(sourcePath, dst, overwrite: false);
            return dst;
        }
        catch
        {
            return sourcePath;
        }
    }

    private static bool FilesHaveSameSha256(string pathA, string pathB)
    {
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var fa = File.OpenRead(pathA);
            var ha = sha.ComputeHash(fa);
            using var fb = File.OpenRead(pathB);
            var hb = sha.ComputeHash(fb);
            return ha.AsSpan().SequenceEqual(hb);
        }
        catch
        {
            return false;
        }
    }

    public static BitmapSource? LoadPreviewBitmap(string filePath, int decodePixelWidth = 360)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = decodePixelWidth;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static (string CleanedText, IReadOnlyList<BitmapSource> Images) ExtractInlineImages(string rawText, int decodePixelWidth = 360)
    {
        var (cleaned, paths) = ChatMediaTagParser.ExtractExistingImages(rawText, GetMediaDir());
        if (paths.Count == 0)
        {
            return (rawText ?? string.Empty, Array.Empty<BitmapSource>());
        }
        var images = new List<BitmapSource>(paths.Count);
        foreach (var p in paths)
        {
            var bmp = LoadPreviewBitmap(p, decodePixelWidth);
            if (bmp is not null)
            {
                images.Add(bmp);
            }
        }
        return images.Count > 0 ? (cleaned, images) : (rawText ?? string.Empty, Array.Empty<BitmapSource>());
    }
}

public enum CyberdeckSection
{
    Chat,
    Tasks,
    Hub,
    Memory,
    Settings,
}

public readonly record struct MicroHudFeedEntry(
    bool IsUser,
    string Text,
    string TurnId = "",
    bool CanRegenerate = false,
    bool CanRewind = false);

public readonly record struct MicroHudControlsSnapshot(
    string CompanionMode,
    bool TtsEnabled,
    bool WakeActive,
    bool GameModeActive);

public sealed record MemoryEntryItem(string Key, string Fact, string Category)
{
    public string CategoryLabel => Category.ToUpperInvariant();
}

public sealed record PendingMemoryItem(string Id, string Key, string Fact, string Category)
{
    public string CategoryLabel => Category.ToUpperInvariant();
}

public sealed class ChatBlockViewModel
{
    public MarkdownBlockKind Kind { get; init; }
    public string Content { get; init; } = string.Empty;
    public string LanguageLabel { get; init; } = "code";
    public double FontSize => Kind == MarkdownBlockKind.Heading ? 15.0 : 13.5;
    public FontWeight FontWeight => Kind == MarkdownBlockKind.Heading ? FontWeights.SemiBold : FontWeights.Normal;
    public Visibility TextVisibility => Kind == MarkdownBlockKind.CodeBlock ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CodeVisibility => Kind == MarkdownBlockKind.CodeBlock ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class ChatMessageItem : INotifyPropertyChanged
{
    private static SolidColorBrush FrozenBrush(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    private static readonly SolidColorBrush YouBg = FrozenBrush(0xE8, 0x20, 0x16, 0x24);
    private static readonly SolidColorBrush YouBorder = FrozenBrush(0x60, 0xD9, 0x46, 0x6E);
    private static readonly SolidColorBrush YouAccent = FrozenBrush(0xFF, 0xE2, 0x72, 0x93);

    private static readonly SolidColorBrush CapriBg = FrozenBrush(0xEA, 0x15, 0x18, 0x28);
    private static readonly SolidColorBrush CapriBorder = FrozenBrush(0x44, 0x7B, 0x68, 0xE8);
    private static readonly SolidColorBrush CapriAccent = FrozenBrush(0xFF, 0x4A, 0xDE, 0xB0);

    private static readonly SolidColorBrush ToolBg = FrozenBrush(0xE0, 0x10, 0x13, 0x21);
    private static readonly SolidColorBrush ToolBorder = FrozenBrush(0x38, 0x7B, 0x68, 0xE8);
    private static readonly SolidColorBrush ToolAccent = FrozenBrush(0xFF, 0x60, 0xB8, 0xE8);

    private static readonly SolidColorBrush SysBg = FrozenBrush(0xDC, 0x1B, 0x18, 0x22);
    private static readonly SolidColorBrush SysBorder = FrozenBrush(0x66, 0xEB, 0xB0, 0x4E);
    private static readonly SolidColorBrush SysAccent = FrozenBrush(0xFF, 0xEB, 0xB0, 0x4E);

    private static readonly System.Windows.Media.Brush CapriOffset = CreateFrozenGradient(
        System.Windows.Media.Color.FromArgb(0x55, 0x7B, 0x68, 0xE8),
        System.Windows.Media.Color.FromArgb(0x66, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush YouOffset = FrozenBrush(0x58, 0xD9, 0x46, 0x6E);
    private static readonly SolidColorBrush SysOffset = FrozenBrush(0x55, 0xEB, 0xB0, 0x4E);

    private static LinearGradientBrush CreateFrozenGradient(System.Windows.Media.Color a, System.Windows.Media.Color b)
    {
        var g = new LinearGradientBrush(a, b, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        g.Freeze();
        return g;
    }

    private static readonly SolidColorBrush ToolRunningDot = FrozenBrush(0xFF, 0xFB, 0xBF, 0x24);
    private static readonly SolidColorBrush ToolDoneDot = FrozenBrush(0xFF, 0x00, 0xF5, 0xA0);

    private string _text = string.Empty;
    private string _turnId = string.Empty;
    private int _turnSequence;
    private bool _isEditing;
    private string _editDraft = string.Empty;
    private string _toolName = string.Empty;
    private string _toolSummary = string.Empty;
    private string _toolDetail = string.Empty;
    private bool _isToolRunning;
    private bool _isToolExpanded;
    private IReadOnlyList<ChatBlockViewModel> _blocks = Array.Empty<ChatBlockViewModel>();
    private IReadOnlyList<BitmapSource> _inlineImages = Array.Empty<BitmapSource>();

    public string Role { get; init; } = "Capri";
    public string TimestampLabel { get; init; } = DateTime.Now.ToString("HH:mm");

    public string TurnId
    {
        get => _turnId;
        set
        {
            if (_turnId != value)
            {
                _turnId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanEditVisibility));
                OnPropertyChanged(nameof(CanRegenerateVisibility));
                OnPropertyChanged(nameof(CanMutateTurnVisibility));
            }
        }
    }

    public int TurnSequence
    {
        get => _turnSequence;
        set
        {
            if (_turnSequence != value)
            {
                _turnSequence = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (_isEditing != value)
            {
                _isEditing = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BlocksVisibility));
                OnPropertyChanged(nameof(EditPanelVisibility));
                OnPropertyChanged(nameof(CanEditVisibility));
            }
        }
    }

    public string EditDraft
    {
        get => _editDraft;
        set
        {
            if (_editDraft != value)
            {
                _editDraft = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsToolCard => string.Equals(Role, "Tool", StringComparison.Ordinal);

    public Visibility ToolPillVisibility => IsToolCard ? Visibility.Visible : Visibility.Collapsed;

    public Visibility StandardBubbleVisibility =>
        !IsToolCard && (!string.Equals(Role, "Capri", StringComparison.Ordinal) || !string.IsNullOrEmpty(_text))
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility CanCopyVisibility =>
        (string.Equals(Role, "You", StringComparison.Ordinal) || string.Equals(Role, "Capri", StringComparison.Ordinal))
        && !string.IsNullOrEmpty(_text)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility CanEditVisibility =>
        string.Equals(Role, "You", StringComparison.Ordinal)
        && !string.IsNullOrEmpty(_turnId)
        && !_isEditing
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility CanRegenerateVisibility =>
        string.Equals(Role, "Capri", StringComparison.Ordinal)
        && !string.IsNullOrEmpty(_turnId)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility CanMutateTurnVisibility =>
        (string.Equals(Role, "You", StringComparison.Ordinal) || string.Equals(Role, "Capri", StringComparison.Ordinal))
        && !string.IsNullOrEmpty(_turnId)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility BlocksVisibility => _isEditing ? Visibility.Collapsed : Visibility.Visible;
    public Visibility EditPanelVisibility => _isEditing ? Visibility.Visible : Visibility.Collapsed;

    public string ToolName
    {
        get => _toolName;
        set { if (_toolName != value) { _toolName = value; OnPropertyChanged(); } }
    }

    public string ToolSummary
    {
        get => _toolSummary;
        set { if (_toolSummary != value) { _toolSummary = value; OnPropertyChanged(); } }
    }

    public string ToolDetail
    {
        get => _toolDetail;
        set
        {
            if (_toolDetail != value)
            {
                _toolDetail = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolExpandButtonVisibility));
                OnPropertyChanged(nameof(ToolDetailVisibility));
            }
        }
    }

    public bool IsToolRunning
    {
        get => _isToolRunning;
        set
        {
            if (_isToolRunning != value)
            {
                _isToolRunning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolDotBrush));
            }
        }
    }

    public bool IsToolExpanded
    {
        get => _isToolExpanded;
        set
        {
            if (_isToolExpanded != value)
            {
                _isToolExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolExpandGlyph));
                OnPropertyChanged(nameof(ToolDetailVisibility));
            }
        }
    }

    public System.Windows.Media.Brush ToolDotBrush => _isToolRunning ? ToolRunningDot : ToolDoneDot;
    public string ToolExpandGlyph => _isToolExpanded ? "▾" : "▸";
    public Visibility ToolExpandButtonVisibility =>
        !string.IsNullOrWhiteSpace(_toolDetail) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ToolDetailVisibility =>
        _isToolExpanded && !string.IsNullOrWhiteSpace(_toolDetail) ? Visibility.Visible : Visibility.Collapsed;

    public static ChatMessageItem CreateToolCall(string toolName, string detail, bool running)
    {
        var cleanName = string.IsNullOrWhiteSpace(toolName) ? "tool" : toolName.Trim();
        var item = new ChatMessageItem
        {
            Role = "Tool",
            ToolName = cleanName,
            IsToolRunning = running,
        };
        if (running)
        {
            item.ToolSummary = UiStrings.T("Chat.ToolRunning");
            item.ToolDetail = CleanDetail(detail, cleanName);
        }
        else
        {
            item.ApplyToolResult(detail);
        }
        return item;
    }

    public static ChatMessageItem CreateFromFeedEntry(ChatFeedEntry entry)
    {
        if (!string.Equals(entry.Role, "Tool", StringComparison.Ordinal))
        {
            return new ChatMessageItem
            {
                Role = entry.Role,
                Text = entry.Text,
                TurnId = entry.TurnId,
                TurnSequence = entry.Sequence,
            };
        }
        var raw = (entry.Text ?? string.Empty).Trim();
        string name = "tool";
        string detail = raw;
        if (raw.StartsWith('[') && raw.IndexOf(']') is int close && close > 1)
        {
            name = raw[1..close].Replace(" result", "", StringComparison.OrdinalIgnoreCase).Trim();
            detail = raw[(close + 1)..].Trim();
        }
        var card = CreateToolCall(name, detail, running: false);
        card.TurnId = entry.TurnId;
        card.TurnSequence = entry.Sequence;
        return card;
    }

    public void ApplyToolResult(string detail)
    {
        IsToolRunning = false;
        var clean = CleanDetail(detail, ToolName);
        ToolDetail = clean;
        ToolSummary = BuildSingleLineSummary(clean);
    }

    private static string CleanDetail(string? raw, string toolName)
    {
        var s = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(s)) return string.Empty;
        if (UiStrings.IsToolStartEcho(s, toolName))
        {
            return string.Empty;
        }
        return s;
    }

    private static string BuildSingleLineSummary(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return UiStrings.T("Chat.ToolDone");
        var lines = detail.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrEmpty(l) && !l.All(c => c is '-' or '=' or '_'))
            .ToArray();
        var first = lines.Length > 0 ? string.Join(" · ", lines.Take(2)) : detail;
        // Collapse extra whitespace from PowerShell formatted tables
        first = System.Text.RegularExpressions.Regex.Replace(first, @"\s{2,}", " ");
        return first.Length > 92 ? first[..89] + "…" : first;
    }

    public string DisplayRole => Role switch
    {
        "You" => UiStrings.T("Chat.RoleYou"),
        "Capri" => UiStrings.T("Chat.RoleCapri"),
        "Tool" => UiStrings.T("Chat.RoleTool"),
        "System" => UiStrings.T("Chat.RoleSystem"),
        _ => Role.ToUpperInvariant(),
    };

    public void RefreshDisplayRole() => OnPropertyChanged(nameof(DisplayRole));

    public System.Windows.Media.Brush BubbleBackground => Role switch
    {
        "You" => YouBg,
        "Tool" => ToolBg,
        "System" => SysBg,
        _ => CapriBg,
    };

    public System.Windows.Media.Brush BubbleBorder => Role switch
    {
        "You" => YouBorder,
        "Tool" => ToolBorder,
        "System" => SysBorder,
        _ => CapriBorder,
    };

    public System.Windows.Media.Brush RoleBrush => Role switch
    {
        "You" => YouAccent,
        "Tool" => ToolAccent,
        "System" => SysAccent,
        _ => CapriAccent,
    };

    public System.Windows.Media.Brush BubbleOffsetBrush => Role switch
    {
        "You" => YouOffset,
        "System" => SysOffset,
        _ => CapriOffset,
    };

    public System.Windows.HorizontalAlignment BubbleAlignment =>
        Role == "You" ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Stretch;

    public Thickness BubbleMargin => Role == "You"
        ? new Thickness(64, 0, 0, 10)
        : new Thickness(0, 0, 36, 10);

    public double BubbleMaxWidth => Role == "You" ? 620.0 : double.PositiveInfinity;

    public string Text
    {
        get => _text;
        set
        {
            if (_text != value)
            {
                _text = value;
                var (cleaned, imgs) = ChatImageHelper.ExtractInlineImages(value, decodePixelWidth: 420);
                _inlineImages = imgs;
                _blocks = string.IsNullOrWhiteSpace(cleaned) ? Array.Empty<ChatBlockViewModel>() : BuildBlocks(cleaned);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Blocks));
                OnPropertyChanged(nameof(InlineImages));
                OnPropertyChanged(nameof(InlineImagesVisibility));
                OnPropertyChanged(nameof(StandardBubbleVisibility));
                OnPropertyChanged(nameof(CanCopyVisibility));
            }
        }
    }

    public IReadOnlyList<ChatBlockViewModel> Blocks => _blocks;
    public IReadOnlyList<BitmapSource> InlineImages => _inlineImages;
    public Visibility InlineImagesVisibility => _inlineImages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private static IReadOnlyList<ChatBlockViewModel> BuildBlocks(string markdown)
    {
        var parsed = MarkdownBlockParser.Parse(markdown);
        if (parsed.Count == 0 && !string.IsNullOrEmpty(markdown))
        {
            return new[] { new ChatBlockViewModel { Kind = MarkdownBlockKind.Paragraph, Content = markdown } };
        }
        return parsed.Select(b => new ChatBlockViewModel
        {
            Kind = b.Kind,
            Content = b.Content,
            LanguageLabel = string.IsNullOrWhiteSpace(b.Language) ? "code" : b.Language!,
        }).ToArray();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class SessionSummaryItem : INotifyPropertyChanged
{
    private string _title;
    private bool _isRenaming;
    private string _draftTitle = string.Empty;

    public SessionSummaryItem(string id, string title, int turnCount = 0)
    {
        Id = id;
        _title = title;
        TurnCount = turnCount;
    }

    public string Id { get; }
    public int TurnCount { get; }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnPropertyChanged();
        }
    }

    public bool IsRenaming
    {
        get => _isRenaming;
        set
        {
            if (_isRenaming == value) return;
            _isRenaming = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayVisibility));
            OnPropertyChanged(nameof(RenameVisibility));
        }
    }

    public string DraftTitle
    {
        get => _draftTitle;
        set
        {
            if (_draftTitle == value) return;
            _draftTitle = value;
            OnPropertyChanged();
        }
    }

    public Visibility DisplayVisibility => _isRenaming ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RenameVisibility => _isRenaming ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record ComposerAttachmentItem(
    string Label,
    string FullPath,
    string Kind,
    BitmapSource? Thumbnail = null)
{
    public Visibility ThumbnailVisibility => Thumbnail is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TextChipVisibility => Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
}

public sealed record CapabilityItemView(
    string Id,
    string Label,
    string StatusText,
    string Detail,
    System.Windows.Media.Brush StatusBrush,
    bool CanConfigure = false)
{
    public Visibility ActionVisibility => CanConfigure ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StaticStatusVisibility => CanConfigure ? Visibility.Collapsed : Visibility.Visible;
}

public sealed record CapabilityCategoryView(
    string Id,
    string Title,
    IReadOnlyList<CapabilityItemView> Items);

public sealed record ReminderItemView(
    string Id,
    string Title,
    string DueText,
    string RecurrenceBadge);

public sealed record TodoItemView(
    string Id,
    string Title,
    bool Done);
