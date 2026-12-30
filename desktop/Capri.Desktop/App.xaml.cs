using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Capri.Desktop.Core.Localization;
using Capri.Desktop.Core.Native;
using Capri.Desktop.Core.Supervision;
using Capri.Desktop.Localization;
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
                : (asm.GetName().Version?.ToString(3) ?? "0.5.0");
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
    private AvatarContextMenuWindow? _avatarMenuWindow;
    private long _suppressDeckMotionHideUntilTicks;
    private readonly object _boundsLock = new();
    private AvatarBoundsSnapshot? _lastAvatarBounds;
    private bool _avatarPinned;
    private bool _manualGameModeActive;
    private int _reconnectingBrain;
    private volatile bool _isExiting;

    private enum CompanionUiSurface
    {
        Hidden,
        QuickAsk,
        DockedCyberdeck,
    }

    private CompanionUiSurface _activeSurface = CompanionUiSurface.Hidden;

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
        bool forceShowDeck = e.Args.Any(a => a == "--show-deck");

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

        bool sidecarExisted = File.Exists(DesktopSidecarStore.GetSidecarPath());
        bool profileConfigExists = File.Exists(Path.Combine(Win32PipeNames.ResolveProfileDir(), "config.yaml"));
        _sidecar = DesktopSidecarStore.Load();
        UiSoundEffects.Enabled = _sidecar.UiSoundsEnabled;
        EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.Primitives.ButtonBase),
            UIElement.MouseEnterEvent,
            new System.Windows.Input.MouseEventHandler((s, _) =>
            {
                if (s is System.Windows.Controls.Primitives.ButtonBase { IsEnabled: true }
                    and not System.Windows.Controls.Primitives.RepeatButton)
                {
                    UiSoundEffects.PlayHoverTick();
                }
            }));
        EventManager.RegisterClassHandler(
            typeof(System.Windows.Controls.TabItem),
            UIElement.MouseEnterEvent,
            new System.Windows.Input.MouseEventHandler((s, _) =>
            {
                if (s is System.Windows.Controls.TabItem { IsEnabled: true, IsSelected: false })
                {
                    UiSoundEffects.PlayHoverTick();
                }
            }));
        var initialLang = !string.IsNullOrWhiteSpace(_sidecar.UiLanguage)
            ? UiStrings.NormalizeLanguage(_sidecar.UiLanguage)
            : UiStrings.DetectSystemLanguage();
        WpfLocalization.ApplyToApplication(initialLang);
        bool autoDetectFirstRunEnglish = !sidecarExisted && !profileConfigExists && initialLang == "en";

        if (_sidecar.StartMinimized)
        {
            startMinimized = true;
        }

        var brainPipe = Win32PipeNames.DefaultBrainPipeName();
        var avatarPipe = Win32PipeNames.DefaultAvatarPipeName();
        var desktopPipe = Win32PipeNames.DefaultDesktopPipeName();

        _avatarClient = new AvatarIpcClient(avatarPipe);
        _brainClient = new BrainIpcClient(brainPipe);
        _brainClient.UnsolicitedEventReceived += HandleBrainUnsolicitedEvent;

        _supervisor = new ChildProcessSupervisor(new SupervisorOptions(
            BrainPipeName: brainPipe,
            AvatarPipeName: avatarPipe,
            DesktopPipeName: desktopPipe,
            EnableAvatar: !noAvatar && _sidecar.AutoStartAvatar,
            HeartbeatMs: _sidecar.HeartbeatMs,
            MaxRestartsPerMinute: _sidecar.MaxRestartsPerMinute));

        _mainWindow = new MainWindow(
            _sidecar,
            _brainClient,
            _avatarClient,
            _supervisor,
            _tempTracker,
            autoDetectFirstRunEnglish);
        _quickAskWindow = new QuickAskWindow(_tempTracker);
        _avatarMenuWindow = new AvatarContextMenuWindow();

        _avatarMenuWindow.OpenDeckClicked += () => ShowMainWindow(null);
        _avatarMenuWindow.PinToggleClicked += pin =>
        {
            _avatarPinned = pin;
            _ = _avatarClient.SendLocomotionAsync("stay", enabled: pin);
        };
        _avatarMenuWindow.QuitClicked += () => _ = QuitHostAsync();

        _quickAskWindow.OpenCyberdeckRequested += () => ShowMainWindow(null);
        _quickAskWindow.OpenDeckSectionRequested += section => ShowMainWindow(section);
        _quickAskWindow.NewChatRequested += () => _mainWindow.StartNewSessionFromHudAsync();
        _quickAskWindow.ListSessionsRequested += () => _mainWindow.GetHudSessionsListAsync();
        _quickAskWindow.SwitchSessionRequested += sid => _mainWindow.SwitchSessionFromHudAsync(sid);
        _quickAskWindow.DeleteSessionRequested += sid => _mainWindow.DeleteSessionFromHudAsync(sid);
        _quickAskWindow.EditTurnRequested += (tid, text, cb) => _mainWindow.EditTurnFromHudAsync(tid, text, cb);
        _quickAskWindow.RegenerateTurnRequested += (tid, cb) => _mainWindow.RegenerateTurnFromHudAsync(tid, cb);
        _quickAskWindow.RewindTurnRequested += tid => _mainWindow.RewindTurnFromHudAsync(tid);
        _quickAskWindow.DeleteTurnRequested += tid => _mainWindow.DeleteTurnFromHudAsync(tid);
        _quickAskWindow.CancelActiveRequested += () => _ = _mainWindow.CancelActiveTurnAsync();
        _quickAskWindow.SnipRequested += () => RunRegionCapture(attachToQuickAsk: true);
        _quickAskWindow.VoiceCaptureRequested += onState => _mainWindow.CaptureVoiceWithStatusAsync(onState);
        _quickAskWindow.VoiceStopRequested += () => _ = _mainWindow.StopVoiceCaptureAsync();
        _quickAskWindow.QuickAskSubmitted += (text, atts, previewCb) =>
            _mainWindow.RunQuickAskAsync(text, atts, previewCb);
        _quickAskWindow.RefreshOrganizerRequested += () => _mainWindow.RefreshOrganizerForMicroHudAsync();
        _quickAskWindow.MutateOrganizerRequested += args => _mainWindow.MutateOrganizerForMicroHudAsync(args);
        _quickAskWindow.ControlsSnapshotRequested += () => _mainWindow.GetMicroHudControlsSnapshot(_manualGameModeActive);
        _quickAskWindow.CompanionModeRequested += mode => _mainWindow.SetCompanionModeFromMicroHudAsync(mode);
        _quickAskWindow.FocusTimerRequested += secs => _mainWindow.SetFocusTimerFromMicroHudAsync(secs);
        _quickAskWindow.TtsToggleRequested += () => _mainWindow.ToggleTtsFromHostAsync();
        _quickAskWindow.WakeToggleRequested += () => _mainWindow.ToggleWakeFromHostAsync();
        _quickAskWindow.GameModeToggleRequested += () => SetManualGameMode(!_manualGameModeActive);
        _quickAskWindow.TeleportWindowRequested += () => _mainWindow.TeleportWindowFromMicroHudAsync();
        _quickAskWindow.GoHomeRequested += () => _mainWindow.GoHomeFromMicroHudAsync();
        _quickAskWindow.AvatarNudgeRequested += () => _ = _avatarClient.SendLocomotionAsync("nudge");

        _mainWindow.SnipRequested += () => RunRegionCapture(attachToQuickAsk: false);
        _mainWindow.CollapseToMicroHudRequested += tab => OpenQuickAskSurface(triggerVoice: false, tab: tab);
        _mainWindow.FilesDroppedToHudRequested += files =>
        {
            OpenQuickAskSurface(triggerVoice: false, tab: MicroHudTab.Chat);
            foreach (var f in files)
            {
                _quickAskWindow?.AttachFile(f);
            }
        };
        _mainWindow.SetupWizardRequested += () => _ = OpenOnboardingWizardSafeAsync();
        _mainWindow.UpdateInstallerLaunched += installerPath => _ = QuitHostAsync(installerPath);
        _mainWindow.SettingsSaved += SyncHotkeys;
        _mainWindow.UiLanguageApplied += ApplyUiLanguage;
        _mainWindow.GameModeOverrideChanged += ov =>
        {
            _manualGameModeActive = ov == true;
            _trayService?.UpdateGameModeState(_manualGameModeActive);
        };
        _mainWindow.ActiveChatPreviewSynced += preview =>
        {
            Dispatcher.InvokeAsync(() => _quickAskWindow?.SyncChatPreview(preview));
        };
        _mainWindow.ActiveChatFeedSynced += feed =>
        {
            Dispatcher.InvokeAsync(() => _quickAskWindow?.SyncChatFeed(feed));
        };
        _mainWindow.CyberdeckHiddenOrMinimized += () =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_activeSurface == CompanionUiSurface.DockedCyberdeck)
                {
                    _activeSurface = CompanionUiSurface.Hidden;
                }
                if (_mainWindow is null || _quickAskWindow is null) return;
                if (_quickAskWindow.IsVisible && !_quickAskWindow.IsPassiveMode) return;
                var snap = _mainWindow.GetActiveSpeechSnapshot();
                if ((snap.IsStreaming || snap.IsSpeaking) && !string.IsNullOrEmpty(snap.TurnId))
                {
                    var display = string.IsNullOrWhiteSpace(snap.Text) ? UiStrings.T("QuickAsk.Thinking") : snap.Text;
                    _quickAskWindow.ShowOrUpdateStreamingSpeech(
                        snap.TurnId,
                        display,
                        GetLastAvatarBounds(),
                        isFinal: !snap.IsStreaming);
                }
            });
        };
        _mainWindow.ReplySpeechPreviewAvailable += (turnId, text, isFinal) =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_mainWindow is null || _quickAskWindow is null) return;
                if (_mainWindow.IsChatVisibleOnScreen) return;
                if (_quickAskWindow.IsVisible && !_quickAskWindow.IsPassiveMode) return;
                _quickAskWindow.ShowOrUpdateStreamingSpeech(turnId, text, GetLastAvatarBounds(), isFinal);
            });
        };
        _mainWindow.StreamingTurnEnded += () =>
        {
            Dispatcher.InvokeAsync(() => _quickAskWindow?.CompletePassiveStreaming());
        };

        _commandRouter = new DesktopCommandRouter(new AppHostActions(this), _avatarClient, _brainClient);
        _desktopServer = new DesktopIpcServer(desktopPipe);
        _desktopServer.CommandReceived += cmd => _commandRouter.HandleAsync(cmd);
        _desktopServer.Start();

        _trayService = new TrayService();
        _trayService.OpenCyberdeckRequested += () => Dispatcher.Invoke(() => ShowMainWindow(null));
        _trayService.ToggleCyberdeckRequested += () => Dispatcher.Invoke(ToggleMainWindow);
        _trayService.QuickAskRequested += () => Dispatcher.Invoke(() => OpenQuickAskSurface());
        _trayService.DashboardRequested += () => Dispatcher.Invoke(OpenDashboard);
        _trayService.RegionCaptureRequested += () => Dispatcher.Invoke(() => RunRegionCapture(attachToQuickAsk: false));
        _trayService.SettingsRequested += () => Dispatcher.Invoke(OpenSettings);
        _trayService.AvatarLayerRequested += layer => _ = _avatarClient.SendConfigSyncAsync(avatarLayer: layer);
        _trayService.GameModeToggleRequested += active => Dispatcher.Invoke(() => SetManualGameMode(active));
        _trayService.RunDoctorRequested += () => Dispatcher.Invoke(() =>
        {
            ShowMainWindow(CyberdeckSection.Hub);
            _ = _mainWindow.RunDoctorFromHostAsync();
        });
        _trayService.RestartBrainRequested += () => _ = RestartBrainFromHostAsync();
        _trayService.QuitRequested += () => Dispatcher.Invoke(() => _ = QuitHostAsync());

        _hotkeys = new Win32Hotkeys();
        _hotkeys.HotkeyPressed += id => Dispatcher.Invoke(() =>
        {
            switch (id)
            {
                case Win32Hotkeys.HotkeyToggleCyberdeckId:
                    ToggleMainWindow();
                    break;
                case Win32Hotkeys.HotkeyQuickAskId:
                    OpenQuickAskSurface();
                    break;
                case Win32Hotkeys.HotkeyLookRegionId:
                    RunRegionCapture(attachToQuickAsk: _quickAskWindow.IsVisible);
                    break;
            }
        });
        SyncHotkeys();

        _supervisor.ChildStateChanged += (kind, state, detail) =>
            Dispatcher.InvokeAsync(() => _mainWindow?.UpdateChildStatus(kind, state, detail));
        _supervisor.ChildFaulted += (kind, msg) =>
            Dispatcher.InvokeAsync(() => _mainWindow?.AppendSystemNotice($"[Fault] {kind}: {msg}"));

        bool avatarWillStart = !noAvatar && _sidecar.AutoStartAvatar;
        bool showMainOnStartup = forceShowDeck || (!startMinimized && (!avatarWillStart || _sidecar.OpenCyberdeckOnStartup));
        if (showMainOnStartup)
        {
            ShowMainWindow(CyberdeckSection.Chat);
        }

        try
        {
            await _supervisor.StartAsync().ConfigureAwait(true);
            await EnsureBrainConnectedAsync().ConfigureAwait(true);
            _brainClient.Disconnected += _reason => { _ = ReconnectBrainLoopAsync(); };
            await _mainWindow.InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            await MaybeShowFirstRunOnboardingAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _mainWindow.AppendSystemNotice(UiStrings.F("Chat.StartupError", ex.Message));
        }
    }

    private async Task MaybeShowFirstRunOnboardingAsync()
    {
        if (_sidecar.OnboardingCompleted || _brainClient is null || !_brainClient.IsConnected)
        {
            return;
        }
        try
        {
            var probe = await _brainClient.ProbeOnboardingAsync().ConfigureAwait(true);
            if (!probe.Ok || probe.Result.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            if (!probe.Result.TryGetProperty("has_api_key", out var hk))
            {
                return;
            }
            if (hk.ValueKind == JsonValueKind.True)
            {
                // Existing configured users skip the first-run wizard automatically
                _sidecar.OnboardingCompleted = true;
                DesktopSidecarStore.Save(_sidecar);
                return;
            }
            if (hk.ValueKind == JsonValueKind.False)
            {
                await OpenOnboardingWizardAsync().ConfigureAwait(true);
            }
        }
        catch
        {
        }
    }

    private async Task OpenOnboardingWizardSafeAsync()
    {
        try
        {
            await OpenOnboardingWizardAsync().ConfigureAwait(true);
        }
        catch
        {
            _mainWindow?.SetHubStatus(UiStrings.T("Hub.StatusBrainOffline"));
        }
    }

    private async Task OpenOnboardingWizardAsync()
    {
        if (_brainClient is null)
        {
            _mainWindow?.SetHubStatus(UiStrings.T("Hub.StatusBrainOffline"));
            return;
        }
        if (!_brainClient.IsConnected)
        {
            try
            {
                await EnsureBrainConnectedAsync().ConfigureAwait(true);
            }
            catch
            {
                _mainWindow?.SetHubStatus(UiStrings.T("Hub.StatusBrainOffline"));
                return;
            }
        }
        if (!_brainClient.IsConnected)
        {
            _mainWindow?.SetHubStatus(UiStrings.T("Hub.StatusBrainOffline"));
            return;
        }
        var wizard = new OnboardingWizardWindow(_brainClient, ApplyUiLanguage);
        if (_mainWindow is not null && _mainWindow.IsVisible)
        {
            wizard.Owner = _mainWindow;
        }
        bool? result = wizard.ShowDialog();
        _sidecar.OnboardingCompleted = true;
        try { DesktopSidecarStore.Save(_sidecar); } catch { }
        if (result == true && wizard.Saved && _mainWindow is not null)
        {
            await _mainWindow.InitializeAfterBrainReadyAsync().ConfigureAwait(true);
            await _mainWindow.RefreshHubPanelsAsync().ConfigureAwait(true);
        }
    }

    private void ApplyUiLanguage(string lang)
    {
        var norm = UiStrings.NormalizeLanguage(lang);
        bool changed = !string.Equals(UiStrings.CurrentLanguage, norm, StringComparison.Ordinal);
        if (changed)
        {
            WpfLocalization.ApplyToApplication(norm);
        }
        if (!string.Equals(_sidecar.UiLanguage, norm, StringComparison.Ordinal))
        {
            _sidecar.UiLanguage = norm;
            try
            {
                DesktopSidecarStore.Save(_sidecar);
            }
            catch
            {
            }
        }
        if (changed)
        {
            _trayService?.ApplyLocalization();
            _quickAskWindow?.RefreshLocalization();
            _mainWindow?.RefreshLocalizedRuntimeStrings();
        }
    }

    private void OpenDashboard() => ShowMainWindow(CyberdeckSection.Hub);

    private void SetManualGameMode(bool active)
    {
        _manualGameModeActive = active;
        _ = _avatarClient?.SendPowerSaverAsync(overrideValue: active, reason: "user");
        _trayService?.UpdateGameModeState(active);
        _mainWindow?.UpdateGameModeVisual(active ? true : null);
        if (_quickAskWindow is { IsVisible: true, IsPassiveMode: false, ActiveTab: MicroHudTab.Controls })
        {
            _quickAskWindow.RefreshActivePanelState();
        }
        if (active)
        {
            _trayService?.ShowBalloon(
                UiStrings.T("Tray.GameModeBalloonTitle"),
                UiStrings.T("Tray.GameModeBalloonBody"));
        }
    }

    private void OpenSettings() => ShowMainWindow(CyberdeckSection.Settings);

    private void RunRegionCapture(bool attachToQuickAsk)
    {
        var snip = new RegionCaptureWindow();
        if (snip.ShowDialog() == true && !string.IsNullOrEmpty(snip.CapturedFilePath))
        {
            if (_quickAskWindow is not null)
            {
                OpenQuickAskSurface(triggerVoice: false, tab: MicroHudTab.Chat);
                _quickAskWindow.AttachImage(snip.CapturedFilePath, isTemp: true);
                _quickAskWindow.FocusInput(GetLastAvatarBounds());
            }
        }
        else if (attachToQuickAsk)
        {
            _quickAskWindow?.FocusInput(GetLastAvatarBounds());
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

    private async Task RestartBrainFromHostAsync()
    {
        if (_isExiting || _supervisor is null || _brainClient is null) return;
        try
        {
            await _supervisor.RestartChildAsync(ManagedChildKind.Brain).ConfigureAwait(false);
            await _brainClient.ReconnectAsync(1000).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_mainWindow is not null)
                {
                    _ = _mainWindow.InitializeAfterBrainReadyAsync();
                }
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() => _mainWindow?.AppendSystemNotice(UiStrings.F("Chat.RestartBrainNoticeError", ex.Message)));
        }
    }

    private async Task ReconnectBrainLoopAsync()
    {
        if (_isExiting || _brainClient is null) return;
        if (Interlocked.CompareExchange(ref _reconnectingBrain, 1, 0) != 0)
        {
            return;
        }
        try
        {
            for (int i = 0; i < 30 && !_isExiting; i++)
            {
                await Task.Delay(500).ConfigureAwait(false);
                if (_isExiting) return;
                try
                {
                    await _brainClient.ReconnectAsync(700).ConfigureAwait(false);
                    await _brainClient.PingAsync(1200).ConfigureAwait(false);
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
        finally
        {
            Interlocked.Exchange(ref _reconnectingBrain, 0);
        }
    }

    private sealed class AppHostActions(App owner) : IDesktopHostActions
    {
        public void ShowMainWindow() => owner.Dispatcher.Invoke(() => owner.ShowMainWindow(null));
        public void HideMainWindow() => owner.Dispatcher.Invoke(() =>
        {
            owner._mainWindow?.HideToCompanion(notifyHidden: true);
            owner._activeSurface = CompanionUiSurface.Hidden;
        });
        public void ToggleMainWindow() => owner.Dispatcher.Invoke(owner.ToggleMainWindow);
        public void OpenQuickAsk() => owner.Dispatcher.Invoke(() => owner.OpenQuickAskSurface());
        public void RequestQuit() => owner.Dispatcher.Invoke(() => { _ = owner.QuitHostAsync(); });
        public void TriggerLookRegion() => owner.Dispatcher.Invoke(() =>
            owner.RunRegionCapture(attachToQuickAsk: owner._quickAskWindow is { IsVisible: true }));
        public void ToggleVoice() => owner.Dispatcher.Invoke(() =>
        {
            if (owner._mainWindow is { IsVisible: true })
            {
                _ = owner._mainWindow.ToggleVoiceAsync();
            }
            else if (owner._quickAskWindow is not null)
            {
                owner.OpenQuickAskSurface(triggerVoice: true);
            }
        });
        public void OpenSettings() => owner.Dispatcher.Invoke(owner.OpenSettings);
        public void OpenAvatarMenu(AvatarMenuSnapshot menu) => owner.Dispatcher.Invoke(() =>
        {
            owner._avatarPinned = menu.Pinned;
            owner._manualGameModeActive = menu.GameMode;
            Rect? avoid = null;
            static Rect ToPhysicalRect(Window w)
            {
                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
                return new Rect(
                    w.Left * dpi.DpiScaleX,
                    w.Top * dpi.DpiScaleY,
                    w.ActualWidth * dpi.DpiScaleX,
                    w.ActualHeight * dpi.DpiScaleY);
            }
            if (owner._mainWindow is { IsVisible: true } mw && mw.ActualWidth > 40)
            {
                avoid = ToPhysicalRect(mw);
            }
            else if (owner._quickAskWindow is { IsVisible: true } qa && qa.ActualWidth > 40)
            {
                avoid = ToPhysicalRect(qa);
            }
            owner._avatarMenuWindow?.ShowAt(menu, owner.GetLastAvatarBounds(), avoid);
        });
        public void OnAvatarBounds(AvatarBoundsSnapshot bounds) => owner.UpdateAvatarBounds(bounds);
        public void OnAvatarInteraction(AvatarInteractionEvent interaction) => owner.HandleAvatarInteraction(interaction);
        public void OnAvatarFilesDropped(IReadOnlyList<string> files) => owner.Dispatcher.Invoke(() =>
        {
            if (owner._quickAskWindow is null || files.Count == 0) return;
            owner.OpenQuickAskSurface(triggerVoice: false, tab: MicroHudTab.Chat);
            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f)) continue;
                bool isLocalDrivePath = f.Length >= 3
                    && char.IsAsciiLetter(f[0])
                    && f[1] == ':'
                    && (f[2] is '\\' or '/');
                if (!isLocalDrivePath || !File.Exists(f)) continue;
                try
                {
                    var root = Path.GetPathRoot(f);
                    if (string.IsNullOrEmpty(root) || new DriveInfo(root).DriveType == DriveType.Network) continue;
                    // Reject reparse points on the file itself and any ancestor directory
                    if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) continue;
                    var dir = Path.GetDirectoryName(f);
                    bool ancestorReparse = false;
                    while (!string.IsNullOrEmpty(dir) && !string.Equals(dir, root, StringComparison.OrdinalIgnoreCase))
                    {
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                        {
                            ancestorReparse = true;
                            break;
                        }
                        dir = Path.GetDirectoryName(dir);
                    }
                    if (ancestorReparse) continue;
                }
                catch
                {
                    continue;
                }
                owner._quickAskWindow.AttachFile(f);
            }
            owner._quickAskWindow.FocusInput(owner.GetLastAvatarBounds());
        });
    }

    private void SyncHotkeys()
    {
        if (_hotkeys is not null && _mainWindow is not null)
        {
            _hotkeys.SetEnabled(_mainWindow, _sidecar.GlobalHotkeysEnabled);
        }
    }

    private static bool IsAvatarInMotion(string? state) =>
        state is "grabbed" or "falling" or "gliding" or "teleporting" or "wall_splat";

    private void UpdateAvatarBounds(AvatarBoundsSnapshot bounds)
    {
        bool moved;
        bool stateChanged;
        bool wasInMotion;
        bool nowInMotion = IsAvatarInMotion(bounds.AvatarState);
        lock (_boundsLock)
        {
            wasInMotion = IsAvatarInMotion(_lastAvatarBounds?.AvatarState);
            moved = _lastAvatarBounds is null
                || Math.Abs(bounds.X - _lastAvatarBounds.X) > 12.0
                || Math.Abs(bounds.Y - _lastAvatarBounds.Y) > 12.0
                || Math.Abs(bounds.Width - _lastAvatarBounds.Width) > 1.0
                || Math.Abs(bounds.Height - _lastAvatarBounds.Height) > 1.0
                || Math.Abs(bounds.WorkLeft - _lastAvatarBounds.WorkLeft) > 1.0
                || Math.Abs(bounds.WorkTop - _lastAvatarBounds.WorkTop) > 1.0
                || Math.Abs(bounds.WorkWidth - _lastAvatarBounds.WorkWidth) > 1.0
                || Math.Abs(bounds.WorkHeight - _lastAvatarBounds.WorkHeight) > 1.0
                || Math.Abs((bounds.DpiScale ?? 1.0) - (_lastAvatarBounds.DpiScale ?? 1.0)) > 0.01
                || !string.Equals(bounds.AvatarState, _lastAvatarBounds.AvatarState, StringComparison.Ordinal);
            stateChanged = _lastAvatarBounds is null
                || !string.Equals(bounds.AvatarState, _lastAvatarBounds.AvatarState, StringComparison.Ordinal)
                || bounds.Perched != _lastAvatarBounds.Perched;
            _lastAvatarBounds = bounds;
        }

        if (string.Equals(bounds.AvatarState, "grabbed", StringComparison.Ordinal))
        {
            Interlocked.Exchange(ref _suppressDeckMotionHideUntilTicks, 0);
        }

        if ((_quickAskWindow is not null || _mainWindow is not null) && (nowInMotion ? !wasInMotion : (moved || wasInMotion)))
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_quickAskWindow is not null)
                {
                    if (nowInMotion)
                    {
                        // Avoid choppy mid-flight chasing: park bubble cleanly during motion without dismissing the turn.
                        _quickAskWindow.HideForAvatarMotion();
                    }
                    else
                    {
                        // Smoothly restore & re-anchor once Capri settles at her new position.
                        _quickAskWindow.RestoreAfterAvatarMotion(bounds);
                    }
                }
                if (_mainWindow is not null)
                {
                    if (nowInMotion)
                    {
                        long until = Interlocked.Read(ref _suppressDeckMotionHideUntilTicks);
                        if (Environment.TickCount64 >= until)
                        {
                            _mainWindow.HideForAvatarMotion();
                        }
                    }
                    else if (_mainWindow.IsHiddenForAvatarMotion)
                    {
                        _mainWindow.RestoreAfterAvatarMotion(bounds);
                    }
                    else if (_mainWindow.IsVisible && moved)
                    {
                        _mainWindow.ReanchorToAvatarIfVisible(bounds);
                    }
                }
            });
        }

        if (stateChanged)
        {
            _ = ForwardCompanionEventAsync(
                "avatar_state",
                avatarState: bounds.AvatarState,
                perched: bounds.Perched);
        }
    }

    public AvatarBoundsSnapshot? GetLastAvatarBounds()
    {
        lock (_boundsLock)
        {
            return _lastAvatarBounds;
        }
    }

    private void HandleAvatarInteraction(AvatarInteractionEvent interaction)
    {
        if (string.Equals(interaction.Interaction, "tap", StringComparison.Ordinal))
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (_quickAskWindow is null) return;
                if (_quickAskWindow.IsVisible && _quickAskWindow.IsActive)
                {
                    _quickAskWindow.HideBubble();
                    _activeSurface = CompanionUiSurface.Hidden;
                }
                else
                {
                    OpenQuickAskSurface();
                }
            });
        }

        if (interaction.Interaction is "throw" or "wall_hit" or "teleport" or "peek_in" or "peek_out")
        {
            _ = ForwardCompanionEventAsync(
                "avatar_interaction",
                interaction: interaction.Interaction,
                intensity: interaction.Intensity);
        }
    }

    private void HandleBrainUnsolicitedEvent(BrainEvent ev)
    {
        if (_isExiting)
        {
            return;
        }
        if (string.Equals(ev.EventType, "voice.state", StringComparison.Ordinal))
        {
            if (ev.Data.ValueKind == JsonValueKind.Object
                && ev.Data.TryGetProperty("source", out var srcProp)
                && string.Equals(srcProp.GetString(), "tts", StringComparison.Ordinal)
                && ev.Data.TryGetProperty("speaking", out var spProp)
                && (spProp.ValueKind == JsonValueKind.True || spProp.ValueKind == JsonValueKind.False))
            {
                bool speaking = spProp.GetBoolean();
                Dispatcher.InvokeAsync(() =>
                {
                    _mainWindow?.SetBackgroundSpeechActive(speaking);
                    _quickAskWindow?.SetBackgroundSpeechActive(speaking);
                });
            }
            else if (ev.Data.ValueKind == JsonValueKind.Object)
            {
                var payload = ev.Data.Clone();
                Dispatcher.InvokeAsync(() =>
                {
                    _mainWindow?.HandleVoiceStateEvent(payload);
                    if (_quickAskWindow is { IsVisible: true, IsPassiveMode: false, ActiveTab: MicroHudTab.Controls })
                    {
                        _quickAskWindow.RefreshActivePanelState();
                    }
                });
            }
            return;
        }
        if (string.Equals(ev.EventType, "system.status", StringComparison.Ordinal))
        {
            if (ev.Data.ValueKind == JsonValueKind.Object
                && ev.Data.TryGetProperty("companion_mode", out var modeProp)
                && modeProp.ValueKind == JsonValueKind.String)
            {
                var newMode = modeProp.GetString();
                if (!string.IsNullOrWhiteSpace(newMode))
                {
                    Dispatcher.InvokeAsync(() =>
                    {
                        _mainWindow?.ApplyExternalCompanionMode(newMode);
                        if (_quickAskWindow is { IsVisible: true, IsPassiveMode: false, ActiveTab: MicroHudTab.Controls })
                        {
                            _quickAskWindow.RefreshActivePanelState();
                        }
                    });
                }
            }
            return;
        }
        if (!string.Equals(ev.EventType, "companion.proactive", StringComparison.Ordinal))
        {
            return;
        }
        if (ev.Data.ValueKind != JsonValueKind.Object
            || !ev.Data.TryGetProperty("text", out var textProp)
            || textProp.ValueKind != JsonValueKind.String)
        {
            return;
        }
        var text = textProp.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        int autoHideMs = 8500;
        if (ev.Data.TryGetProperty("auto_hide_ms", out var hideProp)
            && hideProp.ValueKind == JsonValueKind.Number
            && hideProp.TryGetInt32(out var ms))
        {
            autoHideMs = Math.Clamp(ms, 2000, 30_000);
        }
        var kind = ev.Data.TryGetProperty("kind", out var kindProp) && kindProp.ValueKind == JsonValueKind.String
            ? kindProp.GetString()
            : null;
        bool isAlert = string.Equals(kind, "reminder", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "watcher", StringComparison.OrdinalIgnoreCase);

        Dispatcher.InvokeAsync(() =>
        {
            if (isAlert)
            {
                HudChimePlayer.PlayReminderChime();
                if (_mainWindow is not null)
                {
                    _ = _mainWindow.RefreshHubPanelsAsync();
                }
            }
            if (_quickAskWindow is { IsVisible: true, IsPassiveMode: false })
            {
                _quickAskWindow.ShowInlinePanelFeedback(text, isError: false, durationMs: isAlert ? 9000 : 6500);
                if (isAlert)
                {
                    if (_quickAskWindow.ActiveTab == MicroHudTab.Tasks)
                    {
                        _quickAskWindow.RefreshActivePanelState();
                    }
                    _trayService?.ShowBalloon("Capri", text, 4500);
                }
            }
            else if (_mainWindow is { IsVisible: true, WindowState: not WindowState.Minimized })
            {
                _mainWindow.SetHubStatus(text);
                _mainWindow.AppendSystemNotice(text);
                if (isAlert)
                {
                    _trayService?.ShowBalloon("Capri", text, 4500);
                }
            }
            else
            {
                _quickAskWindow?.ShowPassiveMessage(text, GetLastAvatarBounds(), autoHideMs);
            }
        });
    }

    private async Task ForwardCompanionEventAsync(
        string eventType,
        string? interaction = null,
        double? intensity = null,
        string? avatarState = null,
        bool? perched = null)
    {
        if (_isExiting || _brainClient is not { IsConnected: true })
        {
            return;
        }
        try
        {
            await _brainClient.SendCompanionEventAsync(
                eventType,
                interaction: interaction,
                intensity: intensity,
                avatarState: avatarState,
                perched: perched).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private void OpenQuickAskSurface(bool triggerVoice = false, MicroHudTab? tab = null)
    {
        if (_quickAskWindow is null) return;
        _avatarMenuWindow?.Dismiss();
        if (_mainWindow is not null)
        {
            _mainWindow.HideToCompanion(notifyHidden: false);
        }
        _activeSurface = CompanionUiSurface.QuickAsk;
        if (_mainWindow is not null)
        {
            _quickAskWindow.SyncChatFeed(_mainWindow.GetRecentChatFeed());
        }
        _quickAskWindow.FocusInput(GetLastAvatarBounds(), tab);
        if (triggerVoice)
        {
            _quickAskWindow.TriggerVoiceToggle();
        }
    }

    private void ShowMainWindow(CyberdeckSection? section = null)
    {
        if (_mainWindow is null) return;
        _avatarMenuWindow?.Dismiss();
        _quickAskWindow?.HideBubble(userDismissed: false);

        bool wasVisible = _mainWindow.IsVisible;
        if (section.HasValue)
        {
            _mainWindow.SelectSection(section.Value, reloadIfSettings: false);
        }
        if (!wasVisible)
        {
            var bounds = GetLastAvatarBounds();
            var dock = _mainWindow.DockNearAvatar(bounds);
            _mainWindow.Show();
            if (bounds is not null)
            {
                // Re-anchor once shown so mixed-DPI multi-monitor transitions settle cleanly in the target monitor's DPI.
                dock = _mainWindow.DockNearAvatar(bounds);
            }
            _mainWindow.AnimateDeckEntrance();

            if (dock is { ShouldParkAvatar: true } && !_avatarPinned && !_manualGameModeActive && _avatarClient is not null)
            {
                Interlocked.Exchange(ref _suppressDeckMotionHideUntilTicks, Environment.TickCount64 + 950);
                _ = _avatarClient.SendLocomotionAsync(
                    "come",
                    targetX: dock.Value.ParkAvatarPhysicalX,
                    targetY: dock.Value.ParkAvatarPhysicalY,
                    enabled: false);
            }
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _activeSurface = CompanionUiSurface.DockedCyberdeck;
        _mainWindow.Activate();
        _ = _mainWindow.RefreshOnShowAsync();
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null) return;
        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
        {
            _mainWindow.HideToCompanion(notifyHidden: true);
            _activeSurface = CompanionUiSurface.Hidden;
        }
        else
        {
            ShowMainWindow(null);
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

    public async Task QuitHostAsync(string? launchInstallerAfterShutdown = null)
    {
        if (_isExiting) return;
        _isExiting = true;

        _mainWindow?.PrepareForRealClose();
        _quickAskWindow?.Close();
        _avatarMenuWindow?.Close();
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

        if (!string.IsNullOrWhiteSpace(launchInstallerAfterShutdown) && File.Exists(launchInstallerAfterShutdown))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = launchInstallerAfterShutdown,
                    Arguments = "/SILENT /CLOSEAPPLICATIONS /LAUNCHAFTER",
                    UseShellExecute = true,
                });
            }
            catch
            {
            }
        }

        Shutdown(0);
    }
}
