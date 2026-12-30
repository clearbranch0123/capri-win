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

public partial class MainWindow : Window
{
    private const int MaxAttachments = 6;

    private static readonly SolidColorBrush NavActiveBg = new(System.Windows.Media.Color.FromArgb(0x26, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush NavActiveBorder = new(System.Windows.Media.Color.FromArgb(0x68, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush NavIdleFg = new(System.Windows.Media.Color.FromRgb(0x90, 0x99, 0xB2));
    private static readonly SolidColorBrush ChipActiveBg = new(System.Windows.Media.Color.FromArgb(0x2E, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush ChipActiveBorder = new(System.Windows.Media.Color.FromRgb(0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush ChipIdleBg = new(System.Windows.Media.Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ChipIdleBorder = new(System.Windows.Media.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));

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
    private readonly ObservableCollection<CapabilityCategoryView> _capabilityCategories = new();
    private readonly ObservableCollection<TodoItemView> _hubTodos = new();
    private readonly ObservableCollection<ReminderItemView> _hubReminders = new();

    private SharedSettingsSnapshot _settingsSnap = new();
    private CyberdeckSection _activeSection = CyberdeckSection.Hub;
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
    private bool _hiddenForAvatarMotion;
    private bool _isDocking;
    private AvatarBoundsSnapshot? _lastDockedAvatarBounds;

    public bool IsHiddenForAvatarMotion => _hiddenForAvatarMotion;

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
    public event Action<IReadOnlyList<MicroHudFeedEntry>>? ActiveChatFeedSynced;
    public event Action? CyberdeckHiddenOrMinimized;
    public event Action<MicroHudTab>? CollapseToMicroHudRequested;
    public event Action<string[]>? FilesDroppedToHudRequested;
    public event Action? StreamingTurnEnded;
    public event Action? SetupWizardRequested;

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
        HubCapabilitiesList.ItemsSource = _capabilityCategories;
        HubTodoList.ItemsSource = _hubTodos;
        HubReminderList.ItemsSource = _hubReminders;
        _messages.CollectionChanged += (_, _) => UpdateEmptyChatVisibility();
        MemTurnsText.Text = UiStrings.F("Memory.Interactions", 0);
        MemCountText.Text = FormatFactCount(0);
        UpdateEmptyChatVisibility();
        SelectSection(CyberdeckSection.Chat);
    }

    public void PrepareForRealClose() => _realClose = true;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            _hiddenForAvatarMotion = false;
            CyberdeckHiddenOrMinimized?.Invoke();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible && _lastDockedAvatarBounds is not null)
        {
            DockNearAvatar(_lastDockedAvatarBounds);
        }
    }

    public CyberdeckDockResult? DockNearAvatar(AvatarBoundsSnapshot? bounds)
    {
        if (_isDocking) return null;
        _isDocking = true;
        try
        {
            _hiddenForAvatarMotion = false;
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            if (bounds is not null)
            {
                _lastDockedAvatarBounds = bounds;
                var dpi = VisualTreeHelper.GetDpi(this);
                var dock = CyberdeckDockLayout.Compute(
                    bounds,
                    CyberdeckDockLayout.DefaultDockedWidth,
                    CyberdeckDockLayout.DefaultDockedHeight,
                    dpi.DpiScaleX,
                    dpi.DpiScaleY);
                if (Math.Abs(Width - dock.DeckWidth) > 0.5) Width = dock.DeckWidth;
                if (Math.Abs(Height - dock.DeckHeight) > 0.5) Height = dock.DeckHeight;
                if (Math.Abs(Left - dock.DeckLeft) > 0.5) Left = dock.DeckLeft;
                if (Math.Abs(Top - dock.DeckTop) > 0.5) Top = dock.DeckTop;
                var desiredTail = dock.Side == CyberdeckDockSide.LeftOfAvatar
                    ? Controls.HudTailSide.Right
                    : Controls.HudTailSide.Left;
                if (DeckHull.TailSide != desiredTail)
                {
                    DeckHull.TailSide = desiredTail;
                }
                return dock;
            }

            var wa = SystemParameters.WorkArea;
            Width = Math.Min(CyberdeckDockLayout.DefaultDockedWidth, Math.Max(460.0, wa.Width - 32.0));
            Height = Math.Min(CyberdeckDockLayout.DefaultDockedHeight, Math.Max(520.0, wa.Height - 32.0));
            Left = Math.Max(wa.Left + 16.0, wa.Right - Width - 24.0);
            Top = Math.Max(wa.Top + 16.0, wa.Bottom - Height - 24.0);
            DeckHull.TailSide = Controls.HudTailSide.Right;
            return null;
        }
        finally
        {
            _isDocking = false;
        }
    }

    public void HideForAvatarMotion()
    {
        if (!IsVisible) return;
        _hiddenForAvatarMotion = true;
        Hide();
    }

    public void RestoreAfterAvatarMotion(AvatarBoundsSnapshot bounds)
    {
        _lastDockedAvatarBounds = bounds;
        if (!_hiddenForAvatarMotion)
        {
            if (IsVisible)
            {
                DockNearAvatar(bounds);
            }
            return;
        }
        _hiddenForAvatarMotion = false;
        DockNearAvatar(bounds);
        Show();
        DockNearAvatar(bounds);
        AnimateDeckEntrance();
    }

    public void ReanchorToAvatarIfVisible(AvatarBoundsSnapshot bounds)
    {
        _lastDockedAvatarBounds = bounds;
        if (IsVisible && !_hiddenForAvatarMotion)
        {
            DockNearAvatar(bounds);
        }
    }

    public void AnimateDeckEntrance()
    {
        // Keep layered WPF window crisp with zero DWM stale-frame flicker on Show().
        DeckHull.BeginAnimation(OpacityProperty, null);
        DeckHull.Opacity = 1.0;
        DeckSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        DeckSlideTransform.Y = 0.0;
    }

    public void HideToCompanion(bool notifyHidden = true)
    {
        _hiddenForAvatarMotion = false;
        if (!IsVisible) return;
        Hide();
        if (notifyHidden)
        {
            CyberdeckHiddenOrMinimized?.Invoke();
        }
    }

    public void RefreshLocalizedRuntimeStrings()
    {
        foreach (var msg in _messages)
        {
            msg.RefreshDisplayRole();
        }
        ApplySnapshotToUi(_settingsSnap);
        if (!_voiceActive)
        {
            MicButton.Content = UiStrings.T("Chat.VoiceBtn");
        }
        UpdateWakeAndVoskUi();
        RefreshMcpServersList();
        UpdateManageKeysButtonLabel();
        SetHubStatus(UiStrings.T("Hub.StatusReady"));
        RefreshHubCustomUnitHint();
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
        if (_activeSection is CyberdeckSection.Hub or CyberdeckSection.Tasks && _brain.IsConnected)
        {
            _ = RefreshHubPanelsAsync();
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

    private void OnCollapseToMicroHudClick(object sender, RoutedEventArgs e)
    {
        var targetTab = _activeSection switch
        {
            CyberdeckSection.Tasks => MicroHudTab.Tasks,
            CyberdeckSection.Hub => MicroHudTab.Controls,
            _ => MicroHudTab.Chat,
        };
        HideToCompanion(notifyHidden: false);
        CollapseToMicroHudRequested?.Invoke(targetTab);
    }

    private void OnCloseWindowClick(object sender, RoutedEventArgs e) => HideToCompanion(notifyHidden: true);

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

    public IReadOnlyList<MicroHudFeedEntry> GetRecentChatFeed(int maxCount = 60)
    {
        int cap = Math.Clamp(maxCount, 1, 200);
        var filtered = _messages
            .Where(m => (string.Equals(m.Role, "You", StringComparison.Ordinal)
                      || string.Equals(m.Role, "Capri", StringComparison.Ordinal))
                     && !string.IsNullOrWhiteSpace(m.Text))
            .TakeLast(cap)
            .Select(m => new MicroHudFeedEntry(
                IsUser: string.Equals(m.Role, "You", StringComparison.Ordinal),
                Text: m.Text.Trim(),
                TurnId: m.TurnId ?? string.Empty,
                CanRegenerate: m.CanRegenerateVisibility == Visibility.Visible,
                CanRewind: m.CanMutateTurnVisibility == Visibility.Visible))
            .ToList();
        return filtered;
    }

    private void EmitActiveChatPreview()
    {
        var lastCapri = _messages.LastOrDefault(m => string.Equals(m.Role, "Capri", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(m.Text));
        ActiveChatPreviewSynced?.Invoke(lastCapri?.Text);
        ActiveChatFeedSynced?.Invoke(GetRecentChatFeed());
    }

    private void UpdateEmptyChatVisibility()
    {
        EmptyChatOverlay.Visibility = _messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SelectSection(CyberdeckSection section, bool reloadIfSettings = true)
    {
        // v0.8.0 Terminal architecture: Chat lives exclusively in Micro-HUD; Cyberdeck is the 4-tab Terminal.
        if (section == CyberdeckSection.Chat)
        {
            section = CyberdeckSection.Hub;
        }
        bool changed = _activeSection != section;
        _activeSection = section;
        ChatSectionView.Visibility = Visibility.Collapsed;
        TasksSectionView.Visibility = section == CyberdeckSection.Tasks ? Visibility.Visible : Visibility.Collapsed;
        HubSectionView.Visibility = section == CyberdeckSection.Hub ? Visibility.Visible : Visibility.Collapsed;
        MemorySectionView.Visibility = section == CyberdeckSection.Memory ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionView.Visibility = section == CyberdeckSection.Settings ? Visibility.Visible : Visibility.Collapsed;

        if (changed)
        {
            UIElement activeView = section switch
            {
                CyberdeckSection.Tasks => TasksSectionView,
                CyberdeckSection.Hub => HubSectionView,
                CyberdeckSection.Memory => MemorySectionView,
                _ => SettingsSectionView,
            };
            AnimateSectionEntrance(activeView);
        }

        HighlightNavButton(NavChatBtn, false);
        HighlightNavButton(NavTasksBtn, section == CyberdeckSection.Tasks);
        HighlightNavButton(NavHubBtn, section == CyberdeckSection.Hub);
        HighlightNavButton(NavMemoryBtn, section == CyberdeckSection.Memory);
        HighlightNavButton(NavSettingsBtn, section == CyberdeckSection.Settings);
        if (TermFooterRightText is not null)
        {
            TermFooterRightText.Text = section switch
            {
                CyberdeckSection.Tasks => "Tasks",
                CyberdeckSection.Hub => "Controls",
                CyberdeckSection.Memory => "Memory",
                _ => "Settings",
            };
        }

        if (reloadIfSettings && section == CyberdeckSection.Settings && _brain.IsConnected)
        {
            _ = SafeLoadSettingsAsync();
        }
        else if (section == CyberdeckSection.Memory && _brain.IsConnected)
        {
            _ = LoadMemorySnapshotAsync();
        }
        else if (section is CyberdeckSection.Hub or CyberdeckSection.Tasks && _brain.IsConnected)
        {
            _ = RefreshHubPanelsAsync();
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
            else if (_activeSection is CyberdeckSection.Hub or CyberdeckSection.Tasks)
            {
                await RefreshHubPanelsAsync().ConfigureAwait(true);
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
    }

    private static void HighlightChip(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? ChipActiveBg : ChipIdleBg;
        btn.BorderBrush = active ? ChipActiveBorder : ChipIdleBorder;
        btn.Foreground = active ? System.Windows.Media.Brushes.White : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE2, 0xE8, 0xF0));
    }

    private void OnNavChatClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Chat);
    private void OnNavTasksClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Tasks);
    private void OnNavHubClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Hub);
    private void OnNavMemoryClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Memory);
    private void OnNavSettingsClick(object sender, RoutedEventArgs e) => SelectSection(CyberdeckSection.Settings);

    public void UpdateChildStatus(ManagedChildKind kind, ManagedChildState state, string? detail)
    {
        var label = string.IsNullOrWhiteSpace(detail) ? $"{kind}: {state}" : $"{kind}: {state} ({detail})";
        var dotColor = state switch
        {
            ManagedChildState.Running => System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0xB0),
            ManagedChildState.Faulted or ManagedChildState.Stopped => System.Windows.Media.Color.FromRgb(0xE0, 0x5A, 0x6B),
            _ => System.Windows.Media.Color.FromRgb(0xEB, 0xB0, 0x4E),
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
            if (state == ManagedChildState.Running && _initialized)
            {
                _ = SyncAvatarConfigWithRetryAsync();
            }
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
        var thumb = kind == "image" ? ChatImageHelper.LoadPreviewBitmap(filePath, decodePixelWidth: 112) : null;
        _attachments.Add(new ComposerAttachmentItem($"{prefix}: {Path.GetFileName(filePath)}", filePath, kind, thumb));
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
            _ = RunSilentUpdateCheckIfDueAsync();
        }
        catch (Exception ex)
        {
            AppendSystemNotice(UiStrings.F("Chat.LoadBrainError", ex.Message));
        }
    }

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
            if (e.Key is Key.D1 or Key.NumPad1)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Tasks);
            }
            else if (e.Key is Key.D2 or Key.NumPad2)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Hub);
            }
            else if (e.Key is Key.D3 or Key.NumPad3)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Memory);
            }
            else if (e.Key is Key.D4 or Key.NumPad4)
            {
                e.Handled = true;
                SelectSection(CyberdeckSection.Settings);
            }
            else if (e.Key == Key.N)
            {
                e.Handled = true;
                _ = CreateNewSessionAsync();
                CollapseToMicroHudRequested?.Invoke(MicroHudTab.Chat);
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
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            FilesDroppedToHudRequested?.Invoke(files);
            e.Handled = true;
        }
    }
}
