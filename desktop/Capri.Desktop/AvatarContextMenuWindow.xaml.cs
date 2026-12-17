using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop;

public partial class AvatarContextMenuWindow : Window
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    public event Action? WriteClicked;
    public event Action? VoiceClicked;
    public event Action? SnipClicked;
    public event Action? OpenDeckClicked;
    public event Action? TeleportWindowClicked;
    public event Action<bool>? PeekToggleClicked;
    public event Action? HomeClicked;
    public event Action<bool>? PinToggleClicked;
    public event Action<string>? LayerSelected;
    public event Action<bool>? PhysicsToggled;
    public event Action<bool>? AutonomousToggled;
    public event Action<bool>? GameModeToggled;
    public event Action? SettingsClicked;
    public event Action? DashboardClicked;
    public event Action? QuitClicked;

    private static readonly SolidColorBrush ActiveChipBg = new(System.Windows.Media.Color.FromArgb(0x44, 0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush ActiveChipBorder = new(System.Windows.Media.Color.FromRgb(0xFF, 0x2A, 0x6D));
    private static readonly SolidColorBrush IdleChipBg = new(System.Windows.Media.Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush IdleChipBorder = new(System.Windows.Media.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));

    private readonly DispatcherTimer _outsideClickTimer;
    private AvatarMenuSnapshot _snapshot = new(0, 0, 0, 0, 1920, 1032, 1.0, false, true, true, false, false, "normal", "topmost");
    private bool _closing;
    private long _openedAtTicks;

    public AvatarContextMenuWindow()
    {
        InitializeComponent();
        _outsideClickTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(30),
        };
        _outsideClickTimer.Tick += OnOutsideClickTick;
    }

    public void ShowAt(AvatarMenuSnapshot menu)
    {
        _snapshot = menu;
        _closing = false;
        _openedAtTicks = Environment.TickCount64;

        StateBadgeText.Text = menu.Pinned ? "PINNED" : (menu.Peeking ? "PEEK" : string.Empty);
        PeekLabel.Text = menu.Peeking ? UiStrings.T("Menu.PeekExit") : UiStrings.T("Menu.PeekEnter");
        PinDot.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;
        PhysicsDot.Visibility = menu.PhysicsEnabled ? Visibility.Visible : Visibility.Collapsed;
        AutoDot.Visibility = menu.AutonomousLife ? Visibility.Visible : Visibility.Collapsed;
        GameModeDot.Visibility = menu.GameMode ? Visibility.Visible : Visibility.Collapsed;

        HighlightChip(LayerTopBtn, string.Equals(menu.AvatarLayer, "topmost", StringComparison.OrdinalIgnoreCase));
        HighlightChip(LayerNormBtn, string.Equals(menu.AvatarLayer, "normal", StringComparison.OrdinalIgnoreCase));
        HighlightChip(LayerDeskBtn, string.Equals(menu.AvatarLayer, "desktop", StringComparison.OrdinalIgnoreCase));

        double dpi = menu.DpiScale is >= 0.5 and <= 5.0 ? menu.DpiScale : 1.0;
        PositionClamped(menu, dpi);
        Show();
        UpdateLayout();
        var winDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PositionClamped(menu, winDpi is >= 0.5 and <= 5.0 ? winDpi : dpi);
        Activate();
        _outsideClickTimer.Start();
    }

    private void OnOutsideClickTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _closing)
        {
            _outsideClickTimer.Stop();
            return;
        }
        if (Environment.TickCount64 - _openedAtTicks < 180)
        {
            return;
        }

        bool leftDown = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        bool rightDown = (GetAsyncKeyState(0x02) & 0x8000) != 0;
        if (!leftDown && !rightDown)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetCursorPos(out var pt) || !GetWindowRect(hwnd, out var rc))
        {
            return;
        }

        if (pt.X < rc.Left || pt.X > rc.Right || pt.Y < rc.Top || pt.Y > rc.Bottom)
        {
            Dismiss();
        }
    }

    private void PositionClamped(AvatarMenuSnapshot menu, double dpi)
    {
        double mw = ActualWidth > 40 ? ActualWidth : Width;
        double mh = ActualHeight > 40 ? ActualHeight : 390.0;
        double waLeft = menu.WorkLeft / dpi;
        double waTop = menu.WorkTop / dpi;
        double waRight = (menu.WorkLeft + menu.WorkWidth) / dpi;
        double waBottom = (menu.WorkTop + menu.WorkHeight) / dpi;

        double targetX = menu.X / dpi;
        double targetY = menu.Y / dpi;
        if (targetX + mw > waRight - 8.0)
        {
            targetX -= mw;
        }
        if (targetY + mh > waBottom - 8.0)
        {
            targetY -= mh;
        }

        Left = Math.Clamp(targetX, waLeft + 8.0, Math.Max(waLeft + 8.0, waRight - mw - 8.0));
        Top = Math.Clamp(targetY, waTop + 8.0, Math.Max(waTop + 8.0, waBottom - mh - 8.0));
    }

    private static void HighlightChip(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? ActiveChipBg : IdleChipBg;
        btn.BorderBrush = active ? ActiveChipBorder : IdleChipBorder;
        btn.Foreground = active ? System.Windows.Media.Brushes.White : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xCB, 0xD5, 0xE1));
    }

    public void Dismiss()
    {
        _outsideClickTimer.Stop();
        if (_closing || !IsVisible)
        {
            return;
        }
        _closing = true;
        Hide();
    }

    private void CloseAndRun(Action callback)
    {
        Dismiss();
        callback();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => Dismiss();

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Dismiss();
            e.Handled = true;
        }
    }

    private void OnWriteClick(object sender, RoutedEventArgs e) => CloseAndRun(() => WriteClicked?.Invoke());
    private void OnVoiceClick(object sender, RoutedEventArgs e) => CloseAndRun(() => VoiceClicked?.Invoke());
    private void OnSnipClick(object sender, RoutedEventArgs e) => CloseAndRun(() => SnipClicked?.Invoke());
    private void OnOpenDeckClick(object sender, RoutedEventArgs e) => CloseAndRun(() => OpenDeckClicked?.Invoke());
    private void OnTeleportWindowClick(object sender, RoutedEventArgs e) => CloseAndRun(() => TeleportWindowClicked?.Invoke());
    private void OnPeekToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => PeekToggleClicked?.Invoke(!_snapshot.Peeking));
    private void OnHomeClick(object sender, RoutedEventArgs e) => CloseAndRun(() => HomeClicked?.Invoke());
    private void OnPinToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => PinToggleClicked?.Invoke(!_snapshot.Pinned));
    private void OnPhysicsToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => PhysicsToggled?.Invoke(!_snapshot.PhysicsEnabled));
    private void OnAutonomousToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => AutonomousToggled?.Invoke(!_snapshot.AutonomousLife));
    private void OnGameModeToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => GameModeToggled?.Invoke(!_snapshot.GameMode));
    private void OnSettingsClick(object sender, RoutedEventArgs e) => CloseAndRun(() => SettingsClicked?.Invoke());
    private void OnDashboardClick(object sender, RoutedEventArgs e) => CloseAndRun(() => DashboardClicked?.Invoke());
    private void OnQuitClick(object sender, RoutedEventArgs e) => CloseAndRun(() => QuitClicked?.Invoke());

    private void OnLayerClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string layer })
        {
            CloseAndRun(() => LayerSelected?.Invoke(layer));
        }
    }
}
