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
using Capri.Desktop.Core.Updates;
using Capri.Desktop.Native;

namespace Capri.Desktop;

public partial class MainWindow
{
    private bool _organizerMutationInFlight;

    public void SetHubStatus(string message)
    {
        HubStatusText.Text = message;
        if (TasksStatusText is not null)
        {
            TasksStatusText.Text = message;
        }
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
        SelectSection(CyberdeckSection.Hub);
        try
        {
            var doc = await _brain.RunDoctorAsync().ConfigureAwait(true);
            var md = doc.Result.TryGetProperty("markdown", out var mdP) ? mdP.GetString() ?? "OK" : "OK";
            int okCount = 0, warnCount = 0;
            if (doc.Result.TryGetProperty("items", out var itemsP) && itemsP.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in itemsP.EnumerateArray())
                {
                    var st = it.TryGetProperty("status", out var sP) ? (sP.GetString() ?? "") : "";
                    if (string.Equals(st, "ok", StringComparison.OrdinalIgnoreCase)) okCount++;
                    else warnCount++;
                }
            }
            if (!string.IsNullOrWhiteSpace(md))
            {
                try { System.Windows.Clipboard.SetText(md); } catch { }
            }
            AppendSystemNotice(md);
            var summary = (okCount + warnCount) > 0
                ? $"{UiStrings.T("Hub.StatusDoctorDone")} ({okCount} OK, {warnCount} warn)"
                : UiStrings.T("Hub.StatusDoctorDone");
            HubStatusText.Text = summary;
            if (TermFooterStatusText is not null) TermFooterStatusText.Text = summary;
        }
        catch (Exception ex)
        {
            var err = UiStrings.F("Chat.DoctorError", ex.Message);
            HubStatusText.Text = err;
            AppendSystemNotice(err);
        }
    }

    private async void OnHubDoctorClick(object sender, RoutedEventArgs e)
    {
        await RunDoctorFromHostAsync().ConfigureAwait(true);
    }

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
        var btn = sender as System.Windows.Controls.Button;
        if (btn is not null) btn.IsEnabled = false;
        try
        {
            await _supervisor.RestartChildAsync(ManagedChildKind.Avatar).ConfigureAwait(true);
            HubStatusText.Text = UiStrings.T("Hub.StatusAvatarRestartRequested");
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

            var readyBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0xB0));
            var setupBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEB, 0xB0, 0x4E));
            var offBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6D, 0x76, 0x90));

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
                        var rawDet = it.TryGetProperty("detail", out var dp) ? dp.GetString() ?? "" : "";
                        JsonElement? metaEl = it.TryGetProperty("meta", out var mp) && mp.ValueKind == JsonValueKind.Object
                            ? mp
                            : null;
                        var brush = st switch
                        {
                            "ready" => readyBrush,
                            "needs_setup" => setupBrush,
                            _ => offBrush,
                        };
                        bool canConfigure = string.Equals(st, "needs_setup", StringComparison.OrdinalIgnoreCase);
                        var statusText = canConfigure
                            ? UiStrings.T("Cap.Status.setup_action")
                            : UiStrings.T($"Cap.Status.{st}");
                        items.Add(new CapabilityItemView(
                            itemId,
                            UiStrings.T($"Cap.Item.{itemId}"),
                            statusText,
                            FormatLocalizedCapabilityDetail(itemId, st, rawDet, metaEl),
                            brush,
                            canConfigure));
                    }
                }
                _capabilityCategories.Add(new CapabilityCategoryView(catId, catTitle, items));
            }
        }
        catch
        {
        }
    }

    private async Task<bool> LoadOrganizerAsync()
    {
        if (!_brain.IsConnected) return false;
        try
        {
            var resp = await _brain.GetOrganizerSnapshotAsync(includeDone: false).ConfigureAwait(true);
            if (!resp.Ok || resp.Result.ValueKind != JsonValueKind.Object) return false;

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
                    var dueStr = FormatLocalizedReminderDue(dueSec, rec);
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        _hubReminders.Add(new ReminderItemView(id, title, dueStr, rec));
                    }
                }
            }
            HubReminderEmptyText.Visibility = _hubReminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async void OnHubAddTodoClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || !_brain.IsConnected) return;
        var title = (HubTodoInput.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240)
        {
            SetHubStatus(UiStrings.T("Hub.StatusTodoInvalid"));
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
                SetHubStatus(UiStrings.T("Hub.StatusTodoInvalid"));
                return;
            }
            HubTodoInput.Text = "";
            SetHubStatus(UiStrings.T("Hub.StatusTodoAdded"));
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch (BrainRpcException)
        {
            SetHubStatus(UiStrings.T("Hub.StatusTodoInvalid"));
        }
        catch
        {
            SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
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
                SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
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
                SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private void OnHubCapabilityConfigureClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string itemId }) return;
        if (string.Equals(itemId, "llm_core", StringComparison.OrdinalIgnoreCase))
        {
            SetupWizardRequested?.Invoke();
            return;
        }
        SelectSection(CyberdeckSection.Settings);
        if (SettingsTabControl is not null)
        {
            SettingsTabControl.SelectedIndex = itemId switch
            {
                "tts_voice" or "wake_word" => 1,
                "vision_screen" => 2,
                _ => 0,
            };
        }
    }

    private static string FormatLocalizedCapabilityDetail(string itemId, string status, string rawDetail, JsonElement? meta)
    {
        static string MetaStr(JsonElement? m, string key, string fallback = "") =>
            m is { } el && el.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString() ?? fallback
                : fallback;
        static int MetaInt(JsonElement? m, string key) =>
            m is { } el && el.TryGetProperty(key, out var p) && p.TryGetInt32(out var v) ? v : 0;
        static bool MetaBool(JsonElement? m, string key, bool fallback = false) =>
            m is { } el && el.TryGetProperty(key, out var p)
                ? (p.ValueKind == JsonValueKind.True || (p.ValueKind != JsonValueKind.False && fallback))
                : fallback;

        switch (itemId)
        {
            case "window_app_control":
            {
                var pol = MetaStr(meta, "policy", "ask").ToLowerInvariant();
                var polLabel = pol switch
                {
                    "safe" => UiStrings.T("Cap.Policy.safe"),
                    "trusted" => UiStrings.T("Cap.Policy.trusted"),
                    _ => UiStrings.T("Cap.Policy.ask"),
                };
                return UiStrings.F("Cap.Desc.window_app_control", polLabel);
            }
            case "files_recycle_zip":
                return UiStrings.T("Cap.Desc.files_recycle_zip");
            case "audio_brightness_power":
                return UiStrings.T("Cap.Desc.audio_brightness_power");
            case "clipboard":
                return UiStrings.T("Cap.Desc.clipboard");
            case "reminders_alarms":
                return UiStrings.F("Cap.Desc.reminders_alarms", MetaInt(meta, "count"));
            case "notes_todo":
                return UiStrings.F("Cap.Desc.notes_todo", MetaInt(meta, "count"));
            case "doc_readers":
                return UiStrings.T("Cap.Desc.doc_readers");
            case "event_watchers":
                return UiStrings.F("Cap.Desc.event_watchers", MetaInt(meta, "count"));
            case "tts_voice":
                return status switch
                {
                    "disabled" => UiStrings.T("Cap.Desc.tts_voice_off"),
                    "needs_setup" => UiStrings.T("Cap.Desc.tts_voice_setup"),
                    _ => UiStrings.F("Cap.Desc.tts_voice_on", MetaStr(meta, "engine", rawDetail)),
                };
            case "wake_word":
            {
                if (status == "disabled") return UiStrings.T("Cap.Desc.wake_word_off");
                bool voskReady = MetaBool(meta, "vosk_ready");
                return (status == "needs_setup" || !voskReady)
                    ? UiStrings.T("Cap.Desc.wake_word_missing")
                    : UiStrings.T("Cap.Desc.wake_word_ready");
            }
            case "speech_island":
                return UiStrings.T("Cap.Desc.speech_island");
            case "media_game_mode":
                return MetaBool(meta, "game_mode", true)
                    ? UiStrings.T("Cap.Desc.media_game_mode_on")
                    : UiStrings.T("Cap.Desc.media_game_mode_off");
            case "llm_core":
            {
                if (status == "needs_setup") return UiStrings.T("Cap.Desc.llm_core_setup");
                var prov = MetaStr(meta, "provider");
                var mdl = MetaStr(meta, "model");
                return (!string.IsNullOrWhiteSpace(prov) && !string.IsNullOrWhiteSpace(mdl))
                    ? UiStrings.F("Cap.Desc.llm_core", prov, mdl)
                    : rawDetail;
            }
            case "vision_screen":
                return status switch
                {
                    "disabled" => UiStrings.T("Cap.Desc.vision_screen_off"),
                    "needs_setup" => UiStrings.T("Cap.Desc.vision_screen_setup"),
                    _ => UiStrings.T("Cap.Desc.vision_screen_on"),
                };
            case "memory_emotions":
            {
                var moodKey = $"Cap.Mood.{MetaStr(meta, "mood", "playful").ToLowerInvariant()}";
                var moodLabel = UiStrings.AllEntries.ContainsKey(moodKey) ? UiStrings.T(moodKey) : MetaStr(meta, "mood", "playful");
                return UiStrings.F("Cap.Desc.memory_emotions", moodLabel);
            }
            case "web_search":
                return UiStrings.T("Cap.Desc.web_search");
            default:
                return rawDetail;
        }
    }

    private static string FormatLocalizedReminderDue(double dueUnixSeconds, string recurrence)
    {
        string duePart = string.Empty;
        if (dueUnixSeconds > 0)
        {
            var localDt = DateTimeOffset.FromUnixTimeSeconds((long)dueUnixSeconds).ToLocalTime();
            var today = DateTimeOffset.Now.Date;
            var hm = localDt.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (localDt.Date == today)
            {
                duePart = UiStrings.F("Hub.RemDueToday", hm);
            }
            else if (localDt.Date == today.AddDays(1))
            {
                duePart = UiStrings.F("Hub.RemDueTomorrow", hm);
            }
            else
            {
                duePart = UiStrings.F("Hub.RemDueDate", localDt.ToString("dd.MM", CultureInfo.InvariantCulture), hm);
            }
        }
        var recNorm = (recurrence ?? "none").Trim().ToLowerInvariant();
        string recLabel = recNorm switch
        {
            "daily" => UiStrings.T("Hub.RemRecDaily"),
            "weekly" => UiStrings.T("Hub.RemRecWeekly"),
            _ => string.Empty,
        };
        return string.IsNullOrEmpty(recLabel) ? duePart : $"{duePart} · {recLabel}";
    }

    private void OnHubTodoInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (HubTodoPlaceholder is not null)
        {
            HubTodoPlaceholder.Visibility = string.IsNullOrEmpty(HubTodoInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnHubTodoInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnHubAddTodoClick(sender, new RoutedEventArgs());
        }
    }

    private void OnHubRemTitleInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (HubRemTitlePlaceholder is not null)
        {
            HubRemTitlePlaceholder.Visibility = string.IsNullOrEmpty(HubRemTitleInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnHubRemInputKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnHubAddReminderClick(sender, new RoutedEventArgs());
        }
    }

    private void OnHubRemPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HubRemCustomRow is null) return;
        bool isCustom = HubRemPresetCombo.SelectedItem is ComboBoxItem { Tag: "custom" };
        HubRemCustomRow.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshHubCustomUnitHint()
    {
        if (HubRemCustomHintText is null || HubRemCustomUnitCombo is null) return;
        var unit = (HubRemCustomUnitCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "m";
        HubRemCustomHintText.Text = unit switch
        {
            "h" => UiStrings.T("Hub.RemCustomHintHour"),
            "clock" => UiStrings.T("Hub.RemCustomHintClock"),
            _ => UiStrings.T("Hub.RemCustomHintMin"),
        };
    }

    private void OnHubRemCustomUnitChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HubRemCustomHintText is null || HubRemCustomInput is null) return;
        RefreshHubCustomUnitHint();
        var unit = (HubRemCustomUnitCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "m";
        switch (unit)
        {
            case "h":
                if (HubRemCustomInput.Text is "20" or "18:30") HubRemCustomInput.Text = "2";
                break;
            case "clock":
                if (HubRemCustomInput.Text is "20" or "2") HubRemCustomInput.Text = "18:30";
                break;
            default:
                if (HubRemCustomInput.Text is "2" or "18:30") HubRemCustomInput.Text = "20";
                break;
        }
    }

    private string? ResolveHubReminderWhenExpression()
    {
        var presetTag = (HubRemPresetCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "15m";
        if (!string.Equals(presetTag, "custom", StringComparison.OrdinalIgnoreCase))
        {
            return presetTag;
        }

        var raw = (HubRemCustomInput.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 40)
        {
            return null;
        }

        // If user typed HH:MM clock time directly (regardless of dropdown unit), pass it cleanly
        if (System.Text.RegularExpressions.Regex.IsMatch(raw, @"^\d{1,2}:\d{2}$"))
        {
            return raw;
        }

        var unit = (HubRemCustomUnitCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "m";
        if (unit == "clock")
        {
            return null;
        }
        if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int num) && num > 0)
        {
            return unit == "h" ? $"{num}h" : $"{num}m";
        }
        // Fallback: allow natural expressions like "1h30m" or "tomorrow 10:00"
        return raw;
    }

    private async void OnHubAddReminderClick(object sender, RoutedEventArgs e)
    {
        if (_organizerMutationInFlight || !_brain.IsConnected) return;
        var title = (HubRemTitleInput.Text ?? "").Trim();
        var when = ResolveHubReminderWhenExpression();
        var recurrence = (HubRemRepeatCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
        if (string.IsNullOrWhiteSpace(title) || title.Length > 240 || string.IsNullOrWhiteSpace(when) || when.Length > 80)
        {
            SetHubStatus(UiStrings.T("Hub.StatusReminderInvalid"));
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
                ["recurrence"] = recurrence,
            }).ConfigureAwait(true);
            if (!resp.Ok)
            {
                SetHubStatus(UiStrings.T("Hub.StatusReminderInvalid"));
                return;
            }
            HubRemTitleInput.Text = "";
            SetHubStatus(UiStrings.T("Hub.StatusReminderAdded"));
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch (BrainRpcException)
        {
            SetHubStatus(UiStrings.T("Hub.StatusReminderInvalid"));
        }
        catch
        {
            SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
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
                SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
            }
            await RefreshHubPanelsAsync().ConfigureAwait(true);
        }
        catch
        {
            SetHubStatus(UiStrings.T("Hub.StatusOrganizerError"));
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    public MicroHudControlsSnapshot GetMicroHudControlsSnapshot(bool manualGameModeActive) =>
        new(
            CompanionMode: string.IsNullOrWhiteSpace(_settingsSnap.CompanionMode) ? "normal" : _settingsSnap.CompanionMode,
            TtsEnabled: _settingsSnap.TtsEnabled,
            WakeActive: _continuousVoiceActive,
            GameModeActive: manualGameModeActive);

    public async Task<(bool Ok, string Message)> SetCompanionModeFromMicroHudAsync(string mode)
    {
        if (!_brain.IsConnected)
        {
            return (false, UiStrings.T("Hub.StatusBrainOffline"));
        }
        if (string.IsNullOrWhiteSpace(mode))
        {
            return (false, UiStrings.T("Hub.StatusOrganizerError"));
        }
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
            var okMsg = UiStrings.F("Hub.StatusModeSwitched", mode);
            SetHubStatus(okMsg);
            return (true, okMsg);
        }
        catch (Exception ex)
        {
            var errMsg = UiStrings.F("Hub.StatusModeError", ex.Message);
            SetHubStatus(errMsg);
            return (false, errMsg);
        }
    }

    public async Task<bool> SetFocusTimerFromMicroHudAsync(double seconds)
    {
        bool ok = await _avatar.SendFocusTimerAsync(
            seconds > 0 ? "start" : "stop",
            seconds: seconds > 0 ? seconds : null).ConfigureAwait(true);
        SetHubStatus(ok
            ? (seconds > 0
                ? UiStrings.F("Hub.StatusFocusStarted", Math.Round(seconds / 60.0))
                : UiStrings.T("Hub.StatusFocusStopped"))
            : UiStrings.T("Hub.StatusAvatarOffline"));
        return ok;
    }

    public Task<bool> TeleportWindowFromMicroHudAsync() =>
        _avatar.SendLocomotionAsync("teleport_window");

    public Task<bool> GoHomeFromMicroHudAsync() =>
        _avatar.SendLocomotionAsync("home");

    public async Task<(bool Ok, string ErrorMessage, IReadOnlyList<TodoItemView> Todos, IReadOnlyList<ReminderItemView> Reminders)> RefreshOrganizerForMicroHudAsync()
    {
        if (!_brain.IsConnected)
        {
            return (false, UiStrings.T("Hub.StatusBrainOffline"), _hubTodos.ToList(), _hubReminders.ToList());
        }
        bool ok = await LoadOrganizerAsync().ConfigureAwait(true);
        return (ok, ok ? string.Empty : UiStrings.T("Hub.StatusOrganizerError"), _hubTodos.ToList(), _hubReminders.ToList());
    }

    public async Task<(bool Ok, string ErrorMessage, IReadOnlyList<TodoItemView> Todos, IReadOnlyList<ReminderItemView> Reminders)> MutateOrganizerForMicroHudAsync(Dictionary<string, object?> args)
    {
        if (!_brain.IsConnected)
        {
            return (false, UiStrings.T("Hub.StatusBrainOffline"), _hubTodos.ToList(), _hubReminders.ToList());
        }
        if (_organizerMutationInFlight)
        {
            return (false, UiStrings.T("QA.BusyNotice"), _hubTodos.ToList(), _hubReminders.ToList());
        }
        _organizerMutationInFlight = true;
        try
        {
            var resp = await _brain.MutateOrganizerAsync(args).ConfigureAwait(true);
            await RefreshHubPanelsAsync().ConfigureAwait(true);
            return resp.Ok
                ? (true, string.Empty, _hubTodos.ToList(), _hubReminders.ToList())
                : (false, UiStrings.T("Hub.StatusOrganizerError"), _hubTodos.ToList(), _hubReminders.ToList());
        }
        catch
        {
            await LoadOrganizerAsync().ConfigureAwait(true);
            return (false, UiStrings.T("Hub.StatusOrganizerError"), _hubTodos.ToList(), _hubReminders.ToList());
        }
        finally
        {
            _organizerMutationInFlight = false;
        }
    }

    private UpdateCheckResult? _lastUpdateCheck;
    private bool _silentUpdateCheckStarted;
    private bool _updateCheckInFlight;
    public event Action<string>? UpdateInstallerLaunched;

    private bool IsUpdateCheckDue()
    {
        if (string.IsNullOrWhiteSpace(_sidecar.LastUpdateCheckUtc))
        {
            return true;
        }
        return !DateTimeOffset.TryParse(
            _sidecar.LastUpdateCheckUtc,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var lastCheck)
            || (DateTimeOffset.UtcNow - lastCheck) >= TimeSpan.FromHours(24);
    }

    public async Task RunSilentUpdateCheckIfDueAsync()
    {
        // Immediately restore the Hub update badge from cached version if a newer release was already seen
        var curVerNow = GetCurrentAppVersion();
        if (!string.IsNullOrWhiteSpace(_sidecar.LastKnownLatestVersion)
            && CapriUpdater.CompareSemVer(_sidecar.LastKnownLatestVersion, curVerNow) > 0)
        {
            NavHubUpdateDot.Visibility = Visibility.Visible;
            HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateAvailableCached", _sidecar.LastKnownLatestVersion);
        }
        else
        {
            NavHubUpdateDot.Visibility = Visibility.Collapsed;
        }

        if (_silentUpdateCheckStarted || !IsUpdateCheckDue()) return;
        _silentUpdateCheckStarted = true;

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(12)).ConfigureAwait(true);
            if (_realClose || _updateCheckInFlight || !IsUpdateCheckDue())
            {
                return;
            }
            _updateCheckInFlight = true;
            try
            {
                var curVer = GetCurrentAppVersion();
                var res = await CapriUpdater.CheckForUpdatesAsync(curVer, AppContext.BaseDirectory).ConfigureAwait(true);
                if (_realClose) return;
                _lastUpdateCheck = res;
                _sidecar.LastUpdateCheckUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                _sidecar.LastKnownLatestVersion = res.UpdateAvailable ? res.LatestVersion : null;
                try { DesktopSidecarStore.Save(_sidecar); } catch { }

                if (res.UpdateAvailable)
                {
                    NavHubUpdateDot.Visibility = Visibility.Visible;
                    HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateAvailable", res.LatestVersion, curVer);
                    HubInstallUpdateBtn.Visibility = Visibility.Visible;
                }
                else
                {
                    NavHubUpdateDot.Visibility = Visibility.Collapsed;
                }
            }
            finally
            {
                _updateCheckInFlight = false;
            }
        }
        catch
        {
            // Silent background check never surfaces network errors to the user
        }
    }

    private static string GetCurrentAppVersion()
    {
        var asm = typeof(MainWindow).Assembly;
        var info = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            return info.Split('+')[0].Trim();
        }
        var ver = asm.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "0.9.1";
    }

    private async void OnHubCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_updateCheckInFlight) return;
        _updateCheckInFlight = true;
        HubCheckUpdateBtn.IsEnabled = false;
        HubInstallUpdateBtn.Visibility = Visibility.Collapsed;
        HubUpdateStatusText.Text = UiStrings.T("Hub.UpdateChecking");
        try
        {
            var curVer = GetCurrentAppVersion();
            var res = await CapriUpdater.CheckForUpdatesAsync(curVer, AppContext.BaseDirectory).ConfigureAwait(true);
            _lastUpdateCheck = res;
            _sidecar.LastUpdateCheckUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            _sidecar.LastKnownLatestVersion = res.UpdateAvailable ? res.LatestVersion : null;
            try { DesktopSidecarStore.Save(_sidecar); } catch { }
            if (res.UpdateAvailable)
            {
                NavHubUpdateDot.Visibility = Visibility.Visible;
                HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateAvailable", res.LatestVersion, curVer);
                HubInstallUpdateBtn.Visibility = Visibility.Visible;
            }
            else
            {
                NavHubUpdateDot.Visibility = Visibility.Collapsed;
                HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateUpToDate", $"v{curVer}");
            }
        }
        catch (Exception ex)
        {
            HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateErr", ex.Message);
        }
        finally
        {
            _updateCheckInFlight = false;
            HubCheckUpdateBtn.IsEnabled = true;
        }
    }

    private async void OnHubInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_lastUpdateCheck is null || !_lastUpdateCheck.UpdateAvailable) return;
        var check = _lastUpdateCheck;

        if (check.Flavor == CapriInstallFlavor.DevSource || check.MatchedAsset is null)
        {
            if (!CapriUpdater.IsTrustedGitHubWebUrl(check.ReleaseUrl))
            {
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = check.ReleaseUrl,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateErr", ex.Message);
            }
            return;
        }

        HubInstallUpdateBtn.IsEnabled = false;
        HubCheckUpdateBtn.IsEnabled = false;
        HubUpdateProgress.Visibility = Visibility.Visible;
        HubUpdateProgress.Value = 0;

        try
        {
            // Automatic safety backup before installing an update
            if (_brain.IsConnected)
            {
                try { await _brain.ExportProfileBackupAsync(includeSecrets: false).ConfigureAwait(true); } catch { }
            }

            var safeTag = string.Concat(check.LatestVersion.Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_'));
            if (string.IsNullOrWhiteSpace(safeTag))
            {
                safeTag = "latest";
            }
            var updatesDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Capri", "updates", safeTag);
            var prog = new Progress<int>(pct =>
            {
                HubUpdateProgress.Value = pct;
                HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateDownloading", pct);
            });

            var verifiedFile = await CapriUpdater.DownloadAndVerifyAssetAsync(check, updatesDir, prog).ConfigureAwait(true);
            if (check.Flavor is CapriInstallFlavor.InstallerSelfContained or CapriInstallFlavor.InstallerFrameworkDependent)
            {
                // Hand installer path to App.QuitHostAsync so Brain, Avatar, and Desktop release all file locks
                // and mutexes BEFORE Setup.exe starts overwriting files in /SILENT mode.
                UpdateInstallerLaunched?.Invoke(verifiedFile);
                return;
            }
            else
            {
                HubUpdateStatusText.Text = UiStrings.T("Hub.UpdateVerifiedPortable");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{verifiedFile}\"",
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception ex)
        {
            HubUpdateStatusText.Text = UiStrings.F("Hub.UpdateErr", ex.Message);
        }
        finally
        {
            HubUpdateProgress.Visibility = Visibility.Collapsed;
            HubInstallUpdateBtn.IsEnabled = true;
            HubCheckUpdateBtn.IsEnabled = true;
        }
    }

    // =========================================================================
    // VISUAL MCP MANAGER (Hub -> MCP)
    // =========================================================================

    private sealed class McpServerRowViewModel
    {
        public string Name { get; init; } = string.Empty;
        public string CommandLine { get; init; } = string.Empty;
        public bool Enabled { get; init; } = true;
        public string StatusLabel { get; init; } = string.Empty;
        public System.Windows.Media.Brush StatusBrush { get; init; } = System.Windows.Media.Brushes.Gray;
    }

    private bool _applyingMcpUi;
    private bool _savingMcp;
    private readonly Dictionary<string, string> _lastMcpStatus = new(StringComparer.OrdinalIgnoreCase);

    private void ApplyMcpSnapshotToHub(JsonElement resultObj)
    {
        _lastMcpStatus.Clear();
        if (resultObj.TryGetProperty("mcp_status", out var stObj) && stObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in stObj.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    _lastMcpStatus[prop.Name] = prop.Value.GetString() ?? string.Empty;
                }
            }
        }
        RefreshMcpServersList();
    }

    private void RefreshMcpServersList()
    {
        if (HubMcpEnabledCheck is null || HubMcpServersList is null) return;
        _applyingMcpUi = true;
        try
        {
            HubMcpEnabledCheck.IsChecked = _settingsSnap.McpEnabled;
        }
        finally
        {
            _applyingMcpUi = false;
        }

        var rows = new List<McpServerRowViewModel>();
        foreach (var srv in _settingsSnap.McpServers)
        {
            string cmdLine = srv.Args.Count > 0 ? $"{srv.Command} {string.Join(" ", srv.Args)}" : srv.Command;
            string statusText;
            System.Windows.Media.Brush statusBrush;
            if (!_settingsSnap.McpEnabled || !srv.Enabled)
            {
                statusText = UiStrings.T("Hub.McpStatusDisabled");
                statusBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7F, 0x88, 0xA3));
            }
            else if (_lastMcpStatus.TryGetValue(srv.Name, out var liveSt) && string.Equals(liveSt, "connected", StringComparison.OrdinalIgnoreCase))
            {
                statusText = UiStrings.T("Hub.McpStatusConnected");
                statusBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xF5, 0xA0));
            }
            else if (!string.IsNullOrWhiteSpace(liveSt))
            {
                statusText = liveSt.Length > 36 ? liveSt[..36] + "…" : liveSt;
                statusBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF8, 0x71, 0x71));
            }
            else
            {
                statusText = UiStrings.T("Hub.McpStatusIdle");
                statusBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
            }
            rows.Add(new McpServerRowViewModel
            {
                Name = srv.Name,
                CommandLine = cmdLine,
                Enabled = srv.Enabled,
                StatusLabel = statusText,
                StatusBrush = statusBrush,
            });
        }
        HubMcpServersList.ItemsSource = rows;
        HubMcpEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static List<string> TokenizeMcpArgs(string raw)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return result;
        var cur = new StringBuilder();
        char? quote = null;
        foreach (char ch in raw)
        {
            if (quote is not null)
            {
                if (ch == quote.Value)
                {
                    quote = null;
                }
                else
                {
                    cur.Append(ch);
                }
            }
            else if (ch is '"' or '\'')
            {
                quote = ch;
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (cur.Length > 0)
                {
                    result.Add(cur.ToString());
                    cur.Clear();
                }
            }
            else
            {
                cur.Append(ch);
            }
        }
        if (cur.Length > 0)
        {
            result.Add(cur.ToString());
        }
        return result;
    }

    private (bool Enabled, List<McpServerSnapshot> Servers) CaptureMcpSnapshot() =>
        (
            _settingsSnap.McpEnabled,
            _settingsSnap.McpServers.Select(s => new McpServerSnapshot
            {
                Name = s.Name,
                Command = s.Command,
                Args = new List<string>(s.Args),
                Enabled = s.Enabled,
            }).ToList()
        );

    private async Task PersistMcpConfigAsync((bool Enabled, List<McpServerSnapshot> Servers)? rollback = null)
    {
        if (!_brain.IsConnected || _savingMcp)
        {
            if (rollback.HasValue)
            {
                _settingsSnap.McpEnabled = rollback.Value.Enabled;
                _settingsSnap.McpServers = rollback.Value.Servers;
            }
            RefreshMcpServersList();
            return;
        }
        _savingMcp = true;
        HubMcpAddBtn.IsEnabled = false;
        HubMcpEnabledCheck.IsEnabled = false;
        HubMcpServersList.IsEnabled = false;
        try
        {
            var serverPayloads = _settingsSnap.McpServers.Select(s => new Dictionary<string, object?>
            {
                ["name"] = s.Name,
                ["command"] = s.Command,
                ["args"] = s.Args,
                ["enabled"] = s.Enabled,
            }).ToList();

            var patch = new Dictionary<string, object?>
            {
                ["mcp"] = new Dictionary<string, object?>
                {
                    ["enabled"] = _settingsSnap.McpEnabled,
                    ["servers"] = serverPayloads,
                },
            };
            var resp = await _brain.UpdateConfigAsync(patch).ConfigureAwait(true);
            if (resp.Result.TryGetProperty("config", out var cfgEl))
            {
                _settingsSnap = ConfigPatchBuilder.FromBrainConfig(cfgEl);
            }
            ApplyMcpSnapshotToHub(resp.Result);
            HubMcpStatusText.Text = UiStrings.T("Hub.McpSaved");
        }
        catch (Exception ex)
        {
            if (rollback.HasValue)
            {
                _settingsSnap.McpEnabled = rollback.Value.Enabled;
                _settingsSnap.McpServers = rollback.Value.Servers;
            }
            HubMcpStatusText.Text = ex.Message;
            RefreshMcpServersList();
        }
        finally
        {
            _savingMcp = false;
            HubMcpAddBtn.IsEnabled = true;
            HubMcpEnabledCheck.IsEnabled = true;
            HubMcpServersList.IsEnabled = true;
        }
    }

    private async void OnHubMcpEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_applyingMcpUi || !IsLoaded) return;
        if (!_brain.IsConnected || _savingMcp)
        {
            RefreshMcpServersList();
            return;
        }
        var prev = CaptureMcpSnapshot();
        _settingsSnap.McpEnabled = HubMcpEnabledCheck.IsChecked == true;
        await PersistMcpConfigAsync(prev).ConfigureAwait(true);
    }

    private async void OnHubMcpAddClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected || _savingMcp) return;
        var name = (HubMcpNameBox.Text ?? string.Empty).Trim();
        var cmd = (HubMcpCmdBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(cmd)) return;

        var rawArgs = (HubMcpArgsBox.Text ?? string.Empty).Trim();
        var args = TokenizeMcpArgs(rawArgs);

        var prev = CaptureMcpSnapshot();
        _settingsSnap.McpServers.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        _settingsSnap.McpServers.Add(new McpServerSnapshot
        {
            Name = name,
            Command = cmd,
            Args = args,
            Enabled = true,
        });
        HubMcpNameBox.Text = string.Empty;
        HubMcpCmdBox.Text = string.Empty;
        HubMcpArgsBox.Text = string.Empty;
        await PersistMcpConfigAsync(prev).ConfigureAwait(true);
    }

    private async void OnHubMcpToggleServerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox { Tag: string name } cb) return;
        if (!_brain.IsConnected || _savingMcp)
        {
            RefreshMcpServersList();
            return;
        }
        var found = _settingsSnap.McpServers.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (found is null) return;
        var prev = CaptureMcpSnapshot();
        found.Enabled = cb.IsChecked == true;
        await PersistMcpConfigAsync(prev).ConfigureAwait(true);
    }

    private async void OnHubMcpDeleteServerClick(object sender, RoutedEventArgs e)
    {
        if (!_brain.IsConnected || _savingMcp) return;
        if (sender is not System.Windows.Controls.Button { Tag: string name }) return;
        var prev = CaptureMcpSnapshot();
        _settingsSnap.McpServers.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        await PersistMcpConfigAsync(prev).ConfigureAwait(true);
    }
}
