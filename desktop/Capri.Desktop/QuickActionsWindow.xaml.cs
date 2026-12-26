using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.QuickActions;

namespace Capri.Desktop;

public partial class QuickActionsWindow : Window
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

    public event Action<QuickActionItem, ForegroundContextSnapshot>? ActionSelected;

    private readonly DispatcherTimer _outsideClickTimer;
    private ForegroundContextSnapshot _currentContext = new(ForegroundContextKind.General, string.Empty, string.Empty);
    private AvatarBoundsSnapshot? _lastAnchorBounds;
    private bool _closing;
    private long _openedAtTicks;

    public QuickActionsWindow()
    {
        InitializeComponent();
        _outsideClickTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(30),
        };
        _outsideClickTimer.Tick += OnOutsideClickTick;
    }

    public void ShowForContext(ForegroundContextSnapshot context, AvatarBoundsSnapshot? bounds)
    {
        _currentContext = context;
        _lastAnchorBounds = bounds;
        _closing = false;
        _openedAtTicks = Environment.TickCount64;
        BindContext(context);

        PositionNearAnchor(bounds);
        Show();
        UpdateLayout();
        PositionNearAnchor(bounds);
        AnimateEntrance();
        Activate();
        _outsideClickTimer.Start();
    }

    public void RefreshLocalization()
    {
        BindContext(_currentContext);
    }

    private void BindContext(ForegroundContextSnapshot context)
    {
        ContextBadgeText.Text = QuickActionCatalog.GetContextLabel(context.Kind);
        if (!string.IsNullOrWhiteSpace(context.WindowTitle) || !string.IsNullOrWhiteSpace(context.ProcessName))
        {
            var caption = string.IsNullOrWhiteSpace(context.WindowTitle)
                ? context.ProcessName
                : (string.IsNullOrWhiteSpace(context.ProcessName)
                    ? context.WindowTitle
                    : $"{context.ProcessName} · {context.WindowTitle}");
            WindowCaptionText.Text = caption;
            WindowCaptionText.Visibility = Visibility.Visible;
        }
        else
        {
            WindowCaptionText.Text = string.Empty;
            WindowCaptionText.Visibility = Visibility.Collapsed;
        }
        ActionsList.ItemsSource = QuickActionCatalog.BuildActions(context);
    }

    private void AnimateEntrance()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PaletteCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        PaletteSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible && !_closing)
        {
            PositionNearAnchor(_lastAnchorBounds);
        }
    }

    private void PositionNearAnchor(AvatarBoundsSnapshot? bounds)
    {
        double w = ActualWidth > 60 ? ActualWidth : Width;
        double h = ActualHeight > 60 ? ActualHeight : 340.0;

        if (bounds is not null && bounds.WorkWidth > 100 && bounds.WorkHeight > 100)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            double waLeft = bounds.WorkLeft / sx;
            double waTop = bounds.WorkTop / sy;
            double waRight = (bounds.WorkLeft + bounds.WorkWidth) / sx;
            double waBottom = (bounds.WorkTop + bounds.WorkHeight) / sy;

            double avatarLeft = bounds.X / sx;
            double avatarTop = bounds.Y / sy;
            double avatarRight = (bounds.X + bounds.Width) / sx;

            // Prefer opening beside Capri without covering her face
            double targetX = avatarLeft - w - 10.0;
            if (targetX < waLeft + 8.0)
            {
                targetX = avatarRight + 10.0;
            }
            double targetY = avatarTop;

            Left = Math.Clamp(targetX, waLeft + 8.0, Math.Max(waLeft + 8.0, waRight - w - 8.0));
            Top = Math.Clamp(targetY, waTop + 8.0, Math.Max(waTop + 8.0, waBottom - h - 8.0));
            return;
        }

        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left + 12.0, wa.Right - w - 24.0);
        Top = Math.Max(wa.Top + 12.0, wa.Bottom - h - 24.0);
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

    private void OnWindowDeactivated(object? sender, EventArgs e) => Dismiss();

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Dismiss();
            e.Handled = true;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Dismiss();

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: QuickActionItem item })
        {
            var ctx = _currentContext;
            Dismiss();
            ActionSelected?.Invoke(item, ctx);
        }
    }
}
