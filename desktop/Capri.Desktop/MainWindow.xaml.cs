using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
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
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Native;

namespace Capri.Desktop;

public enum CyberdeckSection
{
    Chat,
    Hub,
    Memory,
    Settings,
}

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

    private static readonly SolidColorBrush YouBg = FrozenBrush(0xE2, 0x1E, 0x0F, 0x1D);
    private static readonly SolidColorBrush YouBorder = FrozenBrush(0x78, 0xFF, 0x2A, 0x6D);
    private static readonly SolidColorBrush YouAccent = FrozenBrush(0xFF, 0xFF, 0x5C, 0x93);

    private static readonly SolidColorBrush CapriBg = FrozenBrush(0xE4, 0x10, 0x11, 0x20);
    private static readonly SolidColorBrush CapriBorder = FrozenBrush(0x55, 0x8B, 0x5C, 0xF6);
    private static readonly SolidColorBrush CapriAccent = FrozenBrush(0xFF, 0x00, 0xF5, 0xA0);

    private static readonly SolidColorBrush ToolBg = FrozenBrush(0xD8, 0x0A, 0x0C, 0x18);
    private static readonly SolidColorBrush ToolBorder = FrozenBrush(0x44, 0x8B, 0x5C, 0xF6);
    private static readonly SolidColorBrush ToolAccent = FrozenBrush(0xFF, 0x38, 0xBD, 0xF8);

    private static readonly SolidColorBrush SysBg = FrozenBrush(0xD4, 0x18, 0x13, 0x1C);
    private static readonly SolidColorBrush SysBorder = FrozenBrush(0x88, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush SysAccent = FrozenBrush(0xFF, 0xFB, 0xBF, 0x24);

    private static readonly System.Windows.Media.Brush CapriOffset = CreateFrozenGradient(
        System.Windows.Media.Color.FromArgb(0x99, 0x8B, 0x5C, 0xF6),
        System.Windows.Media.Color.FromArgb(0xBB, 0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush YouOffset = FrozenBrush(0x88, 0xFF, 0x2A, 0x6D);
    private static readonly SolidColorBrush SysOffset = FrozenBrush(0x77, 0xF5, 0x9E, 0x0B);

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
                _blocks = BuildBlocks(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Blocks));
                OnPropertyChanged(nameof(StandardBubbleVisibility));
                OnPropertyChanged(nameof(CanCopyVisibility));
            }
        }
    }

    public IReadOnlyList<ChatBlockViewModel> Blocks => _blocks;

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

public sealed record ComposerAttachmentItem(string Label, string FullPath, string Kind);

public partial class MainWindow : Window
{
    private const int MaxAttachments = 6;

