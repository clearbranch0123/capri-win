using System.ComponentModel;
using System.Windows;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Supervision;

namespace Capri.Desktop;

public partial class DashboardWindow : Window
{
    private readonly BrainIpcClient _brain;
    private readonly AvatarIpcClient _avatar;
    private readonly ChildProcessSupervisor? _supervisor;
    private bool _realClose;

    public event Action<string>? DoctorReportReady;

    public DashboardWindow(
        BrainIpcClient brain,
        AvatarIpcClient avatar,
        ChildProcessSupervisor? supervisor)
    {
        _brain = brain;
        _avatar = avatar;
        _supervisor = supervisor;
        InitializeComponent();
    }

    public void PrepareForRealClose() => _realClose = true;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_realClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private async void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string mode }) return;
        try
        {
            await _brain.UpdateConfigAsync(new Dictionary<string, object?>
            {
                ["companion"] = new Dictionary<string, object?> { ["mode"] = mode },
            }).ConfigureAwait(true);
            await _avatar.SendConfigSyncAsync(companionMode: mode).ConfigureAwait(true);
            StatusText.Text = $"Mode set to '{mode}'.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Mode change failed: {ex.Message}";
        }
    }

    private async void OnFocusTimerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string secStr } ||
            !double.TryParse(secStr, out double seconds))
        {
            return;
        }
        bool ok = await _avatar.SendFocusTimerAsync(
            seconds > 0 ? "start" : "stop",
            seconds: seconds > 0 ? seconds : null).ConfigureAwait(true);
        StatusText.Text = ok
            ? (seconds > 0 ? $"Focus timer started ({seconds / 60:F0} min)." : "Focus timer stopped.")
            : "Avatar pipe unavailable.";
    }

    private async void OnGameModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag }) return;
        bool? ov = tag switch
        {
            "on" => true,
            "off" => false,
            _ => null,
        };
        bool ok = await _avatar.SendPowerSaverAsync(overrideValue: ov).ConfigureAwait(true);
        StatusText.Text = ok ? $"Game mode override set to '{tag}'." : "Avatar pipe unavailable.";
    }

    private async void OnRestartBrainClick(object sender, RoutedEventArgs e)
    {
        if (_supervisor is null) return;
        await _supervisor.RestartChildAsync(ManagedChildKind.Brain).ConfigureAwait(true);
        StatusText.Text = "Brain restart requested.";
    }

    private async void OnRestartAvatarClick(object sender, RoutedEventArgs e)
    {
        if (_supervisor is null) return;
        await _supervisor.RestartChildAsync(ManagedChildKind.Avatar).ConfigureAwait(true);
        StatusText.Text = "Avatar restart requested.";
    }

    private async void OnDoctorClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var doc = await _brain.RunDoctorAsync().ConfigureAwait(true);
            var md = doc.Result.TryGetProperty("markdown", out var mdP) ? mdP.GetString() ?? "OK" : "OK";
            DoctorReportReady?.Invoke(md);
            StatusText.Text = "Doctor diagnostics complete (posted to feed).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Doctor failed: {ex.Message}";
        }
    }

    private async void OnBugReportClick(object sender, RoutedEventArgs e)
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
            StatusText.Text = string.IsNullOrEmpty(path)
                ? "Bug report copied to clipboard."
                : $"Bug report copied to clipboard & saved at {path}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Bug report failed: {ex.Message}";
        }
    }
}
