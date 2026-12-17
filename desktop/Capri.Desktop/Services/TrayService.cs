using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Capri.Desktop.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon? _ownedIcon;
    private readonly Forms.ToolStripMenuItem _gameModeItem;
    private bool _gameModeActive;
    private bool _disposed;

    public event Action? OpenCyberdeckRequested;
    public event Action? QuickAskRequested;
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
        menu.Items.Add("Открыть Cyberdeck", null, (_, _) => OpenCyberdeckRequested?.Invoke());
        menu.Items.Add("Написать Капри (Quick Ask)", null, (_, _) => QuickAskRequested?.Invoke());
        menu.Items.Add("Область экрана (Snip)", null, (_, _) => RegionCaptureRequested?.Invoke());
        menu.Items.Add("Пульт управления", null, (_, _) => DashboardRequested?.Invoke());
        menu.Items.Add("Настройки", null, (_, _) => SettingsRequested?.Invoke());

        _gameModeItem = new Forms.ToolStripMenuItem("Скрыть Капри (Игровой режим)");
        _gameModeItem.Click += (_, _) => GameModeToggleRequested?.Invoke(!_gameModeActive);
        menu.Items.Add(_gameModeItem);

        var layerMenu = new Forms.ToolStripMenuItem("Слой окон");
        layerMenu.DropDownItems.Add("Поверх всех окон", null, (_, _) => AvatarLayerRequested?.Invoke("topmost"));
        layerMenu.DropDownItems.Add("Обычный", null, (_, _) => AvatarLayerRequested?.Invoke("normal"));
        layerMenu.DropDownItems.Add("На рабочем столе", null, (_, _) => AvatarLayerRequested?.Invoke("desktop"));
        menu.Items.Add(layerMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Диагностика Doctor", null, (_, _) => RunDoctorRequested?.Invoke());
        menu.Items.Add("Перезапустить Brain", null, (_, _) => RestartBrainRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => QuitRequested?.Invoke());

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "Capri for Windows 11",
            Icon = _ownedIcon ?? Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenCyberdeckRequested?.Invoke();
    }

    public void UpdateGameModeState(bool active)
    {
        if (_disposed) return;
        _gameModeActive = active;
        _gameModeItem.Checked = active;
        _gameModeItem.Text = active
            ? "Вернуть Капри (Выйти из Игрового режима)"
            : "Скрыть Капри (Игровой режим)";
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
        _notifyIcon.Dispose();
        _ownedIcon?.Dispose();
    }
}
