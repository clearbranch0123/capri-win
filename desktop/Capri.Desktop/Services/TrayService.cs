using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Capri.Desktop.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon? _ownedIcon;
    private bool _disposed;

    public event Action? OpenCyberdeckRequested;
    public event Action? QuickAskRequested;
    public event Action? DashboardRequested;
    public event Action? RegionCaptureRequested;
    public event Action? SettingsRequested;
    public event Action<string>? AvatarLayerRequested;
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
        menu.Items.Add("Open Cyberdeck (Ctrl+Alt+C)", null, (_, _) => OpenCyberdeckRequested?.Invoke());
        menu.Items.Add("Quick Ask (Ctrl+Alt+Space)", null, (_, _) => QuickAskRequested?.Invoke());
        menu.Items.Add("Capture Screen Region (Ctrl+Alt+S)", null, (_, _) => RegionCaptureRequested?.Invoke());
        menu.Items.Add("Control Dashboard", null, (_, _) => DashboardRequested?.Invoke());
        menu.Items.Add("Settings", null, (_, _) => SettingsRequested?.Invoke());

        var layerMenu = new Forms.ToolStripMenuItem("Avatar Layer");
        layerMenu.DropDownItems.Add("Topmost", null, (_, _) => AvatarLayerRequested?.Invoke("topmost"));
        layerMenu.DropDownItems.Add("Normal", null, (_, _) => AvatarLayerRequested?.Invoke("normal"));
        layerMenu.DropDownItems.Add("Desktop", null, (_, _) => AvatarLayerRequested?.Invoke("desktop"));
        menu.Items.Add(layerMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Run Doctor Diagnostics", null, (_, _) => RunDoctorRequested?.Invoke());
        menu.Items.Add("Restart Brain", null, (_, _) => RestartBrainRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Capri", null, (_, _) => QuitRequested?.Invoke());

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "Capri for Windows 11",
            Icon = _ownedIcon ?? Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenCyberdeckRequested?.Invoke();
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
