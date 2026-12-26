using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Capri.Desktop.Core.Layout;
using Capri.Desktop.Core.Localization;
using Capri.Desktop.Core.QuickActions;

namespace Capri.Desktop;

public partial class QuickAskWindow
{
    public event Func<Task<(bool Ok, string ErrorMessage, IReadOnlyList<TodoItemView> Todos, IReadOnlyList<ReminderItemView> Reminders)>>? RefreshOrganizerRequested;
    public event Func<Dictionary<string, object?>, Task<(bool Ok, string ErrorMessage, IReadOnlyList<TodoItemView> Todos, IReadOnlyList<ReminderItemView> Reminders)>>? MutateOrganizerRequested;
    public event Func<ForegroundContextSnapshot>? ExternalContextRequested;
    public event Action<QuickActionItem, ForegroundContextSnapshot>? QuickActionExecuted;
    public event Func<MicroHudControlsSnapshot>? ControlsSnapshotRequested;
    public event Func<string, Task<(bool Ok, string Message)>>? CompanionModeRequested;
    public event Func<double, Task<bool>>? FocusTimerRequested;
    public event Func<Task<(bool Ok, string ErrorMessage)>>? TtsToggleRequested;
    public event Func<Task<(bool Ok, string ErrorMessage)>>? WakeToggleRequested;
    public event Action? GameModeToggleRequested;
    public event Func<Task<bool>>? TeleportWindowRequested;
    public event Func<Task<bool>>? GoHomeRequested;

    private readonly ObservableCollection<TodoItemView> _hudTodos = new();
    private readonly ObservableCollection<ReminderItemView> _hudReminders = new();
    private ForegroundContextSnapshot _actionsContext = new(ForegroundContextKind.General, string.Empty, string.Empty);
    private DispatcherTimer? _toastTimer;
    private bool _hudOrganizerBusy;
    private bool _hudControlsBusy;
    private int _organizerLoadSeq;

