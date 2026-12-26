using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Capri.Desktop.Core.Ipc;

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

    public event Action? OpenDeckClicked;
    public event Action? QuickActionsClicked;
    public event Action? TeleportWindowClicked;
    public event Action? HomeClicked;
    public event Action<bool>? PinToggleClicked;
    public event Action<bool>? GameModeToggled;
    public event Action? QuitClicked;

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

        StateBadgeText.Text = menu.Pinned ? "PINNED" : (menu.GameMode ? "GAME" : string.Empty);
        PinDot.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;
        GameModeDot.Visibility = menu.GameMode ? Visibility.Visible : Visibility.Collapsed;

        double dpi = menu.DpiScale is >= 0.5 and <= 5.0 ? menu.DpiScale : 1.0;
        PositionClamped(menu, dpi);
        Show();
        UpdateLayout();
        var winDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PositionClamped(menu, winDpi is >= 0.5 and <= 5.0 ? winDpi : dpi);
        ResetButtonTransforms();
        Activate();
        Mouse.Synchronize();
        _outsideClickTimer.Start();
    }

    private void AnimateOpenDeckScale(double to, int ms)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(ms);
        OpenDeckScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, dur) { EasingFunction = ease });
        OpenDeckScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, dur) { EasingFunction = ease });
    }

    private void OnOpenDeckMouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => AnimateOpenDeckScale(1.015, 110);
    private void OnOpenDeckMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => AnimateOpenDeckScale(1.0, 100);
    private void OnOpenDeckMouseDown(object sender, MouseButtonEventArgs e) => AnimateOpenDeckScale(0.97, 60);
    private void OnOpenDeckMouseUp(object sender, MouseButtonEventArgs e) => AnimateOpenDeckScale(1.0, 90);

    private void ResetButtonTransforms()
    {
        OpenDeckScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        OpenDeckScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        OpenDeckScale.ScaleX = 1.0;
        OpenDeckScale.ScaleY = 1.0;

        foreach (var btn in new[] { TeleportBtn, HomeBtn })
        {
            if (btn?.Template.FindName("ChipScale", btn) is ScaleTransform cs)
            {
                cs.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                cs.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                cs.ScaleX = 1.0;
                cs.ScaleY = 1.0;
            }
        }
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
        double mh = ActualHeight > 40 ? ActualHeight : 230.0;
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

    public void Dismiss()
    {
        _outsideClickTimer.Stop();
        if (_closing || !IsVisible)
        {
            return;
        }
        _closing = true;
        Keyboard.ClearFocus();
        Mouse.Capture(null);
        ResetButtonTransforms();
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

    private void OnOpenDeckClick(object sender, RoutedEventArgs e) => CloseAndRun(() => OpenDeckClicked?.Invoke());
    private void OnQuickActionsClick(object sender, RoutedEventArgs e) => CloseAndRun(() => QuickActionsClicked?.Invoke());
    private void OnTeleportWindowClick(object sender, RoutedEventArgs e) => CloseAndRun(() => TeleportWindowClicked?.Invoke());
    private void OnHomeClick(object sender, RoutedEventArgs e) => CloseAndRun(() => HomeClicked?.Invoke());
    private void OnPinToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => PinToggleClicked?.Invoke(!_snapshot.Pinned));
    private void OnGameModeToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => GameModeToggled?.Invoke(!_snapshot.GameMode));
    private void OnQuitClick(object sender, RoutedEventArgs e) => CloseAndRun(() => QuitClicked?.Invoke());
}
