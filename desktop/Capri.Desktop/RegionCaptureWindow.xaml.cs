using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace Capri.Desktop;

public partial class RegionCaptureWindow : Window
{
    private System.Windows.Point _startPt;
    private bool _dragging;

    public string? CapturedFilePath { get; private set; }

    public RegionCaptureWindow()
    {
        InitializeComponent();
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void SafeSetDialogResult(bool value)
    {
        try
        {
            DialogResult = value;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CapturedFilePath = null;
            SafeSetDialogResult(false);
        }
    }

    private void OnCancelClick(object sender, MouseButtonEventArgs e)
    {
        CapturedFilePath = null;
        SafeSetDialogResult(false);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _startPt = e.GetPosition(OverlayCanvas);
        _dragging = true;
        SelectionRect.Visibility = Visibility.Visible;
        SizePill.Visibility = Visibility.Visible;
        UpdateSelectionVisual(_startPt, _startPt);
        CaptureMouse();
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateSelectionVisual(_startPt, e.GetPosition(OverlayCanvas));
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        var endPt = e.GetPosition(OverlayCanvas);
        double x = Math.Min(_startPt.X, endPt.X);
        double y = Math.Min(_startPt.Y, endPt.Y);
        double w = Math.Abs(endPt.X - _startPt.X);
        double h = Math.Abs(endPt.Y - _startPt.Y);

        if (w < 8 || h < 8)
        {
            CapturedFilePath = null;
            SafeSetDialogResult(false);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        int pxLeft = (int)Math.Round((Left + x) * dpi.DpiScaleX);
        int pxTop = (int)Math.Round((Top + y) * dpi.DpiScaleY);
        int pxW = Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX));
        int pxH = Math.Max(1, (int)Math.Round(h * dpi.DpiScaleY));

        // Do NOT call Hide() here: in WPF, calling Hide() on a ShowDialog() window exits the modal
        // loop and causes setting DialogResult afterward to throw InvalidOperationException.
        // Setting Opacity = 0 on this AllowsTransparency layered window makes it invisible to
        // CopyFromScreen while keeping the modal dialog valid.
        SelectionRect.Visibility = Visibility.Collapsed;
        SizePill.Visibility = Visibility.Collapsed;
        Opacity = 0;
        Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        Thread.Sleep(60);

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "capri_clipboard");
            Directory.CreateDirectory(dir);
            var filePath = Path.Combine(dir, $"capri_region_{Guid.NewGuid():N}.png");

            using var bmp = new Drawing.Bitmap(pxW, pxH, Imaging.PixelFormat.Format32bppArgb);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(pxLeft, pxTop, 0, 0, new Drawing.Size(pxW, pxH), Drawing.CopyPixelOperation.SourceCopy);
            }
            bmp.Save(filePath, Imaging.ImageFormat.Png);

            CapturedFilePath = filePath;
            SafeSetDialogResult(true);
        }
        catch
        {
            CapturedFilePath = null;
            SafeSetDialogResult(false);
        }
    }

    private void UpdateSelectionVisual(System.Windows.Point a, System.Windows.Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double w = Math.Abs(b.X - a.X);
        double h = Math.Abs(b.Y - a.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = w;
        SelectionRect.Height = h;

        SizePillText.Text = $"{(int)w}×{(int)h} px";
        Canvas.SetLeft(SizePill, x);
        Canvas.SetTop(SizePill, Math.Max(4, y - 24));
    }
}
