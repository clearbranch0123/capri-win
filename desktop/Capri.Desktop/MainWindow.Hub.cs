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

public partial class MainWindow
{
    private bool _organizerMutationInFlight;

    public void SetHubStatus(string message)
    {
        HubStatusText.Text = message;
    }

    private void HighlightHubMode(string mode)
    {
        HighlightChip(HubModeNormalBtn, string.Equals(mode, "normal", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModeFocusBtn, string.Equals(mode, "focus", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModeQuietBtn, string.Equals(mode, "quiet", StringComparison.OrdinalIgnoreCase));
        HighlightChip(HubModePlayfulBtn, string.Equals(mode, "playful", StringComparison.OrdinalIgnoreCase));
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

    private void OnHubSetupWizardClick(object sender, RoutedEventArgs e)
    {
        SetupWizardRequested?.Invoke();
    }

    private async void OnHubCapabilitiesRefreshClick(object sender, RoutedEventArgs e)
    {
        await RefreshHubPanelsAsync().ConfigureAwait(true);
    }

    public async Task RefreshHubPanelsAsync()
    {
        if (!_brain.IsConnected) return;
        await Task.WhenAll(LoadCapabilitiesAsync(), LoadOrganizerAsync()).ConfigureAwait(true);
    }

    private async Task LoadCapabilitiesAsync()
    {
        try
        {
            var resp = await _brain.GetCapabilitiesSnapshotAsync().ConfigureAwait(true);
            if (!resp.Ok || resp.Result.ValueKind != JsonValueKind.Object) return;
            if (!resp.Result.TryGetProperty("categories", out var catsEl) || catsEl.ValueKind != JsonValueKind.Array) return;

            var readyBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));
            var setupBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B));
            var offBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));

            _capabilityCategories.Clear();
            foreach (var cat in catsEl.EnumerateArray())
            {
                var catId = cat.TryGetProperty("id", out var cid) ? cid.GetString() ?? "" : "";
                var catTitle = UiStrings.T($"Cap.Cat.{catId}");
                var items = new List<CapabilityItemView>();
                if (cat.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in arr.EnumerateArray())
                    {
                        var itemId = it.TryGetProperty("id", out var iid) ? iid.GetString() ?? "" : "";
                        var st = it.TryGetProperty("status", out var sp) ? sp.GetString() ?? "disabled" : "disabled";
                        var det = it.TryGetProperty("detail", out var dp) ? dp.GetString() ?? "" : "";
                        var brush = st switch
                        {
                            "ready" => readyBrush,
                            "needs_setup" => setupBrush,
                            _ => offBrush,
                        };
                        items.Add(new CapabilityItemView(
                            itemId,
                            UiStrings.T($"Cap.Item.{itemId}"),
                            UiStrings.T($"Cap.Status.{st}"),
                            det,
                            brush));
                    }
                }
                _capabilityCategories.Add(new CapabilityCategoryView(catId, catTitle, items));
            }
        }
        catch
        {
        }
    }

    private async Task LoadOrganizerAsync()
    {
        try
        {
            var resp = await _brain.GetOrganizerSnapshotAsync(includeDone: false).ConfigureAwait(true);
            if (!resp.Ok || resp.Result.ValueKind != JsonValueKind.Object) return;

            _hubTodos.Clear();
            if (resp.Result.TryGetProperty("notes", out var notesEl) && notesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var n in notesEl.EnumerateArray())
                {
                    var id = n.TryGetProperty("id", out var idp) ? idp.GetString() ?? "" : "";
                    var title = n.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
                    bool done = n.TryGetProperty("done", out var dp) && dp.ValueKind == JsonValueKind.True;
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        _hubTodos.Add(new TodoItemView(id, title, done));
                    }
                }
            }
            HubTodoEmptyText.Visibility = _hubTodos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _hubReminders.Clear();
            if (resp.Result.TryGetProperty("reminders", out var remsEl) && remsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in remsEl.EnumerateArray())
                {
                    var id = r.TryGetProperty("id", out var idp) ? idp.GetString() ?? "" : "";
                    var title = r.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
                    double dueSec = r.TryGetProperty("due_at", out var duep) && duep.TryGetDouble(out var dVal) ? dVal : 0;
                    var rec = r.TryGetProperty("recurrence", out var rp) ? rp.GetString() ?? "none" : "none";
                    var dueStr = dueSec > 0
                        ? DateTimeOffset.FromUnixTimeSeconds((long)dueSec).ToLocalTime().ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)
                        : "";
                    if (!string.Equals(rec, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        dueStr = $"{dueStr} · {rec}";
                    }
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        _hubReminders.Add(new ReminderItemView(id, title, dueStr, rec));
                    }
                }
            }
            HubReminderEmptyText.Visibility = _hubReminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch
        {
        }
    }

    private async void OnHubAddTodoClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || !_brain.IsConnected) return;
        var title = (HubTodoInput.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240)
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusTodoInvalid");
            return;
        }
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(new Dictionary<string, object?>
            {
                ["action"] = "add_note",
                ["title"] = title,
                ["kind"] = "todo",
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                HubStatusText.Text = UiStrings.T("Hub.StatusTodoInvalid");
                return;
            }
            HubTodoInput.Text = "";
            HubStatusText.Text = UiStrings.T("Hub.StatusTodoAdded");
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch (BrainRpcException)
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusTodoInvalid");
        }
        catch
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private async void OnHubTodoToggleClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || sender is not System.Windows.Controls.CheckBox cb || cb.Tag is not string id || !_brain.IsConnected) return;
        bool done = cb.IsChecked == true;
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(new Dictionary<string, object?>
            {
                ["action"] = "toggle_todo",
                ["id"] = id,
                ["done"] = done,
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
            await LoadOrganizerAsync().ConfigureAwait(true);
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private async void OnHubDeleteTodoClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || sender is not System.Windows.Controls.Button { Tag: string id } || !_brain.IsConnected) return;
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(new Dictionary<string, object?>
            {
                ["action"] = "delete_note",
                ["id"] = id,
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private async void OnHubAddReminderClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || !_brain.IsConnected) return;
        var title = (HubRemTitleInput.Text ?? "").Trim();
        var when = (HubRemWhenInput.Text ?? "15m").Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240 || string.IsNullOrWhiteSpace(when) || when.Length > 80)
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusReminderInvalid");
            return;
        }
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(new Dictionary<string, object?>
            {
                ["action"] = "add_reminder",
                ["title"] = title,
                ["when"] = when,
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                HubStatusText.Text = UiStrings.T("Hub.StatusReminderInvalid");
                return;
            }
            HubRemTitleInput.Text = "";
            HubStatusText.Text = UiStrings.T("Hub.StatusReminderAdded");
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch (BrainRpcException)
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusReminderInvalid");
        }
        catch
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private async void OnHubCancelReminderClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || sender is not System.Windows.Controls.Button { Tag: string id } || !_brain.IsConnected) return;
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(new Dictionary<string, object?>
            {
                ["action"] = "cancel_reminder",
                ["id"] = id,
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            HubStatusText.Text = UiStrings.T("Hub.StatusOrganizerError");
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    // =========================================================================
}
