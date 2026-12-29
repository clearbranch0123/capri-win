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
    public event Action<bool>? PinToggleClicked;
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

        StateBadgeBorder.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;
        PinDot.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;

        double dpi = menu.DpiScale is >= 0.5 and <= 5.0 ? menu.DpiScale : 1.0;
        PositionClamped(menu, dpi);
        Show();
        UpdateLayout();
        var winDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        PositionClamped(menu, winDpi is >= 0.5 and <= 5.0 ? winDpi : dpi);
        PlayEntranceAnimation();
        Activate();
        Mouse.Synchronize();
        _outsideClickTimer.Start();
    }

    private void PlayEntranceAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(135);

        MenuRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop,
        });
        MenuRoot.Opacity = 1.0;

        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop,
        });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop,
        });
        RootScale.ScaleX = 1.0;
        RootScale.ScaleY = 1.0;

        RootSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5.0, 0.0, dur)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop,
        });
        RootSlide.Y = 0.0;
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
        double mh = ActualHeight > 40 ? ActualHeight : 168.0;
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
    private void OnPinToggleClick(object sender, RoutedEventArgs e) => CloseAndRun(() => PinToggleClicked?.Invoke(!_snapshot.Pinned));
    private void OnQuitClick(object sender, RoutedEventArgs e) => CloseAndRun(() => QuitClicked?.Invoke());
}
