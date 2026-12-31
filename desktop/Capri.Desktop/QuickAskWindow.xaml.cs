using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Capri.Desktop.Controls;
using Capri.Desktop.Core.Formatting;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public sealed class MicroHudFeedBubbleViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _isEditing;
    private string _editDraft = string.Empty;

    public bool IsUser { get; init; }
    public string TurnId { get; init; } = string.Empty;
    public bool CanRegenerate { get; init; }
    public bool CanRewind { get; init; }
    public string RoleLabel { get; set; } = string.Empty;
    public string RawText { get; init; } = string.Empty;
    public System.Windows.Media.Brush RoleBrush { get; init; } = System.Windows.Media.Brushes.White;
    public System.Windows.Media.Brush AccentBrush { get; init; } = System.Windows.Media.Brushes.White;
    public System.Windows.Media.Brush CardBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public System.Windows.Media.Brush CardBorder { get; init; } = System.Windows.Media.Brushes.Transparent;
    public ObservableCollection<ChatBlockViewModel> Blocks { get; } = new();
    public ObservableCollection<BitmapSource> InlineImages { get; } = new();
    public Visibility InlineImagesVisibility => InlineImages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CanEditVisibility => (IsUser && !string.IsNullOrEmpty(TurnId)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CanRegenerateVisibility => (!IsUser && CanRegenerate && !string.IsNullOrEmpty(TurnId)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CanRewindVisibility => (CanRewind && !string.IsNullOrEmpty(TurnId)) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CanDeleteVisibility => !string.IsNullOrEmpty(TurnId) ? Visibility.Visible : Visibility.Collapsed;

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (_isEditing == value) return;
            _isEditing = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEditing)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditPanelVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReadPanelVisibility)));
        }
    }

    public string EditDraft
    {
        get => _editDraft;
        set
        {
            if (_editDraft == value) return;
            _editDraft = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditDraft)));
        }
    }

    public Visibility EditPanelVisibility => _isEditing ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReadPanelVisibility => _isEditing ? Visibility.Collapsed : Visibility.Visible;
}

public partial class QuickAskWindow : Window
{
    public event Func<string, IReadOnlyList<ChatAttachment>, Action<string>, Task>? QuickAskSubmitted;
    public event Action? OpenCyberdeckRequested;
    public event Action<CyberdeckSection>? OpenDeckSectionRequested;
    public event Action? CancelActiveRequested;
    public event Action? SnipRequested;
    public event Func<Action<string>?, Task<string?>>? VoiceCaptureRequested;
    public event Action? VoiceStopRequested;
    public event Action? AvatarNudgeRequested;
    public event Func<Task>? NewChatRequested;
    public event Func<Task<IReadOnlyList<MicroHudSessionEntry>>>? ListSessionsRequested;
    public event Func<string, Task>? SwitchSessionRequested;
    public event Func<string, Task>? DeleteSessionRequested;
    public event Func<string, string, Action<string>?, Task>? EditTurnRequested;
    public event Func<string, Action<string>?, Task>? RegenerateTurnRequested;
    public event Func<string, Task>? RewindTurnRequested;
    public event Func<string, Task>? DeleteTurnRequested;

    private const double CompactHudHeight = 336.0;
    private const double ExpandedHudHeight = 500.0;
    private bool _expandedHud;
    private double InteractiveHudHeight => _expandedHud ? ExpandedHudHeight : CompactHudHeight;

    private const int MaxAttachments = 6;
    private readonly TempAttachmentTracker _tempTracker;
    private readonly List<ChatAttachment> _attachments = new();
    private readonly ObservableCollection<ComposerAttachmentItem> _hudAttachments = new();
    private readonly ObservableCollection<ChatBlockViewModel> _replyBlocks = new();
    private readonly ObservableCollection<MicroHudFeedBubbleViewModel> _feedItems = new();
    private readonly List<MicroHudFeedEntry> _syncedFeed = new();
    private readonly DispatcherTimer _autoHideTimer;
    private string _replyRawText = string.Empty;
    private AvatarBoundsSnapshot? _lastBounds;
    private bool _showingDefaultPrompt = true;
    private MicroHudTab _activeTab = MicroHudTab.Chat;

    private bool _busy;
    private bool _bgSpeechActive;
    private bool _passiveStreaming;
    private bool _voiceActive;
    private bool _isMouseInside;
    private bool _passiveMode;
    private bool _hiddenForAvatarMotion;
    private bool _wasPassiveBeforeMotion;
    private bool _wasInteractiveBeforeMotion;
    private bool _dismissedActiveTurnWithoutId;
    private string? _currentPassiveTurnId;
    private string? _dismissedPassiveTurnId;
    private MicroHudFeedBubbleViewModel? _liveStreamBubble;
    private DateTime _lastAvatarNudgeUtc = DateTime.MinValue;
    private BubblePlacement? _lockedPlacement;
    private bool _isAnchoring;

