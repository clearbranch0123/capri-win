using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Capri.Desktop.Native;

public sealed class Win32Hotkeys : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    private const uint VK_C = 0x43;
    private const uint VK_S = 0x53;
    private const uint VK_SPACE = 0x20;

    public const int HotkeyToggleCyberdeckId = 0xC001;
    public const int HotkeyQuickAskId = 0xC002;
    public const int HotkeyLookRegionId = 0xC003;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _source;
    private IntPtr _hwnd;
    private readonly List<int> _registeredIds = new();
    private bool _disposed;

    public event Action<int>? HotkeyPressed;

    public void AttachAndRegister(Window window) => SetEnabled(window, true);

    public void SetEnabled(Window window, bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (_hwnd == IntPtr.Zero)
        {
            if (!enabled)
            {
                return;
            }
            var helper = new WindowInteropHelper(window);
            _hwnd = helper.EnsureHandle();
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }

        if (enabled)
        {
            if (_registeredIds.Count == 0)
            {
                TryRegister(HotkeyToggleCyberdeckId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_C);
                TryRegister(HotkeyQuickAskId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE);
                TryRegister(HotkeyLookRegionId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_S);
            }
        }
        else
        {
            UnregisterAll();
        }
    }

    public void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }
        foreach (var id in _registeredIds)
        {
            UnregisterHotKey(_hwnd, id);
        }
        _registeredIds.Clear();
    }

    private void TryRegister(int id, uint modifiers, uint vk)
    {
        if (_hwnd != IntPtr.Zero && RegisterHotKey(_hwnd, id, modifiers, vk))
        {
            _registeredIds.Add(id);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            HotkeyPressed?.Invoke(id);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }

        if (_hwnd != IntPtr.Zero)
        {
            foreach (var id in _registeredIds)
            {
                UnregisterHotKey(_hwnd, id);
            }
            _registeredIds.Clear();
            _hwnd = IntPtr.Zero;
        }
    }
}
