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

    // =========================================================================
}