    private static readonly SolidColorBrush ToggleOnBg = new(System.Windows.Media.Color.FromArgb(0x28, 0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush ToggleOnBorder = new(System.Windows.Media.Color.FromArgb(0x80, 0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush ToggleOnFg = new(System.Windows.Media.Color.FromRgb(0x5C, 0xE5, 0xBC));
    private static readonly SolidColorBrush ToggleOffBg = new(System.Windows.Media.Color.FromRgb(0x18, 0x1C, 0x2E));
    private static readonly SolidColorBrush ToggleOffBorder = new(System.Windows.Media.Color.FromRgb(0x2D, 0x33, 0x4D));
    private static readonly SolidColorBrush ToggleOffFg = new(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly SolidColorBrush ToastInfoBorder = new(System.Windows.Media.Color.FromArgb(0x55, 0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush ToastInfoAccent = new(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0xB0));
    private static readonly SolidColorBrush ToastErrBorder = new(System.Windows.Media.Color.FromArgb(0x88, 0xD9, 0x46, 0x6E));
    private static readonly SolidColorBrush ToastErrAccent = new(System.Windows.Media.Color.FromRgb(0xD9, 0x46, 0x6E));

    private void InitializeMicroHudPanels()
    {
        HudTodoList.ItemsSource = _hudTodos;
        HudReminderList.ItemsSource = _hudReminders;
        _toastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(4500),
        };
        _toastTimer.Tick += (_, _) => ClearInlineToast();
    }

    public void ClearInlineToast()
    {
        _toastTimer?.Stop();
        if (HudToastBanner is not null && HudToastBanner.Visibility != Visibility.Collapsed)
        {
            HudToastBanner.Visibility = Visibility.Collapsed;
            UpdateScrollViewportBudgets();
        }
    }

    public void ShowInlinePanelFeedback(string text, bool isError = false, int durationMs = 4500)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        HudTasksStatusText.Text = text;
        HudToastText.Text = text.Trim();
        HudToastBanner.BorderBrush = isError ? ToastErrBorder : ToastInfoBorder;
        HudToastAccentBar.Background = isError ? ToastErrAccent : ToastInfoAccent;
        bool newlyShown = HudToastBanner.Visibility != Visibility.Visible;
        HudToastBanner.Visibility = Visibility.Visible;
        if (newlyShown)
        {
            UpdateScrollViewportBudgets();
        }
        if (_toastTimer is not null)
        {
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 2000, 12_000));
            _toastTimer.Start();
        }
    }

    public void RefreshActivePanelState()
    {
        switch (_activeTab)
        {
            case MicroHudTab.Tasks:
                _ = LoadMicroHudOrganizerAsync();
                break;
            case MicroHudTab.Actions:
                RefreshMicroHudActions();
                break;
            case MicroHudTab.Controls:
                RefreshMicroHudControls();
                break;
        }
    }

    // =========================================================================
    // TAB 2: INLINE TASKS & REMINDERS
    // =========================================================================

    private void ApplyOrganizerSnapshot(IReadOnlyList<TodoItemView> todos, IReadOnlyList<ReminderItemView> rems)
    {
        _hudTodos.Clear();
        foreach (var t in todos)
        {
            _hudTodos.Add(t);
        }
        _hudReminders.Clear();
        foreach (var r in rems)
        {
            _hudReminders.Add(r);
        }
        HudTodoEmptyText.Visibility = _hudTodos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HudRemEmptyText.Visibility = _hudReminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (IsVisible && _lastBounds is not null)
        {
            _ = Dispatcher.InvokeAsync(() => AnchorTo(_lastBounds, allowPlacementFlip: false), DispatcherPriority.Loaded);
        }
    }

    public async Task LoadMicroHudOrganizerAsync()
    {
        if (RefreshOrganizerRequested is null) return;
        int seq = ++_organizerLoadSeq;
        try
        {
            var (ok, errMsg, todos, rems) = await RefreshOrganizerRequested.Invoke().ConfigureAwait(true);
            if (seq != _organizerLoadSeq)
            {
                return;
            }
            ApplyOrganizerSnapshot(todos, rems);
            if (!ok && !string.IsNullOrWhiteSpace(errMsg))
            {
                HudTasksStatusText.Text = errMsg;
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
            else if (ok)
            {
                HudTasksStatusText.Text = string.Empty;
            }
        }
        catch
        {
            var err = UiStrings.T("Hub.StatusOrganizerError");
            HudTasksStatusText.Text = err;
            ShowInlinePanelFeedback(err, isError: true);
        }
    }

    private void OnHudTodoTextChanged(object sender, TextChangedEventArgs e)
    {
        HudTodoPlaceholder.Visibility = string.IsNullOrEmpty(HudTodoInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnHudRemTextChanged(object sender, TextChangedEventArgs e)
    {
        HudRemPlaceholder.Visibility = string.IsNullOrEmpty(HudRemInput.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnHudTodoKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = AddMicroHudTodoAsync();
        }
    }

    private void OnHudRemKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = AddMicroHudReminderAsync();
        }
    }

    private void OnHudAddTodoClick(object sender, RoutedEventArgs e) => _ = AddMicroHudTodoAsync();

    private async Task AddMicroHudTodoAsync()
    {
        if (_hudOrganizerBusy || MutateOrganizerRequested is null) return;
        var title = (HudTodoInput.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240)
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusTodoInvalid"), isError: true);
            return;
        }
        _hudOrganizerBusy = true;
        try
        {
            var (ok, errMsg, todos, rems) = await MutateOrganizerRequested.Invoke(new Dictionary<string, object?>
            {
                ["action"] = "add_note",
                ["title"] = title,
                ["kind"] = "todo",
            }).ConfigureAwait(true);
            ++_organizerLoadSeq;
            ApplyOrganizerSnapshot(todos, rems);
            if (ok)
            {
                HudTodoInput.Text = string.Empty;
                ShowInlinePanelFeedback(UiStrings.T("Hub.StatusTodoAdded"));
                RequestAvatarNudge();
            }
            else if (!string.IsNullOrEmpty(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusOrganizerError"), isError: true);
        }
        finally
        {
            _hudOrganizerBusy = false;
        }
    }

    private async void OnHudTodoToggleClick(object sender, RoutedEventArgs e)
    {
        if (_hudOrganizerBusy || MutateOrganizerRequested is null) return;
        if (sender is not System.Windows.Controls.CheckBox cb || cb.Tag is not string id) return;
        _hudOrganizerBusy = true;
        try
        {
            var (ok, errMsg, todos, rems) = await MutateOrganizerRequested.Invoke(new Dictionary<string, object?>
            {
                ["action"] = "toggle_todo",
                ["id"] = id,
                ["done"] = cb.IsChecked == true,
            }).ConfigureAwait(true);
            ++_organizerLoadSeq;
            ApplyOrganizerSnapshot(todos, rems);
            if (ok)
            {
                RequestAvatarNudge();
            }
            else if (!string.IsNullOrEmpty(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusOrganizerError"), isError: true);
        }
        finally
        {
            _hudOrganizerBusy = false;
        }
    }

    private async void OnHudDeleteTodoClick(object sender, RoutedEventArgs e)
    {
        if (_hudOrganizerBusy || MutateOrganizerRequested is null) return;
        if (sender is not System.Windows.Controls.Button { Tag: string id }) return;
        _hudOrganizerBusy = true;
        try
        {
            var (ok, errMsg, todos, rems) = await MutateOrganizerRequested.Invoke(new Dictionary<string, object?>
            {
                ["action"] = "delete_note",
                ["id"] = id,
            }).ConfigureAwait(true);
            ++_organizerLoadSeq;
            ApplyOrganizerSnapshot(todos, rems);
            if (!ok && !string.IsNullOrEmpty(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusOrganizerError"), isError: true);
        }
        finally
        {
            _hudOrganizerBusy = false;
        }
    }

    private void OnHudAddReminderClick(object sender, RoutedEventArgs e) => _ = AddMicroHudReminderAsync();

    private async Task AddMicroHudReminderAsync()
    {
        if (_hudOrganizerBusy || MutateOrganizerRequested is null) return;
        var title = (HudRemInput.Text ?? string.Empty).Trim();
        var when = (HudRemPresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "15m";
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240)
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusReminderInvalid"), isError: true);
            return;
        }
        _hudOrganizerBusy = true;
        try
        {
            var (ok, errMsg, todos, rems) = await MutateOrganizerRequested.Invoke(new Dictionary<string, object?>
            {
                ["action"] = "add_reminder",
                ["title"] = title,
                ["when"] = when,
                ["recurrence"] = "none",
            }).ConfigureAwait(true);
            ++_organizerLoadSeq;
            ApplyOrganizerSnapshot(todos, rems);
            if (ok)
            {
                HudRemInput.Text = string.Empty;
                ShowInlinePanelFeedback(UiStrings.T("Hub.StatusReminderAdded"));
                RequestAvatarNudge();
            }
            else if (!string.IsNullOrEmpty(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusOrganizerError"), isError: true);
        }
        finally
        {
            _hudOrganizerBusy = false;
        }
    }

    private async void OnHudCancelReminderClick(object sender, RoutedEventArgs e)
    {
        if (_hudOrganizerBusy || MutateOrganizerRequested is null) return;
        if (sender is not System.Windows.Controls.Button { Tag: string id }) return;
        _hudOrganizerBusy = true;
        try
        {
            var (ok, errMsg, todos, rems) = await MutateOrganizerRequested.Invoke(new Dictionary<string, object?>
            {
                ["action"] = "cancel_reminder",
                ["id"] = id,
            }).ConfigureAwait(true);
            ++_organizerLoadSeq;
            ApplyOrganizerSnapshot(todos, rems);
            if (!ok && !string.IsNullOrEmpty(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusOrganizerError"), isError: true);
        }
        finally
        {
            _hudOrganizerBusy = false;
        }
    }

    // =========================================================================
    // TAB 3: INLINE CONTEXT-AWARE QUICK ACTIONS
    // =========================================================================

    public void RefreshMicroHudActions()
    {
        _actionsContext = ExternalContextRequested?.Invoke()
            ?? new ForegroundContextSnapshot(ForegroundContextKind.General, string.Empty, string.Empty);
        HudActionsContextBadge.Text = QuickActionCatalog.GetContextLabel(_actionsContext.Kind);
        if (!string.IsNullOrWhiteSpace(_actionsContext.WindowTitle) || !string.IsNullOrWhiteSpace(_actionsContext.ProcessName))
        {
            HudActionsWindowCaption.Text = string.IsNullOrWhiteSpace(_actionsContext.WindowTitle)
                ? _actionsContext.ProcessName
                : (string.IsNullOrWhiteSpace(_actionsContext.ProcessName)
                    ? _actionsContext.WindowTitle
                    : $"{_actionsContext.ProcessName} · {_actionsContext.WindowTitle}");
        }
        else
        {
            HudActionsWindowCaption.Text = string.Empty;
        }
        HudActionsList.ItemsSource = QuickActionCatalog.BuildActions(_actionsContext);
    }

    private void OnHudActionItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: QuickActionItem item }) return;
        QuickActionExecuted?.Invoke(item, _actionsContext);
    }

    // =========================================================================
    // TAB 4: INLINE COMPANION CONTROLS
    // =========================================================================

    private static void StyleControlToggle(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? ToggleOnBg : ToggleOffBg;
        btn.BorderBrush = active ? ToggleOnBorder : ToggleOffBorder;
        btn.Foreground = active ? ToggleOnFg : ToggleOffFg;
    }

    private static void StyleModeChip(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? TabActiveBg : ToggleOffBg;
        btn.BorderBrush = active ? TabActiveBorder : ToggleOffBorder;
        btn.Foreground = active ? TabActiveFg : ToggleOffFg;
    }

    public void RefreshMicroHudControls()
    {
        var snap = ControlsSnapshotRequested?.Invoke()
            ?? new MicroHudControlsSnapshot("normal", false, false, false);
        StyleModeChip(HudModeNormalBtn, string.Equals(snap.CompanionMode, "normal", StringComparison.OrdinalIgnoreCase));
        StyleModeChip(HudModeFocusBtn, string.Equals(snap.CompanionMode, "focus", StringComparison.OrdinalIgnoreCase));
        StyleModeChip(HudModeQuietBtn, string.Equals(snap.CompanionMode, "quiet", StringComparison.OrdinalIgnoreCase));
        StyleModeChip(HudModePlayfulBtn, string.Equals(snap.CompanionMode, "playful", StringComparison.OrdinalIgnoreCase));

        HudTtsToggleBtn.Content = snap.TtsEnabled ? UiStrings.T("Header.TtsOn") : UiStrings.T("Header.TtsOff");
        StyleControlToggle(HudTtsToggleBtn, snap.TtsEnabled);

        HudWakeToggleBtn.Content = snap.WakeActive ? UiStrings.T("Header.WakeOn") : UiStrings.T("Header.WakeOff");
        StyleControlToggle(HudWakeToggleBtn, snap.WakeActive);

        HudGameModeBtn.Content = snap.GameModeActive
            ? UiStrings.T("MicroHud.GameModeOn")
            : UiStrings.T("MicroHud.GameModeOff");
        StyleControlToggle(HudGameModeBtn, snap.GameModeActive);
    }

    private async void OnHudModeClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy || CompanionModeRequested is null || sender is not System.Windows.Controls.Button { Tag: string mode }) return;
        _hudControlsBusy = true;
        try
        {
            var (ok, msg) = await CompanionModeRequested.Invoke(mode).ConfigureAwait(true);
            RefreshMicroHudControls();
            ShowInlinePanelFeedback(msg, isError: !ok);
            if (ok) RequestAvatarNudge();
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusBrainOffline"), isError: true);
        }
        finally
        {
            _hudControlsBusy = false;
        }
    }

    private async void OnHudFocusTimerClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy
            || FocusTimerRequested is null
            || sender is not System.Windows.Controls.Button { Tag: string raw }
            || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs))
        {
            return;
        }
        _hudControlsBusy = true;
        try
        {
            bool ok = await FocusTimerRequested.Invoke(secs).ConfigureAwait(true);
            ShowInlinePanelFeedback(ok
                ? (secs > 0 ? UiStrings.F("Hub.StatusFocusStarted", Math.Round(secs / 60.0)) : UiStrings.T("Hub.StatusFocusStopped"))
                : UiStrings.T("Hub.StatusAvatarOffline"),
                isError: !ok);
            if (ok) RequestAvatarNudge();
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusAvatarOffline"), isError: true);
        }
        finally
        {
            _hudControlsBusy = false;
        }
    }

    private async void OnHudTtsToggleClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy || TtsToggleRequested is null) return;
        _hudControlsBusy = true;
        try
        {
            var (ok, errMsg) = await TtsToggleRequested.Invoke().ConfigureAwait(true);
            RefreshMicroHudControls();
            if (!ok && !string.IsNullOrWhiteSpace(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusBrainOffline"), isError: true);
        }
        finally
        {
            _hudControlsBusy = false;
        }
    }

    private async void OnHudWakeToggleClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy || WakeToggleRequested is null) return;
        _hudControlsBusy = true;
        HudWakeToggleBtn.IsEnabled = false;
        try
        {
            var (ok, errMsg) = await WakeToggleRequested.Invoke().ConfigureAwait(true);
            RefreshMicroHudControls();
            if (!ok && !string.IsNullOrWhiteSpace(errMsg))
            {
                ShowInlinePanelFeedback(errMsg, isError: true);
            }
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusBrainOffline"), isError: true);
        }
        finally
        {
            HudWakeToggleBtn.IsEnabled = true;
            _hudControlsBusy = false;
        }
    }

    private void OnHudGameModeToggleClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy) return;
        GameModeToggleRequested?.Invoke();
        RefreshMicroHudControls();
    }

    private async void OnHudTeleportWindowClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy || TeleportWindowRequested is null) return;
        _hudControlsBusy = true;
        try
        {
            bool ok = await TeleportWindowRequested.Invoke().ConfigureAwait(true);
            ShowInlinePanelFeedback(ok ? UiStrings.T("Hub.StatusTeleportSent") : UiStrings.T("Hub.StatusAvatarNoResponse"), isError: !ok);
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusAvatarNoResponse"), isError: true);
        }
        finally
        {
            _hudControlsBusy = false;
        }
    }

    private async void OnHudGoHomeClick(object sender, RoutedEventArgs e)
    {
        if (_hudControlsBusy || GoHomeRequested is null) return;
        _hudControlsBusy = true;
        try
        {
            bool ok = await GoHomeRequested.Invoke().ConfigureAwait(true);
            ShowInlinePanelFeedback(ok ? UiStrings.T("Hub.StatusReturningHome") : UiStrings.T("Hub.StatusAvatarNoResponse"), isError: !ok);
        }
        catch
        {
            ShowInlinePanelFeedback(UiStrings.T("Hub.StatusAvatarNoResponse"), isError: true);
        }
        finally
        {
            _hudControlsBusy = false;
        }
    }
}
