using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Capri.Desktop.Native;

public static class Win32Backdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_NONE = 1;
    private const int DWMSBT_MAINWINDOW = 2; // Mica
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    public static void ApplyDarkMica(Window window, string? mode = "mica")
    {
        if (window.AllowsTransparency)
        {
            return;
        }
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int backdrop = mode?.ToLowerInvariant() switch
            {
                "acrylic" => DWMSBT_TRANSIENTWINDOW,
                "none" or "solid" => DWMSBT_NONE,
                _ => DWMSBT_MAINWINDOW,
            };

            int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            if (hr == 0 && backdrop != DWMSBT_NONE)
            {
                var helper = HwndSource.FromHwnd(hwnd);
                if (helper?.CompositionTarget is not null)
                {
                    helper.CompositionTarget.BackgroundColor = Colors.Transparent;
                }
            }
        }
        catch (Exception)
        {
            // Fallback gracefully on older Windows builds.
        }
    }
}
