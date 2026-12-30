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

    public void ShowAt(AvatarMenuSnapshot menu, AvatarBoundsSnapshot? avatarBounds = null, Rect? avoidRect = null)
    {
        _snapshot = menu;
        _closing = false;
        _openedAtTicks = Environment.TickCount64;

        StateBadgeBorder.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;
        PinDot.Visibility = menu.Pinned ? Visibility.Visible : Visibility.Collapsed;

        double targetDpi = menu.DpiScale is >= 0.5 and <= 5.0 ? menu.DpiScale : 1.0;
        PositionClamped(menu, avatarBounds, targetDpi, targetDpi, avoidRect);
        Show();
        UpdateLayout();
        var winDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double safeWinDpi = winDpi is >= 0.5 and <= 5.0 ? winDpi : targetDpi;
        PositionClamped(menu, avatarBounds, targetDpi, safeWinDpi, avoidRect);
        Activate();
        Mouse.Synchronize();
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

    private void PositionClamped(AvatarMenuSnapshot menu, AvatarBoundsSnapshot? bounds, double targetDpi, double winDpi, Rect? avoidRect = null)
    {
        double dpi = targetDpi;
        // In Per-Monitor-V2 WPF, logical DIP dimensions remain ActualWidth/ActualHeight on the target monitor.
        double mw = ActualWidth > 40 ? ActualWidth : Width;
        double mh = ActualHeight > 40 ? ActualHeight : 168.0;

        double waLeft = (bounds is { WorkWidth: > 100 } ? bounds.WorkLeft : menu.WorkLeft) / dpi;
        double waTop = (bounds is { WorkHeight: > 100 } ? bounds.WorkTop : menu.WorkTop) / dpi;
        double waRight = ((bounds is { WorkWidth: > 100 } ? bounds.WorkLeft + bounds.WorkWidth : menu.WorkLeft + menu.WorkWidth)) / dpi;
        double waBottom = ((bounds is { WorkHeight: > 100 } ? bounds.WorkTop + bounds.WorkHeight : menu.WorkTop + menu.WorkHeight)) / dpi;

        const double margin = 6.0;
        double maxLeft = Math.Max(waLeft + margin, waRight - mw - margin);
        double maxTop = Math.Max(waTop + margin, waBottom - mh - margin);
        double targetX;
        double targetY;

        Rect? avoidInTargetDpi = avoidRect is { Width: > 1, Height: > 1 } avPx
            ? new Rect(avPx.X / dpi, avPx.Y / dpi, avPx.Width / dpi, avPx.Height / dpi)
            : null;

        bool OverlapsAvoid(double x, double y) =>
            avoidInTargetDpi is { Width: > 1, Height: > 1 } av
            && new Rect(x + 8, y + 8, Math.Max(1, mw - 16), Math.Max(1, mh - 16)).IntersectsWith(av);

        if (bounds is { Width: > 20, Height: > 20 })
        {
            double avLeft = bounds.X / dpi;
            double avRight = (bounds.X + bounds.Width) / dpi;
            double avTop = bounds.Y / dpi;
            double avHeight = bounds.Height / dpi;

            const double shadowOverlap = 4.0;
            double leftX = avLeft - mw + shadowOverlap;
            double rightX = avRight - shadowOverlap;
            double sideY = Math.Clamp(avTop + Math.Max(0.0, avHeight * 0.14), waTop + margin, maxTop);
            double aboveX = Math.Clamp((avLeft + avRight - mw) * 0.5, waLeft + margin, maxLeft);
            double aboveY = avTop - mh + shadowOverlap;

            bool leftFits = leftX >= waLeft + margin;
            bool rightFits = rightX + mw <= waRight - margin;
            bool aboveFits = aboveY >= waTop + margin;

            // Prefer left -> right -> above, avoiding overlap with open Cyberdeck / Micro-HUD
            if (leftFits && !OverlapsAvoid(leftX, sideY))
            {
                targetX = leftX;
                targetY = sideY;
            }
            else if (rightFits && !OverlapsAvoid(rightX, sideY))
            {
                targetX = rightX;
                targetY = sideY;
            }
            else if (aboveFits && !OverlapsAvoid(aboveX, aboveY))
            {
                targetX = aboveX;
                targetY = aboveY;
            }
            else if (leftFits)
            {
                targetX = leftX;
                targetY = sideY;
            }
            else if (rightFits)
            {
                targetX = rightX;
                targetY = sideY;
            }
            else
            {
                targetX = (waRight - avRight) >= (avLeft - waLeft) ? rightX : leftX;
                targetY = sideY;
            }
        }
        else
        {
            targetX = menu.X / dpi;
            targetY = menu.Y / dpi;
            if (targetX + mw > waRight - margin)
            {
                targetX -= mw;
            }
            if (targetY + mh > waBottom - margin)
            {
                targetY -= mh;
            }
        }

        double clampedLeft = Math.Clamp(targetX, waLeft + margin, maxLeft);
        double clampedTop = Math.Clamp(targetY, waTop + margin, maxTop);
        // Convert from target-monitor DIPs -> physical pixels -> this window's DPI space
        Left = clampedLeft * (targetDpi / winDpi);
        Top = clampedTop * (targetDpi / winDpi);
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