    private void RequestAvatarNudge()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastAvatarNudgeUtc).TotalMilliseconds >= 1200)
        {
            _lastAvatarNudgeUtc = now;
            AvatarNudgeRequested?.Invoke();
        }
    }

    private static readonly SolidColorBrush ReadyStatusBrush = new(System.Windows.Media.Color.FromRgb(0x16, 0x30, 0x29));
    private static readonly SolidColorBrush ReadyStatusBorder = new(System.Windows.Media.Color.FromArgb(0x55, 0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush ReadyStatusFg = new(System.Windows.Media.Color.FromRgb(0x5C, 0xE5, 0xBC));
    private static readonly SolidColorBrush BusyStatusBrush = new(System.Windows.Media.Color.FromRgb(0x36, 0x19, 0x26));
    private static readonly SolidColorBrush BusyStatusBorder = new(System.Windows.Media.Color.FromArgb(0x88, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush BusyStatusFg = new(System.Windows.Media.Color.FromRgb(0xF5, 0xA3, 0xB9));
    private static readonly SolidColorBrush MutedTagBrush = new(System.Windows.Media.Color.FromRgb(0x7C, 0x87, 0xA6));
    private static readonly SolidColorBrush AttachTagBrush = new(System.Windows.Media.Color.FromRgb(0xE0, 0x7A, 0x99));

    private static readonly LinearGradientBrush TabActiveBg = new(
        System.Windows.Media.Color.FromRgb(0x28, 0x18, 0x29),
        System.Windows.Media.Color.FromRgb(0x1B, 0x1E, 0x34),
        new System.Windows.Point(0, 0),
        new System.Windows.Point(1, 1));
    private static readonly SolidColorBrush TabActiveBorder = new(System.Windows.Media.Color.FromArgb(0x88, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush TabActiveFg = new(System.Windows.Media.Color.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly SolidColorBrush TabIdleFg = new(System.Windows.Media.Color.FromRgb(0x8E, 0x98, 0xB3));

    private static readonly SolidColorBrush UserCardBg = new(System.Windows.Media.Color.FromRgb(0x1E, 0x16, 0x26));
    private static readonly SolidColorBrush UserCardBorder = new(System.Windows.Media.Color.FromArgb(0x55, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush UserAccentBrush = new(System.Windows.Media.Color.FromRgb(0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush UserRoleBrush = new(System.Windows.Media.Color.FromRgb(0xEA, 0x7A, 0x99));

    private static readonly SolidColorBrush CapriCardBg = new(System.Windows.Media.Color.FromRgb(0x14, 0x17, 0x26));
    private static readonly SolidColorBrush CapriCardBorder = new(System.Windows.Media.Color.FromArgb(0x48, 0x7B, 0x68, 0xE8));
    private static readonly SolidColorBrush CapriAccentBrush = new(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush CapriRoleBrush = new(System.Windows.Media.Color.FromRgb(0x5C, 0xE5, 0xBC));

    public QuickAskWindow(TempAttachmentTracker? tempTracker = null)
    {
        _tempTracker = tempTracker ?? new TempAttachmentTracker();
        InitializeComponent();
        ReplyBlocksControl.ItemsSource = _replyBlocks;
        ChatFeedControl.ItemsSource = _feedItems;
        HudAttachmentStrip.ItemsSource = _hudAttachments;
        InitializeMicroHudPanels();
        SetReplyContent(UiStrings.T("QuickAsk.DefaultPrompt"));
        SelectTab(MicroHudTab.Chat, animate: false);

        _autoHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(8),
        };
        _autoHideTimer.Tick += OnAutoHideTick;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _isMouseInside = false;
            }
        };
    }

    public MicroHudTab ActiveTab => _activeTab;
    public bool IsPassiveMode => _passiveMode;
    public bool IsBusy => _busy;

    private void SetHudStatus(bool busy, string? label = null)
    {
        StatusBadgeBorder.Background = busy ? BusyStatusFg : ReadyStatusFg;
        StatusBadgeBorder.BorderBrush = busy ? BusyStatusBorder : ReadyStatusBorder;
        var txt = label ?? (busy ? "SYNC" : "READY");
        StatusBadgeText.Text = txt;
        StatusBadgeBorder.ToolTip = txt;
    }

    private void ResetAttachBadge()
    {
        AttachBadgeText.Text = string.Empty;
        AttachBadgeText.Foreground = MutedTagBrush;
        _hudAttachments.Clear();
        HudAttachmentStrip.Visibility = Visibility.Collapsed;
    }

    private void SyncHudAttachmentStripVisibility()
    {
        HudAttachmentStrip.Visibility = (!_passiveMode && _hudAttachments.Count > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateStopButtonsVisibility()
    {
        bool canStop = _busy || _passiveStreaming || _bgSpeechActive;
        CancelButton.Visibility = canStop ? Visibility.Visible : Visibility.Collapsed;
        PassiveStopButton.Visibility = (_passiveMode && canStop) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateChatSurfaceVisibility()
    {
        bool showFeed = !_passiveMode && !_voiceActive && _feedItems.Count > 0;
        ChatFeedControl.Visibility = showFeed ? Visibility.Visible : Visibility.Collapsed;
        SingleReplyPanel.Visibility = showFeed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetCompactPassiveVisuals(bool passive)
    {
        if (passive)
        {
            SizeToContent = SizeToContent.Height;
            Height = double.NaN;
            MaxHeight = 320;
            ReplyScroll.MaxHeight = 220;
        }
        else
        {
            SizeToContent = SizeToContent.Manual;
            MaxHeight = InteractiveHudHeight;
            Height = InteractiveHudHeight;
            ReplyScroll.MaxHeight = double.PositiveInfinity;
        }

        MicroHudTabBar.Visibility = passive ? Visibility.Collapsed : Visibility.Visible;
        InputBarContainer.Visibility = passive ? Visibility.Collapsed : Visibility.Visible;
        HeaderActionsPanel.Visibility = passive ? Visibility.Collapsed : Visibility.Visible;
        SyncHudAttachmentStripVisibility();
        if (passive)
        {
            ClearInlineToast();
            ChatTabPanel.Visibility = Visibility.Visible;
            TasksTabPanel.Visibility = Visibility.Collapsed;
            ControlsScroll.Visibility = Visibility.Collapsed;
        }
        else
        {
            ApplyTabPanelVisibility(_activeTab);
        }
        UpdateChatSurfaceVisibility();
        UpdateStopButtonsVisibility();
        ReplyScroll.Cursor = passive ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
    }

    private void OnHudToggleExpandClick(object sender, RoutedEventArgs e)
    {
        if (_passiveMode) return;
        _expandedHud = !_expandedHud;
        MaxHeight = InteractiveHudHeight;
        Height = InteractiveHudHeight;
        HudExpandButton.Content = _expandedHud ? "⤡" : "↕";
        if (IsVisible && _lastBounds is not null)
        {
            _ = Dispatcher.InvokeAsync(() => AnchorTo(_lastBounds, allowPlacementFlip: false), DispatcherPriority.Loaded);
        }
    }

    private void ApplyTabPanelVisibility(MicroHudTab tab)
    {
        bool isChat = tab == MicroHudTab.Chat;
        ChatTabPanel.Visibility = isChat ? Visibility.Visible : Visibility.Collapsed;
        TasksTabPanel.Visibility = tab == MicroHudTab.Tasks ? Visibility.Visible : Visibility.Collapsed;
        ControlsScroll.Visibility = tab == MicroHudTab.Controls ? Visibility.Visible : Visibility.Collapsed;
        HudSessionsToggleButton.Visibility = isChat ? Visibility.Visible : Visibility.Collapsed;
        NewChatHudButton.Visibility = isChat ? Visibility.Visible : Visibility.Collapsed;
        if (!isChat)
        {
            HudSessionsDrawer.Visibility = Visibility.Collapsed;
        }
    }

    private static void HighlightTabButton(System.Windows.Controls.Button btn, bool active)
    {
        btn.Tag = active ? "active" : null;
    }

    public void SelectTab(MicroHudTab tab, bool animate = true)
    {
        bool changed = _activeTab != tab;
        _activeTab = tab;
        if (HudRemPresetCombo.IsDropDownOpen)
        {
            HudRemPresetCombo.IsDropDownOpen = false;
        }

        HighlightTabButton(TabChatBtn, tab == MicroHudTab.Chat);
        HighlightTabButton(TabTasksBtn, tab == MicroHudTab.Tasks);
        HighlightTabButton(TabControlsBtn, tab == MicroHudTab.Controls);

        if (!_passiveMode)
        {
            ApplyTabPanelVisibility(tab);
            if (changed && animate && IsVisible)
            {
                AnimateTabTransition();
                RequestAvatarNudge();
            }
            if (tab == MicroHudTab.Chat && IsVisible)
            {
                ReplyScroll.ScrollToEnd();
                QueryBox.Focus();
            }
            else if (IsVisible)
            {
                RefreshActivePanelState();
            }
            if (IsVisible && _lastBounds is not null)
            {
                _ = Dispatcher.InvokeAsync(() => AnchorTo(_lastBounds, allowPlacementFlip: false), DispatcherPriority.Loaded);
            }
        }
    }

    private void AnimateTabTransition()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
        var slide = new DoubleAnimation(5.0, 0.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
        TabContentHost.BeginAnimation(OpacityProperty, fade);
        TabSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private static void PopulateBlocks(ObservableCollection<ChatBlockViewModel> target, string text)
    {
        target.Clear();
        var parsed = MarkdownBlockParser.Parse(text);
        if (parsed.Count == 0 && !string.IsNullOrEmpty(text))
        {
            target.Add(new ChatBlockViewModel { Kind = MarkdownBlockKind.Paragraph, Content = text });
            return;
        }
        foreach (var b in parsed)
        {
            target.Add(new ChatBlockViewModel
            {
                Kind = b.Kind,
                Content = b.Content,
                LanguageLabel = string.IsNullOrWhiteSpace(b.Language) ? "code" : b.Language!,
            });
        }
    }

    private static MicroHudFeedBubbleViewModel CreateFeedBubble(
        bool isUser,
        string text,
        string turnId = "",
        bool canRegenerate = false,
        bool canRewind = false)
    {
        var (cleaned, imgs) = ChatImageHelper.ExtractInlineImages(text, decodePixelWidth: 320);
        var vm = new MicroHudFeedBubbleViewModel
        {
            IsUser = isUser,
            TurnId = turnId,
            CanRegenerate = canRegenerate,
            CanRewind = canRewind,
            RawText = string.IsNullOrWhiteSpace(cleaned) ? text : cleaned,
            RoleLabel = UiStrings.T(isUser ? "MicroHud.RoleYou" : "MicroHud.RoleCapri"),
            RoleBrush = isUser ? UserRoleBrush : CapriRoleBrush,
            AccentBrush = isUser ? UserAccentBrush : CapriAccentBrush,
            CardBg = isUser ? UserCardBg : CapriCardBg,
            CardBorder = isUser ? UserCardBorder : CapriCardBorder,
        };
        foreach (var img in imgs)
        {
            vm.InlineImages.Add(img);
        }
        if (!string.IsNullOrWhiteSpace(cleaned))
        {
            PopulateBlocks(vm.Blocks, cleaned);
        }
        return vm;
    }

    private void RebuildFeedItems()
    {
        _feedItems.Clear();
        foreach (var entry in _syncedFeed)
        {
            _feedItems.Add(CreateFeedBubble(entry.IsUser, entry.Text, entry.TurnId, entry.CanRegenerate, entry.CanRewind));
        }
        if (_liveStreamBubble is not null)
        {
            _feedItems.Add(_liveStreamBubble);
        }
        UpdateChatSurfaceVisibility();
    }

    private bool _awaitingStreamStart;

    public void SyncChatFeed(IReadOnlyList<MicroHudFeedEntry>? entries)
    {
        _syncedFeed.Clear();
        if (entries is not null)
        {
            foreach (var e in entries)
            {
                if (!string.IsNullOrWhiteSpace(e.Text))
                {
                    _syncedFeed.Add(e);
                }
            }
        }
        if (!_awaitingStreamStart && (!_busy || (_syncedFeed.Count > 0 && !_syncedFeed[^1].IsUser)))
        {
            _liveStreamBubble = null;
        }
        RebuildFeedItems();
        if (IsVisible && !_passiveMode && _activeTab == MicroHudTab.Chat)
        {
            ReplyScroll.ScrollToEnd();
        }
    }

    private void SetReplyContent(string? text)
    {
        var value = text ?? string.Empty;
        if (string.Equals(value, _replyRawText, StringComparison.Ordinal) && _replyBlocks.Count > 0)
        {
            return;
        }
        _replyRawText = value;
        PopulateBlocks(_replyBlocks, value);
    }

    private async void OnCopyCodeClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string code) return;
        try
        {
            System.Windows.Clipboard.SetText(code);
            var prev = btn.Content;
            btn.Content = UiStrings.T("Approval.CopiedBtn");
            await Task.Delay(1200).ConfigureAwait(true);
            btn.Content = prev;
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private void OnHudEditMsgClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || sender is not System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm } || string.IsNullOrEmpty(vm.TurnId))
        {
            return;
        }
        foreach (var item in _feedItems)
        {
            if (!ReferenceEquals(item, vm) && item.IsEditing)
            {
                item.IsEditing = false;
            }
        }
        vm.EditDraft = ChatImageHelper.SplitUserTextAndMediaAttachments(vm.RawText).CleanPrompt;
        vm.IsEditing = true;
    }

    private void OnHudCancelEditClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm })
        {
            vm.IsEditing = false;
        }
    }

    private async void OnHudEditKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { Tag: MicroHudFeedBubbleViewModel vm }) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.IsEditing = false;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await CommitHudEditAsync(vm).ConfigureAwait(true);
        }
    }

    private async void OnHudSaveEditClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm })
        {
            await CommitHudEditAsync(vm).ConfigureAwait(true);
        }
    }

    private Action<string> CreateHudLiveStreamCallback()
    {
        _awaitingStreamStart = true;
        if (_liveStreamBubble is null)
        {
            _liveStreamBubble = CreateFeedBubble(isUser: false, UiStrings.T("QuickAsk.Thinking"));
            RebuildFeedItems();
            ReplyScroll.ScrollToEnd();
        }
        return chunk =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                _awaitingStreamStart = false;
                if (!_busy || string.IsNullOrEmpty(chunk)) return;
                if (_liveStreamBubble is null)
                {
                    _liveStreamBubble = CreateFeedBubble(isUser: false, chunk);
                    RebuildFeedItems();
                }
                else
                {
                    PopulateBlocks(_liveStreamBubble.Blocks, chunk);
                }
                ReplyScroll.ScrollToEnd();
            });
        };
    }

    private async Task CommitHudEditAsync(MicroHudFeedBubbleViewModel vm)
    {
        if (_busy || string.IsNullOrEmpty(vm.TurnId) || EditTurnRequested is null) return;
        var draft = (vm.EditDraft ?? string.Empty).Trim();
        vm.IsEditing = false;
        await RunHudTurnMutationAsync(async () =>
        {
            var cb = CreateHudLiveStreamCallback();
            try
            {
                await EditTurnRequested(vm.TurnId, draft, cb).ConfigureAwait(true);
            }
            finally
            {
                _awaitingStreamStart = false;
                if (_liveStreamBubble is not null)
                {
                    _liveStreamBubble = null;
                    RebuildFeedItems();
                }
            }
        }).ConfigureAwait(true);
    }

    private async void OnHudRegenerateMsgClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || RegenerateTurnRequested is null || sender is not System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm } || string.IsNullOrEmpty(vm.TurnId))
        {
            return;
        }
        await RunHudTurnMutationAsync(async () =>
        {
            var cb = CreateHudLiveStreamCallback();
            try
            {
                await RegenerateTurnRequested(vm.TurnId, cb).ConfigureAwait(true);
            }
            finally
            {
                _awaitingStreamStart = false;
                if (_liveStreamBubble is not null)
                {
                    _liveStreamBubble = null;
                    RebuildFeedItems();
                }
            }
        }).ConfigureAwait(true);
    }

    private async void OnHudRewindMsgClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || RewindTurnRequested is null || sender is not System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm } || string.IsNullOrEmpty(vm.TurnId))
        {
            return;
        }
        await RunHudTurnMutationAsync(() => RewindTurnRequested(vm.TurnId)).ConfigureAwait(true);
    }

    private static FrameworkElement? FindBubbleContainer(DependencyObject? start)
    {
        var cur = start;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.ContentPresenter cp && VisualTreeHelper.GetParent(cp) is System.Windows.Controls.Panel)
            {
                return cp;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private async void OnHudDeleteMsgClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || DeleteTurnRequested is null || sender is not System.Windows.Controls.Button { Tag: MicroHudFeedBubbleViewModel vm } btn || string.IsNullOrEmpty(vm.TurnId))
        {
            return;
        }
        var container = FindBubbleContainer(btn);
        await RunHudTurnMutationAsync(async () =>
        {
            // Smooth exit animation runs inside the _busy guard so rapid double-clicks cannot re-enter
            if (container is not null)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(165);
                var shift = new TranslateTransform(0, 0);
                var scale = new ScaleTransform(1, 1);
                var grp = new TransformGroup();
                grp.Children.Add(scale);
                grp.Children.Add(shift);
                container.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
                container.RenderTransform = grp;
                container.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.0, dur) { EasingFunction = ease });
                shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0.0, -14.0, dur) { EasingFunction = ease });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.84, dur) { EasingFunction = ease });
                await Task.Delay(165).ConfigureAwait(true);
            }
            try
            {
                await DeleteTurnRequested(vm.TurnId).ConfigureAwait(true);
            }
            finally
            {
                // If delete failed or was skipped, restore the bubble so it never remains stuck at Opacity=0
                if (container is not null && _feedItems.Contains(vm))
                {
                    container.BeginAnimation(OpacityProperty, null);
                    container.Opacity = 1.0;
                    container.RenderTransform = Transform.Identity;
                }
            }
        }).ConfigureAwait(true);
    }

    private async Task RunHudTurnMutationAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        SendButton.IsEnabled = false;
        SetHudStatus(true);
        UpdateStopButtonsVisibility();
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowInlinePanelFeedback(ex.Message, isError: true);
        }
        finally
        {
            _busy = false;
            SendButton.IsEnabled = true;
            SetHudStatus(_bgSpeechActive);
            UpdateStopButtonsVisibility();
        }
    }

    public void SetBackgroundSpeechActive(bool speaking)
    {
        _bgSpeechActive = speaking;
        UpdateStopButtonsVisibility();
        if (speaking)
        {
            _autoHideTimer.Stop();
        }
        else if (_passiveMode && IsVisible && !_passiveStreaming && !_isMouseInside)
        {
            SchedulePassiveAutoHide(_replyRawText);
        }
    }

    public void CompletePassiveStreaming()
    {
        _dismissedActiveTurnWithoutId = false;
        if (!_passiveStreaming)
        {
            return;
        }
        _passiveStreaming = false;
        SetHudStatus(busy: false);
        UpdateStopButtonsVisibility();
        if (_passiveMode && IsVisible && !_bgSpeechActive && !_isMouseInside)
        {
            SchedulePassiveAutoHide(_replyRawText);
        }
    }

    public void SyncChatPreview(string? latestCapriReply)
    {
        if (latestCapriReply is null)
        {
            if (_passiveMode || !IsVisible)
            {
                foreach (var att in _attachments)
                {
                    _tempTracker.DeleteIfTemp(att.Path);
                }
                _attachments.Clear();
                ResetAttachBadge();
            }
            _passiveStreaming = false;
            _dismissedActiveTurnWithoutId = false;
            _currentPassiveTurnId = null;
            _dismissedPassiveTurnId = null;
            if (!_busy)
            {
                _liveStreamBubble = null;
            }
            _syncedFeed.Clear();
            RebuildFeedItems();
            _showingDefaultPrompt = true;
            SetReplyContent(UiStrings.T("QuickAsk.DefaultPrompt"));
            if (_passiveMode && IsVisible)
            {
                HideBubble(userDismissed: false);
            }
            return;
        }

        if (!_busy && !_voiceActive && !_passiveStreaming)
        {
            _showingDefaultPrompt = false;
            SetReplyContent(latestCapriReply.Trim());
            ReplyScroll.ScrollToEnd();
        }
    }

    public void RefreshLocalization()
    {
        if (_showingDefaultPrompt && !_busy && !_voiceActive && !_passiveStreaming)
        {
            SetReplyContent(UiStrings.T("QuickAsk.DefaultPrompt"));
        }
        if (_voiceActive)
        {
            MicButton.Background = BusyStatusBrush;
            MicButton.BorderBrush = BusyStatusBorder;
        }
        if (_liveStreamBubble is not null)
        {
            _liveStreamBubble.RoleLabel = UiStrings.T("MicroHud.RoleCapri");
        }
        RebuildFeedItems();
        RefreshActivePanelState();
    }

    private void SchedulePassiveAutoHide(string text)
    {
        if (_passiveStreaming || _bgSpeechActive || _isMouseInside)
        {
            _autoHideTimer.Stop();
            return;
        }
        int holdMs = Math.Clamp(6000 + (text?.Length ?? 0) * 40, 7500, 16_000);
        _autoHideTimer.Stop();
        _autoHideTimer.Interval = TimeSpan.FromMilliseconds(holdMs);
        _autoHideTimer.Start();
    }

    private bool _modalDialogOpen;

    public void HideForAvatarMotion()
    {
        if (!IsVisible || _modalDialogOpen)
        {
            return;
        }
        _hiddenForAvatarMotion = true;
        _wasPassiveBeforeMotion = _passiveMode;
        _wasInteractiveBeforeMotion = !_passiveMode;
        _lockedPlacement = null;
        _autoHideTimer.Stop();
        Hide();
    }

    public void RestoreAfterAvatarMotion(AvatarBoundsSnapshot bounds)
    {
        _lastBounds = bounds;
        if (!_hiddenForAvatarMotion)
        {
            if (IsVisible)
            {
                AnchorTo(bounds);
            }
            return;
        }

        _hiddenForAvatarMotion = false;
        bool isDismissedTurn = _wasPassiveBeforeMotion
            && !string.IsNullOrEmpty(_currentPassiveTurnId)
            && string.Equals(_currentPassiveTurnId, _dismissedPassiveTurnId, StringComparison.Ordinal);
        if (isDismissedTurn)
        {
            _wasInteractiveBeforeMotion = false;
            return;
        }

        bool shouldRestore = _wasInteractiveBeforeMotion
            || _wasPassiveBeforeMotion
            || _busy
            || _passiveStreaming
            || _bgSpeechActive;
        bool restoreInteractive = _wasInteractiveBeforeMotion && !_wasPassiveBeforeMotion;
        _wasInteractiveBeforeMotion = false;
        if (!shouldRestore)
        {
            return;
        }

        ShowActivated = restoreInteractive;
        SetCompactPassiveVisuals(!restoreInteractive);
        AnchorTo(bounds);
        Show();
        AnchorTo(bounds);
        AnimateBubbleEntrance();
        ShowActivated = true;

        if (restoreInteractive)
        {
            if (_activeTab == MicroHudTab.Chat)
            {
                QueryBox.Focus();
                ReplyScroll.ScrollToEnd();
            }
            else
            {
                RefreshActivePanelState();
            }
        }
        else if (_wasPassiveBeforeMotion && !_passiveStreaming && !_bgSpeechActive && !_isMouseInside)
        {
            _autoHideTimer.Stop();
            _autoHideTimer.Interval = TimeSpan.FromMilliseconds(5500);
            _autoHideTimer.Start();
        }
    }

    private void AnimateBubbleEntrance()
    {
        // Keep layered WPF window crisp with zero DWM stale-frame flicker on Show().
        BubbleCard.BeginAnimation(OpacityProperty, null);
        BubbleCard.Opacity = 1.0;
        BubbleSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        BubbleSlideTransform.Y = 0.0;
    }

    public void HideBubble(bool userDismissed = false)
    {
        // If the user closes interactive Micro-HUD (x / Esc) while Capri is actively thinking or speaking,
        // collapse gracefully into the compact floating speech island instead of losing her live reply.
        if (userDismissed && !_passiveMode && (_busy || _bgSpeechActive))
        {
            _passiveMode = true;
            _passiveStreaming = _busy;
            _hiddenForAvatarMotion = false;
            _wasInteractiveBeforeMotion = false;
            SetCompactPassiveVisuals(true);
            AnchorTo(_lastBounds);
            if (!_busy && !_bgSpeechActive && !_isMouseInside)
            {
                SchedulePassiveAutoHide(_replyRawText);
            }
            else
            {
                _autoHideTimer.Stop();
            }
            return;
        }

        if (userDismissed && _passiveMode)
        {
            if (!string.IsNullOrEmpty(_currentPassiveTurnId))
            {
                _dismissedPassiveTurnId = _currentPassiveTurnId;
            }
            else if (_busy || _passiveStreaming || _bgSpeechActive)
            {
                _dismissedActiveTurnWithoutId = true;
            }
        }
        _hiddenForAvatarMotion = false;
        _wasInteractiveBeforeMotion = false;
        _passiveMode = false;
        _passiveStreaming = false;
        _isMouseInside = false;
        _lockedPlacement = null;
        _autoHideTimer.Stop();
        ClearInlineToast();
        Hide();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible && _lastBounds is not null)
        {
            AnchorTo(_lastBounds);
        }
    }

    public void FocusInput(AvatarBoundsSnapshot? bounds = null, MicroHudTab? tab = null)
    {
        bool wasVisible = IsVisible;
        _hiddenForAvatarMotion = false;
        _wasInteractiveBeforeMotion = false;
        _passiveMode = false;
        _passiveStreaming = false;
        _dismissedActiveTurnWithoutId = false;
        _dismissedPassiveTurnId = null;
        _currentPassiveTurnId = null;
        _autoHideTimer.Stop();
        if (tab is { } requestedTab)
        {
            SelectTab(requestedTab, animate: false);
        }
        SetCompactPassiveVisuals(false);
        ShowActivated = true;
        AnchorTo(bounds);
        if (!wasVisible)
        {
            Show();
            AnchorTo(bounds);
            AnimateBubbleEntrance();
        }
        else
        {
            AnchorTo(bounds);
        }
        Activate();
        if (_activeTab == MicroHudTab.Chat)
        {
            ReplyScroll.ScrollToEnd();
            QueryBox.Focus();
            QueryBox.SelectAll();
        }
        else
        {
            RefreshActivePanelState();
        }
    }

    public void ShowPassiveMessage(string text, AvatarBoundsSnapshot? bounds = null, int autoHideMs = 8000)
    {
        if (_busy || (IsVisible && !_passiveMode) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        bool wasVisible = IsVisible;
        _passiveMode = true;
        _passiveStreaming = false;
        _hiddenForAvatarMotion = false;
        _currentPassiveTurnId = null;
        SetCompactPassiveVisuals(true);
        SetHudStatus(busy: false);
        _showingDefaultPrompt = false;
        SetReplyContent(text.Trim());
        ReplyScroll.ScrollToTop();
        ShowActivated = false;
        AnchorTo(bounds);
        if (!wasVisible)
        {
            Show();
            AnchorTo(bounds);
            AnimateBubbleEntrance();
        }
        else
        {
            AnchorTo(bounds);
        }
        ShowActivated = true;

        _autoHideTimer.Stop();
        _autoHideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(autoHideMs, 2000, 30_000));
        _autoHideTimer.Start();
    }

    public void ShowOrUpdateStreamingSpeech(string turnId, string text, AvatarBoundsSnapshot? bounds, bool isFinal)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        if ((IsVisible && !_passiveMode) || (_hiddenForAvatarMotion && _wasInteractiveBeforeMotion))
        {
            return;
        }
        if (_dismissedActiveTurnWithoutId)
        {
            _dismissedPassiveTurnId = turnId;
            _dismissedActiveTurnWithoutId = false;
            return;
        }
        if (!string.IsNullOrEmpty(_dismissedPassiveTurnId)
            && string.Equals(_dismissedPassiveTurnId, turnId, StringComparison.Ordinal))
        {
            return;
        }

        bool wasVisible = IsVisible;
        _passiveMode = true;
        _passiveStreaming = !isFinal;
        _currentPassiveTurnId = turnId;
        SetCompactPassiveVisuals(true);
        SetHudStatus(busy: !isFinal);
        _showingDefaultPrompt = false;
        SetReplyContent(text.Trim());
        ReplyScroll.ScrollToEnd();

        if (_hiddenForAvatarMotion)
        {
            _wasPassiveBeforeMotion = true;
            return;
        }

        if (!wasVisible)
        {
            ShowActivated = false;
            AnchorTo(bounds);
            Show();
            AnchorTo(bounds);
            AnimateBubbleEntrance();
            ShowActivated = true;
        }

        if (isFinal)
        {
            SchedulePassiveAutoHide(text);
        }
        else
        {
            _autoHideTimer.Stop();
        }
    }

    private void UpdateScrollViewportBudgets(double? overrideMaxH = null)
    {
        double maxH = overrideMaxH ?? (double.IsFinite(MaxHeight) && MaxHeight >= 200.0 ? MaxHeight : BubbleAnchorLayout.DefaultMicroHudMaxHeight);
        double toastReserve = HudToastBanner.Visibility == Visibility.Visible ? 50.0 : 0.0;
        if (_passiveMode)
        {
            ReplyScroll.MaxHeight = Math.Min(220.0, Math.Max(72.0, maxH - 100.0));
        }
        else
        {
            ReplyScroll.MaxHeight = double.PositiveInfinity;
        }
        TasksScroll.MaxHeight = Math.Max(90.0, maxH - 160.0 - toastReserve);
        ControlsScroll.MaxHeight = Math.Max(100.0, maxH - 140.0 - toastReserve);
    }

    public void AnchorTo(AvatarBoundsSnapshot? bounds, bool allowPlacementFlip = true)
    {
        if (_isAnchoring)
        {
            return;
        }
        _isAnchoring = true;
        try
        {
            bool avatarMoved = bounds is not null && (_lastBounds is null
                || Math.Abs(bounds.X - _lastBounds.X) > 6.0
                || Math.Abs(bounds.Y - _lastBounds.Y) > 6.0
                || Math.Abs(bounds.Width - _lastBounds.Width) > 1.0
                || Math.Abs(bounds.Height - _lastBounds.Height) > 1.0
                || Math.Abs(bounds.WorkLeft - _lastBounds.WorkLeft) > 1.0
                || Math.Abs(bounds.WorkTop - _lastBounds.WorkTop) > 1.0
                || Math.Abs(bounds.WorkWidth - _lastBounds.WorkWidth) > 1.0
                || Math.Abs(bounds.WorkHeight - _lastBounds.WorkHeight) > 1.0
                || Math.Abs((bounds.DpiScale ?? 1.0) - (_lastBounds.DpiScale ?? 1.0)) > 0.01);
            if (bounds is not null)
            {
                _lastBounds = bounds;
            }
            if (avatarMoved || !IsVisible)
            {
                _lockedPlacement = null;
            }

            var target = bounds ?? _lastBounds;
            var dpi = VisualTreeHelper.GetDpi(this);
            double desiredCeiling = _passiveMode ? 320.0 : InteractiveHudHeight;
            double maxH = BubbleAnchorLayout.ComputeMaxHudHeight(target, desiredCeiling, dpi.DpiScaleY);
            if (Math.Abs(MaxHeight - maxH) > 1.0)
            {
                MaxHeight = maxH;
            }
            UpdateScrollViewportBudgets(maxH);

            double bw = ActualWidth > 40.0 ? ActualWidth : Width;
            double bh = Math.Min(ActualHeight > 40.0 ? ActualHeight : 210.0, maxH);

            if (target is not null)
            {
                // Keep placement sticky during live height growth so TailSide changes cannot cause an Above<->Left layout loop.
                BubblePlacement? locked = allowPlacementFlip ? null : _lockedPlacement;
                if (locked is BubblePlacement.Above or BubblePlacement.Below)
                {
                    double effSy = target.DpiScale is { } d && double.IsFinite(d) && d is >= 0.5 and <= 5.0 ? d : dpi.DpiScaleY;
                    double bodyTopDip = (target.Y + target.Height * 0.14) / effSy;
                    double bodyBottomDip = (target.Y + target.Height * 0.96) / effSy;
                    double wtDip = target.WorkTop / effSy;
                    double wbDip = (target.WorkTop + target.WorkHeight) / effSy;
                    if ((locked == BubblePlacement.Above && bodyTopDip - 10.0 - (wtDip + 12.0) < bh)
                        || (locked == BubblePlacement.Below && (wbDip - 12.0) - (bodyBottomDip + 10.0) < bh))
                    {
                        locked = null;
                        _lockedPlacement = null;
                    }
                }
                double evalHeight = locked is null && !_passiveMode ? Math.Min(maxH, Math.Max(bh, 300.0)) : bh;
                var anchor = BubbleAnchorLayout.Compute(
                    target,
                    bw,
                    evalHeight,
                    dpi.DpiScaleX,
                    dpi.DpiScaleY,
                    preferredPlacement: locked);
                if (locked is null)
                {
                    _lockedPlacement = anchor.Placement;
                    // Re-compute exact Top with actual current bh for the chosen placement.
                    if (Math.Abs(evalHeight - bh) > 1.0)
                    {
                        anchor = BubbleAnchorLayout.Compute(
                            target,
                            bw,
                            bh,
                            dpi.DpiScaleX,
                            dpi.DpiScaleY,
                            preferredPlacement: _lockedPlacement);
                    }
                }
                if (Math.Abs(Left - anchor.Left) > 0.5) Left = anchor.Left;
                if (Math.Abs(Top - anchor.Top) > 0.5) Top = anchor.Top;
                HighlightAnchorSide(anchor.Placement);
            }
            else
            {
                var wa = SystemParameters.WorkArea;
                Left = Math.Max(wa.Left + 12.0, wa.Right - bw - 24.0);
                Top = Math.Max(wa.Top + 12.0, wa.Bottom - bh - 24.0);
                HighlightAnchorSide(BubblePlacement.Right);
            }
        }
        finally
        {
            _isAnchoring = false;
        }
    }

    private void HighlightAnchorSide(BubblePlacement placement)
    {
        BubbleCard.TailSide = placement switch
        {
            BubblePlacement.Above => HudTailSide.BottomRight,
            BubblePlacement.Below => HudTailSide.Top,
            BubblePlacement.Left => HudTailSide.Right,
            BubblePlacement.Right => HudTailSide.Left,
            _ => HudTailSide.BottomRight,
        };
    }

    public void AttachImage(string filePath, bool isTemp = false) =>
        AttachFile(filePath, "image", isTemp);

    public void AttachFile(string filePath, string? kindOverride = null, bool isTemp = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        if (_attachments.Count >= MaxAttachments ||
            _attachments.Any(a => string.Equals(a.Path, filePath, StringComparison.OrdinalIgnoreCase)))
        {
            if (isTemp)
            {
                _tempTracker.DiscardTempFile(filePath);
            }
            return;
        }
        if (isTemp)
        {
            _tempTracker.RegisterTempFile(filePath);
        }
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var kind = kindOverride ?? (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" ? "image" : "file");
        _attachments.Add(new ChatAttachment(filePath, kind));
        var thumb = kind == "image" ? ChatImageHelper.LoadPreviewBitmap(filePath, decodePixelWidth: 120) : null;
        _hudAttachments.Add(new ComposerAttachmentItem(Path.GetFileName(filePath), filePath, kind, thumb));
        SyncHudAttachmentStripVisibility();
    }

    private void OnRemoveHudAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string fullPath }) return;
        _attachments.RemoveAll(a => string.Equals(a.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        var item = _hudAttachments.FirstOrDefault(a => string.Equals(a.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            _hudAttachments.Remove(item);
        }
        _tempTracker.DeleteIfTemp(fullPath);
        SyncHudAttachmentStripVisibility();
    }

    private void OnAutoHideTick(object? sender, EventArgs e)
    {
        if (!_passiveMode || _busy || _passiveStreaming || _bgSpeechActive || _isMouseInside || QueryBox.IsKeyboardFocusWithin)
        {
            _autoHideTimer.Stop();
            return;
        }
        HideBubble(userDismissed: false);
    }

    private void OnWindowMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isMouseInside = true;
        _autoHideTimer.Stop();
    }

    private void OnWindowMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isMouseInside = false;
        if (_passiveMode && IsVisible && !_busy && !_passiveStreaming && !_bgSpeechActive)
        {
            _autoHideTimer.Stop();
            _autoHideTimer.Interval = TimeSpan.FromMilliseconds(4500);
            _autoHideTimer.Start();
        }
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isAnchoring || !IsVisible || _lastBounds is null)
        {
            return;
        }
        if (Math.Abs(e.NewSize.Height - e.PreviousSize.Height) < 1.5
            && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 1.5)
        {
            return;
        }
        AnchorTo(_lastBounds, allowPlacementFlip: false);
    }

    private void OnWindowDragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                AttachFile(f);
            }
        }
    }

    private void OnReplyAreaClick(object sender, MouseButtonEventArgs e)
    {
        if (_passiveMode)
        {
            FocusInput(_lastBounds, MicroHudTab.Chat);
        }
    }

    private void OnQueryTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        InputPlaceholderText.Visibility = string.IsNullOrEmpty(QueryBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnQueryBoxGotFocus(object sender, RoutedEventArgs e)
    {
        _passiveMode = false;
        _dismissedPassiveTurnId = null;
        _currentPassiveTurnId = null;
        _autoHideTimer.Stop();
        SetCompactPassiveVisuals(false);
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (HudRemPresetCombo.IsDropDownOpen)
            {
                HudRemPresetCombo.IsDropDownOpen = false;
                e.Handled = true;
                return;
            }
            HideBubble(userDismissed: true);
            e.Handled = true;
            return;
        }
        if (!_passiveMode && Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D1:
                    SelectTab(MicroHudTab.Chat);
                    e.Handled = true;
                    break;
                case Key.D2:
                    SelectTab(MicroHudTab.Tasks);
                    e.Handled = true;
                    break;
                case Key.D3:
                    SelectTab(MicroHudTab.Controls);
                    e.Handled = true;
                    break;
            }
        }
    }

    private void OnQueryKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        _passiveMode = false;
        _dismissedPassiveTurnId = null;
        _currentPassiveTurnId = null;
        _autoHideTimer.Stop();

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
                        AttachImage(path, isTemp: true);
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
            _ = SubmitAsync();
        }
    }

    private void OnTabChatClick(object sender, RoutedEventArgs e) => SelectTab(MicroHudTab.Chat);
    private void OnTabTasksClick(object sender, RoutedEventArgs e) => SelectTab(MicroHudTab.Tasks);
    private void OnTabControlsClick(object sender, RoutedEventArgs e) => SelectTab(MicroHudTab.Controls);

    private void OnOpenTasksBridgeClick(object sender, RoutedEventArgs e)
    {
        HideBubble();
        OpenDeckSectionRequested?.Invoke(CyberdeckSection.Tasks);
    }

    private void OnOpenHubBridgeClick(object sender, RoutedEventArgs e)
    {
        HideBubble();
        OpenDeckSectionRequested?.Invoke(CyberdeckSection.Hub);
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => _ = SubmitAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => CancelActiveRequested?.Invoke();

    private void OnSnipClick(object sender, RoutedEventArgs e)
    {
        HideBubble();
        SnipRequested?.Invoke();
    }

    public async Task SubmitExternalPromptAsync(string prompt, AvatarBoundsSnapshot? bounds)
    {
        if (string.IsNullOrWhiteSpace(prompt) || _busy || QuickAskSubmitted is null)
        {
            return;
        }
        FocusInput(bounds, MicroHudTab.Chat);
        await SubmitWithPromptAsync(prompt.Trim()).ConfigureAwait(true);
    }

    public void TriggerVoiceToggle() => OnMicClick(MicButton, new RoutedEventArgs());

    private async void OnMicClick(object sender, RoutedEventArgs e)
    {
        if (VoiceCaptureRequested is null) return;
        if (_voiceActive)
        {
            Services.UiSoundEffects.PlayVoiceStop();
            VoiceStopRequested?.Invoke();
            return;
        }

        Services.UiSoundEffects.PlayVoiceStart();
        _passiveMode = false;
        _dismissedPassiveTurnId = null;
        _currentPassiveTurnId = null;
        _autoHideTimer.Stop();
        SelectTab(MicroHudTab.Chat, animate: false);
        _voiceActive = true;
        SetCompactPassiveVisuals(false);
        MicButton.Background = BusyStatusBrush;
        MicButton.BorderBrush = BusyStatusBorder;
        SetHudStatus(busy: true, label: "REC");
        _showingDefaultPrompt = false;
        SetReplyContent(UiStrings.T("QuickAsk.Listening"));
        try
        {
            var text = await VoiceCaptureRequested.Invoke(st =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (!_voiceActive) return;
                    SetReplyContent(st switch
                    {
                        "transcribing" => UiStrings.T("QuickAsk.Transcribing"),
                        "listening" => UiStrings.T("QuickAsk.Listening"),
                        _ => _replyRawText,
                    });
                });
            }).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(text))
            {
                QueryBox.Text = string.IsNullOrWhiteSpace(QueryBox.Text) ? text : $"{QueryBox.Text} {text}";
                QueryBox.CaretIndex = QueryBox.Text.Length;
                QueryBox.Focus();
                SetReplyContent(UiStrings.T("QuickAsk.VoiceRecognized"));
            }
            else
            {
                SetReplyContent(UiStrings.T("QuickAsk.VoiceEmpty"));
            }
        }
        catch (Exception ex)
        {
            SetReplyContent(ex.Message);
        }
        finally
        {
            _voiceActive = false;
            MicButton.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
            MicButton.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
            SetHudStatus(busy: false);
            UpdateChatSurfaceVisibility();
        }
    }

    private void OnHudExportChatMarkdownClick(object sender, RoutedEventArgs e)
    {
        if (_syncedFeed.Count == 0)
        {
            ShowInlinePanelFeedback(UiStrings.T("MicroHud.ExportMdEmpty"), isError: true);
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = UiStrings.T("MicroHud.ExportMdTitle"),
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt",
            DefaultExt = ".md",
            FileName = $"capri-chat-{DateTime.Now:yyyyMMdd-HHmm}.md",
        };
        bool? picked;
        _modalDialogOpen = true;
        try
        {
            picked = dlg.ShowDialog(this);
        }
        finally
        {
            _modalDialogOpen = false;
        }
        if (picked != true || string.IsNullOrWhiteSpace(dlg.FileName))
        {
            return;
        }
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"# Capri Chat Export ({DateTime.Now:yyyy-MM-dd HH:mm})");
            sb.AppendLine();
            string youLabel = UiStrings.T("MicroHud.RoleYou");
            string capriLabel = UiStrings.T("MicroHud.RoleCapri");
            foreach (var entry in _syncedFeed)
            {
                sb.AppendLine($"## {(entry.IsUser ? youLabel : capriLabel)}");
                sb.AppendLine();
                sb.AppendLine(entry.Text.Trim());
                sb.AppendLine();
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            HudSessionsDrawer.Visibility = Visibility.Collapsed;
            ShowInlinePanelFeedback(UiStrings.F("MicroHud.ExportMdSaved", Path.GetFileName(dlg.FileName)), isError: false);
        }
        catch (Exception ex)
        {
            ShowInlinePanelFeedback(ex.Message, isError: true);
        }
    }

    private async void OnHudToggleSessionsClick(object sender, RoutedEventArgs e)
    {
        if (HudSessionsDrawer.Visibility == Visibility.Visible)
        {
            HudSessionsDrawer.Visibility = Visibility.Collapsed;
            return;
        }
        SelectTab(MicroHudTab.Chat);
        if (ListSessionsRequested is not null)
        {
            try
            {
                HudSessionsList.ItemsSource = await ListSessionsRequested.Invoke().ConfigureAwait(true);
            }
            catch
            {
            }
        }
        HudSessionsDrawer.Visibility = Visibility.Visible;
    }

    private async void OnHudSelectSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string sid } || SwitchSessionRequested is null) return;
        try
        {
            await SwitchSessionRequested.Invoke(sid).ConfigureAwait(true);
            HudSessionsDrawer.Visibility = Visibility.Collapsed;
            QueryBox.Focus();
        }
        catch (Exception ex)
        {
            ShowInlinePanelFeedback(ex.Message, isError: true, durationMs: 3500);
        }
    }

    private async void OnHudDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string sid } || DeleteSessionRequested is null) return;
        try
        {
            await DeleteSessionRequested.Invoke(sid).ConfigureAwait(true);
            if (ListSessionsRequested is not null)
            {
                HudSessionsList.ItemsSource = await ListSessionsRequested.Invoke().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            ShowInlinePanelFeedback(ex.Message, isError: true, durationMs: 3500);
        }
    }

    private void OnHudAttachFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiStrings.T("Chat.AttachDialogTitle"),
            Multiselect = true,
            Filter = "Supported files|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.pdf;*.docx;*.xlsx;*.txt;*.md;*.json;*.py;*.cs;*.rs;*.log|All files|*.*",
        };
        _modalDialogOpen = true;
        try
        {
            if (dlg.ShowDialog(this) == true)
            {
                foreach (var f in dlg.FileNames)
                {
                    AttachFile(f);
                }
                QueryBox.Focus();
            }
        }
        finally
        {
            _modalDialogOpen = false;
        }
    }

    private async void OnHudNewChatClick(object sender, RoutedEventArgs e)
    {
        if (NewChatRequested is null) return;
        try
        {
            await NewChatRequested.Invoke().ConfigureAwait(true);
            SelectTab(MicroHudTab.Chat);
            QueryBox.Focus();
            ShowInlinePanelFeedback(UiStrings.T("Chat.NewSessionTitle"), isError: false, durationMs: 2200);
        }
        catch (Exception ex)
        {
            ShowInlinePanelFeedback(ex.Message, isError: true, durationMs: 4000);
        }
    }

    private void OnOpenDeckClick(object sender, RoutedEventArgs e)
    {
        var section = _activeTab switch
        {
            MicroHudTab.Tasks => CyberdeckSection.Tasks,
            MicroHudTab.Controls => CyberdeckSection.Hub,
            _ => CyberdeckSection.Chat,
        };
        HideBubble();
        if (OpenDeckSectionRequested is not null)
        {
            OpenDeckSectionRequested.Invoke(section);
        }
        else
        {
            OpenCyberdeckRequested?.Invoke();
        }
    }

    private void OnHideClick(object sender, RoutedEventArgs e) => HideBubble(userDismissed: true);

    private async Task SubmitAsync()
    {
        var text = QueryBox.Text.Trim();
        if (_busy || (string.IsNullOrEmpty(text) && _attachments.Count == 0) || QuickAskSubmitted is null)
        {
            return;
        }
        QueryBox.Clear();
        await SubmitWithPromptAsync(text).ConfigureAwait(true);
    }

    private async Task SubmitWithPromptAsync(string prompt)
    {
        if (_busy || QuickAskSubmitted is null)
        {
            return;
        }

        _passiveMode = false;
        _dismissedActiveTurnWithoutId = false;
        _dismissedPassiveTurnId = null;
        _currentPassiveTurnId = null;
        _autoHideTimer.Stop();
        SelectTab(MicroHudTab.Chat, animate: false);

        var rawAtts = _attachments.ToArray();
        var atts = rawAtts.Select(att =>
        {
            if (string.Equals(att.Kind, "image", StringComparison.OrdinalIgnoreCase))
            {
                var persisted = ChatImageHelper.PersistThumbnailCopy(att.Path);
                return new ChatAttachment(persisted, att.Kind);
            }
            return att;
        }).ToArray();
        var attTags = string.Join(" · ", atts.Select(a => $"[{(a.Kind == "image" ? "IMG" : "FILE")}: {Path.GetFileName(a.Path)}]"));
        var feedUserText = atts.Length == 0
            ? prompt
            : (string.IsNullOrWhiteSpace(prompt) ? attTags : $"{prompt}\n\n{attTags}");
        _attachments.Clear();
        ResetAttachBadge();
        foreach (var raw in rawAtts)
        {
            if (!atts.Any(a => string.Equals(a.Path, raw.Path, StringComparison.OrdinalIgnoreCase)))
            {
                _tempTracker.DeleteIfTemp(raw.Path);
            }
        }

        _busy = true;
        SetHudStatus(busy: true);
        SendButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        _showingDefaultPrompt = false;

        // Immediately append the user turn + live streaming Capri bubble into the mini-feed
        _syncedFeed.Add(new MicroHudFeedEntry(IsUser: true, Text: feedUserText));
        while (_syncedFeed.Count > 60)
        {
            _syncedFeed.RemoveAt(0);
        }
        _liveStreamBubble = CreateFeedBubble(isUser: false, UiStrings.T("QuickAsk.Thinking"));
        RebuildFeedItems();
        SetReplyContent(UiStrings.T("QuickAsk.Thinking"));
        ReplyScroll.ScrollToEnd();

        bool hadError = false;
        string? errorText = null;
        try
        {
            await QuickAskSubmitted.Invoke(prompt, atts, preview =>
            {
                Dispatcher.InvokeAsync(() =>
                {
                    _showingDefaultPrompt = false;
                    SetReplyContent(preview);
                    if (_liveStreamBubble is not null)
                    {
                        PopulateBlocks(_liveStreamBubble.Blocks, preview);
                    }
                    ReplyScroll.ScrollToEnd();
                });
            });
        }
        catch (Exception ex)
        {
            hadError = true;
            errorText = UiStrings.F("Chat.ErrorTag", ex.Message);
            SetReplyContent(errorText);
        }
        finally
        {
            _busy = false;
            _liveStreamBubble = null;
            if (hadError && !string.IsNullOrWhiteSpace(errorText))
            {
                _syncedFeed.Add(new MicroHudFeedEntry(IsUser: false, Text: errorText));
                while (_syncedFeed.Count > 60)
                {
                    _syncedFeed.RemoveAt(0);
                }
            }
            RebuildFeedItems();
            SetHudStatus(busy: false);
            SendButton.IsEnabled = true;
            UpdateStopButtonsVisibility();
            ReplyScroll.ScrollToEnd();
        }
    }
}
