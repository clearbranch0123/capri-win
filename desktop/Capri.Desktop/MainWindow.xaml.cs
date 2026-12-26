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
    private WindowState _lastWindowState = WindowState.Normal;
    private DateTime _lastAvatarNudgeUtc = DateTime.MinValue;
    private Rect _savedDockedBounds = new(0, 0, CyberdeckDockLayout.DefaultDockedWidth, CyberdeckDockLayout.DefaultDockedHeight);

    public long WindowHandle => new System.Windows.Interop.WindowInteropHelper(this).Handle.ToInt64();
    public bool IsExpanded => _isExpanded || WindowState == WindowState.Maximized;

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
    public event Action<bool>? ExpandedStateChanged;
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
        UpdateMaximizedLayout();
        ExpandedStateChanged?.Invoke(_isExpanded);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        var prev = _lastWindowState;
        _lastWindowState = WindowState;
        UpdateMaximizedLayout();
        if (WindowState == WindowState.Minimized)
        {
            CyberdeckHiddenOrMinimized?.Invoke();
        }
        else if (prev == WindowState.Minimized && WindowState == WindowState.Normal)
        {
            ExpandedStateChanged?.Invoke(_isExpanded);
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
        ExpandedStateChanged?.Invoke(_isExpanded);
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
        HubStatusText.Text = UiStrings.T("Hub.StatusReady");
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

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => HideToCompanion(notifyHidden: true);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) => ToggleExpandedLayout();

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
        TasksSectionView.Visibility = section == CyberdeckSection.Tasks ? Visibility.Visible : Visibility.Collapsed;
        HubSectionView.Visibility = section == CyberdeckSection.Hub ? Visibility.Visible : Visibility.Collapsed;
        MemorySectionView.Visibility = section == CyberdeckSection.Memory ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionView.Visibility = section == CyberdeckSection.Settings ? Visibility.Visible : Visibility.Collapsed;

        if (changed)
        {
            UIElement activeView = section switch
            {
                CyberdeckSection.Chat => ChatSectionView,
                CyberdeckSection.Tasks => TasksSectionView,
                CyberdeckSection.Hub => HubSectionView,
                CyberdeckSection.Memory => MemorySectionView,
                _ => SettingsSectionView,
            };
            AnimateSectionEntrance(activeView);
            if (IsVisible && !_isStreamingTurn && section is CyberdeckSection.Tasks or CyberdeckSection.Memory or CyberdeckSection.Hub)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastAvatarNudgeUtc).TotalMilliseconds >= 1500)
                {
                    _lastAvatarNudgeUtc = now;
                    _ = _avatar.SendLocomotionAsync("nudge");
                }
            }
        }

        HighlightNavButton(NavChatBtn, section == CyberdeckSection.Chat);
        HighlightNavButton(NavTasksBtn, section == CyberdeckSection.Tasks);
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
}
