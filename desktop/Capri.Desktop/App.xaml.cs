using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Native;
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Native;
using Capri.Desktop.Services;

namespace Capri.Desktop;

public partial class App : System.Windows.Application
{
    public static string HostVersion
    {
        get
        {
            var asm = typeof(App).Assembly;
            var info = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion;
            var ver = !string.IsNullOrWhiteSpace(info)
                ? info.Split('+')[0]
                : (asm.GetName().Version?.ToString(3) ?? "0.3.0");
            return $"capri-desktop {ver}";
        }
    }

    private Mutex? _singleInstanceMutex;
    private DesktopSidecarConfig _sidecar = new();
    private DesktopIpcServer? _desktopServer;
    private DesktopCommandRouter? _commandRouter;
    private ChildProcessSupervisor? _supervisor;
    private BrainIpcClient? _brainClient;
    private AvatarIpcClient? _avatarClient;
    private readonly TempAttachmentTracker _tempTracker = new();
    private TrayService? _trayService;
    private Win32Hotkeys? _hotkeys;
    private MainWindow? _mainWindow;
    private QuickAskWindow? _quickAskWindow;
    private DashboardWindow? _dashboardWindow;
    private volatile bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a is "--version" or "-V"))
        {
            Console.WriteLine(HostVersion);
            Shutdown(0);
            return;
        }

        bool noAvatar = e.Args.Any(a => a == "--no-avatar");
        bool startMinimized = e.Args.Any(a => a == "--minimized");

        var slug = Win32PipeNames.SafeUserSlug();
        _singleInstanceMutex = new Mutex(initiallyOwned: true, $"Local\\CapriDesktopHost-{slug}", out bool createdNew);
        if (!createdNew)
        {
            await SendShowToExistingHostAsync(Win32PipeNames.DefaultDesktopPipeName()).ConfigureAwait(true);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        _sidecar = DesktopSidecarStore.Load();
        if (_sidecar.StartMinimized)
        {
            startMinimized = true;
        }

        var brainPipe = Win32PipeNames.DefaultBrainPipeName();
        var avatarPipe = Win32PipeNames.DefaultAvatarPipeName();
        var desktopPipe = Win32PipeNames.DefaultDesktopPipeName();

        _avatarClient = new AvatarIpcClient(avatarPipe);
        _brainClient = new BrainIpcClient(brainPipe);

        _supervisor = new ChildProcessSupervisor(new SupervisorOptions(
            BrainPipeName: brainPipe,
            AvatarPipeName: avatarPipe,
            DesktopPipeName: desktopPipe,
            EnableAvatar: !noAvatar && _sidecar.AutoStartAvatar,
            HeartbeatMs: _sidecar.HeartbeatMs,
            MaxRestartsPerMinute: _sidecar.MaxRestartsPerMinute));

        _mainWindow = new MainWindow(_sidecar, _brainClient, _avatarClient, _tempTracker);
        _quickAskWindow = new QuickAskWindow(_tempTracker);
        _dashboardWindow = new DashboardWindow(_brainClient, _avatarClient, _supervisor);
        _dashboardWindow.DoctorReportReady += md => Dispatcher.InvokeAsync(() =>
        {
            ShowMainWindow();
            _mainWindow.AppendSystemNotice(md);
        });

        _quickAskWindow.OpenCyberdeckRequested += ShowMainWindow;
        _quickAskWindow.CancelActiveRequested += () => _ = _mainWindow.CancelActiveTurnAsync();
        _quickAskWindow.SnipRequested += () => RunRegionCapture(attachToQuickAsk: true);
        _quickAskWindow.VoiceCaptureRequested += () => _mainWindow.CaptureVoiceOnceAsync();
        _quickAskWindow.QuickAskSubmitted += (text, atts, previewCb) =>
            _mainWindow.RunQuickAskAsync(text, atts, previewCb);

        _mainWindow.RestartRequested += () => _ = _supervisor.RestartChildAsync(ManagedChildKind.Brain);
        _mainWindow.OpenDashboardRequested += OpenDashboard;
        _mainWindow.OpenSettingsRequested += OpenSettings;
        _mainWindow.SnipRequested += () => RunRegionCapture(attachToQuickAsk: false);

        _commandRouter = new DesktopCommandRouter(new AppHostActions(this), _avatarClient, _brainClient);
        _desktopServer = new DesktopIpcServer(desktopPipe);
        _desktopServer.CommandReceived += cmd => _commandRouter.HandleAsync(cmd);
        _desktopServer.Start();

        _trayService = new TrayService();
        _trayService.OpenCyberdeckRequested += () => Dispatcher.Invoke(ShowMainWindow);
        _trayService.QuickAskRequested += () => Dispatcher.Invoke(() => _quickAskWindow.FocusInput());
        _trayService.DashboardRequested += () => Dispatcher.Invoke(OpenDashboard);
        _trayService.RegionCaptureRequested += () => Dispatcher.Invoke(() => RunRegionCapture(attachToQuickAsk: false));
        _trayService.SettingsRequested += () => Dispatcher.Invoke(OpenSettings);
        _trayService.AvatarLayerRequested += layer => _ = _avatarClient.SendConfigSyncAsync(avatarLayer: layer);
        _trayService.RunDoctorRequested += () => Dispatcher.Invoke(() =>
        {
            ShowMainWindow();
            _ = _mainWindow.RunDoctorFromHostAsync();
        });
        _trayService.RestartBrainRequested += () => _ = _supervisor.RestartChildAsync(ManagedChildKind.Brain);
        _trayService.QuitRequested += () => Dispatcher.Invoke(() => _ = QuitHostAsync());

        _hotkeys = new Win32Hotkeys();
        _hotkeys.AttachAndRegister(_mainWindow);
        _hotkeys.HotkeyPressed += id => Dispatcher.Invoke(() =>
        {
            switch (id)
            {
                case Win32Hotkeys.HotkeyToggleCyberdeckId:
                    ToggleMainWindow();
                    break;
                case Win32Hotkeys.HotkeyQuickAskId:
                    _quickAskWindow.FocusInput();
                    break;
                case Win32Hotkeys.HotkeyLookRegionId:
                    RunRegionCapture(attachToQuickAsk: _quickAskWindow.IsVisible);
                    break;
            }
        });

        _supervisor.ChildStateChanged += (kind, state, detail) =>
            Dispatcher.InvokeAsync(() => _mainWindow?.UpdateChildStatus(kind, state, detail));
        _supervisor.ChildFaulted += (kind, msg) =>
            Dispatcher.InvokeAsync(() => _mainWindow?.AppendSystemNotice($"[Fault] {kind}: {msg}"));

        if (!startMinimized)
        {
            ShowMainWindow();
        }

        try
        {
            await _supervisor.StartAsync().ConfigureAwait(true);
            await EnsureBrainConnectedAsync().ConfigureAwait(true);
            _brainClient.Disconnected += _reason => { _ = ReconnectBrainLoopAsync(); };
            await _mainWindow.InitializeAfterBrainReadyAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _mainWindow.AppendSystemNotice($"Startup error: {ex.Message}");
        }
    }

    private void OpenDashboard()
    {
        if (_dashboardWindow is null) return;
        _dashboardWindow.Owner = _mainWindow is { IsVisible: true } ? _mainWindow : null;
        if (!_dashboardWindow.IsVisible)
        {
            _dashboardWindow.Show();
        }
        _dashboardWindow.Activate();
    }

    private async void OpenSettings()
    {
        if (_brainClient is null || _avatarClient is null || _mainWindow is null) return;
        try
        {
            var cfgResp = await _brainClient.GetConfigAsync().ConfigureAwait(true);
            var snap = cfgResp.Result.TryGetProperty("config", out var cfgObj)
                ? ConfigPatchBuilder.FromBrainConfig(cfgObj)
                : new SharedSettingsSnapshot();

            var dlg = new SettingsWindow(_brainClient, _avatarClient, _sidecar, snap)
            {
                Owner = _mainWindow.IsVisible ? _mainWindow : null,
            };
            if (dlg.ShowDialog() == true)
            {
                Win32Backdrop.ApplyDarkMica(_mainWindow, _sidecar.ThemeBackdrop);
                await _mainWindow.InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _mainWindow.AppendSystemNotice($"Failed to open settings: {ex.Message}");
        }
    }

    private void RunRegionCapture(bool attachToQuickAsk)
    {
        var snip = new RegionCaptureWindow();
        if (snip.ShowDialog() == true && !string.IsNullOrEmpty(snip.CapturedFilePath))
        {
            if (attachToQuickAsk && _quickAskWindow is not null)
            {
                _quickAskWindow.AttachImage(snip.CapturedFilePath, isTemp: true);
                _quickAskWindow.FocusInput();
            }
            else if (_mainWindow is not null)
            {
                _mainWindow.AttachFilePath(snip.CapturedFilePath, "image", isTemp: true);
                ShowMainWindow();
            }
        }
        else if (attachToQuickAsk)
        {
            _quickAskWindow?.FocusInput();
        }
    }

    private async Task EnsureBrainConnectedAsync()
    {
        if (_brainClient is null) return;
        for (int i = 0; i < 10 && !_isExiting; i++)
        {
            try
            {
                await _brainClient.ConnectAsync(500).ConfigureAwait(true);
                return;
            }
            catch
            {
                await Task.Delay(200).ConfigureAwait(true);
            }
        }
    }

    private async Task ReconnectBrainLoopAsync()
    {
        if (_isExiting || _brainClient is null) return;
        for (int i = 0; i < 20 && !_isExiting; i++)
        {
            await Task.Delay(500).ConfigureAwait(false);
            if (_isExiting) return;
            try
            {
                await _brainClient.ConnectAsync(500).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_mainWindow is not null)
                    {
                        _ = _mainWindow.InitializeAfterBrainReadyAsync();
                    }
                });
                return;
            }
            catch
            {
            }
        }
    }

    private sealed class AppHostActions(App owner) : IDesktopHostActions
    {
        public void ShowMainWindow() => owner.Dispatcher.Invoke(owner.ShowMainWindow);
        public void HideMainWindow() => owner.Dispatcher.Invoke(() => owner._mainWindow?.Hide());
        public void ToggleMainWindow() => owner.Dispatcher.Invoke(owner.ToggleMainWindow);
        public void OpenQuickAsk() => owner.Dispatcher.Invoke(() => owner._quickAskWindow?.FocusInput());
        public void RequestQuit() => owner.Dispatcher.Invoke(() => { _ = owner.QuitHostAsync(); });
        public void TriggerLookRegion() => owner.Dispatcher.Invoke(() =>
            owner.RunRegionCapture(attachToQuickAsk: owner._quickAskWindow is { IsVisible: true }));
        public void ToggleVoice() => owner.Dispatcher.Invoke(() =>
        {
            if (owner._mainWindow is not null)
            {
                _ = owner._mainWindow.ToggleVoiceAsync();
            }
        });
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null) return;
        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
        {
            _mainWindow.Hide();
        }
        else
        {
            ShowMainWindow();
        }
    }

    private static async Task SendShowToExistingHostAsync(string pipeName)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Win32PipeNames.NormalizeShortPipeName(pipeName), PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(300).ConfigureAwait(false);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, cmd = "show" });
            byte[] framed = new byte[bytes.Length + 1];
            Buffer.BlockCopy(bytes, 0, framed, 0, bytes.Length);
            framed[bytes.Length] = (byte)'\n';
            await pipe.WriteAsync(framed).ConfigureAwait(false);
            await pipe.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async Task QuitHostAsync()
    {
        if (_isExiting) return;
        _isExiting = true;

        _mainWindow?.PrepareForRealClose();
        _dashboardWindow?.PrepareForRealClose();
        _dashboardWindow?.Close();
        _quickAskWindow?.Close();
        _hotkeys?.Dispose();
        _trayService?.Dispose();

        if (_desktopServer is not null)
        {
            await _desktopServer.DisposeAsync().ConfigureAwait(true);
        }
        if (_brainClient is not null)
        {
            await _brainClient.DisposeAsync().ConfigureAwait(true);
        }
        if (_supervisor is not null)
        {
            await _supervisor.ShutdownAsync().ConfigureAwait(true);
            await _supervisor.DisposeAsync().ConfigureAwait(true);
        }

        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        _tempTracker.CleanupAll();
        Shutdown(0);
    }
}
