using System.IO;
using Capri.Desktop.Core.Localization;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Capri.Desktop.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon? _ownedIcon;
    private readonly Forms.ToolStripMenuItem _openDeckItem;
    private readonly Forms.ToolStripMenuItem _quickAskItem;
    private readonly Forms.ToolStripMenuItem _quickActionsItem;
    private readonly Forms.ToolStripMenuItem _snipItem;
    private readonly Forms.ToolStripMenuItem _hubItem;
    private readonly Forms.ToolStripMenuItem _settingsItem;
    private readonly Forms.ToolStripMenuItem _gameModeItem;
    private readonly Forms.ToolStripMenuItem _layerMenu;
    private readonly Forms.ToolStripMenuItem _layerTopItem;
    private readonly Forms.ToolStripMenuItem _layerNormItem;
    private readonly Forms.ToolStripMenuItem _layerDeskItem;
    private readonly Forms.ToolStripMenuItem _doctorItem;
    private readonly Forms.ToolStripMenuItem _restartBrainItem;
    private readonly Forms.ToolStripMenuItem _quitItem;
    private bool _gameModeActive;
    private bool _disposed;

    public event Action? OpenCyberdeckRequested;
    public event Action? ToggleCyberdeckRequested;
    public event Action? QuickAskRequested;
    public event Action? QuickActionsRequested;
    public event Action? DashboardRequested;
    public event Action? RegionCaptureRequested;
    public event Action? SettingsRequested;
    public event Action<string>? AvatarLayerRequested;
    public event Action<bool>? GameModeToggleRequested;
    public event Action? RunDoctorRequested;
    public event Action? RestartBrainRequested;
    public event Action? QuitRequested;

    public TrayService()
    {
        var icoPath = Path.Combine(AppContext.BaseDirectory, "capri.ico");
        if (File.Exists(icoPath))
        {
            try
            {
                _ownedIcon = new Drawing.Icon(icoPath);
            }
            catch
            {
            }
        }

        var menu = new Forms.ContextMenuStrip();
        _openDeckItem = new Forms.ToolStripMenuItem();
        _openDeckItem.Click += (_, _) => OpenCyberdeckRequested?.Invoke();
        menu.Items.Add(_openDeckItem);

        _quickAskItem = new Forms.ToolStripMenuItem();
        _quickAskItem.Click += (_, _) => QuickAskRequested?.Invoke();
        menu.Items.Add(_quickAskItem);

        _quickActionsItem = new Forms.ToolStripMenuItem();
        _quickActionsItem.Click += (_, _) => QuickActionsRequested?.Invoke();
        menu.Items.Add(_quickActionsItem);

        _snipItem = new Forms.ToolStripMenuItem();
        _snipItem.Click += (_, _) => RegionCaptureRequested?.Invoke();
        menu.Items.Add(_snipItem);

        _hubItem = new Forms.ToolStripMenuItem();
        _hubItem.Click += (_, _) => DashboardRequested?.Invoke();
        menu.Items.Add(_hubItem);

        _settingsItem = new Forms.ToolStripMenuItem();
        _settingsItem.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(_settingsItem);

        _gameModeItem = new Forms.ToolStripMenuItem();
        _gameModeItem.Click += (_, _) => GameModeToggleRequested?.Invoke(!_gameModeActive);
        menu.Items.Add(_gameModeItem);

        _layerMenu = new Forms.ToolStripMenuItem();
        _layerTopItem = new Forms.ToolStripMenuItem();
        _layerTopItem.Click += (_, _) => AvatarLayerRequested?.Invoke("topmost");
        _layerNormItem = new Forms.ToolStripMenuItem();
        _layerNormItem.Click += (_, _) => AvatarLayerRequested?.Invoke("normal");
        _layerDeskItem = new Forms.ToolStripMenuItem();
        _layerDeskItem.Click += (_, _) => AvatarLayerRequested?.Invoke("desktop");
        _layerMenu.DropDownItems.Add(_layerTopItem);
        _layerMenu.DropDownItems.Add(_layerNormItem);
        _layerMenu.DropDownItems.Add(_layerDeskItem);
        menu.Items.Add(_layerMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        _doctorItem = new Forms.ToolStripMenuItem();
        _doctorItem.Click += (_, _) => RunDoctorRequested?.Invoke();
        menu.Items.Add(_doctorItem);

        _restartBrainItem = new Forms.ToolStripMenuItem();
        _restartBrainItem.Click += (_, _) => RestartBrainRequested?.Invoke();
        menu.Items.Add(_restartBrainItem);

        menu.Items.Add(new Forms.ToolStripSeparator());
        _quitItem = new Forms.ToolStripMenuItem();
        _quitItem.Click += (_, _) => QuitRequested?.Invoke();
        menu.Items.Add(_quitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "Capri for Windows 11",
            Icon = _ownedIcon ?? Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ToggleCyberdeckRequested?.Invoke();
            }
        };

        ApplyLocalization();
    }

    public void ApplyLocalization()
    {
        if (_disposed) return;
        _openDeckItem.Text = UiStrings.T("Tray.OpenDeck");
        _quickAskItem.Text = UiStrings.T("Tray.QuickAsk");
        _quickActionsItem.Text = UiStrings.T("Tray.QuickActions");
        _snipItem.Text = UiStrings.T("Tray.Snip");
        _hubItem.Text = UiStrings.T("Tray.Hub");
        _settingsItem.Text = UiStrings.T("Tray.Settings");
        _gameModeItem.Text = _gameModeActive
            ? UiStrings.T("Tray.GameModeShow")
            : UiStrings.T("Tray.GameModeHide");
        _layerMenu.Text = UiStrings.T("Tray.LayerMenu");
        _layerTopItem.Text = UiStrings.T("Tray.LayerTopmost");
        _layerNormItem.Text = UiStrings.T("Tray.LayerNormal");
        _layerDeskItem.Text = UiStrings.T("Tray.LayerDesktop");
        _doctorItem.Text = UiStrings.T("Tray.Doctor");
        _restartBrainItem.Text = UiStrings.T("Tray.RestartBrain");
        _quitItem.Text = UiStrings.T("Tray.Quit");
    }

    public void UpdateGameModeState(bool active)
    {
        if (_disposed) return;
        _gameModeActive = active;
        _gameModeItem.Checked = active;
        _gameModeItem.Text = active
            ? UiStrings.T("Tray.GameModeShow")
            : UiStrings.T("Tray.GameModeHide");
    }

    public void ShowBalloon(string title, string message, int timeoutMs = 4000)
    {
        if (_disposed) return;
        try
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, Forms.ToolTipIcon.Info);
        }
        catch
        {
        }
    }

    public void UpdateTooltip(string text)
    {
        if (_disposed) return;
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _ownedIcon?.Dispose();
    }
}