    private static readonly SolidColorBrush NavActiveBg = new(System.Windows.Media.Color.FromArgb(0x2E, 0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush NavActiveBorder = new(System.Windows.Media.Color.FromArgb(0x78, 0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush NavIdleFg = new(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly SolidColorBrush ChipActiveBg = new(System.Windows.Media.Color.FromArgb(0x38, 0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush ChipActiveBorder = new(System.Windows.Media.Color.FromRgb(0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush ChipIdleBg = new(System.Windows.Media.Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ChipIdleBorder = new(System.Windows.Media.Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    private readonly DesktopSidecarConfig _sidecar;
    private readonly BrainIpcClient _brain;
    private readonly AvatarIpcClient _avatar;
    private readonly ChildProcessSupervisor? _supervisor;
    private readonly TempAttachmentTracker _tempTracker;
    private readonly ObservableCollection<ChatMessageItem> _messages = new();
    private readonly ObservableCollection<SessionSummaryItem> _sessions = new();
    private readonly ObservableCollection<ComposerAttachmentItem> _attachments = new();
    private readonly ObservableCollection<MemoryEntryItem> _memoryEntries = new();
    private readonly ObservableCollection<PendingMemoryItem> _pendingMemories = new();

    private SharedSettingsSnapshot _settingsSnap = new();
    private CyberdeckSection _activeSection = CyberdeckSection.Chat;
    private string? _activeSessionId;
    private string? _activeRequestId;
    private string? _latestTurnId;
    private string _latestTurnText = string.Empty;
    private bool _isStreamingTurn;
    private bool _isHistoryMutationInFlight;

    private void UpdateSessionControlsEnabled()
    {
        bool busy = _isStreamingTurn || _isHistoryMutationInFlight;
        SessionListBox.IsEnabled = !busy;
        NewChatButton.IsEnabled = !busy;
    }
    private bool _voiceActive;
    private bool _continuousVoiceActive;
    private bool _voskModelReady;
    private bool _voskDownloadInFlight;
    private bool _bgSpeechActive;
    private bool _realClose;
    private bool _initialized;
    private bool _loadingSettings;
    private bool _savingSettings;
    private bool _loadingMemory;
    private bool _suppressSessionSelection;
    private bool _isExpanded;
    private Rect _savedDockedBounds = new(0, 0, CyberdeckDockLayout.DefaultDockedWidth, CyberdeckDockLayout.DefaultDockedHeight);

    private readonly bool _autoDetectFirstRunEnglish;
    private bool _firstRunLangChecked;
    private int _lastMemoryTurns;
    private string _lastRelationshipLabel = string.Empty;

    public bool IsChatVisibleOnScreen =>
        IsVisible && WindowState != WindowState.Minimized && _activeSection == CyberdeckSection.Chat;

    public (string? TurnId, string Text, bool IsStreaming, bool IsSpeaking) GetActiveSpeechSnapshot() =>
        (_latestTurnId, _latestTurnText, _isStreamingTurn, _bgSpeechActive);

    public event Action? SnipRequested;
    public event Action? SettingsSaved;
    public event Action<string>? UiLanguageApplied;
    public event Action<bool?>? GameModeOverrideChanged;
    public event Action<string, string, bool>? ReplySpeechPreviewAvailable;
    public event Action<string?>? ActiveChatPreviewSynced;
    public event Action? CyberdeckHiddenOrMinimized;
    public event Action? StreamingTurnEnded;

    public MainWindow(
        DesktopSidecarConfig sidecar,
        BrainIpcClient brain,
        AvatarIpcClient avatar,
        ChildProcessSupervisor? supervisor = null,
        TempAttachmentTracker? tempTracker = null,
        bool autoDetectFirstRunEnglish = false)
    {
        _sidecar = sidecar;
        _brain = brain;
        _avatar = avatar;
        _supervisor = supervisor;
        _tempTracker = tempTracker ?? new TempAttachmentTracker();
        _autoDetectFirstRunEnglish = autoDetectFirstRunEnglish;

        InitializeComponent();

        Width = CyberdeckDockLayout.DefaultDockedWidth;
        Height = CyberdeckDockLayout.DefaultDockedHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left + 16, wa.Right - Width - 16);
        Top = Math.Max(wa.Top + 16, wa.Bottom - Height - 16);

        MessagesControl.ItemsSource = _messages;
        SessionListBox.ItemsSource = _sessions;
        AttachmentStrip.ItemsSource = _attachments;
        MemoryEntriesList.ItemsSource = _memoryEntries;
        PendingMemoryList.ItemsSource = _pendingMemories;
        _messages.CollectionChanged += (_, _) => UpdateEmptyChatVisibility();
        MemTurnsText.Text = UiStrings.F("Memory.Interactions", 0);
        MemCountText.Text = FormatFactCount(0);
        UpdateEmptyChatVisibility();
        SelectSection(CyberdeckSection.Chat);
    }

    public void PrepareForRealClose() => _realClose = true;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateMaximizedLayout();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        UpdateMaximizedLayout();
        if (WindowState == WindowState.Minimized)
        {
            CyberdeckHiddenOrMinimized?.Invoke();
        }
    }

    private void UpdateMaximizedLayout()
    {
        bool expanded = _isExpanded || WindowState == WindowState.Maximized;
        MaxGlyph.Data = Geometry.Parse(expanded ? "M 2 0 H 9 V 7 M 0 2 H 7 V 9 H 0 Z" : "M 0 0 H 9 V 9 H 0 Z");
        MaximizeBtn.ToolTip = expanded ? UiStrings.T("Header.RestoreTip") : UiStrings.T("Header.MaximizeTip");
    }

    public CyberdeckDockResult? DockNearAvatar(AvatarBoundsSnapshot? bounds)
    {
        _isExpanded = false;
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
        }

        if (bounds is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var dock = CyberdeckDockLayout.Compute(
                bounds,
                CyberdeckDockLayout.DefaultDockedWidth,
                CyberdeckDockLayout.DefaultDockedHeight,
                dpi.DpiScaleX,
                dpi.DpiScaleY);
            Width = dock.DeckWidth;
            Height = dock.DeckHeight;
            Left = dock.DeckLeft;
            Top = dock.DeckTop;
            _savedDockedBounds = new Rect(Left, Top, Width, Height);
            UpdateMaximizedLayout();
            return dock;
        }

        var wa = SystemParameters.WorkArea;
        Width = Math.Min(CyberdeckDockLayout.DefaultDockedWidth, Math.Max(720.0, wa.Width - 32.0));
        Height = Math.Min(CyberdeckDockLayout.DefaultDockedHeight, Math.Max(480.0, wa.Height - 32.0));
        Left = Math.Max(wa.Left + 16.0, wa.Right - Width - 24.0);
        Top = Math.Max(wa.Top + 16.0, wa.Bottom - Height - 24.0);
        _savedDockedBounds = new Rect(Left, Top, Width, Height);
        UpdateMaximizedLayout();
        return null;
    }

    public void AnimateDeckEntrance()
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        var slide = new System.Windows.Media.Animation.DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        DeckHull.BeginAnimation(OpacityProperty, fade);
        DeckSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    public void HideToCompanion(bool notifyHidden = true)
    {
        if (!IsVisible) return;
        Hide();
        if (notifyHidden)
        {
            CyberdeckHiddenOrMinimized?.Invoke();
        }
    }

    private static bool IsInsideInteractiveControl(DependencyObject? source)
    {
        var cur = source;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase
                || cur is System.Windows.Controls.ComboBox
                || cur is System.Windows.Controls.Primitives.TextBoxBase)
            {
                return true;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject)) return;
        if (e.ClickCount == 2)
        {
            ToggleExpandedLayout();
            return;
        }
        try
        {
            DragMove();
        }
        catch
        {
        }
    }

    private void ToggleExpandedLayout()
    {
        if (_isExpanded)
        {
            _isExpanded = false;
            Left = _savedDockedBounds.Left;
            Top = _savedDockedBounds.Top;
            Width = _savedDockedBounds.Width;
            Height = _savedDockedBounds.Height;
        }
        else
        {
            _savedDockedBounds = new Rect(Left, Top, Width, Height);
            _isExpanded = true;
            var dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX is >= 0.5 and <= 5.0 ? dpi.DpiScaleX : 1.0;
            double sy = dpi.DpiScaleY is >= 0.5 and <= 5.0 ? dpi.DpiScaleY : 1.0;
            var centerPhys = new System.Drawing.Point(
                (int)Math.Round((Left + Width * 0.5) * sx),
                (int)Math.Round((Top + Height * 0.5) * sy));
            var waPhys = System.Windows.Forms.Screen.FromPoint(centerPhys).WorkingArea;
            double waLeft = waPhys.Left / sx;
            double waTop = waPhys.Top / sy;
            double waWidth = waPhys.Width / sx;
            double waHeight = waPhys.Height / sy;
            double padX = Math.Min(8.0, waWidth * 0.05);
            double padY = Math.Min(8.0, waHeight * 0.05);
            Left = waLeft + padX;
            Top = waTop + padY;
            Width = Math.Max(320.0, waWidth - padX * 2.0);
            Height = Math.Max(320.0, waHeight - padY * 2.0);
        }
        UpdateMaximizedLayout();
    }

    public void RefreshLocalizedRuntimeStrings()
    {
        foreach (var msg in _messages)
        {
            msg.RefreshDisplayRole();
        }
        UpdateMaximizedLayout();
        ApplySnapshotToUi(_settingsSnap);
        if (!_voiceActive)
        {
            MicButton.Content = UiStrings.T("Chat.VoiceBtn");
        }
        UpdateWakeAndVoskUi();
        MemTurnsText.Text = UiStrings.F("Memory.Interactions", _lastMemoryTurns);
        MemCountText.Text = FormatFactCount(_memoryEntries.Count);
        if (string.IsNullOrWhiteSpace(_lastRelationshipLabel))
        {
            MemStageText.Text = UiStrings.T("Memory.DefaultStage");
        }
        else if (_activeSection == CyberdeckSection.Memory && _brain.IsConnected)
        {
            _ = LoadMemorySnapshotAsync();
        }
    }

    private static string FormatFactCount(int count) =>
        UiStrings.FormatCount(count, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount");

    public void SetBackgroundSpeechActive(bool speaking)
    {
        _bgSpeechActive = speaking;
        CancelButton.Visibility = (_activeRequestId is not null || _bgSpeechActive)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => HideToCompanion(notifyHidden: true);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) => ToggleExpandedLayout();

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => HideToCompanion(notifyHidden: true);

    private async void OnHeaderTtsToggleClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected) return;
        bool next = !_settingsSnap.TtsEnabled;
        try
        {
            await _brain.UpdateConfigAsync(new Dictionary<string, object?>
            {
                ["voice"] = new Dictionary<string, object?> { ["tts_enabled"] = next },
            }).ConfigureAwait(true);
            _settingsSnap.TtsEnabled = next;
            ApplySnapshotToUi(_settingsSnap);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.TtsToggleError", ex.Message));
        }
    }

    private void UpdateWakeAndVoskUi()
    {
        HeaderWakeToggleBtn.Content = _continuousVoiceActive ? UiStrings.T("Header.WakeOn") : UiStrings.T("Header.WakeOff");
        HeaderWakeToggleBtn.Foreground = _continuousVoiceActive
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
            : NavIdleFg;
        if (!_voskDownloadInFlight)
        {
            VoskModelStatusText.Text = _voskModelReady
                ? UiStrings.T("Settings.VoskReady")
                : UiStrings.T("Settings.VoskMissing");
            VoskModelStatusText.Foreground = _voskModelReady
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
            DownloadVoskButton.IsEnabled = !_voskModelReady;
            DownloadVoskButton.Visibility = _voskModelReady ? Visibility.Collapsed : Visibility.Visible;
        }
        if (!_continuousVoiceActive && !_voiceActive && !_voskDownloadInFlight)
        {
            MicIndicatorPill.Visibility = Visibility.Collapsed;
        }
    }

    private void SetMicIndicator(string label, System.Windows.Media.Color dotColor, string? tooltip = null)
    {
        MicIndicatorText.Text = label;
        MicIndicatorDot.Fill = new SolidColorBrush(dotColor);
        MicIndicatorPill.ToolTip = tooltip;
        MicIndicatorPill.Visibility = Visibility.Visible;
    }

    public void HandleVoiceStateEvent(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        string state = data.TryGetProperty("state", out var stP) && stP.ValueKind == JsonValueKind.String
            ? stP.GetString() ?? string.Empty
            : string.Empty;
        string source = data.TryGetProperty("source", out var srcP) && srcP.ValueKind == JsonValueKind.String
            ? srcP.GetString() ?? string.Empty
            : string.Empty;
        string processing = data.TryGetProperty("processing", out var prP) && prP.ValueKind == JsonValueKind.String
            ? prP.GetString() ?? string.Empty
            : string.Empty;

        switch (state)
        {
            case "standby":
                _continuousVoiceActive = true;
                UpdateWakeAndVoskUi();
                SetMicIndicator(
                    UiStrings.T("Header.MicLocalStandby"),
                    System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                    UiStrings.T("Header.MicTipLocal"));
                break;

            case "listening":
                SetMicIndicator(
                    UiStrings.T("Header.MicListening"),
                    System.Windows.Media.Color.FromRgb(0xFF, 0x2A, 0x6D),
                    UiStrings.T("Header.MicTipLocal"));
                break;

            case "transcribing":
                bool isLocal = string.Equals(processing, "local", StringComparison.OrdinalIgnoreCase);
                SetMicIndicator(
                    isLocal ? UiStrings.T("Header.MicSttLocal") : UiStrings.T("Header.MicSttCloud"),
                    isLocal
                        ? System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0)
                        : System.Windows.Media.Color.FromRgb(0xFB, 0xBF, 0x24),
                    isLocal ? UiStrings.T("Header.MicTipLocal") : UiStrings.T("Header.MicTipCloud"));
                break;

            case "downloading_model":
                int pct = data.TryGetProperty("percent", out var pctP)
                    && pctP.ValueKind == JsonValueKind.Number
                    && pctP.TryGetInt32(out var pv)
                    ? Math.Clamp(pv, 0, 100)
                    : 0;
                VoskDownloadProgress.Visibility = Visibility.Visible;
                VoskDownloadProgress.Value = pct;
                VoskModelStatusText.Text = UiStrings.F("Settings.VoskDownloading", pct);
                SetMicIndicator(
                    $"VOSK {pct}%",
                    System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8),
                    UiStrings.F("Settings.VoskDownloading", pct));
                break;

            case "wake_ready":
                if (data.TryGetProperty("text", out var wtP) && wtP.ValueKind == JsonValueKind.String)
                {
                    var wakeText = (wtP.GetString() ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(wakeText))
                    {
                        if (!_isStreamingTurn
                            && !_isHistoryMutationInFlight
                            && _activeRequestId is null)
                        {
                            _ = StreamChatTurnAsync(
                                wakeText,
                                source: "voice",
                                attachments: Array.Empty<ChatAttachment>(),
                                previewCallback: null);
                        }
                        else
                        {
                            InputBox.Text = string.IsNullOrWhiteSpace(InputBox.Text)
                                ? wakeText
                                : $"{InputBox.Text} {wakeText}";
                            InputBox.CaretIndex = InputBox.Text.Length;
                        }
                    }
                }
                break;

            case "idle":
                if (data.TryGetProperty("vosk_model_ready", out var vmP)
                    && (vmP.ValueKind == JsonValueKind.True || vmP.ValueKind == JsonValueKind.False))
                {
                    _voskModelReady = vmP.GetBoolean();
                }
                if (string.Equals(source, "wake", StringComparison.Ordinal))
                {
                    _continuousVoiceActive = false;
                }
                UpdateWakeAndVoskUi();
                if (_continuousVoiceActive && !string.Equals(source, "wake", StringComparison.Ordinal))
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
                else if (!_voiceActive && !_voskDownloadInFlight)
                {
                    MicIndicatorPill.Visibility = Visibility.Collapsed;
                }
                break;

            case "error":
                if (_continuousVoiceActive)
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
                else if (!_voiceActive && !_voskDownloadInFlight)
                {
                    MicIndicatorPill.Visibility = Visibility.Collapsed;
                }
                UpdateWakeAndVoskUi();
                break;
        }
    }

    private async void OnHeaderWakeToggleClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected) return;
        HeaderWakeToggleBtn.IsEnabled = false;
        try
        {
            if (_continuousVoiceActive)
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
                _continuousVoiceActive = false;
                UpdateWakeAndVoskUi();
                MicIndicatorPill.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (!_settingsSnap.WakeWordEnabled)
                {
                    await _brain.ToggleWakeWordAsync(true).ConfigureAwait(true);
                    _settingsSnap.WakeWordEnabled = true;
                    WakeWordCheck.IsChecked = true;
                }
                var resp = await _brain.StartVoiceAsync(mode: "continuous").ConfigureAwait(true);
                bool active = resp.Result.TryGetProperty("active", out var actP) && actP.ValueKind == JsonValueKind.True;
                _continuousVoiceActive = active;
                UpdateWakeAndVoskUi();
                if (active)
                {
                    SetMicIndicator(
                        UiStrings.T("Header.MicLocalStandby"),
                        System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
                        UiStrings.T("Header.MicTipLocal"));
                }
            }
        }
        catch (BrainRpcException rpcEx) when (string.Equals(rpcEx.Code, "vosk_model_missing", StringComparison.Ordinal))
        {
            AppendSystemNotice(UiStrings.T("Chat.WakeNeedModel"));
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.VoiceError", ex.Message));
        }
        finally
        {
            HeaderWakeToggleBtn.IsEnabled = true;
        }
    }

