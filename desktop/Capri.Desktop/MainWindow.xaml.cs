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

    private static readonly SolidColorBrush YouBg = FrozenBrush(0xD8, 0x1D, 0x12, 0x20);
    private static readonly SolidColorBrush YouBorder = FrozenBrush(0x62, 0xFF, 0x2A, 0x6D);
    private static readonly SolidColorBrush YouAccent = FrozenBrush(0xFF, 0xFF, 0x75, 0x9F);

    private static readonly SolidColorBrush CapriBg = FrozenBrush(0xD8, 0x10, 0x15, 0x24);
    private static readonly SolidColorBrush CapriBorder = FrozenBrush(0xFF, 0x25, 0x32, 0x4B);
    private static readonly SolidColorBrush CapriAccent = FrozenBrush(0xFF, 0x00, 0xF5, 0xA0);

    private static readonly SolidColorBrush ToolBg = FrozenBrush(0xCC, 0x0C, 0x12, 0x1D);
    private static readonly SolidColorBrush ToolBorder = FrozenBrush(0xFF, 0x22, 0x33, 0x4E);
    private static readonly SolidColorBrush ToolAccent = FrozenBrush(0xFF, 0x38, 0xBD, 0xF8);

    private static readonly SolidColorBrush SysBg = FrozenBrush(0xCC, 0x18, 0x14, 0x1B);
    private static readonly SolidColorBrush SysBorder = FrozenBrush(0x88, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush SysAccent = FrozenBrush(0xFF, 0xFB, 0xBF, 0x24);

    private string _text = string.Empty;
    private IReadOnlyList<ChatBlockViewModel> _blocks = Array.Empty<ChatBlockViewModel>();

    public string Role { get; init; } = "Capri";
    public string TimestampLabel { get; init; } = DateTime.Now.ToString("HH:mm");

    public string DisplayRole => Role switch
    {
        "You" => "ВЫ",
        "Capri" => "CAPRI",
        "Tool" => "ИНСТРУМЕНТ",
        "System" => "СИСТЕМА",
        _ => Role.ToUpperInvariant(),
    };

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

public sealed record SessionSummaryItem(string Id, string Title);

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
    private bool _voiceActive;
    private bool _bgSpeechActive;
    private bool _realClose;
    private bool _initialized;
    private bool _loadingSettings;
    private bool _loadingMemory;
    private bool _suppressSessionSelection;

    public bool IsChatVisibleOnScreen =>
        IsVisible && WindowState != WindowState.Minimized && _activeSection == CyberdeckSection.Chat;

    public (string? TurnId, string Text, bool IsStreaming, bool IsSpeaking) GetActiveSpeechSnapshot() =>
        (_latestTurnId, _latestTurnText, _isStreamingTurn, _bgSpeechActive);

    public event Action? SnipRequested;
    public event Action? SettingsSaved;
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
        TempAttachmentTracker? tempTracker = null)
    {
        _sidecar = sidecar;
        _brain = brain;
        _avatar = avatar;
        _supervisor = supervisor;
        _tempTracker = tempTracker ?? new TempAttachmentTracker();

        InitializeComponent();

        if (_sidecar.WindowWidth >= 860) Width = _sidecar.WindowWidth;
        if (_sidecar.WindowHeight >= 560) Height = _sidecar.WindowHeight;
        if (_sidecar.WindowLeft is { } l && _sidecar.WindowTop is { } t)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }

        MessagesControl.ItemsSource = _messages;
        SessionListBox.ItemsSource = _sessions;
        AttachmentStrip.ItemsSource = _attachments;
        MemoryEntriesList.ItemsSource = _memoryEntries;
        PendingMemoryList.ItemsSource = _pendingMemories;
        _messages.CollectionChanged += (_, _) => UpdateEmptyChatVisibility();
        UpdateEmptyChatVisibility();
        SelectSection(CyberdeckSection.Chat);
    }

    public void PrepareForRealClose() => _realClose = true;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Win32Backdrop.ApplyDarkMica(this, _sidecar.ThemeBackdrop);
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
        bool maximized = WindowState == WindowState.Maximized;
        RootShellGrid.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaxGlyph.Data = Geometry.Parse(maximized ? "M 2 0 H 9 V 7 M 0 2 H 7 V 9 H 0 Z" : "M 0 0 H 9 V 9 H 0 Z");
        MaximizeBtn.ToolTip = maximized ? "Восстановить" : "Развернуть";
    }

    public void SetBackgroundSpeechActive(bool speaking)
    {
        _bgSpeechActive = speaking;
        CancelButton.Visibility = (_activeRequestId is not null || _bgSpeechActive)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => Close();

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
            AppendSystemNotice($"Не удалось переключить TTS: {ex.Message}");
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
        _activeSection = section;
        ChatSectionView.Visibility = section == CyberdeckSection.Chat ? Visibility.Visible : Visibility.Collapsed;
        HubSectionView.Visibility = section == CyberdeckSection.Hub ? Visibility.Visible : Visibility.Collapsed;
        MemorySectionView.Visibility = section == CyberdeckSection.Memory ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionView.Visibility = section == CyberdeckSection.Settings ? Visibility.Visible : Visibility.Collapsed;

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

    private async Task SafeLoadSettingsAsync()
    {
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"Ошибка загрузки настроек: {ex.Message}";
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
            AppendSystemNotice($"Не удалось загрузить состояние Brain: {ex.Message}");
        }
    }

    private async Task LoadSettingsFromBrainAsync(bool syncAvatar = false)
    {
        if (_loadingSettings) return;
        _loadingSettings = true;
        try
        {
            var cfgResp = await _brain.GetConfigAsync().ConfigureAwait(true);
            if (!cfgResp.Result.TryGetProperty("config", out var cfgObj)) return;

            _settingsSnap = ConfigPatchBuilder.FromBrainConfig(cfgObj);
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
        PolicyBadgePill.ToolTip = $"Политика инструментов: {policyUpper}";
        ModelBadgeText.Text = string.IsNullOrWhiteSpace(snap.LlmModel) ? snap.LlmProvider : snap.LlmModel;
        var voiceSummary = $"{(snap.TtsEnabled ? snap.TtsEngine : "TTS выкл")} · STT {snap.SttMode}";
        HubVoiceSummary.Text = voiceSummary;
        SidebarVoiceText.Text = voiceSummary;
        SidebarModeText.Text = snap.CompanionMode.ToUpperInvariant();
        HeaderTtsToggleBtn.Content = snap.TtsEnabled ? "TTS ВКЛ" : "TTS ВЫКЛ";
        HeaderTtsToggleBtn.Foreground = snap.TtsEnabled
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0))
            : NavIdleFg;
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
                    var title = item.TryGetProperty("title", out var tP) ? tP.GetString() ?? "Диалог" : "Диалог";
                    if (!string.IsNullOrEmpty(id))
                    {
                        _sessions.Add(new SessionSummaryItem(id, title));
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
        try
        {
            var resp = await _brain.LoadSessionAsync(sel.Id).ConfigureAwait(true);
            _activeSessionId = sel.Id;
            _messages.Clear();
            foreach (var entry in BrainEventParsers.ParseSessionTurns(resp.Result))
            {
                _messages.Add(new ChatMessageItem
                {
                    Role = entry.Role,
                    Text = entry.Text,
                });
            }
            FeedScroll.ScrollToEnd();
            EmitActiveChatPreview();
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Ошибка загрузки диалога: {ex.Message}");
        }
    }

    private async void OnDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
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
            AppendSystemNotice($"Ошибка удаления диалога: {ex.Message}");
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e) => await CreateNewSessionAsync().ConfigureAwait(true);

    private async Task CreateNewSessionAsync()
    {
        try
        {
            var resp = await _brain.CreateSessionAsync("Новый чат").ConfigureAwait(true);
            if (resp.Result.TryGetProperty("session", out var sObj) &&
                sObj.TryGetProperty("id", out var idP))
            {
                _activeSessionId = idP.GetString();
                _messages.Clear();
                _latestTurnId = null;
                _latestTurnText = string.Empty;
                EmitActiveChatPreview();
                await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppendSystemNotice($"Не удалось создать чат: {ex.Message}");
        }
    }

    private void OnStarterPromptClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string prompt } && !string.IsNullOrWhiteSpace(prompt))
        {
            InputBox.Text = prompt;
            _ = SendCurrentInputAsync();
        }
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
            AppendSystemNotice($"Doctor ошибка: {ex.Message}");
        }
    }

    // =========================================================================
    // CONTROL HUB HANDLERS
    // =========================================================================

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
            HubStatusText.Text = $"Режим компаньона переключён на «{mode}».";
        }
        catch (Exception ex)
        {
            HubStatusText.Text = $"Ошибка смены режима: {ex.Message}";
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
            ? (seconds > 0 ? $"Фокус-таймер запущен на {seconds / 60:F0} мин." : "Фокус-таймер остановлен.")
            : "Аватар сейчас не запущен.";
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
            ? $"Игровой режим: {tag}."
            : "Аватар сейчас не запущен.";
    }

    private async void OnHubTeleportWindowClick(object sender, RoutedEventArgs e)
    {
        bool ok = await _avatar.SendLocomotionAsync("teleport_window").ConfigureAwait(true);
        HubStatusText.Text = ok ? "Команда телепортации на окно отправлена." : "Аватар не отвечает.";
    }

    private async void OnHubHomeClick(object sender, RoutedEventArgs e)
    {
        bool ok = await _avatar.SendLocomotionAsync("home").ConfigureAwait(true);
        HubStatusText.Text = ok ? "Капри возвращается на базу." : "Аватар не отвечает.";
    }

    private async void OnHubRestartBrainClick(object sender, RoutedEventArgs e)
    {
        if (_supervisor is null) return;
        var btn = sender as System.Windows.Controls.Button;
        if (btn is not null) btn.IsEnabled = false;
        HubStatusText.Text = "Перезапускаю Brain и восстанавливаю соединение...";
        try
        {
            await _supervisor.RestartChildAsync(ManagedChildKind.Brain).ConfigureAwait(true);
            await _brain.ReconnectAsync(1200).ConfigureAwait(true);
            await InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            HubStatusText.Text = "Brain перезапущен и подключён.";
        }
        catch (Exception ex)
        {
            HubStatusText.Text = $"Ошибка перезапуска Brain: {ex.Message}";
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
        HubStatusText.Text = "Перезапуск Rust-аватара запрошен.";
    }

    private async void OnHubDoctorClick(object sender, RoutedEventArgs e)
    {
        await RunDoctorFromHostAsync().ConfigureAwait(true);
        HubStatusText.Text = "Диагностика завершена (отчёт открыт в чате).";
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
                ? "Bug report скопирован в буфер обмена."
                : $"Bug report скопирован и сохранён в {path}";
        }
        catch (Exception ex)
        {
            HubStatusText.Text = $"Ошибка Bug Report: {ex.Message}";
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

                MemMoodText.Text = mood.ToUpperInvariant();
                MemTurnsText.Text = $"Взаимодействий: {turns}";
                MemTrustValueText.Text = trust.ToString(CultureInfo.InvariantCulture);
                MemStageText.Text = string.IsNullOrWhiteSpace(label) ? "Партнёр" : label;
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
            MemCountText.Text = $"{_memoryEntries.Count} фактов";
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
            MemoryStatusText.Text = $"Не удалось загрузить память: {ex.Message}";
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
            MemoryStatusText.Text = "Факт сохранён в долговременную память.";
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = $"Ошибка сохранения факта: {ex.Message}";
        }
    }

    private async void OnDeleteMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string key }) return;
        try
        {
            await _brain.DeleteMemoryAsync(key).ConfigureAwait(true);
            MemoryStatusText.Text = "Факт удалён.";
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = $"Ошибка удаления факта: {ex.Message}";
        }
    }

    private async void OnApprovePendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: true).ConfigureAwait(true);
            MemoryStatusText.Text = "Факт принят в память.";
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = $"Ошибка подтверждения: {ex.Message}";
        }
    }

    private async void OnRejectPendingMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string cid }) return;
        try
        {
            await _brain.DecidePendingMemoryAsync(cid, approve: false).ConfigureAwait(true);
            MemoryStatusText.Text = "Кандидат отклонён.";
            await LoadMemorySnapshotAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = $"Ошибка отклонения: {ex.Message}";
        }
    }

    private async void OnResetCompanionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string scope }) return;
        var (title, prompt) = scope switch
        {
            "emotions" => ("Сброс эмоций", "Сбросить настроение и шкалу отношений Капри к стартовым? Память и чаты останутся."),
            "memory" => ("Очистка памяти", "Удалить все сохранённые факты и рабочий контекст Капри? Чаты и настройки останутся."),
            "sessions" => ("Удаление всех чатов", "Удалить всю историю диалогов? Память и настройки останутся."),
            _ => ("Полный сброс Капри", "Сбросить память, эмоции, контекст и все диалоги Капри? Настройки и API-ключи в .env сохранятся."),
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
                "emotions" => "Эмоции и отношения сброшены.",
                "memory" => "Долговременная память и контекст очищены.",
                "sessions" => "Все диалоги удалены.",
                _ => "Полный сброс Капри выполнен (настройки сохранены).",
            };
        }
        catch (Exception ex)
        {
            MemoryStatusText.Text = $"Ошибка сброса: {ex.Message}";
        }
    }

    // =========================================================================
    // EMBEDDED SETTINGS HANDLERS
    // =========================================================================

    private async void OnReloadSettingsClick(object sender, RoutedEventArgs e)
    {
        SettingsStatusText.Text = "Загрузка...";
        try
        {
            await LoadSettingsFromBrainAsync(syncAvatar: false).ConfigureAwait(true);
            SettingsStatusText.Text = "Настройки обновлены из конфига.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"Ошибка загрузки: {ex.Message}";
        }
    }

    private async void OnSaveSettingsClick(object sender, RoutedEventArgs e)
    {
        SaveSettingsButton.IsEnabled = false;
        SettingsStatusText.Text = "Сохраняю...";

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

            ApplySnapshotToUi(_settingsSnap);
            Win32Backdrop.ApplyDarkMica(this, _sidecar.ThemeBackdrop);
            SettingsSaved?.Invoke();
            SettingsStatusText.Text = "Настройки сохранены и применены.";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"Ошибка сохранения: {ex.Message}";
        }
        finally
        {
            SaveSettingsButton.IsEnabled = true;
        }
    }

    // =========================================================================
    // INPUT, ATTACHMENTS, VOICE & CHAT STREAMING
    // =========================================================================

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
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
            Title = "Прикрепить файлы или изображения",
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
        MicButton.Content = "Слушаю...";
        try
        {
            var resp = await _brain.StartVoiceAsync(
                mode: "ptt",
                onEvent: ev =>
                {
                    if (ev.EventType == "voice.state" &&
                        ev.Data.TryGetProperty("state", out var stP))
                    {
                        var st = stP.GetString() ?? "listening";
                        Dispatcher.InvokeAsync(() =>
                        {
                            MicButton.Content = st switch
                            {
                                "transcribing" => "STT...",
                                "listening" => "Стоп",
                                _ => "Голос",
                            };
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
            AppendSystemNotice($"Ошибка голоса: {ex.Message}");
        }
        finally
        {
            _voiceActive = false;
            MicButton.Content = "Голос";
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
        if ((string.IsNullOrEmpty(text) && _attachments.Count == 0) || _activeRequestId is not null)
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
                AppendSystemNotice($"Команда не выполнена: {ex.Message}");
            }
            return;
        }

        var prompt = string.IsNullOrEmpty(text) ? "Проанализируй прикреплённые материалы." : text;
        await StreamChatTurnAsync(prompt, source: "cyberdeck", attachments: atts, previewCallback: null).ConfigureAwait(true);
    }

    public Task RunQuickAskAsync(string text, IReadOnlyList<ChatAttachment> attachments, Action<string> previewCallback) =>
        StreamChatTurnAsync(text, source: "quick_ask", attachments: attachments, previewCallback: previewCallback);

    private async Task StreamChatTurnAsync(
        string text,
        string source,
        IReadOnlyList<ChatAttachment> attachments,
        Action<string>? previewCallback)
    {
        var userLabel = attachments.Count == 0
            ? text
            : $"{text}\n\n" + string.Join(" · ", attachments.Select(a => $"[{(a.Kind == "image" ? "IMG" : "FILE")}: {Path.GetFileName(a.Path)}]"));
        _messages.Add(new ChatMessageItem { Role = "You", Text = userLabel });
        var replyItem = new ChatMessageItem { Role = "Capri", Text = "" };
        _messages.Add(replyItem);
        FeedScroll.ScrollToEnd();

        var sb = new StringBuilder();
        _isStreamingTurn = true;
        _latestTurnId = null;
        _latestTurnText = string.Empty;
        SendButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;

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
                onEvent: ev => _ = HandleStreamEventAsync(ev, sb, replyItem, previewCallback)).ConfigureAwait(true);
            if (chatResp.Result.TryGetProperty("session_id", out var sidProp) && sidProp.ValueKind == JsonValueKind.String)
            {
                var resolvedSid = sidProp.GetString();
                if (!string.IsNullOrWhiteSpace(resolvedSid))
                {
                    _activeSessionId = resolvedSid;
                }
            }
            await RefreshSessionsAsync(SessionSearchBox.Text.Trim()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            var errText = sb.Length > 0 ? $"{sb}\n[Ошибка: {ex.Message}]" : $"[Ошибка: {ex.Message}]";
            replyItem.Text = errText;
            previewCallback?.Invoke(errText);
            if (!string.IsNullOrEmpty(_latestTurnId))
            {
                ReplySpeechPreviewAvailable?.Invoke(_latestTurnId, errText, true);
            }
        }
        finally
        {
            foreach (var att in attachments)
            {
                _tempTracker.DeleteIfTemp(att.Path);
            }
            _isStreamingTurn = false;
            _activeRequestId = null;
            SendButton.IsEnabled = true;
            CancelButton.Visibility = _bgSpeechActive ? Visibility.Visible : Visibility.Collapsed;
            FeedScroll.ScrollToEnd();
            StreamingTurnEnded?.Invoke();
        }
    }

    private async Task HandleStreamEventAsync(
        BrainEvent ev,
        StringBuilder sb,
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
                    _messages.Add(new ChatMessageItem { Role = "Tool", Text = toolDisplay.DisplayText });
                    FeedScroll.ScrollToEnd();
                });
                break;

            case "chat.cancelled":
                var cancelledText = sb.Length == 0 ? "[Отменено]" : $"{sb}\n[Отменено]";
                _latestTurnText = cancelledText;
                _isStreamingTurn = false;
                previewCallback?.Invoke(cancelledText);
                ReplySpeechPreviewAvailable?.Invoke(ev.RequestId, cancelledText, true);
                await Dispatcher.InvokeAsync(() =>
                {
                    replyItem.Text = cancelledText;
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
                    var dlg = new ApprovalDialog(prompt)
                    {
                        Owner = IsVisible ? this : null,
                    };
                    bool? res = dlg.ShowDialog();
                    return res == true ? (dlg.Approved, dlg.RememberForSession) : (false, false);
                });

                await _brain.RespondApprovalAsync(prompt.ApprovalId, approved, remember).ConfigureAwait(false);
                break;
        }
    }
}
