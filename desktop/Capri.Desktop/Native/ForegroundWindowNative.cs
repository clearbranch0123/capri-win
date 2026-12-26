using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Capri.Desktop.Core.QuickActions;

namespace Capri.Desktop.Native;

/// <summary>
/// Lightweight Win32 foreground window inspector for Context-Aware Quick Actions.
/// Captures the active external application (ignoring Capri's own host and Rust avatar)
/// so clicking Capri's avatar or tray remembers the user's real active window.
/// </summary>
public static class ForegroundWindowNative
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        StringBuilder lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "capri.desktop",
        "capri-avatar-win",
        "screenclippinghost",
        "snippingtool",
        "searchhost",
        "shellexperiencehost",
        "startmenuexperiencehost",
        "lockapp",
    };

    public static ForegroundContextSnapshot? TryCaptureExternalForeground()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId)
            {
                return null;
            }

            var clsSb = new StringBuilder(128);
            _ = GetClassNameW(hwnd, clsSb, clsSb.Capacity);
            if (IgnoredClasses.Contains(clsSb.ToString()))
            {
                return null;
            }

            var procName = QueryProcessExeName(pid);
            var normProc = ForegroundContextClassifier.NormalizeProcessName(procName);
            if (string.IsNullOrWhiteSpace(normProc) || IgnoredProcesses.Contains(normProc))
            {
                return null;
            }

            var titleSb = new StringBuilder(256);
            _ = GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
            bool fullscreen = IsWindowCoveringMonitor(hwnd);

            return ForegroundContextClassifier.Classify(procName, titleSb.ToString(), fullscreen);
        }
        catch
        {
            return null;
        }
    }

    private static string QueryProcessExeName(uint pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return string.Empty;
        }
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            if (QueryFullProcessImageNameW(handle, 0, sb, ref size))
            {
                return Path.GetFileName(sb.ToString());
            }
            return string.Empty;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool IsWindowCoveringMonitor(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var rc))
        {
            return false;
        }
        IntPtr mon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (mon == IntPtr.Zero)
        {
            return false;
        }
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(mon, ref mi))
        {
            return false;
        }
        return rc.Left <= mi.rcMonitor.Left + 2
            && rc.Top <= mi.rcMonitor.Top + 2
            && rc.Right >= mi.rcMonitor.Right - 2
            && rc.Bottom >= mi.rcMonitor.Bottom - 2;
    }
}