    private async void OnDownloadVoskClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected || _voskDownloadInFlight) return;
        _voskDownloadInFlight = true;
        DownloadVoskButton.IsEnabled = false;
        VoskDownloadProgress.Visibility = Visibility.Visible;
        VoskDownloadProgress.Value = 0;
        VoskModelStatusText.Text = UiStrings.F("Settings.VoskDownloading", 0);
        try
        {
            var resp = await _brain.DownloadVoiceModelAsync(
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state")
                    {
                        var payload = ev.Data.Clone();
                        Dispatcher.InvokeAsync(() => HandleVoiceStateEvent(payload));
                    }
                }).ConfigureAwait(true);
            bool ready = resp.Result.TryGetProperty("ready", out var rP) && rP.ValueKind == JsonValueKind.True;
            _voskModelReady = ready;
            if (ready)
            {
                AppendSystemNotice(UiStrings.T("Settings.VoskDownloadOk"));
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Settings.VoskDownloadErr", ex.Message));
        }
        finally
        {
            _voskDownloadInFlight = false;
            VoskDownloadProgress.Visibility = Visibility.Collapsed;
            UpdateWakeAndVoskUi();
            if (!_continuousVoiceActive && !_voiceActive)
            {
                MicIndicatorPill.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _sidecar.WindowWidth = Width;
        _sidecar.WindowHeight = Height;
        _sidecar.WindowLeft = Left;
        _sidecar.WindowTop = Top;
        DesktopSidecarStore.Save(_sidecar);

        if (!_realClose)
        {
            e.Cancel = true;
            Hide();
            CyberdeckHiddenOrMinimized?.Invoke();
        }
    }

    private void EmitActiveChatPreview()
    {
        var lastCapri = _messages.LastOrDefault(m => string.Equals(m.Role, "Capri", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(m.Text));
        ActiveChatPreviewSynced?.Invoke(lastCapri?.Text);
    }

    private void UpdateEmptyChatVisibility()
    {
        EmptyChatOverlay.Visibility = _messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SelectSection(CyberdeckSection section, bool reloadIfSettings = true)
    {
        bool changed = _activeSection != section;
        _activeSection = section;
        ChatSectionView.Visibility = section == CyberdeckSection.Chat ? Visibility.Visible : Visibility.Collapsed;
        HubSectionView.Visibility = section == CyberdeckSection.Hub ? Visibility.Visible : Visibility.Collapsed;
        MemorySectionView.Visibility = section == CyberdeckSection.Memory ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionView.Visibility = section == CyberdeckSection.Settings ? Visibility.Visible : Visibility.Collapsed;

        if (changed)
        {
            UIElement activeView = section switch
            {
                CyberdeckSection.Chat => ChatSectionView,
                CyberdeckSection.Hub => HubSectionView,
                CyberdeckSection.Memory => MemorySectionView,
                _ => SettingsSectionView,
            };
            AnimateSectionEntrance(activeView);
        }

        HighlightNavButton(NavChatBtn, section == CyberdeckSection.Chat);
        HighlightNavButton(NavHubBtn, section == CyberdeckSection.Hub);
        HighlightNavButton(NavMemoryBtn, section == CyberdeckSection.Memory);
        HighlightNavButton(NavSettingsBtn, section == CyberdeckSection.Settings);

        if (reloadIfSettings && section == CyberdeckSection.Settings && _brain.IsConnected)
        {
            _ = SafeLoadSettingsAsync();
        }
        else if (section == CyberdeckSection.Memory && _brain.IsConnected)
        {
            _ = LoadMemorySnapshotAsync();
        }
    }

    private static void AnimateSectionEntrance(UIElement view)
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
        var shift = new TranslateTransform(0, 8);
        view.RenderTransform = shift;
        view.BeginAnimation(OpacityProperty, fade);
        shift.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    private async Task SafeLoadSettingsAsync()
    {
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusLoadError", ex.Message);
        }
    }

    public async Task RefreshOnShowAsync()
    {
        if (!_brain.IsConnected) return;
        try
        {
            if (!_initialized)
            {
                await InitializeAfterBrainReadyAsync().ConfigureAwait(true);
                return;
            }
            if (_activeSection == CyberdeckSection.Settings)
            {
                await LoadSettingsFromBrainAsync().ConfigureAwait(true);
            }
            else if (_activeSection == CyberdeckSection.Memory)
            {
                await LoadMemorySnapshotAsync().ConfigureAwait(true);
            }
            else if (_activeSection == CyberdeckSection.Chat)
            {
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
                if (_messages.Count == 0 && _sessions.Count > 0 && _activeSessionId is null)
                {
                    SessionListBox.SelectedIndex = 0;
                }
            }
        }
        catch
        {
        }
    }

    private static void HighlightNavButton(System.Windows.Controls.Button btn, bool active)
    {
        btn.Tag = active ? "active" : null;
        btn.Background = active ? NavActiveBg : System.Windows.Media.Brushes.Transparent;
        btn.BorderBrush = active ? NavActiveBorder : System.Windows.Media.Brushes.Transparent;
        btn.Foreground = active ? System.Windows.Media.Brushes.White : NavIdleFg;
    }

    private static void HighlightChip(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? ChipActiveBg : ChipIdleBg;
        btn.BorderBrush = active ? ChipActiveBorder : ChipIdleBorder;
        btn.Foreground = active ? System.Windows.Media.Brushes.White : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE2, 0xE8, 0xF0));
    }

    private void OnNavChatClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Chat);
    private void OnNavHubClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Hub);
    private void OnNavMemoryClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Memory);
    private void OnNavSettingsClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Settings);

    public void UpdateChildStatus(ManagedChildKind kind, ManagedChildState state, string? detail)
    {
        var label = string.IsNullOrWhiteSpace(detail) ? $"{kind}: {state}" : $"{kind}: {state} ({detail})";
        var dotColor = state switch
        {
            ManagedChildState.Running => System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0),
            ManagedChildState.Faulted or ManagedChildState.Stopped => System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44),
            _ => System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B),
        };
        var brush = new SolidColorBrush(dotColor);
        if (kind == ManagedChildKind.Brain)
        {
            BrainStatusDot.Fill = brush;
            BrainStatusPill.ToolTip = label;
            HubBrainDetail.Text = string.IsNullOrWhiteSpace(detail) ? state.ToString() : $"{state} ({detail})";
        }
        else
        {
            AvatarStatusDot.Fill = brush;
            AvatarStatusPill.ToolTip = label;
            HubAvatarDetail.Text = string.IsNullOrWhiteSpace(detail) ? state.ToString() : $"{state} ({detail})";
        }
    }

    public void UpdateGameModeVisual(bool? overrideState)
    {
        HighlightChip(HubGmAutoBtn, overrideState is null);
        HighlightChip(HubGmOnBtn, overrideState == true);
        HighlightChip(HubGmOffBtn, overrideState == false);
    }

    public void AppendSystemNotice(string text)
    {
        _messages.Add(new ChatMessageItem { Role = "System", Text = text });
        FeedScroll.ScrollToEnd();
    }

    public void AttachFilePath(string filePath, string? kindOverride = null, bool isTemp = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        if (_attachments.Count >= MaxAttachments ||
            _attachments.Any(a => string.Equals(a.FullPath, filePath, StringComparison.OrdinalIgnoreCase)))
        {
            if (isTemp) _tempTracker.DiscardTempFile(filePath);
            return;
        }
        if (isTemp) _tempTracker.RegisterTempFile(filePath);

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var kind = kindOverride ?? (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" ? "image" : "file");
        var prefix = kind == "image" ? "IMG" : "FILE";
        _attachments.Add(new ComposerAttachmentItem($"{prefix}: {Path.GetFileName(filePath)}", filePath, kind));
    }

    public async Task InitializeAfterBrainReadyAsync()
    {
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: true).ConfigureAwait(true);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (_messages.Count == 0 && _sessions.Count > 0 && _activeSessionId is null)
            {
                SessionListBox.SelectedIndex = 0;
            }
            else
            {
                EmitActiveChatPreview();
            }
            _initialized = true;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.LoadBrainError", ex.Message));
        }
    }

    private async Task LoadSettingsFromBrainAsync(bool syncAvatar = false)
    {
        if (_loadingSettings || _savingSettings) return;
        _loadingSettings = true;
        try
        {
            var cfgResp = await _brain.GetConfigAsync().ConfigureAwait(true);
            if (!cfgResp.Result.TryGetProperty("config", out var cfgObj)) return;

            _settingsSnap = ConfigPatchBuilder.FromBrainConfig(cfgObj);
            if (cfgResp.Result.TryGetProperty("vosk_model_ready", out var vmrP)
                && (vmrP.ValueKind == JsonValueKind.True || vmrP.ValueKind == JsonValueKind.False))
            {
                _voskModelReady = vmrP.GetBoolean();
            }
            if (cfgResp.Result.TryGetProperty("continuous_voice_active", out var cvaP)
                && (cvaP.ValueKind == JsonValueKind.True || cvaP.ValueKind == JsonValueKind.False))
            {
                _continuousVoiceActive = cvaP.GetBoolean();
            }

            bool firstRunFallbackKeepEn = false;
            if (_autoDetectFirstRunEnglish && !_firstRunLangChecked)
            {
                if (string.Equals(UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage), "ru", StringComparison.Ordinal))
                {
                    try
                    {
                        await _brain.UpdateConfigAsync(new Dictionary<string, object?>
                        {
                            ["ui"] = new Dictionary<string, object?> { ["language"] = "en" },
                            ["voice"] = new Dictionary<string, object?> { ["stt_language"] = "en" },
                        }).ConfigureAwait(true);
                        _settingsSnap.UiLanguage = "en";
                        _settingsSnap.SttLanguage = "en";
                        _firstRunLangChecked = true;
                    }
                    catch
                    {
                        // Do not flip first-run EN user back to RU or persist "ru" in sidecar on transient RPC error.
                        _settingsSnap.UiLanguage = "en";
                        firstRunFallbackKeepEn = true;
                    }
                }
                else
                {
                    _firstRunLangChecked = true;
                }
            }

            if (!firstRunFallbackKeepEn)
            {
                UiLanguageApplied?.Invoke(_settingsSnap.UiLanguage);
            }
            ApplySnapshotToUi(_settingsSnap);

            if (syncAvatar)
            {
                try
                {
                    await _avatar.SendConfigSyncAsync(
                        avatarLayer: _settingsSnap.AvatarLayer,
                        uiLanguage: _settingsSnap.UiLanguage,
                        companionMode: _settingsSnap.CompanionMode,
                        physicsEnabled: _settingsSnap.PhysicsEnabled,
                        gameModeEnabled: _settingsSnap.GameModeEnabled,
                        reducedMotion: _settingsSnap.ReducedMotion,
                        autoAvatarPoses: _settingsSnap.AutoAvatarPoses,
                        autonomousLifeEnabled: _settingsSnap.AutonomousLife).ConfigureAwait(true);
                }
                catch
                {
                }
            }
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private void ApplySnapshotToUi(SharedSettingsSnapshot snap)
    {
        var policyUpper = snap.ToolPolicy.ToUpperInvariant();
        PolicyBadgeText.Text = policyUpper;
        PolicyBadgePill.ToolTip = UiStrings.F("Header.PolicyTipValue", policyUpper);
        ModelBadgeText.Text = string.IsNullOrWhiteSpace(snap.LlmModel) ? snap.LlmProvider : snap.LlmModel;
        var voiceSummary = $"{(snap.TtsEnabled ? snap.TtsEngine : UiStrings.T("Chat.TtsDisabledShort"))} · STT {snap.SttMode}";
        HubVoiceSummary.Text = voiceSummary;
        SidebarVoiceText.Text = voiceSummary;
        SidebarModeText.Text = snap.CompanionMode.ToUpperInvariant();
        HeaderTtsToggleBtn.Content = snap.TtsEnabled ? UiStrings.T("Header.TtsOn") : UiStrings.T("Header.TtsOff");
        HeaderTtsToggleBtn.Foreground = snap.TtsEnabled
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
            : NavIdleFg;
        UpdateWakeAndVoskUi();
        SelectLayerCombo(snap.AvatarLayer);
        HighlightHubMode(snap.CompanionMode);

        // Settings form fields
        SelectComboValue(LlmProviderCombo, snap.LlmProvider);
        LlmBaseUrlBox.Text = snap.LlmBaseUrl;
        LlmModelBox.Text = snap.LlmModel;
        LlmTempBox.Text = snap.LlmTemperature.ToString(CultureInfo.InvariantCulture);
        LlmMaxTokensBox.Text = snap.LlmMaxTokens.ToString(CultureInfo.InvariantCulture);

        TtsEnabledCheck.IsChecked = snap.TtsEnabled;
        SelectComboValue(TtsEngineCombo, snap.TtsEngine);
        SelectComboValue(SttModeCombo, snap.SttMode);
        SelectComboValue(SttLangCombo, snap.SttLanguage);
        WakeWordCheck.IsChecked = snap.WakeWordEnabled;
        BargeInCheck.IsChecked = snap.BargeInEnabled;

        VisionEnabledCheck.IsChecked = snap.VisionEnabled;
        SelectComboValue(VisionProviderCombo, snap.VisionProvider);
        VisionModelBox.Text = snap.VisionModel;
        CompanionNameBox.Text = snap.CompanionName;
        UserNameBox.Text = snap.UserName;
        SelectComboValue(CompanionModeCombo, snap.CompanionMode);
        ProactiveCheck.IsChecked = snap.ProactiveEnabled;

        SelectComboValue(UiLangCombo, snap.UiLanguage);
        SelectComboValue(PolicyCombo, snap.ToolPolicy);
        SelectComboValue(AvatarLayerCombo, snap.AvatarLayer);
        AllowReadShellCheck.IsChecked = snap.AllowShellReadOnly;
        PhysicsCheck.IsChecked = snap.PhysicsEnabled;
        GameModeCheck.IsChecked = snap.GameModeEnabled;
        ReducedMotionCheck.IsChecked = snap.ReducedMotion;
        AutoPosesCheck.IsChecked = snap.AutoAvatarPoses;
        AutonomousCheck.IsChecked = snap.AutonomousLife;

        SelectComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
        HeartbeatBox.Text = _sidecar.HeartbeatMs.ToString(CultureInfo.InvariantCulture);
        OpenDeckOnStartupCheck.IsChecked = _sidecar.OpenCyberdeckOnStartup;
        GlobalHotkeysCheck.IsChecked = _sidecar.GlobalHotkeysEnabled;
        AutoAvatarCheck.IsChecked = _sidecar.AutoStartAvatar;
    }

    private void HighlightHubMode(string mode)
    {
        HighlightChip(HubModeNormalBtn, string.Equals(mode, "normal", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModeFocusBtn, string.Equals(mode, "focus", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModeQuietBtn, string.Equals(mode, "quiet", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModePlayfulBtn, string.Equals(mode, "playful", StringComparison.OrdinalIgnoreCase));
    }

    private static void SelectComboValue(System.Windows.Controls.ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi &&
                string.Equals(cbi.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string ReadComboValue(System.Windows.Controls.ComboBox combo, string fallback) =>
        combo.SelectedItem is ComboBoxItem cbi ? (cbi.Content?.ToString() ?? fallback) : fallback;

    private void SelectLayerCombo(string layer) => SelectComboValue(LayerCombo, layer);

    private async Task RefreshSessionsAsync(string? query = null)
    {
        var resp = await _brain.ListSessionsAsync(40, string.IsNullOrWhiteSpace(query) ? null : query).ConfigureAwait(true);
        _suppressSessionSelection = true;
        try
        {
            _sessions.Clear();
            if (resp.Result.TryGetProperty("sessions", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idP) ? idP.GetString() ?? "" : "";
                    var title = item.TryGetProperty("title", out var tP)
                        ? tP.GetString() ?? UiStrings.T("Chat.DefaultSessionTitle")
                        : UiStrings.T("Chat.DefaultSessionTitle");
                    int turnCount = item.TryGetProperty("turn_count", out var tcP)
                        && tcP.ValueKind == JsonValueKind.Number
                        && tcP.TryGetInt32(out var tcV)
                        ? tcV
                        : 0;
                    if (!string.IsNullOrEmpty(id))
                    {
                        _sessions.Add(new SessionSummaryItem(id, title, turnCount));
                    }
                }
            }
            if (!string.IsNullOrEmpty(_activeSessionId))
            {
                var match = _sessions.FirstOrDefault(s => s.Id == _activeSessionId);
                SessionListBox.SelectedItem = match;
            }
        }
        finally
        {
            _suppressSessionSelection = false;
        }
    }

    private async void OnSessionSearchChanged(object sender, TextChangedEventArgs e)
    {
        SessionSearchPlaceholder.Visibility = string.IsNullOrEmpty(SessionSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (!_initialized) return;
        try
        {
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch
        {
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        InputPlaceholder.Visibility = string.IsNullOrEmpty(InputBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnSessionSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSessionSelection || SessionListBox.SelectedItem is not SessionSummaryItem sel) return;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null)
        {
            _suppressSessionSelection = true;
            try
            {
                SessionListBox.SelectedItem = _sessions.FirstOrDefault(s => s.Id == _activeSessionId);
            }
            finally
            {
                _suppressSessionSelection = false;
            }
            return;
        }
        try
        {
            var resp = await _brain.LoadSessionAsync(sel.Id).ConfigureAwait(true);
            _activeSessionId = sel.Id;
            _messages.Clear();
            foreach (var entry in BrainEventParsers.ParseSessionTurns(resp.Result))
            {
                _messages.Add(ChatMessageItem.CreateFromFeedEntry(entry));
            }
            FeedScroll.ScrollToEnd();
            EmitActiveChatPreview();
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.LoadSessionError", ex.Message));
        }
    }

    private bool _isSessionRenameInFlight;

    private void BeginSessionRename(SessionSummaryItem item)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        foreach (var other in _sessions)
        {
            if (!ReferenceEquals(other, item) && other.IsRenaming)
            {
                var otherDraft = (other.DraftTitle ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(otherDraft) && !string.Equals(otherDraft, other.Title, StringComparison.Ordinal))
                {
                    _ = CommitSessionRenameAsync(other);
                    return;
                }
                other.IsRenaming = false;
            }
        }
        item.DraftTitle = item.Title;
        item.IsRenaming = true;
    }

    private void OnRenameSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button { Tag: string sid }) return;
        var item = _sessions.FirstOrDefault(s => s.Id == sid);
        if (item is not null) BeginSessionRename(item);
    }

    private void OnSessionTitleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        if (sender is FrameworkElement { DataContext: SessionSummaryItem item })
        {
            e.Handled = true;
            BeginSessionRename(item);
        }
    }

    private void OnSessionRenameBoxVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                tb.Focus();
                tb.SelectAll();
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private async void OnSessionRenameBoxKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { DataContext: SessionSummaryItem item }) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            item.IsRenaming = false;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await CommitSessionRenameAsync(item).ConfigureAwait(true);
        }
    }

    private async void OnSessionRenameBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { DataContext: SessionSummaryItem item }) return;
        if (!item.IsRenaming) return;
        await CommitSessionRenameAsync(item).ConfigureAwait(true);
    }

    private async Task CommitSessionRenameAsync(SessionSummaryItem item)
    {
        if (!item.IsRenaming) return;
        if (_isSessionRenameInFlight) return;
        var newTitle = string.Join(" ", (item.DraftTitle ?? string.Empty).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

        if (string.IsNullOrWhiteSpace(newTitle) || string.Equals(newTitle, item.Title, StringComparison.Ordinal))
        {
            item.IsRenaming = false;
            return;
        }
        if (newTitle.Length > 80) newTitle = newTitle[..80].Trim();
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null)
        {
            AppendSystemNotice(UiStrings.F("Chat.RenameSessionError", "busy"));
            return;
        }

        item.IsRenaming = false;
        _isSessionRenameInFlight = true;
        try
        {
            var resp = await _brain.RenameSessionAsync(item.Id, newTitle).ConfigureAwait(true);
            var serverTitle = resp.Result.TryGetProperty("title", out var tEl) && tEl.ValueKind == JsonValueKind.String
                ? tEl.GetString()
                : newTitle;
            item.Title = string.IsNullOrWhiteSpace(serverTitle) ? newTitle : serverTitle;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.RenameSessionError", ex.Message));
        }
        finally
        {
            _isSessionRenameInFlight = false;
        }
    }

    private async void OnDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        if (sender is not System.Windows.Controls.Button { Tag: string sid }) return;
        try
        {
            var resp = await _brain.DeleteSessionAsync(sid).ConfigureAwait(true);
            string? nextSid = resp.Result.TryGetProperty("next_session_id", out var nextProp) && nextProp.ValueKind == JsonValueKind.String
                ? nextProp.GetString()
                : null;

            bool deletedActiveOrImplicit = string.Equals(_activeSessionId, sid, StringComparison.Ordinal)
                || string.IsNullOrEmpty(_activeSessionId);

            if (deletedActiveOrImplicit)
            {
                _activeSessionId = null;
                _messages.Clear();
            }

            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);

            if (_sessions.Count == 0)
            {
                _activeSessionId = null;
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
            }
            else if (deletedActiveOrImplicit)
            {
                var target = !string.IsNullOrEmpty(nextSid)
                    ? _sessions.FirstOrDefault(s => s.Id == nextSid) ?? _sessions[0]
                    : _sessions[0];
                SessionListBox.SelectedItem = target;
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.DeleteSessionError", ex.Message));
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e) => await CreateNewSessionAsync().ConfigureAwait(true);

    private async Task CreateNewSessionAsync()
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _isSessionRenameInFlight || _activeRequestId is not null) return;
        // Reuse the current empty chat or an existing empty draft instead of spawning infinite empty chats
        if (!string.IsNullOrEmpty(_activeSessionId) && _messages.Count == 0)
        {
            SelectSection(CyberdeckSection.Chat);
            InputBox.Focus();
            return;
        }
        var existingEmpty = _sessions.FirstOrDefault(s => s.TurnCount == 0);
        if (existingEmpty is not null)
        {
            SelectSection(CyberdeckSection.Chat);
            SessionListBox.SelectedItem = existingEmpty;
            InputBox.Focus();
            return;
        }
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.CreateSessionAsync(UiStrings.T("Chat.NewSessionTitle")).ConfigureAwait(true);
            if (resp.Result.TryGetProperty("session", out var sObj) &&
                sObj.TryGetProperty("id", out var idP))
            {
                _activeSessionId = idP.GetString();
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
                InputBox.Focus();
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.CreateSessionError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    private void OnStarterPromptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } || string.IsNullOrWhiteSpace(tag))
        {
            return;
        }
        var prompt = tag switch
        {
            "starter1" => UiStrings.T("Chat.Starter1Prompt"),
            "starter2" => UiStrings.T("Chat.Starter2Prompt"),
            _ => tag,
        };
        InputBox.Text = prompt;
        _ = SendCurrentInputAsync();
    }

    private async void OnLayerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || LayerCombo.SelectedItem is not ComboBoxItem item) return;
        var layer = item.Content?.ToString();
        if (!string.IsNullOrWhiteSpace(layer))
        {
            await _avatar.SendConfigSyncAsync(avatarLayer: layer).ConfigureAwait(true);
        }
    }

    private void OnDoctorClick(object sender, RoutedEventArgs e) => _ = RunDoctorFromHostAsync();

    public async Task RunDoctorFromHostAsync()
    {
        SelectSection(CyberdeckSection.Chat);
        try
        {
            var doc = await _brain.RunDoctorAsync().ConfigureAwait(true);
            var md = doc.Result.TryGetProperty("markdown", out var mdP) ? mdP.GetString() ?? "OK" : "OK";
            AppendSystemNotice(md);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.DoctorError", ex.Message));
        }
    }

    // =========================================================================
    // CONTROL HUB HANDLERS
    // =========================================================================

    public void ApplyExternalCompanionMode(string mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return;
        var clean = mode.Trim().ToLowerInvariant();
        _settingsSnap.CompanionMode = clean;
        HighlightHubMode(clean);
        SidebarModeText.Text = clean.ToUpperInvariant();
        SelectComboValue(CompanionModeCombo, clean);
    }

    private async void OnHubModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string mode }) return;
        try
        {
            await _brain.UpdateConfigAsync(new Dictionary<string, object?>
            {
                ["companion"] = new Dictionary<string, object?> { ["mode"] = mode },
            }).ConfigureAwait(true);
            await _avatar.SendConfigSyncAsync(companionMode: mode).ConfigureAwait(true);
            _settingsSnap.CompanionMode = mode;
            HighlightHubMode(mode);
            SidebarModeText.Text = mode.ToUpperInvariant();
            SelectComboValue(CompanionModeCombo, mode);
            HubStatusText.Text = UiStrings.F("Hub.StatusModeSwitched", mode);
        }
        catch (Exception ex)
        {
            HubStatusText.Text = UiStrings.F("Hub.StatusModeError", ex.Message);
        }
    }

    private async void OnHubFocusTimerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string secStr } ||
            !double.TryParse(secStr, out double seconds))
        {
            return;
        }
        bool ok = await _avatar.SendFocusTimerAsync(
            seconds > 0 ? "start" : "stop",
            seconds: seconds > 0 ? seconds : null).ConfigureAwait(true);
        HubStatusText.Text = ok
            ? (seconds > 0
                ? UiStrings.F("Hub.StatusFocusStarted", Math.Round(seconds / 60.0))
                : UiStrings.T("Hub.StatusFocusStopped"))
            : UiStrings.T("Hub.StatusAvatarOffline");
    }

    private async void OnHubGameModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag }) return;
        bool? ov = tag switch
        {
            "on" => true,
            "off" => false,
            _ => null,
        };
        bool ok = await _avatar.SendPowerSaverAsync(overrideValue: ov, reason: "user").ConfigureAwait(true);
        UpdateGameModeVisual(ov);
        GameModeOverrideChanged?.Invoke(ov);
        HubStatusText.Text = ok
            ? UiStrings.F("Hub.StatusGameMode", tag)
            : UiStrings.T("Hub.StatusAvatarOffline");
    }

    private async void OnHubTeleportWindowClick(object sender, RoutedEventArgs e)
    {
        bool ok = await _avatar.SendLocomotionAsync("teleport_window").ConfigureAwait(true);
        HubStatusText.Text = ok ? UiStrings.T("Hub.StatusTeleportSent") : UiStrings.T("Hub.StatusAvatarNoResponse");
    }

    private async void OnHubHomeClick(object sender, RoutedEventArgs e)
    {
        bool ok = await _avatar.SendLocomotionAsync("home").ConfigureAwait(true);
        HubStatusText.Text = ok ? UiStrings.T("Hub.StatusReturningHome") : UiStrings.T("Hub.StatusAvatarNoResponse");
    }

    private async void OnHubRestartBrainClick(object sender, RoutedEventArgs e)
    {
        if (_supervisor is null) return;
        var btn = sender as System.Windows.Controls.Button;
        if (btn is not null) btn.IsEnabled = false;
        HubStatusText.Text = UiStrings.T("Hub.StatusRestartingBrain");
        try
        {
            await _supervisor.RestartChildAsync(ManagedChildKind.Brain).ConfigureAwait(true);
            await _brain.ReconnectAsync(1200).ConfigureAwait(true);
            await InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            HubStatusText.Text = UiStrings.T("Hub.StatusBrainRestarted");
        }
        catch (Exception ex)
        {
            HubStatusText.Text = UiStrings.F("Hub.StatusBrainRestartError", ex.Message);
        }
        finally
        {
            if (btn is not null) btn.IsEnabled = true;
        }
    }

    private async void OnHubRestartAvatarClick(object sender, RoutedEventArgs e)
    {
        if (_supervisor is null) return;
        await _supervisor.RestartChildAsync(ManagedChildKind.Avatar).ConfigureAwait(true);
        HubStatusText.Text = UiStrings.T("Hub.StatusAvatarRestartRequested");
    }

    private async void OnHubDoctorClick(object sender, RoutedEventArgs e)
    {
        await RunDoctorFromHostAsync().ConfigureAwait(true);
        HubStatusText.Text = UiStrings.T("Hub.StatusDoctorDone");
    }

    private async void OnHubBugReportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var bug = await _brain.RunBugReportAsync().ConfigureAwait(true);
            var report = bug.Result.TryGetProperty("report", out var rP) ? rP.GetString() ?? "" : "";
            var path = bug.Result.TryGetProperty("report_path", out var pP) ? pP.GetString() ?? "" : "";
            if (!string.IsNullOrEmpty(report))
            {
                System.Windows.Clipboard.SetText(report);
            }
            HubStatusText.Text = string.IsNullOrEmpty(path)
                ? UiStrings.T("Hub.StatusBugCopied")
                : UiStrings.F("Hub.StatusBugCopiedSaved", path);
        }
        catch (Exception ex)
        {
            HubStatusText.Text = UiStrings.F("Hub.StatusBugError", ex.Message);
        }
    }

    // =========================================================================
    // MEMORY, EMOTIONS & RESET HANDLERS
    // =========================================================================

    private async Task LoadMemorySnapshotAsync()
    {
        if (_loadingMemory || !_brain.IsConnected) return;
        _loadingMemory = true;
        try
        {
            var resp = await _brain.GetMemorySnapshotAsync().ConfigureAwait(true);
            if (resp.Result.TryGetProperty("emotions", out var emo) && emo.ValueKind == JsonValueKind.Object)
            {
                var mood = emo.TryGetProperty("mood", out var mP) ? (mP.GetString() ?? "neutral") : "neutral";
                int trust = emo.TryGetProperty("trust", out var tP) && tP.TryGetInt32(out var tv) ? tv : 25;
                int irr = emo.TryGetProperty("irritation", out var iP) && iP.TryGetInt32(out var iv) ? iv : 0;
                int turns = emo.TryGetProperty("interaction_counter", out var cP) && cP.TryGetInt32(out var cv) ? cv : 0;
                var label = emo.TryGetProperty("relationship_label", out var lP) ? (lP.GetString() ?? "") : "";

                _lastMemoryTurns = turns;
                _lastRelationshipLabel = label;

                MemMoodText.Text = mood.ToUpperInvariant();
                MemTurnsText.Text = UiStrings.F("Memory.Interactions", turns);
                MemTrustValueText.Text = trust.ToString(CultureInfo.InvariantCulture);
                MemStageText.Text = string.IsNullOrWhiteSpace(label) ? UiStrings.T("Memory.DefaultStage") : label;
                double trustFrac = Math.Clamp((trust + 100.0) / 200.0, 0.02, 1.0);
                MemTrustBar.Width = Math.Round(trustFrac * 210.0);

                MemIrritationValueText.Text = $"{irr} / 100";
                double irrFrac = Math.Clamp(irr / 100.0, 0.02, 1.0);
                MemIrritationBar.Width = Math.Round(irrFrac * 210.0);
            }

            _memoryEntries.Clear();
            if (resp.Result.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in entries.EnumerateArray())
                {
                    var key = item.TryGetProperty("key", out var kP) ? (kP.GetString() ?? "") : "";
                    var fact = item.TryGetProperty("fact", out var fP) ? (fP.GetString() ?? "") : "";
                    var cat = item.TryGetProperty("category", out var cP) ? (cP.GetString() ?? "general") : "general";
                    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(fact))
                    {
                        _memoryEntries.Add(new MemoryEntryItem(key, fact, cat));
                    }
                }
            }
            MemCountText.Text = FormatFactCount(_memoryEntries.Count);
            EmptyMemoryText.Visibility = _memoryEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _pendingMemories.Clear();
            if (resp.Result.TryGetProperty("pending", out var pend) && pend.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in pend.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idP) ? (idP.GetString() ?? "") : "";
                    var key = item.TryGetProperty("key", out var kP) ? (kP.GetString() ?? "") : "";
                    var fact = item.TryGetProperty("fact", out var fP) ? (fP.GetString() ?? "") : "";
                    var cat = item.TryGetProperty("category", out var cP) ? (cP.GetString() ?? "general") : "general";
                    if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(fact))
                    {
                        _pendingMemories.Add(new PendingMemoryItem(id, key, fact, cat));
                    }
                }
            }
            PendingMemoryCard.Visibility = _pendingMemories.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusLoadError", ex.Message);
        }
        finally
        {
            _loadingMemory = false;
        }
    }

    private void OnNewMemoryTextChanged(object sender, TextChangedEventArgs e)
    {
        NewMemoryPlaceholder.Visibility = string.IsNullOrEmpty(NewMemoryFactBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnMemoryRefreshClick(object sender, RoutedEventArgs e) => _ = LoadMemorySnapshotAsync();

    private async void OnAddMemoryClick(object sender, RoutedEventArgs e)
    {
        var fact = NewMemoryFactBox.Text.Trim();
        if (string.IsNullOrEmpty(fact)) return;
        var cat = ReadComboValue(NewMemoryCategoryCombo, "general");
        try
        {
            await _brain.UpsertMemoryAsync(fact, category: cat, importance: 3).ConfigureAwait(true);
            NewMemoryFactBox.Clear();
            MemoryStatusText.Text = UiStrings.T("Memory.StatusFactSaved");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusFactSaveError", ex.Message);
        }
    }

    private async void OnDeleteMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string key }) return;
        try
        {
            await _brain.DeleteMemoryAsync(key).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusFactDeleted");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusFactDeleteError", ex.Message);
        }
    }

    private async void OnApprovePendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: true).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusApproved");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusApproveError", ex.Message);
        }
    }

    private async void OnRejectPendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: false).ConfigureAwait(true);
            MemoryStatusText.Text = UiStrings.T("Memory.StatusRejected");
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusRejectError", ex.Message);
        }
    }

    private async void OnResetCompanionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string scope }) return;
        var (title, prompt) = scope switch
        {
            "emotions" => (UiStrings.T("Memory.ResetEmotionsTitle"), UiStrings.T("Memory.ResetEmotionsPrompt")),
            "memory" => (UiStrings.T("Memory.ResetMemoryTitle"), UiStrings.T("Memory.ResetMemoryPrompt")),
            "sessions" => (UiStrings.T("Memory.ResetSessionsTitle"), UiStrings.T("Memory.ResetSessionsPrompt")),
            _ => (UiStrings.T("Memory.ResetFullTitle"), UiStrings.T("Memory.ResetFullPrompt")),
        };

        var confirm = System.Windows.MessageBox.Show(
            this,
            prompt,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await _brain.ResetCompanionAsync(scope).ConfigureAwait(true);
            if (scope is "sessions" or "full")
            {
                _activeSessionId = null;
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            }
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
            MemoryStatusText.Text = scope switch
            {
                "emotions" => UiStrings.T("Memory.StatusResetEmotions"),
                "memory" => UiStrings.T("Memory.StatusResetMemory"),
                "sessions" => UiStrings.T("Memory.StatusResetSessions"),
                _ => UiStrings.T("Memory.StatusResetFull"),
            };
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = UiStrings.F("Memory.StatusResetError", ex.Message);
        }
    }

    // =========================================================================
    // EMBEDDED SETTINGS HANDLERS
    // =========================================================================

    private async void OnReloadSettingsClick(object sender, RoutedEventArgs e)
    {
        SettingsStatusText.Text = UiStrings.T("Settings.StatusLoading");
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
            SettingsStatusText.Text = UiStrings.T("Settings.StatusReloaded");
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusLoadError", ex.Message);
        }
    }

    private async void OnSaveSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_savingSettings) return;
        _savingSettings = true;
        SaveSettingsButton.IsEnabled = false;
        SettingsStatusText.Text = UiStrings.T("Settings.StatusSaving");

        try
        {
            _settingsSnap.LlmProvider = ReadComboValue(LlmProviderCombo, _settingsSnap.LlmProvider);
            _settingsSnap.LlmBaseUrl = LlmBaseUrlBox.Text.Trim();
            _settingsSnap.LlmModel = LlmModelBox.Text.Trim();
            if (double.TryParse(LlmTempBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
                _settingsSnap.LlmTemperature = Math.Clamp(temp, 0.0, 2.0);
            if (int.TryParse(LlmMaxTokensBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTok))
                _settingsSnap.LlmMaxTokens = Math.Clamp(maxTok, 64, 131_072);

            _settingsSnap.TtsEnabled = TtsEnabledCheck.IsChecked == true;
            _settingsSnap.TtsEngine = ReadComboValue(TtsEngineCombo, _settingsSnap.TtsEngine);
            _settingsSnap.SttMode = ReadComboValue(SttModeCombo, _settingsSnap.SttMode);
            _settingsSnap.SttLanguage = ReadComboValue(SttLangCombo, _settingsSnap.SttLanguage);
            _settingsSnap.WakeWordEnabled = WakeWordCheck.IsChecked == true;
            _settingsSnap.BargeInEnabled = BargeInCheck.IsChecked == true;

            _settingsSnap.VisionEnabled = VisionEnabledCheck.IsChecked == true;
            _settingsSnap.VisionProvider = ReadComboValue(VisionProviderCombo, _settingsSnap.VisionProvider);
            _settingsSnap.VisionModel = VisionModelBox.Text.Trim();
            _settingsSnap.CompanionName = CompanionNameBox.Text.Trim();
            _settingsSnap.UserName = UserNameBox.Text.Trim();
            _settingsSnap.CompanionMode = ReadComboValue(CompanionModeCombo, _settingsSnap.CompanionMode);
            _settingsSnap.ProactiveEnabled = ProactiveCheck.IsChecked == true;

            _settingsSnap.UiLanguage = ReadComboValue(UiLangCombo, _settingsSnap.UiLanguage);
            _settingsSnap.ToolPolicy = ReadComboValue(PolicyCombo, _settingsSnap.ToolPolicy);
            _settingsSnap.AvatarLayer = ReadComboValue(AvatarLayerCombo, _settingsSnap.AvatarLayer);
            _settingsSnap.AllowShellReadOnly = AllowReadShellCheck.IsChecked == true;
            _settingsSnap.PhysicsEnabled = PhysicsCheck.IsChecked == true;
            _settingsSnap.GameModeEnabled = GameModeCheck.IsChecked == true;
            _settingsSnap.ReducedMotion = ReducedMotionCheck.IsChecked == true;
            _settingsSnap.AutoAvatarPoses = AutoPosesCheck.IsChecked == true;
            _settingsSnap.AutonomousLife = AutonomousCheck.IsChecked == true;

            await _brain.UpdateConfigAsync(ConfigPatchBuilder.BuildPatch(_settingsSnap)).ConfigureAwait(true);
            if (!_settingsSnap.WakeWordEnabled && _continuousVoiceActive)
            {
                try
                {
                    await _brain.StopVoiceAsync().ConfigureAwait(true);
                }
                catch
                {
                }
                _continuousVoiceActive = false;
                UpdateWakeAndVoskUi();
            }

            var llmKey = LlmApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(llmKey))
            {
                await _brain.SetSecretAsync(ConfigPatchBuilder.ProviderSecretKey(_settingsSnap.LlmProvider), llmKey).ConfigureAwait(true);
                LlmApiKeyBox.Clear();
            }

            var groqKey = GroqApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(groqKey))
            {
                await _brain.SetSecretAsync("GROQ_API_KEY", groqKey).ConfigureAwait(true);
                GroqApiKeyBox.Clear();
            }

            var fishKey = FishApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(fishKey))
            {
                await _brain.SetSecretAsync("FISH_AUDIO_API_KEY", fishKey).ConfigureAwait(true);
                FishApiKeyBox.Clear();
            }

            var elevenKey = ElevenApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(elevenKey))
            {
                await _brain.SetSecretAsync("ELEVENLABS_API_KEY", elevenKey).ConfigureAwait(true);
                ElevenApiKeyBox.Clear();
            }

            var geminiKey = GeminiApiKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(geminiKey))
            {
                await _brain.SetSecretAsync("GEMINI_API_KEY", geminiKey).ConfigureAwait(true);
                GeminiApiKeyBox.Clear();
            }

            _sidecar.ThemeBackdrop = ReadComboValue(BackdropCombo, _sidecar.ThemeBackdrop);
            if (int.TryParse(HeartbeatBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hb))
                _sidecar.HeartbeatMs = Math.Clamp(hb, 1000, 60_000);
            _sidecar.OpenCyberdeckOnStartup = OpenDeckOnStartupCheck.IsChecked == true;
            _sidecar.GlobalHotkeysEnabled = GlobalHotkeysCheck.IsChecked == true;
            _sidecar.StartMinimized = !_sidecar.OpenCyberdeckOnStartup;
            _sidecar.AutoStartAvatar = AutoAvatarCheck.IsChecked == true;
            _sidecar.UiLanguage = UiStrings.NormalizeLanguage(_settingsSnap.UiLanguage);
            DesktopSidecarStore.Save(_sidecar);

            await _avatar.SendConfigSyncAsync(
                avatarLayer: _settingsSnap.AvatarLayer,
                uiLanguage: _settingsSnap.UiLanguage,
                companionMode: _settingsSnap.CompanionMode,
                physicsEnabled: _settingsSnap.PhysicsEnabled,
                gameModeEnabled: _settingsSnap.GameModeEnabled,
                reducedMotion: _settingsSnap.ReducedMotion,
                autoAvatarPoses: _settingsSnap.AutoAvatarPoses,
                autonomousLifeEnabled: _settingsSnap.AutonomousLife).ConfigureAwait(true);

            UiLanguageApplied?.Invoke(_settingsSnap.UiLanguage);
            ApplySnapshotToUi(_settingsSnap);
            SettingsSaved?.Invoke();
            SettingsStatusText.Text = UiStrings.T("Settings.StatusSaved");
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = UiStrings.F("Settings.StatusSaveError", ex.Message);
        }
        finally
        {
            _savingSettings = false;
            SaveSettingsButton.IsEnabled = true;
        }
    }

    // =========================================================================
    // INPUT, ATTACHMENTS, VOICE & CHAT STREAMING
    // =========================================================================

    private static bool IsAnyComboBoxDropDownOpen(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.ComboBox cb && cb.IsDropDownOpen)
            {
                return true;
            }
            if (IsAnyComboBoxDropDownOpen(child))
            {
                return true;
            }
        }
        return false;
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_sessions.Any(s => s.IsRenaming) || _messages.Any(m => m.IsEditing) || IsAnyComboBoxDropDownOpen(this))
            {
                return;
            }
            e.Handled = true;
            HideToCompanion(notifyHidden: true);
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key == Key.N)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Chat);
                _ = CreateNewSessionAsync();
            }
            else if (e.Key == Key.K)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Chat);
                SessionSearchBox.Focus();
                SessionSearchBox.SelectAll();
            }
        }
    }

    private void OnWindowDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnWindowDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                AttachFilePath(f);
            }
            SelectSection(CyberdeckSection.Chat);
            e.Handled = true;
        }
    }

    private void OnCopyCodeClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string code })
        {
            System.Windows.Clipboard.SetText(code);
        }
    }

    private void OnRemoveAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string fullPath }) return;
        var found = _attachments.FirstOrDefault(a => a.FullPath == fullPath);
        if (found is not null)
        {
            _attachments.Remove(found);
            _tempTracker.DeleteIfTemp(fullPath);
        }
    }

    private void OnAttachClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiStrings.T("Chat.AttachDialogTitle"),
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) == true)
        {
            foreach (var file in dlg.FileNames)
            {
                AttachFilePath(file);
            }
        }
    }

    private void OnSnipClick(object sender, RoutedEventArgs e) => SnipRequested?.Invoke();

    private void OnMicClick(object sender, RoutedEventArgs e) => _ = ToggleVoiceAsync();

    public async Task ToggleVoiceAsync()
    {
        if (_voiceActive)
        {
            try
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
            }
            catch
            {
            }
            return;
        }

        _voiceActive = true;
        MicButton.Content = UiStrings.T("Chat.VoiceListening");
        try
        {
            var resp = await _brain.StartVoiceAsync(
                mode: "ptt",
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state")
                    {
                        var payload = ev.Data.Clone();
                        Dispatcher.InvokeAsync(() =>
                        {
                            HandleVoiceStateEvent(payload);
                            if (payload.TryGetProperty("state", out var stP))
                            {
                                var st = stP.GetString() ?? "listening";
                                MicButton.Content = st switch
                                {
                                    "transcribing" => "STT...",
                                    "listening" => UiStrings.T("Chat.VoiceStop"),
                                    _ => UiStrings.T("Chat.VoiceBtn"),
                                };
                            }
                        });
                    }
                }).ConfigureAwait(true);

            var text = resp.Result.TryGetProperty("text", out var tP) ? tP.GetString()?.Trim() ?? "" : "";
            if (!string.IsNullOrEmpty(text))
            {
                InputBox.Text = string.IsNullOrWhiteSpace(InputBox.Text) ? text : $"{InputBox.Text} {text}";
                InputBox.CaretIndex = InputBox.Text.Length;
                InputBox.Focus();
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.VoiceError", ex.Message));
        }
        finally
        {
            _voiceActive = false;
            MicButton.Content = UiStrings.T("Chat.VoiceBtn");
            UpdateWakeAndVoskUi();
        }
    }

    public async Task<string?> CaptureVoiceWithStatusAsync(Action<string>? onStateChanged)
    {
        var resp = await _brain.StartVoiceAsync(
            mode: "ptt",
            onEvent: ev =>
            {
                if (ev.EventType == "voice.state" &&
                    ev.Data.TryGetProperty("state", out var stP))
                {
                    var st = stP.GetString() ?? "listening";
                    onStateChanged?.Invoke(st);
                }
            }).ConfigureAwait(true);
        return resp.Result.TryGetProperty("text", out var tP) ? tP.GetString()?.Trim() : null;
    }

    public async Task StopVoiceCaptureAsync()
    {
        try
        {
            await _brain.StopVoiceAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private void OnInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            try
            {
                if (System.Windows.Clipboard.ContainsImage())
                {
                    var img = System.Windows.Clipboard.GetImage();
                    if (img is not null)
                    {
                        var dir = Path.Combine(Path.GetTempPath(), "capri_clipboard");
                        Directory.CreateDirectory(dir);
                        var path = Path.Combine(dir, $"clipboard_{Guid.NewGuid():N}.png");
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(img));
                        using (var fs = File.Create(path))
                        {
                            encoder.Save(fs);
                        }
                        AttachFilePath(path, "image", isTemp: true);
                        e.Handled = true;
                    }
                    return;
                }
            }
            catch
            {
            }
        }

        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendCurrentInputAsync();
        }
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => _ = SendCurrentInputAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => _ = CancelActiveTurnAsync();

    public async Task CancelActiveTurnAsync()
    {
        var target = _activeRequestId;
        if (!string.IsNullOrEmpty(target))
        {
            try
            {
                await _brain.CancelChatAsync(target).ConfigureAwait(true);
            }
            catch
            {
            }
        }
        else if (_bgSpeechActive)
        {
            try
            {
                await _brain.StopVoiceAsync().ConfigureAwait(true);
            }
            catch
            {
            }
            finally
            {
                SetBackgroundSpeechActive(false);
            }
        }
    }

    private async Task SendCurrentInputAsync()
    {
        var text = InputBox.Text.Trim();
        if ((string.IsNullOrEmpty(text) && _attachments.Count == 0)
            || _isStreamingTurn
            || _isHistoryMutationInFlight
            || _activeRequestId is not null)
        {
            return;
        }

        var atts = _attachments.Select(a => new ChatAttachment(a.FullPath, a.Kind)).ToArray();
        _attachments.Clear();
        InputBox.Clear();

        if (text.StartsWith("/", StringComparison.Ordinal) && atts.Length == 0)
        {
            _messages.Add(new ChatMessageItem { Role = "You", Text = text });
            try
            {
                var cmdRes = await _brain.RunCommandAsync(text, _activeSessionId).ConfigureAwait(true);
                var output = cmdRes.Result.TryGetProperty("output", out var outP) ? outP.GetString() ?? "OK" : "OK";
                AppendSystemNotice(output);
                await InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppendSystemNotice(UiStrings.F("Chat.CommandError", ex.Message));
            }
            return;
        }

        var prompt = string.IsNullOrEmpty(text) ? UiStrings.T("Chat.AnalyzeAttachmentsPrompt") : text;
        await StreamChatTurnAsync(prompt, source: "cyberdeck", attachments: atts, previewCallback: null).ConfigureAwait(true);
    }

    public Task RunQuickAskAsync(string text, IReadOnlyList<ChatAttachment> attachments, Action<string> previewCallback) =>
        StreamChatTurnAsync(text, source: "quick_ask", attachments: attachments, previewCallback: previewCallback);

    private async Task<bool> StreamChatTurnAsync(
        string text,
        string source,
        IReadOnlyList<ChatAttachment> attachments,
        Action<string>? previewCallback)
    {
        var userLabel = attachments.Count == 0
            ? text
            : $"{text}\n\n" + string.Join(" · ", attachments.Select(a => $"[{(a.Kind == "image" ? "IMG" : "FILE")}: {Path.GetFileName(a.Path)}]"));
        var userItem = new ChatMessageItem { Role = "You", Text = userLabel };
        _messages.Add(userItem);
        var replyItem = new ChatMessageItem { Role = "Capri", Text = "" };
        _messages.Add(replyItem);
        FeedScroll.ScrollToEnd();

        var sb = new StringBuilder();
        _isStreamingTurn = true;
        _latestTurnId = null;
        _latestTurnText = string.Empty;
        SendButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        UpdateSessionControlsEnabled();

        try
        {
            var chatResp = await _brain.SendChatAsync(
                text,
                sessionId: _activeSessionId,
                source: source,
                attachments: attachments.Count > 0 ? attachments : null,
                onRequestIdAssigned: rid =>
                {
                    _activeRequestId = rid;
                    _latestTurnId = rid;
                },
                onEvent: ev => _ = HandleStreamEventAsync(ev, sb, userItem, replyItem, previewCallback)).ConfigureAwait(true);
            if (chatResp.Result.TryGetProperty("session_id", out var sidProp) && sidProp.ValueKind == JsonValueKind.String)
            {
                var resolvedSid = sidProp.GetString();
                if (!string.IsNullOrWhiteSpace(resolvedSid))
                {
                    _activeSessionId = resolvedSid;
                }
            }
            StampTurnMetadataFromJson(chatResp.Result, userItem, replyItem);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            FinalizeRunningToolCards(replyItem);
            var tag = UiStrings.F("Chat.ErrorTag", ex.Message);
            var errText = sb.Length > 0 ? $"{sb}\n{tag}" : tag;
            replyItem.Text = errText;
            previewCallback?.Invoke(errText);
            if (!string.IsNullOrEmpty(_latestTurnId))
            {
                ReplySpeechPreviewAvailable?.Invoke(_latestTurnId, errText, true);
            }
            return false;
        }
        finally
        {
            FinalizeRunningToolCards(replyItem);
            foreach (var att in attachments)
            {
                _tempTracker.DeleteIfTemp(att.Path);
            }
            _isStreamingTurn = false;
            _activeRequestId = null;
            SendButton.IsEnabled = true;
            CancelButton.Visibility = _bgSpeechActive ? Visibility.Visible : Visibility.Collapsed;
            UpdateSessionControlsEnabled();
            FeedScroll.ScrollToEnd();
            StreamingTurnEnded?.Invoke();
        }
    }

    private void FinalizeRunningToolCards(ChatMessageItem replyItem)
    {
        int replyIdx = _messages.IndexOf(replyItem);
        int endIdx = replyIdx >= 0 ? replyIdx - 1 : _messages.Count - 1;
        for (int i = endIdx; i >= 0; i--)
        {
            var item = _messages[i];
            if (!item.IsToolCard) break;
            if (item.IsToolRunning)
            {
                item.ApplyToolResult(item.ToolDetail);
            }
        }
    }

    private async Task HandleStreamEventAsync(
        BrainEvent ev,
        StringBuilder sb,
        ChatMessageItem userItem,
        ChatMessageItem replyItem,
        Action<string>? previewCallback)
    {
        switch (ev.EventType)
        {
            case "chat.delta":
                if (ev.Data.TryGetProperty("text", out var dText))
                {
                    var chunk = dText.GetString() ?? "";
                    sb.Append(chunk);
                    var current = sb.ToString();
                    _latestTurnId = ev.RequestId;
                    _latestTurnText = current;
                    previewCallback?.Invoke(current);
                    ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, current, false);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        replyItem.Text = current;
                        FeedScroll.ScrollToEnd();
                    });
                }
                break;

            case "chat.tool_call":
                var toolDisplay = BrainEventParsers.ParseToolCallEvent(ev.Data);
                await Dispatcher.InvokeAsync(() =>
                {
                    int replyIdx = _messages.IndexOf(replyItem);
                    if (string.Equals(toolDisplay.Phase, "tool_result", StringComparison.OrdinalIgnoreCase))
                    {
                        // Merge tool_result cleanly into the matching running tool pill above replyItem
                        int searchEnd = replyIdx >= 0 ? replyIdx - 1 : _messages.Count - 1;
                        ChatMessageItem? runningPill = null;
                        for (int i = searchEnd; i >= 0; i--)
                        {
                            var cand = _messages[i];
                            if (!cand.IsToolCard) break;
                            if (cand.IsToolRunning && string.Equals(cand.ToolName, toolDisplay.ToolName, StringComparison.OrdinalIgnoreCase))
                            {
                                runningPill = cand;
                                break;
                            }
                        }
                        if (runningPill is not null)
                        {
                            runningPill.ApplyToolResult(toolDisplay.Detail);
                        }
                        else
                        {
                            var donePill = ChatMessageItem.CreateToolCall(toolDisplay.ToolName, toolDisplay.Detail, running: false);
                            if (replyIdx >= 0) _messages.Insert(replyIdx, donePill);
                            else _messages.Add(donePill);
                        }
                    }
                    else
                    {
                        var startPill = ChatMessageItem.CreateToolCall(
                            toolDisplay.ToolName,
                            toolDisplay.Detail,
                            running: string.Equals(toolDisplay.Phase, "tool_start", StringComparison.OrdinalIgnoreCase));
                        if (replyIdx >= 0) _messages.Insert(replyIdx, startPill);
                        else _messages.Add(startPill);
                    }
                    FeedScroll.ScrollToEnd();
                });
                break;

            case "chat.cancelled":
                var cancelTag = UiStrings.T("Chat.CancelledTag");
                var cancelledText = sb.Length == 0 ? cancelTag : $"{sb}\n{cancelTag}";
                _latestTurnText = cancelledText;
                _isStreamingTurn = false;
                previewCallback?.Invoke(cancelledText);
                ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, cancelledText, true);
                await Dispatcher.InvokeAsync(() =>
                {
                    FinalizeRunningToolCards(replyItem);
                    replyItem.Text = cancelledText;
                    StampTurnMetadataFromJson(ev.Data, userItem, replyItem);
                });
                break;

            case "chat.done":
                if (ev.Data.TryGetProperty("session_id", out var doneSidProp) && doneSidProp.ValueKind == JsonValueKind.String)
                {
                    var doneSid = doneSidProp.GetString();
                    if (!string.IsNullOrWhiteSpace(doneSid))
                    {
                        await Dispatcher.InvokeAsync(() => _activeSessionId = doneSid);
                    }
                }
                await Dispatcher.InvokeAsync(() => StampTurnMetadataFromJson(ev.Data, userItem, replyItem));
                _isStreamingTurn = false;
                if (ev.Data.TryGetProperty("text", out var doneText))
                {
                    var finalText = doneText.GetString() ?? "";
                    if (!string.IsNullOrEmpty(finalText))
                    {
                        sb.Clear();
                        sb.Append(finalText);
                        _latestTurnId = ev.RequestId;
                        _latestTurnText = finalText;
                        previewCallback?.Invoke(finalText);
                        ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, finalText, true);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            replyItem.Text = finalText;
                            FeedScroll.ScrollToEnd();
                            EmitActiveChatPreview();
                        });
                    }
                }
                break;

            case "approval.request":
                var prompt = BrainEventParsers.ParseApprovalRequest(ev.Data);

                (bool approved, bool remember) = await Dispatcher.InvokeAsync(() =>
                {
                    bool isTrusted = string.Equals(PolicyBadgeText.Text?.Trim(), "TRUSTED", StringComparison.OrdinalIgnoreCase);
                    var dlg = new ApprovalDialog(prompt, isTrustedMode: isTrusted)
                    {
                        Owner = IsVisible ? this : null,
                        WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                    };
                    bool? res = dlg.ShowDialog();
                    return res == true ? (dlg.Approved, dlg.RememberForSession) : (false, false);
                });

                await _brain.RespondApprovalAsync(prompt.ApprovalId, approved, remember).ConfigureAwait(false);
                break;
        }
    }

    private void OnToggleToolExpandClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            item.IsToolExpanded = !item.IsToolExpanded;
        }
    }

    private void StampTurnMetadataFromJson(JsonElement payload, ChatMessageItem userItem, ChatMessageItem replyItem)
    {
        if (payload.ValueKind != JsonValueKind.Object) return;
        string turnId = payload.TryGetProperty("turn_id", out var tidP) && tidP.ValueKind == JsonValueKind.String
            ? tidP.GetString() ?? string.Empty
            : string.Empty;
        if (string.IsNullOrEmpty(turnId)) return;

        int seq = payload.TryGetProperty("sequence", out var seqP)
            && seqP.ValueKind == JsonValueKind.Number
            && seqP.TryGetInt32(out var seqV)
            ? seqV
            : 0;

        userItem.TurnId = turnId;
        userItem.TurnSequence = seq;
        replyItem.TurnId = turnId;
        replyItem.TurnSequence = seq;

        int replyIdx = _messages.IndexOf(replyItem);
        for (int i = replyIdx - 1; i >= 0; i--)
        {
            var cand = _messages[i];
            if (!cand.IsToolCard) break;
            cand.TurnId = turnId;
            cand.TurnSequence = seq;
        }
    }

    private void ApplyTurnsFromResult(JsonElement result, string? expectedSessionId = null)
    {
        if (!string.IsNullOrEmpty(expectedSessionId)
            && !string.Equals(_activeSessionId, expectedSessionId, StringComparison.Ordinal))
        {
            return;
        }
        if (result.TryGetProperty("session", out var sObj)
            && sObj.ValueKind == JsonValueKind.Object
            && sObj.TryGetProperty("id", out var sidP)
            && sidP.ValueKind == JsonValueKind.String
            && !string.Equals(sidP.GetString(), _activeSessionId, StringComparison.Ordinal))
        {
            return;
        }

        _messages.Clear();
        string lastCapriText = string.Empty;
        string lastTurnId = string.Empty;
        foreach (var entry in BrainEventParsers.ParseSessionTurns(result))
        {
            _messages.Add(ChatMessageItem.CreateFromFeedEntry(entry));
            if (string.Equals(entry.Role, "Capri", StringComparison.Ordinal) && !string.IsNullOrEmpty(entry.Text))
            {
                lastCapriText = entry.Text;
                lastTurnId = entry.TurnId;
            }
        }
        _latestTurnText = lastCapriText;
        _latestTurnId = string.IsNullOrEmpty(lastTurnId) ? null : lastTurnId;
        FeedScroll.ScrollToEnd();
        EmitActiveChatPreview();
    }

    private static readonly Geometry MsgCopyIconGeometry = Geometry.Parse("M 4 4 H 10 V 10 H 4 Z M 2 7 V 2 H 7");
    private static readonly Geometry MsgCheckIconGeometry = Geometry.Parse("M 2 6.5 L 5 9.5 L 10.5 3");
    private static readonly SolidColorBrush MsgCopiedIconBrush = new(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));

    private async void OnCopyMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } btn || string.IsNullOrEmpty(item.Text))
        {
            return;
        }
        try
        {
            System.Windows.Clipboard.SetText(item.Text);
            if (btn.Content is System.Windows.Shapes.Path path)
            {
                path.Data = MsgCheckIconGeometry;
                path.Stroke = MsgCopiedIconBrush;
                btn.ToolTip = UiStrings.T("Chat.MsgCopied");
                await Task.Delay(1200).ConfigureAwait(true);
                path.Data = MsgCopyIconGeometry;
                path.SetBinding(
                    System.Windows.Shapes.Shape.StrokeProperty,
                    new System.Windows.Data.Binding("Foreground")
                    {
                        RelativeSource = new System.Windows.Data.RelativeSource(
                            System.Windows.Data.RelativeSourceMode.FindAncestor,
                            typeof(System.Windows.Controls.Button),
                            1),
                    });
                btn.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Chat.MsgCopy");
            }
            else
            {
                btn.ToolTip = UiStrings.T("Chat.MsgCopied");
                await Task.Delay(1200).ConfigureAwait(true);
                btn.SetResourceReference(FrameworkElement.ToolTipProperty, "Str.Chat.MsgCopy");
            }
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private void OnEditMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null) return;
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        foreach (var msg in _messages)
        {
            if (!ReferenceEquals(msg, item) && msg.IsEditing)
            {
                msg.IsEditing = false;
            }
        }
        item.EditDraft = item.Text;
        item.IsEditing = true;
    }

    private void OnCancelEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            item.IsEditing = false;
        }
    }

    private async void OnInlineEditKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { Tag: ChatMessageItem item }) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            item.IsEditing = false;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await CommitEditAndResendAsync(item).ConfigureAwait(true);
        }
    }

    private async void OnSaveEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: ChatMessageItem item })
        {
            await CommitEditAndResendAsync(item).ConfigureAwait(true);
        }
    }

    private async Task CommitEditAndResendAsync(ChatMessageItem item)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId) || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var newText = (item.EditDraft ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(newText))
        {
            item.IsEditing = false;
            return;
        }
        var targetSessionId = _activeSessionId;
        item.IsEditing = false;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        string? promptToSend = null;
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: true).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (!string.Equals(_activeSessionId, targetSessionId, StringComparison.Ordinal))
            {
                return;
            }
            promptToSend = newText;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
        if (!string.IsNullOrEmpty(promptToSend))
        {
            bool ok = await StreamChatTurnAsync(promptToSend, source: "cyberdeck", attachments: Array.Empty<ChatAttachment>(), previewCallback: null).ConfigureAwait(true);
            if (!ok && string.IsNullOrWhiteSpace(InputBox.Text))
            {
                InputBox.Text = promptToSend;
            }
        }
    }

    private async void OnRegenerateMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        string? promptToSend = null;
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: true).ConfigureAwait(true);
            var targetPrompt = resp.Result.TryGetProperty("target_user_text", out var up) && up.ValueKind == JsonValueKind.String
                ? (up.GetString() ?? string.Empty).Trim()
                : string.Empty;
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            if (!string.Equals(_activeSessionId, targetSessionId, StringComparison.Ordinal))
            {
                return;
            }
            if (string.IsNullOrEmpty(targetPrompt))
            {
                AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", "empty prompt"));
                return;
            }
            promptToSend = targetPrompt;
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
        if (!string.IsNullOrEmpty(promptToSend))
        {
            bool ok = await StreamChatTurnAsync(promptToSend, source: "cyberdeck", attachments: Array.Empty<ChatAttachment>(), previewCallback: null).ConfigureAwait(true);
            if (!ok && string.IsNullOrWhiteSpace(InputBox.Text))
            {
                InputBox.Text = promptToSend;
            }
        }
    }

    private async void OnRewindMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.RewindSessionAsync(targetSessionId, item.TurnId, inclusive: false).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }

    private async void OnDeleteMessageClick(object sender, RoutedEventArgs e)
    {
        if (_isStreamingTurn || _isHistoryMutationInFlight || _activeRequestId is not null || string.IsNullOrEmpty(_activeSessionId))
        {
            return;
        }
        if (sender is not System.Windows.Controls.Button { Tag: ChatMessageItem item } || string.IsNullOrEmpty(item.TurnId))
        {
            return;
        }
        var targetSessionId = _activeSessionId;
        _isHistoryMutationInFlight = true;
        UpdateSessionControlsEnabled();
        try
        {
            var resp = await _brain.DeleteTurnAsync(targetSessionId, item.TurnId).ConfigureAwait(true);
            ApplyTurnsFromResult(resp.Result, targetSessionId);
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.MsgMutateError", ex.Message));
        }
        finally
        {
            _isHistoryMutationInFlight = false;
            UpdateSessionControlsEnabled();
        }
    }
}
