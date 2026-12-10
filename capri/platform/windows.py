"""
CAPRI-WIN // Native Windows 11 Platform Layer (v0.1.0).

Pure-Python Win32 / DWM / Shell / SMTC / CoreAudio / Qt6 integration:
- Click-through topmost overlay (`WS_EX_LAYERED` / `WS_EX_TRANSPARENT` / `WS_EX_NOACTIVATE` / `HWND_TOPMOST`)
- Real window shelves (`EnumWindows` + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` + DPI normalization)
- Multi-monitor work areas (`EnumDisplayMonitors` + `GetMonitorInfoW` + `GetDpiForMonitor`)
- Windows SMTC media playback detection & transport controls (`winrt` + media-key fallback)
- Native Windows Game Mode (`SHQueryUserNotificationState` + fullscreen & game executable detection)
- Global hotkeys (`RegisterHotKey` + `QAbstractNativeEventFilter`)
- Native Qt6 / Pillow screen capture & Crimson Graphite interactive region snipping overlay
- Native Windows audio playback (`winsound` for UI WAVs, `mpv` / `winmm` MCI for interruptible TTS)
"""

from __future__ import annotations

import asyncio
import ctypes
import ctypes.wintypes as wt
import logging
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Callable, Optional

logger = logging.getLogger(__name__)

IS_WINDOWS = sys.platform == "win32"

# ---------------------------------------------------------------------------
# Win32 Constants
# ---------------------------------------------------------------------------

GWL_EXSTYLE = -20
WS_EX_TRANSPARENT = 0x00000020
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_APPWINDOW = 0x00040000
WS_EX_LAYERED = 0x00080000
WS_EX_NOACTIVATE = 0x08000000

HWND_TOPMOST = -1
HWND_NOTOPMOST = -2
HWND_BOTTOM = 1
SWP_NOSIZE = 0x0001
SWP_NOMOVE = 0x0002
SWP_NOZORDER = 0x0004
SWP_NOACTIVATE = 0x0010
SWP_FRAMECHANGED = 0x0020

VALID_AVATAR_LAYERS: tuple[str, ...] = ("topmost", "normal", "desktop")

SW_HIDE = 0
SW_SHOWNORMAL = 1
SW_SHOWMINIMIZED = 2
SW_SHOWMAXIMIZED = 3
SW_RESTORE = 9

GW_HWNDPREV = 3
GW_OWNER = 4
LWA_ALPHA = 0x00000002

DWMWA_EXTENDED_FRAME_BOUNDS = 9
DWMWA_CLOAKED = 14

MONITOR_DEFAULTTOPRIMARY = 1
MONITORINFOF_PRIMARY = 1
MDT_EFFECTIVE_DPI = 0

PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
STILL_ACTIVE = 259

WM_CLOSE = 0x0010
WM_HOTKEY = 0x0312

MOD_ALT = 0x0001
MOD_CONTROL = 0x0002
MOD_SHIFT = 0x0004
MOD_WIN = 0x0008
MOD_NOREPEAT = 0x4000

VK_VOLUME_MUTE = 0xAD
VK_VOLUME_DOWN = 0xAE
VK_VOLUME_UP = 0xAF
VK_MEDIA_NEXT_TRACK = 0xB0
VK_MEDIA_PREV_TRACK = 0xB1
VK_MEDIA_STOP = 0xB2
VK_MEDIA_PLAY_PAUSE = 0xB3
KEYEVENTF_KEYUP = 0x0002

# SHQueryUserNotificationState values
QUNS_NOT_PRESENT = 1
QUNS_BUSY = 2
QUNS_RUNNING_D3D_FULL_SCREEN = 3
QUNS_PRESENTATION_MODE = 4
QUNS_ACCEPTS_NOTIFICATIONS = 5
QUNS_QUIET_TIME = 6
QUNS_APP = 7

# Windows shell / system window classes and executables excluded from shelves & fullscreen game mode
_SHELL_WINDOW_CLASSES = frozenset({
    "progman",
    "workerw",
    "shell_traywnd",
    "shell_secondarytraywnd",
    "windows.ui.core.corewindow",
    "foregroundstaging",
    "multitaskingviewframe",
    "notifyiconoverflowwindow",
    "xaml_windowedpopupclass",
    "xamlwindow",
    "tooltips_class32",
    "applicationframeinputwindow",
    "edgeuiinputtopwndclass",
    "dummydwmwindow",
    "shell_inputswitchdismissoverlay",
    "windows.ui.composition.desktopwindowcontentbridge",
    "qt6qwindowtoolsavebits",
})

_CAPRI_OWN_TITLES = frozenset({
    "capri-avatar",
    "capri quick ask",
    "capri quick control",
    "capri relic dashboard",
    "capri // relic construct",
})

_CAPRI_OWN_APPS = frozenset({
    "capri-avatar",
    "capri-cyberdeck",
    "capri-dashboard",
    "capri-win",
})

_PREFERRED_MUSIC_PLAYERS = frozenset({
    "spotify",
    "musicbee",
    "foobar2000",
    "aimp",
    "cider",
    "tidal",
    "applemusic",
    "itunes",
    "vlc",
    "mpv",
    "yandexmusic",
    "youtube-music",
    "pear-desktop",
    "groove",
    "microsoft.zunemusic",
})

_KNOWN_GAME_EXES = frozenset({
    "cyberpunk2077",
    "witcher3",
    "eldenring",
    "cs2",
    "csgo",
    "dota2",
    "valorant-win64-shipping",
    "valorant",
    "league of legends",
    "overwatch",
    "r5apex",
    "fortniteclient-win64-shipping",
    "gta5",
    "rdr2",
    "bg3",
    "bg3_dx11",
    "helldivers2",
    "destiny2",
    "genshinimpact",
    "starrail",
    "zenlesszonezero",
    "wuthering waves",
    "minecraft",
    "javaw",
    "osu!",
    "factorio",
    "terraria",
    "stardew valley",
    "balatro",
    "celeste",
    "hollow_knight",
    "retroarch",
    "rpcs3",
    "pcsx2-qt",
    "dolphin",
    "ryujinx",
    "yuzu",
    "cemu",
    "ppssppwindows64",
    "stalker2-win64-shipping",
    "pathofexile",
    "pathofexilesteam",
    "warframe.x64",
    "escapeFromTarkov",
    "escapefromtarkov",
    "pubg",
    "tslgame",
    "cod",
    "bf2042",
    "doom eternal",
    "doometernalx64vk",
    "hades",
    "hades2",
    "deadlock",
    "project8",
})

_GAME_EXE_SUFFIXES = (
    "-win64-shipping",
    "-win64-test",
    "_dx11",
    "_dx12",
    "_vulkan",
)


# ---------------------------------------------------------------------------
# Shared Dataclasses
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class MonitorWorkArea:
    """Normalized logical-pixel monitor geometry with taskbar reserved insets."""

    name: str
    x: float
    y: float
    width: float
    height: float
    scale: float = 1.0
    reserved_left: float = 0.0
    reserved_top: float = 0.0
    reserved_right: float = 0.0
    reserved_bottom: float = 0.0
    is_focused: bool = False

    @property
    def work_left(self) -> float:
        return self.x + self.reserved_left

    @property
    def work_top(self) -> float:
        return self.y + self.reserved_top

    @property
    def work_right(self) -> float:
        return max(self.work_left + 1.0, self.x + self.width - self.reserved_right)

    @property
    def work_bottom(self) -> float:
        return max(self.work_top + 1.0, self.y + self.height - self.reserved_bottom)

    @property
    def work_width(self) -> float:
        return self.work_right - self.work_left

    @property
    def work_height(self) -> float:
        return self.work_bottom - self.work_top

    def contains(self, px: float, py: float) -> bool:
        return (self.x <= px < self.x + self.width) and (self.y <= py < self.y + self.height)


@dataclass(frozen=True)
class MediaPlaybackState:
    """Normalized snapshot of active desktop media playback (Windows SMTC)."""

    is_playing: bool = False
    status: str = "Stopped"
    player: str = ""
    artist: str = ""
    title: str = ""

    @property
    def track_label(self) -> str:
        a = self.artist.strip()
        t = self.title.strip()
        if a and t:
            return f"{a} — {t}"
        return t or a


@dataclass(frozen=True)
class GameModeState:
    """Normalized snapshot of fullscreen / Game Mode Power Saver state."""

    active: bool = False
    reason: str = ""
    app_id: str = ""
    title: str = ""
    is_fullscreen: bool = False


def find_adjacent_monitor(
    current: MonitorWorkArea,
    side: int,
    y_ref: float,
    monitors: list[MonitorWorkArea],
    edge_tolerance: float = 64.0,
) -> Optional[MonitorWorkArea]:
    """Find the adjacent monitor touching `current` on `side` (-1=left, +1=right) at global `y_ref`."""
    if side not in (-1, 1) or not monitors:
        return None
    target_edge = current.x if side < 0 else (current.x + current.width)
    best: Optional[tuple[float, MonitorWorkArea]] = None
    for m in monitors:
        if m.name == current.name:
            continue
        m_edge = (m.x + m.width) if side < 0 else m.x
        edge_gap = abs(m_edge - target_edge)
        if edge_gap > edge_tolerance:
            continue
        if not (m.y <= y_ref <= (m.y + m.height)):
            continue
        if best is None or edge_gap < best[0]:
            best = (edge_gap, m)
    return best[1] if best is not None else None


def map_y_between_monitors(
    local_y: float,
    src: MonitorWorkArea,
    dst: MonitorWorkArea,
    avatar_h: float = 420.0,
) -> float:
    """Convert stage-local Y on `src` into clamped stage-local Y on `dst`."""
    global_y = src.work_top + float(local_y)
    dst_local = global_y - dst.work_top
    max_y = max(0.0, float(dst.work_height) - float(avatar_h))
    return max(0.0, min(max_y, dst_local))


# ---------------------------------------------------------------------------
# Win32 ctypes helpers
# ---------------------------------------------------------------------------

if IS_WINDOWS:
    _user32 = ctypes.windll.user32
    _kernel32 = ctypes.windll.kernel32
    _dwmapi = ctypes.windll.dwmapi
    _shell32 = ctypes.windll.shell32
    _winmm = ctypes.windll.winmm
    try:
        _shcore = ctypes.windll.shcore
    except Exception:
        _shcore = None

    # 64-bit safe GetWindowLongPtrW / SetWindowLongPtrW
    if ctypes.sizeof(ctypes.c_void_p) == 8:
        _GetWindowLongPtr = _user32.GetWindowLongPtrW
        _SetWindowLongPtr = _user32.SetWindowLongPtrW
        _GetWindowLongPtr.restype = ctypes.c_longlong
        _GetWindowLongPtr.argtypes = [wt.HWND, ctypes.c_int]
        _SetWindowLongPtr.restype = ctypes.c_longlong
        _SetWindowLongPtr.argtypes = [wt.HWND, ctypes.c_int, ctypes.c_longlong]
    else:
        _GetWindowLongPtr = _user32.GetWindowLongW
        _SetWindowLongPtr = _user32.SetWindowLongW
        _GetWindowLongPtr.restype = ctypes.c_long
        _GetWindowLongPtr.argtypes = [wt.HWND, ctypes.c_int]
        _SetWindowLongPtr.restype = ctypes.c_long
        _SetWindowLongPtr.argtypes = [wt.HWND, ctypes.c_int, ctypes.c_long]

    _SetWindowPos = _user32.SetWindowPos
    _SetWindowPos.argtypes = [
        wt.HWND,
        wt.HWND,
        ctypes.c_int,
        ctypes.c_int,
        ctypes.c_int,
        ctypes.c_int,
        wt.UINT,
    ]
    _SetWindowPos.restype = wt.BOOL

    # Explicit 64-bit-safe prototypes for ALL Win32 DLL functions used in this module
    # (prevents 64-bit HWND/HMONITOR/HANDLE/HDESK truncation to default 32-bit c_int)
    _WNDENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    _MONITORENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, wt.HMONITOR, wt.HDC, ctypes.POINTER(wt.RECT), wt.LPARAM)

    _user32.GetForegroundWindow.argtypes = []
    _user32.GetForegroundWindow.restype = wt.HWND

    _user32.MonitorFromWindow.argtypes = [wt.HWND, wt.DWORD]
    _user32.MonitorFromWindow.restype = wt.HMONITOR

    _user32.GetWindow.argtypes = [wt.HWND, wt.UINT]
    _user32.GetWindow.restype = wt.HWND

    _user32.IsWindow.argtypes = [wt.HWND]
    _user32.IsWindow.restype = wt.BOOL

    _user32.IsWindowVisible.argtypes = [wt.HWND]
    _user32.IsWindowVisible.restype = wt.BOOL

    _user32.IsIconic.argtypes = [wt.HWND]
    _user32.IsIconic.restype = wt.BOOL

    _user32.GetWindowTextLengthW.argtypes = [wt.HWND]
    _user32.GetWindowTextLengthW.restype = ctypes.c_int

    _user32.GetWindowTextW.argtypes = [wt.HWND, wt.LPWSTR, ctypes.c_int]
    _user32.GetWindowTextW.restype = ctypes.c_int

    _user32.GetClassNameW.argtypes = [wt.HWND, wt.LPWSTR, ctypes.c_int]
    _user32.GetClassNameW.restype = ctypes.c_int

    _user32.GetWindowThreadProcessId.argtypes = [wt.HWND, wt.LPDWORD]
    _user32.GetWindowThreadProcessId.restype = wt.DWORD

    _user32.GetWindowRect.argtypes = [wt.HWND, ctypes.POINTER(wt.RECT)]
    _user32.GetWindowRect.restype = wt.BOOL

    _user32.GetLayeredWindowAttributes.argtypes = [
        wt.HWND,
        wt.LPDWORD,
        ctypes.POINTER(ctypes.c_ubyte),
        wt.LPDWORD,
    ]
    _user32.GetLayeredWindowAttributes.restype = wt.BOOL

    _user32.GetMonitorInfoW.argtypes = [wt.HMONITOR, wt.LPVOID]
    _user32.GetMonitorInfoW.restype = wt.BOOL

    _user32.EnumDisplayMonitors.argtypes = [wt.HDC, ctypes.POINTER(wt.RECT), _MONITORENUMPROC, wt.LPARAM]
    _user32.EnumDisplayMonitors.restype = wt.BOOL

    _user32.EnumWindows.argtypes = [_WNDENUMPROC, wt.LPARAM]
    _user32.EnumWindows.restype = wt.BOOL

    _user32.ShowWindow.argtypes = [wt.HWND, ctypes.c_int]
    _user32.ShowWindow.restype = wt.BOOL

    _user32.SetForegroundWindow.argtypes = [wt.HWND]
    _user32.SetForegroundWindow.restype = wt.BOOL

    _user32.PostMessageW.argtypes = [wt.HWND, wt.UINT, wt.WPARAM, wt.LPARAM]
    _user32.PostMessageW.restype = wt.BOOL

    _user32.keybd_event.argtypes = [wt.BYTE, wt.BYTE, wt.DWORD, ctypes.c_size_t]
    _user32.keybd_event.restype = None

    _user32.OpenInputDesktop.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
    _user32.OpenInputDesktop.restype = wt.HANDLE

    _user32.CloseDesktop.argtypes = [wt.HANDLE]
    _user32.CloseDesktop.restype = wt.BOOL

    _user32.RegisterHotKey.argtypes = [wt.HWND, ctypes.c_int, wt.UINT, wt.UINT]
    _user32.RegisterHotKey.restype = wt.BOOL

    _user32.UnregisterHotKey.argtypes = [wt.HWND, ctypes.c_int]
    _user32.UnregisterHotKey.restype = wt.BOOL

    if hasattr(_user32, "GetDpiForWindow"):
        _user32.GetDpiForWindow.argtypes = [wt.HWND]
        _user32.GetDpiForWindow.restype = wt.UINT

    _kernel32.OpenProcess.argtypes = [wt.DWORD, wt.BOOL, wt.DWORD]
    _kernel32.OpenProcess.restype = wt.HANDLE

    _kernel32.CloseHandle.argtypes = [wt.HANDLE]
    _kernel32.CloseHandle.restype = wt.BOOL

    _kernel32.GetExitCodeProcess.argtypes = [wt.HANDLE, wt.LPDWORD]
    _kernel32.GetExitCodeProcess.restype = wt.BOOL

    _kernel32.QueryFullProcessImageNameW.argtypes = [wt.HANDLE, wt.DWORD, wt.LPWSTR, wt.LPDWORD]
    _kernel32.QueryFullProcessImageNameW.restype = wt.BOOL

    _kernel32.GetTickCount64.argtypes = []
    _kernel32.GetTickCount64.restype = ctypes.c_uint64

    _kernel32.GlobalMemoryStatusEx.argtypes = [wt.LPVOID]
    _kernel32.GlobalMemoryStatusEx.restype = wt.BOOL

    _kernel32.GetSystemTimes.argtypes = [
        ctypes.POINTER(wt.FILETIME),
        ctypes.POINTER(wt.FILETIME),
        ctypes.POINTER(wt.FILETIME),
    ]
    _kernel32.GetSystemTimes.restype = wt.BOOL

    _dwmapi.DwmGetWindowAttribute.argtypes = [wt.HWND, wt.DWORD, wt.LPVOID, wt.DWORD]
    _dwmapi.DwmGetWindowAttribute.restype = ctypes.HRESULT

    _shell32.SHQueryUserNotificationState.argtypes = [ctypes.POINTER(ctypes.c_int)]
    _shell32.SHQueryUserNotificationState.restype = ctypes.HRESULT

    if hasattr(_shell32, "SetCurrentProcessExplicitAppUserModelID"):
        _shell32.SetCurrentProcessExplicitAppUserModelID.argtypes = [wt.LPCWSTR]
        _shell32.SetCurrentProcessExplicitAppUserModelID.restype = ctypes.HRESULT

    if _shcore is not None and hasattr(_shcore, "GetDpiForMonitor"):
        _shcore.GetDpiForMonitor.argtypes = [
            wt.HMONITOR,
            wt.UINT,
            ctypes.POINTER(wt.UINT),
            ctypes.POINTER(wt.UINT),
        ]
        _shcore.GetDpiForMonitor.restype = ctypes.HRESULT

    class _MONITORINFOEXW(ctypes.Structure):
        _fields_ = [
            ("cbSize", wt.DWORD),
            ("rcMonitor", wt.RECT),
            ("rcWork", wt.RECT),
            ("dwFlags", wt.DWORD),
            ("szDevice", wt.WCHAR * 32),
        ]

    class _MEMORYSTATUSEX(ctypes.Structure):
        _fields_ = [
            ("dwLength", wt.DWORD),
            ("dwMemoryLoad", wt.DWORD),
            ("ullTotalPhys", ctypes.c_uint64),
            ("ullAvailPhys", ctypes.c_uint64),
            ("ullTotalPageFile", ctypes.c_uint64),
            ("ullAvailPageFile", ctypes.c_uint64),
            ("ullTotalVirtual", ctypes.c_uint64),
            ("ullAvailVirtual", ctypes.c_uint64),
            ("ullAvailExtendedVirtual", ctypes.c_uint64),
        ]

    class _MSG(ctypes.Structure):
        _fields_ = [
            ("hwnd", wt.HWND),
            ("message", wt.UINT),
            ("wParam", wt.WPARAM),
            ("lParam", wt.LPARAM),
            ("time", wt.DWORD),
            ("pt", wt.POINT),
        ]
else:
    _user32 = _kernel32 = _dwmapi = _shell32 = _winmm = _shcore = None


def _monitor_dpi_scale(hmonitor: Any) -> float:
    if not IS_WINDOWS or _shcore is None or not hmonitor:
        return 1.0
    try:
        dpi_x = wt.UINT(96)
        dpi_y = wt.UINT(96)
        hr = _shcore.GetDpiForMonitor(
            ctypes.c_void_p(int(hmonitor)),
            MDT_EFFECTIVE_DPI,
            ctypes.byref(dpi_x),
            ctypes.byref(dpi_y),
        )
        if hr == 0 and dpi_x.value > 0:
            return max(0.5, float(dpi_x.value) / 96.0)
    except Exception:
        pass
    return 1.0


def _get_window_dpi_scale(hwnd: int) -> float:
    if not IS_WINDOWS or not hwnd:
        return 1.0
    try:
        if hasattr(_user32, "GetDpiForWindow"):
            dpi = int(_user32.GetDpiForWindow(wt.HWND(hwnd)))
            if dpi > 0:
                return max(0.5, dpi / 96.0)
    except Exception:
        pass
    try:
        hmon = _user32.MonitorFromWindow(wt.HWND(hwnd), MONITOR_DEFAULTTOPRIMARY)
        return _monitor_dpi_scale(hmon)
    except Exception:
        return 1.0


def _get_window_text(hwnd: int) -> str:
    if not IS_WINDOWS or not hwnd:
        return ""
    try:
        length = int(_user32.GetWindowTextLengthW(wt.HWND(hwnd)))
        if length <= 0:
            return ""
        buf = ctypes.create_unicode_buffer(length + 2)
        _user32.GetWindowTextW(wt.HWND(hwnd), buf, length + 1)
        return buf.value.strip()
    except Exception:
        return ""


def _get_window_class(hwnd: int) -> str:
    if not IS_WINDOWS or not hwnd:
        return ""
    try:
        buf = ctypes.create_unicode_buffer(256)
        _user32.GetClassNameW(wt.HWND(hwnd), buf, 255)
        return buf.value.strip()
    except Exception:
        return ""


def _get_window_pid(hwnd: int) -> int:
    if not IS_WINDOWS or not hwnd:
        return 0
    try:
        pid = wt.DWORD(0)
        _user32.GetWindowThreadProcessId(wt.HWND(hwnd), ctypes.byref(pid))
        return int(pid.value)
    except Exception:
        return 0


def _get_process_exe_path(pid: int) -> str:
    if not IS_WINDOWS or pid <= 0:
        return ""
    handle = None
    try:
        handle = _kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, wt.DWORD(pid))
        if not handle:
            return ""
        size = wt.DWORD(512)
        buf = ctypes.create_unicode_buffer(size.value)
        if _kernel32.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(size)):
            return str(buf.value or "")
    except Exception:
        pass
    finally:
        if handle:
            try:
                _kernel32.CloseHandle(handle)
            except Exception:
                pass
    return ""


def _get_process_exe_stem(pid: int) -> str:
    p = _get_process_exe_path(pid)
    return Path(p).stem.lower() if p else ""


def _is_window_cloaked(hwnd: int) -> bool:
    if not IS_WINDOWS or not hwnd:
        return False
    try:
        cloaked = wt.DWORD(0)
        hr = _dwmapi.DwmGetWindowAttribute(
            wt.HWND(hwnd),
            wt.DWORD(DWMWA_CLOAKED),
            ctypes.byref(cloaked),
            ctypes.sizeof(cloaked),
        )
        return hr == 0 and cloaked.value != 0
    except Exception:
        return False


def _is_window_invisible_overlay(hwnd: int, ex_style: int) -> bool:
    """Return True if HWND is a click-through, non-activating, owned popup, or 0-alpha layered overlay."""
    if not IS_WINDOWS or not hwnd:
        return True
    if ex_style & WS_EX_TRANSPARENT:
        return True
    if (ex_style & WS_EX_NOACTIVATE) and not (ex_style & WS_EX_APPWINDOW):
        return True
    if (ex_style & WS_EX_TOOLWINDOW) and not (ex_style & WS_EX_APPWINDOW):
        return True
    try:
        owner = int(_user32.GetWindow(wt.HWND(hwnd), GW_OWNER) or 0)
        if owner != 0 and not (ex_style & WS_EX_APPWINDOW):
            return True
    except Exception:
        pass
    if ex_style & WS_EX_LAYERED:
        try:
            cr_key = wt.DWORD(0)
            b_alpha = ctypes.c_ubyte(255)
            dw_flags = wt.DWORD(0)
            ok = _user32.GetLayeredWindowAttributes(
                wt.HWND(hwnd),
                ctypes.byref(cr_key),
                ctypes.byref(b_alpha),
                ctypes.byref(dw_flags),
            )
            if ok and (dw_flags.value & LWA_ALPHA) and b_alpha.value < 25:
                return True
        except Exception:
            pass
    return False


def _get_window_physical_rect(hwnd: int) -> Optional[tuple[int, int, int, int]]:
    """Return `(left, top, right, bottom)` in physical pixels via DWMWA_EXTENDED_FRAME_BOUNDS."""
    if not IS_WINDOWS or not hwnd:
        return None
    rect = wt.RECT()
    try:
        hr = _dwmapi.DwmGetWindowAttribute(
            wt.HWND(hwnd),
            wt.DWORD(DWMWA_EXTENDED_FRAME_BOUNDS),
            ctypes.byref(rect),
            ctypes.sizeof(rect),
        )
        if hr == 0 and (rect.right > rect.left) and (rect.bottom > rect.top):
            return int(rect.left), int(rect.top), int(rect.right), int(rect.bottom)
    except Exception:
        pass
    try:
        if _user32.GetWindowRect(wt.HWND(hwnd), ctypes.byref(rect)):
            if (rect.right > rect.left) and (rect.bottom > rect.top):
                return int(rect.left), int(rect.top), int(rect.right), int(rect.bottom)
    except Exception:
        pass
    return None


# ---------------------------------------------------------------------------
# Click-Through Overlay Styles & Process Liveness
# ---------------------------------------------------------------------------

def set_windows_app_user_model_id(app_id: str) -> bool:
    """Register an explicit AppUserModelID so Windows 11 taskbar uses Capri's icon instead of pythonw.exe."""
    if not IS_WINDOWS or _shell32 is None or not app_id:
        return False
    try:
        fn = getattr(_shell32, "SetCurrentProcessExplicitAppUserModelID", None)
        if fn is None:
            return False
        return int(fn(ctypes.c_wchar_p(str(app_id)))) == 0
    except Exception:
        return False


def normalize_avatar_layer(layer: Optional[str]) -> str:
    norm = str(layer or "topmost").strip().lower()
    return norm if norm in VALID_AVATAR_LAYERS else "topmost"


def set_avatar_window_layer(hwnd: int, layer: str = "topmost") -> bool:
    """
    Set native Windows 11 Z-order layer for the avatar overlay without stealing focus:
    - `'topmost'`: always above all normal windows (`HWND_TOPMOST`)
    - `'normal'`: standard window layer (`HWND_NOTOPMOST` — regular windows can cover Capri)
    - `'desktop'`: pinned to the bottom of the Z-order (`HWND_BOTTOM` — stays on desktop under windows)
    """
    if not IS_WINDOWS or not hwnd:
        return False
    norm = normalize_avatar_layer(layer)
    flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED
    try:
        h = wt.HWND(int(hwnd))
        if norm == "topmost":
            return bool(_SetWindowPos(h, wt.HWND(HWND_TOPMOST), 0, 0, 0, 0, flags))
        if norm == "desktop":
            _SetWindowPos(h, wt.HWND(HWND_NOTOPMOST), 0, 0, 0, 0, flags)
            return bool(_SetWindowPos(h, wt.HWND(HWND_BOTTOM), 0, 0, 0, 0, flags))
        return bool(_SetWindowPos(h, wt.HWND(HWND_NOTOPMOST), 0, 0, 0, 0, flags))
    except Exception:
        return False


def apply_overlay_window_styles(
    hwnd: int,
    *,
    click_through: bool = False,
    no_activate: bool = True,
    topmost: bool = True,
    layer: Optional[str] = None,
    tool_window: bool = True,
) -> bool:
    """Apply native Windows 11 overlay styles (`WS_EX_LAYERED`, optional `WS_EX_TRANSPARENT`, Z-order layer)."""
    if not IS_WINDOWS or not hwnd:
        return False
    try:
        h = wt.HWND(int(hwnd))
        ex = int(_GetWindowLongPtr(h, GWL_EXSTYLE))
        ex |= WS_EX_LAYERED
        if tool_window:
            ex |= WS_EX_TOOLWINDOW
        if no_activate:
            ex |= WS_EX_NOACTIVATE
        if click_through:
            ex |= WS_EX_TRANSPARENT
        else:
            ex &= ~WS_EX_TRANSPARENT
        _SetWindowLongPtr(h, GWL_EXSTYLE, ex)
        resolved_layer = normalize_avatar_layer(layer) if layer is not None else ("topmost" if topmost else "normal")
        return set_avatar_window_layer(hwnd, resolved_layer)
    except Exception as exc:
        logger.debug("apply_overlay_window_styles failed: %s", exc)
        return False


def set_click_through(hwnd: int, enabled: bool) -> bool:
    """Toggle `WS_EX_TRANSPARENT` click-through on an overlay window without altering its Z-order layer."""
    if not IS_WINDOWS or not hwnd:
        return False
    try:
        h = wt.HWND(int(hwnd))
        ex = int(_GetWindowLongPtr(h, GWL_EXSTYLE))
        ex |= WS_EX_LAYERED
        if enabled:
            ex |= WS_EX_TRANSPARENT
        else:
            ex &= ~WS_EX_TRANSPARENT
        _SetWindowLongPtr(h, GWL_EXSTYLE, ex)
        _SetWindowPos(
            h,
            wt.HWND(0),
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED,
        )
        return True
    except Exception:
        return False


def set_topmost(hwnd: int, topmost: bool = True) -> bool:
    """Pin or unpin a window as `HWND_TOPMOST` without stealing focus."""
    if not IS_WINDOWS or not hwnd:
        return False
    try:
        z_order = HWND_TOPMOST if topmost else HWND_NOTOPMOST
        return bool(
            _SetWindowPos(
                wt.HWND(int(hwnd)),
                wt.HWND(z_order),
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED,
            )
        )
    except Exception:
        return False


def is_process_alive(pid: int) -> bool:
    """Reliable Windows check for whether a PID is still running."""
    if pid <= 0:
        return False
    if not IS_WINDOWS:
        try:
            os.kill(pid, 0)
            return True
        except OSError:
            return False
    handle = None
    try:
        handle = _kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, wt.DWORD(pid))
        if not handle:
            return False
        code = wt.DWORD(0)
        if _kernel32.GetExitCodeProcess(handle, ctypes.byref(code)):
            return int(code.value) == STILL_ACTIVE
        return False
    except Exception:
        return False
    finally:
        if handle:
            try:
                _kernel32.CloseHandle(handle)
            except Exception:
                pass


def is_screen_locked() -> bool:
    """Return True if the Windows 11 lock screen / secure desktop is currently active."""
    if not IS_WINDOWS:
        return False
    try:
        hdesk = _user32.OpenInputDesktop(0, False, 0x0100)  # DESKTOP_SWITCHDESKTOP
        if not hdesk:
            return True
        _user32.CloseDesktop(hdesk)
    except Exception:
        pass
    try:
        fg = int(_user32.GetForegroundWindow() or 0)
        if fg:
            exe = _get_process_exe_stem(_get_window_pid(fg))
            if exe in ("lockapp", "logonui"):
                return True
    except Exception:
        pass
    return False


# ---------------------------------------------------------------------------
# Monitors & Window Shelves (WinDesktopBackend)
# ---------------------------------------------------------------------------

def _enumerate_monitors_physical() -> list[dict[str, Any]]:
    """Enumerate display monitors in physical pixels with DPI scale and primary flag."""
    if not IS_WINDOWS:
        return []
    results: list[dict[str, Any]] = []
    fg_hwnd = int(_user32.GetForegroundWindow() or 0)
    fg_mon = int(_user32.MonitorFromWindow(wt.HWND(fg_hwnd), MONITOR_DEFAULTTOPRIMARY) or 0) if fg_hwnd else 0

    def _cb(hmon, _hdc, _lprect, _lparam):
        info = _MONITORINFOEXW()
        info.cbSize = ctypes.sizeof(_MONITORINFOEXW)
        if _user32.GetMonitorInfoW(hmon, ctypes.byref(info)):
            scale = _monitor_dpi_scale(hmon)
            rm = info.rcMonitor
            rw = info.rcWork
            is_primary = bool(info.dwFlags & MONITORINFOF_PRIMARY)
            is_focused = (int(hmon) == fg_mon) if fg_mon else is_primary
            results.append({
                "hmonitor": int(hmon),
                "name": str(info.szDevice or f"DISPLAY{len(results) + 1}"),
                "scale": scale,
                "phys_mon": (int(rm.left), int(rm.top), int(rm.right), int(rm.bottom)),
                "phys_work": (int(rw.left), int(rw.top), int(rw.right), int(rw.bottom)),
                "is_primary": is_primary,
                "is_focused": is_focused,
            })
        return True

    try:
        _user32.EnumDisplayMonitors(None, None, _MONITORENUMPROC(_cb), 0)
    except Exception as exc:
        logger.debug("EnumDisplayMonitors failed: %s", exc)
    return results


def _phys_monitor_to_work_area(item: dict[str, Any]) -> MonitorWorkArea:
    scale = float(item.get("scale", 1.0) or 1.0)
    ml, mt, mr, mb = item["phys_mon"]
    wl, wt_, wr, wb = item["phys_work"]
    return MonitorWorkArea(
        name=str(item.get("name") or "DISPLAY1"),
        x=ml / scale,
        y=mt / scale,
        width=max(1.0, (mr - ml) / scale),
        height=max(1.0, (mb - mt) / scale),
        scale=scale,
        reserved_left=max(0.0, (wl - ml) / scale),
        reserved_top=max(0.0, (wt_ - mt) / scale),
        reserved_right=max(0.0, (mr - wr) / scale),
        reserved_bottom=max(0.0, (mb - wb) / scale),
        is_focused=bool(item.get("is_focused", False)),
    )


def _rect_covers_monitor(
    rect: tuple[int, int, int, int],
    monitors_phys: list[dict[str, Any]],
    tolerance: int = 8,
) -> bool:
    l, t, r, b = rect
    for m in monitors_phys:
        ml, mt, mr, mb = m["phys_mon"]
        if (
            l <= ml + tolerance
            and t <= mt + tolerance
            and r >= mr - tolerance
            and b >= mb - tolerance
        ):
            return True
    return False


class WinDesktopBackend:
    """Native Windows 11 desktop / window manager backend."""

    kind: str = "windows"

    @property
    def is_available(self) -> bool:
        return IS_WINDOWS

    def get_monitors(self) -> list[MonitorWorkArea]:
        raw = _enumerate_monitors_physical()
        if not raw:
            return [MonitorWorkArea(name="DISPLAY1", x=0.0, y=0.0, width=1920.0, height=1080.0, is_focused=True)]
        return [_phys_monitor_to_work_area(item) for item in raw]

    def get_screen_size(self) -> tuple[int, int]:
        mons = self.get_monitors()
        focused = next((m for m in mons if m.is_focused), mons[0])
        return int(round(focused.width)), int(round(focused.height))

    def get_monitor_for_point(self, px: float, py: float) -> MonitorWorkArea:
        mons = self.get_monitors()
        for m in mons:
            if m.contains(px, py):
                return m
        return next((m for m in mons if m.is_focused), mons[0])

    def get_workspaces(self) -> list[dict[str, Any]]:
        return [{"id": 1, "idx": 1, "is_active": True, "is_focused": True}]

    def get_windows(self, *, exclude_pid: Optional[int] = None) -> list[dict[str, Any]]:
        if not IS_WINDOWS:
            return []
        monitors_phys = _enumerate_monitors_physical()
        fg_hwnd = int(_user32.GetForegroundWindow() or 0)
        windows: list[dict[str, Any]] = []
        z_index = 0

        def _enum_cb(hwnd, _lparam):
            nonlocal z_index
            h = int(hwnd)
            if not _user32.IsWindowVisible(wt.HWND(h)):
                return True
            if _user32.IsIconic(wt.HWND(h)):
                return True
            if _is_window_cloaked(h):
                return True

            ex_style = int(_GetWindowLongPtr(wt.HWND(h), GWL_EXSTYLE))
            if _is_window_invisible_overlay(h, ex_style):
                return True

            cls_name = _get_window_class(h).lower()
            if cls_name in _SHELL_WINDOW_CLASSES:
                return True

            title = _get_window_text(h)
            if not title:
                return True
            if title.lower() in _CAPRI_OWN_TITLES:
                return True

            pid = _get_window_pid(h)
            if exclude_pid is not None and pid == exclude_pid:
                return True

            phys_rect = _get_window_physical_rect(h)
            if phys_rect is None:
                return True
            l, t, r, b = phys_rect
            if (r - l) < 80 or (b - t) < 40:
                return True

            app_id = _get_process_exe_stem(pid) or cls_name or "window"
            scale = _get_window_dpi_scale(h)
            lx = l / scale
            ly = t / scale
            lw = (r - l) / scale
            lh = (b - t) / scale

            is_fs = _rect_covers_monitor(phys_rect, monitors_phys)
            if app_id == "explorer" and cls_name in ("progman", "workerw", "shell_traywnd"):
                return True

            windows.append({
                "id": h,
                "hwnd": h,
                "pid": pid,
                "app_id": app_id,
                "title": title,
                "class_name": cls_name,
                "workspace_id": 1,
                "is_focused": (h == fg_hwnd),
                "is_floating": True,
                "is_fullscreen": is_fs,
                "z_order": z_index,
                "layout": {
                    "tile_pos_in_workspace_view": [lx, ly],
                    "tile_size": [lw, lh],
                    "window_size": [lw, lh],
                },
            })
            z_index += 1
            return True

        try:
            _user32.EnumWindows(_WNDENUMPROC(_enum_cb), 0)
        except Exception as exc:
            logger.debug("EnumWindows failed: %s", exc)
        return windows

    def get_window_rect_logical(self, win_id: Any) -> Optional[tuple[float, float, float, float]]:
        """
        Ultra-fast (~20us) single-HWND geometry query for 60 Hz perched window tracking.
        Returns `(x, y, width, height)` in logical pixels, or `None` if closed/minimized/hidden/cloaked.
        """
        if not IS_WINDOWS or win_id is None:
            return None
        try:
            hwnd = int(win_id)
        except (TypeError, ValueError):
            return None
        if hwnd <= 0:
            return None
        try:
            h = wt.HWND(hwnd)
            if not _user32.IsWindow(h):
                return None
            if not _user32.IsWindowVisible(h):
                return None
            if _user32.IsIconic(h):
                return None
            if _is_window_cloaked(hwnd):
                return None
            phys_rect = _get_window_physical_rect(hwnd)
            if phys_rect is None:
                return None
            l, t, r, b = phys_rect
            if (r - l) < 80 or (b - t) < 40:
                return None
            scale = _get_window_dpi_scale(hwnd)
            return (l / scale, t / scale, (r - l) / scale, (b - t) / scale)
        except Exception:
            return None

    def is_point_occluded_above(
        self,
        win_id: Any,
        px: float,
        py: float,
        *,
        exclude_pid: Optional[int] = None,
    ) -> bool:
        """
        Walk Win32 Z-order strictly ABOVE `win_id` (`GW_HWNDPREV`) and return True if any real,
        visible non-overlay window covers logical point `(px, py)`.
        """
        if not IS_WINDOWS or win_id is None:
            return False
        try:
            hwnd = int(win_id)
        except (TypeError, ValueError):
            return False
        if hwnd <= 0:
            return False
        try:
            cur = int(_user32.GetWindow(wt.HWND(hwnd), GW_HWNDPREV) or 0)
            steps = 0
            while cur and steps < 64:
                steps += 1
                if _user32.IsWindowVisible(wt.HWND(cur)) and not _user32.IsIconic(wt.HWND(cur)) and not _is_window_cloaked(cur):
                    ex_style = int(_GetWindowLongPtr(wt.HWND(cur), GWL_EXSTYLE))
                    if not _is_window_invisible_overlay(cur, ex_style):
                        cls_name = _get_window_class(cur).lower()
                        if cls_name not in _SHELL_WINDOW_CLASSES:
                            pid = _get_window_pid(cur)
                            if exclude_pid is None or pid != exclude_pid:
                                title = _get_window_text(cur)
                                if title and title.lower() not in _CAPRI_OWN_TITLES:
                                    rect = _get_window_physical_rect(cur)
                                    if rect is not None:
                                        l, t, r, b = rect
                                        if (r - l) >= 80 and (b - t) >= 40:
                                            sc = _get_window_dpi_scale(cur)
                                            lx, ly, rx, by = l / sc, t / sc, r / sc, b / sc
                                            if lx <= px <= rx and ly <= py <= by:
                                                return True
                cur = int(_user32.GetWindow(wt.HWND(cur), GW_HWNDPREV) or 0)
        except Exception:
            return False
        return False

    def get_focused_window(self) -> Optional[dict[str, Any]]:
        if not IS_WINDOWS:
            return None
        fg = int(_user32.GetForegroundWindow() or 0)
        if not fg:
            return None
        cls_name = _get_window_class(fg).lower()
        if cls_name in _SHELL_WINDOW_CLASSES:
            return None
        title = _get_window_text(fg)
        pid = _get_window_pid(fg)
        exe_path = _get_process_exe_path(pid)
        app_id = (Path(exe_path).stem.lower() if exe_path else "") or cls_name or ""
        phys_rect = _get_window_physical_rect(fg)
        monitors_phys = _enumerate_monitors_physical()
        is_fs = _rect_covers_monitor(phys_rect, monitors_phys) if phys_rect else False
        scale = _get_window_dpi_scale(fg)
        if phys_rect:
            l, t, r, b = phys_rect
            layout = {
                "tile_pos_in_workspace_view": [l / scale, t / scale],
                "tile_size": [(r - l) / scale, (b - t) / scale],
                "window_size": [(r - l) / scale, (b - t) / scale],
            }
        else:
            layout = {}
        return {
            "id": fg,
            "hwnd": fg,
            "pid": pid,
            "app_id": app_id,
            "exe_path": exe_path,
            "title": title,
            "class_name": cls_name,
            "workspace_id": 1,
            "is_focused": True,
            "is_floating": True,
            "is_fullscreen": is_fs,
            "layout": layout,
        }

    def focus_window(self, win_id: Any) -> tuple[bool, str]:
        if not IS_WINDOWS:
            return False, "Windows API unavailable"
        try:
            hwnd = int(win_id)
        except (TypeError, ValueError):
            return False, f"Некорректный HWND окна: {win_id}"
        if not _user32.IsWindow(wt.HWND(hwnd)):
            return False, f"Окно {hwnd} больше не существует."
        try:
            if _user32.IsIconic(wt.HWND(hwnd)):
                _user32.ShowWindow(wt.HWND(hwnd), SW_RESTORE)
            else:
                _user32.ShowWindow(wt.HWND(hwnd), SW_SHOWNORMAL)
            ok = bool(_user32.SetForegroundWindow(wt.HWND(hwnd)))
            if not ok:
                # Gently pulse Alt key to satisfy Windows ForegroundLock if needed
                _user32.keybd_event(0x12, 0, 0, 0)
                _user32.keybd_event(0x12, 0, KEYEVENTF_KEYUP, 0)
                ok = bool(_user32.SetForegroundWindow(wt.HWND(hwnd)))
            return (True, "ok") if ok else (False, "Windows заблокировал перевод фокуса.")
        except Exception as exc:
            return False, str(exc)

    def dispatch_action(self, action: str, win_id: Any = None) -> tuple[bool, str]:
        if not IS_WINDOWS:
            return False, "Windows API unavailable"
        act = (action or "").strip().lower().replace("_", "-")
        hwnd = int(win_id) if win_id is not None else int(_user32.GetForegroundWindow() or 0)
        if act in ("minimize", "minimize-window"):
            if not hwnd:
                return False, "Нет активного окна."
            _user32.ShowWindow(wt.HWND(hwnd), SW_SHOWMINIMIZED)
            return True, "ok"
        if act in ("maximize", "maximize-window", "fullscreen", "fullscreen-window"):
            if not hwnd:
                return False, "Нет активного окна."
            _user32.ShowWindow(wt.HWND(hwnd), SW_SHOWMAXIMIZED)
            return True, "ok"
        if act in ("restore", "restore-window"):
            if not hwnd:
                return False, "Нет активного окна."
            _user32.ShowWindow(wt.HWND(hwnd), SW_RESTORE)
            return True, "ok"
        if act in ("close", "close-window"):
            if not hwnd:
                return False, "Нет активного окна."
            _user32.PostMessageW(wt.HWND(hwnd), WM_CLOSE, 0, 0)
            return True, "ok"
        if act in ("snap-left", "snap-right"):
            if not hwnd:
                return False, "Нет активного окна."
            hmon = _user32.MonitorFromWindow(wt.HWND(hwnd), MONITOR_DEFAULTTOPRIMARY)
            info = _MONITORINFOEXW()
            info.cbSize = ctypes.sizeof(_MONITORINFOEXW)
            if not _user32.GetMonitorInfoW(hmon, ctypes.byref(info)):
                return False, "Не удалось получить геометрию монитора."
            rw = info.rcWork
            half_w = (rw.right - rw.left) // 2
            h_px = rw.bottom - rw.top
            x_px = rw.left if act == "snap-left" else (rw.left + half_w)
            _user32.ShowWindow(wt.HWND(hwnd), SW_RESTORE)
            _SetWindowPos(wt.HWND(hwnd), wt.HWND(0), x_px, rw.top, half_w, h_px, 0)
            return True, "ok"
        if act in ("show-desktop", "toggle-desktop"):
            # Win+D
            _user32.keybd_event(0x5B, 0, 0, 0)
            _user32.keybd_event(0x44, 0, 0, 0)
            _user32.keybd_event(0x44, 0, KEYEVENTF_KEYUP, 0)
            _user32.keybd_event(0x5B, 0, KEYEVENTF_KEYUP, 0)
            return True, "ok"
        return False, f"Неизвестное действие окна Windows: '{action}'"

    async def async_list_windows(self) -> list[dict[str, Any]]:
        return await asyncio.to_thread(self.get_windows)

    async def async_focus_window(self, win_id: Any) -> tuple[bool, str]:
        return await asyncio.to_thread(self.focus_window, win_id)

    async def async_dispatch_action(self, action: str, win_id: Any = None) -> tuple[bool, str]:
        return await asyncio.to_thread(self.dispatch_action, action, win_id)


desktop_backend = WinDesktopBackend()


# ---------------------------------------------------------------------------
# Windows SMTC (System Media Transport Controls)
# ---------------------------------------------------------------------------

def _clean_aumid(raw_id: str) -> str:
    s = (raw_id or "").strip()
    if not s:
        return ""
    if "!" in s:
        s = s.split("!", 1)[0]
    if "\\" in s:
        s = Path(s).stem
    s = s.split("_")[0]
    if s.lower().endswith(".exe"):
        s = s[:-4]
    return s.strip()


def _smtc_playback_status_name(status_val: Any) -> str:
    try:
        # GlobalSystemMediaTransportControlsSessionPlaybackStatus:
        # 0=Closed, 1=Opened, 2=Changing, 3=Stopped, 4=Playing, 5=Paused
        code = int(status_val)
    except Exception:
        name = str(status_val or "").split(".")[-1]
        return name or "Stopped"
    return {
        0: "Stopped",
        1: "Opened",
        2: "Changing",
        3: "Stopped",
        4: "Playing",
        5: "Paused",
    }.get(code, "Stopped")


async def _query_smtc_async() -> MediaPlaybackState:
    try:
        from winrt.windows.media.control import (
            GlobalSystemMediaTransportControlsSessionManager as SessionManager,
        )
    except Exception:
        return MediaPlaybackState()

    try:
        mgr = await SessionManager.request_async()
        if mgr is None:
            return MediaPlaybackState()
        sessions = list(mgr.get_sessions() or [])
        current = mgr.get_current_session()
        if current is not None:
            sessions.insert(0, current)

        seen: set[int] = set()
        playing_candidates: list[MediaPlaybackState] = []
        paused_candidate: Optional[MediaPlaybackState] = None

        for sess in sessions:
            if sess is None or id(sess) in seen:
                continue
            seen.add(id(sess))
            try:
                pb_info = sess.get_playback_info()
                status_str = _smtc_playback_status_name(getattr(pb_info, "playback_status", 3))
                player_name = _clean_aumid(getattr(sess, "source_app_user_model_id", "") or "")
                artist = ""
                title = ""
                try:
                    props = await sess.try_get_media_properties_async()
                    if props is not None:
                        artist = str(getattr(props, "artist", "") or "").strip()
                        title = str(getattr(props, "title", "") or "").strip()
                except Exception:
                    pass
                st = MediaPlaybackState(
                    is_playing=(status_str.lower() == "playing"),
                    status=status_str,
                    player=player_name,
                    artist=artist,
                    title=title,
                )
                if st.is_playing:
                    playing_candidates.append(st)
                elif paused_candidate is None and status_str.lower() == "paused":
                    paused_candidate = st
            except Exception:
                continue

        if playing_candidates:
            for cand in playing_candidates:
                if cand.player.lower() in _PREFERRED_MUSIC_PLAYERS:
                    return cand
            return playing_candidates[0]
        if paused_candidate is not None:
            return paused_candidate
        return MediaPlaybackState()
    except Exception as exc:
        logger.debug("SMTC query failed: %s", exc)
        return MediaPlaybackState()


def query_smtc_playback(timeout: float = 1.2) -> MediaPlaybackState:
    """Query Windows 11 SMTC active media playback synchronously. Never raises."""
    if not IS_WINDOWS:
        return MediaPlaybackState()
    result: list[MediaPlaybackState] = [MediaPlaybackState()]

    def _runner():
        loop = asyncio.new_event_loop()
        try:
            asyncio.set_event_loop(loop)
            result[0] = loop.run_until_complete(asyncio.wait_for(_query_smtc_async(), timeout=timeout))
        except Exception:
            pass
        finally:
            try:
                loop.close()
            except Exception:
                pass

    t = threading.Thread(target=_runner, daemon=True)
    t.start()
    t.join(timeout=timeout + 0.3)
    return result[0]


def _send_media_vk(vk_code: int) -> bool:
    if not IS_WINDOWS:
        return False
    try:
        _user32.keybd_event(vk_code, 0, 0, 0)
        _user32.keybd_event(vk_code, 0, KEYEVENTF_KEYUP, 0)
        return True
    except Exception:
        return False


async def control_smtc(action: str, player: str = "") -> tuple[bool, str]:
    """Control Windows 11 media playback via SMTC (with hardware media-key fallback)."""
    act = (action or "").strip().lower()
    if act in ("status", "info", "current", "track", "статус"):
        st = await asyncio.to_thread(query_smtc_playback, 1.5)
        if st.track_label:
            p_lbl = f" [{st.player}]" if st.player else ""
            return True, f"Сейчас играет ({st.status}): {st.track_label}{p_lbl}"
        if st.status and st.status != "Stopped":
            return True, f"Статус медиаплеера: {st.status} ({st.player or 'трек не определён'})."
        return True, "Нет активных медиаплееров в Windows SMTC."

    norm_map = {
        "play": "play",
        "играть": "play",
        "pause": "pause",
        "пауза": "pause",
        "stop": "stop",
        "стоп": "stop",
        "останови": "stop",
        "остановить": "stop",
        "play-pause": "toggle",
        "toggle": "toggle",
        "next": "next",
        "следующий": "next",
        "previous": "previous",
        "prev": "previous",
        "предыдущий": "previous",
    }
    norm = norm_map.get(act)
    if not norm:
        return False, f"Неизвестное действие '{action}'. Доступно: play, pause, stop, play-pause, next, previous, status."

    if not IS_WINDOWS:
        return False, "Windows SMTC недоступен на этой ОС."

    # Try WinRT SMTC first
    try:
        from winrt.windows.media.control import (
            GlobalSystemMediaTransportControlsSessionManager as SessionManager,
        )

        mgr = await SessionManager.request_async()
        if mgr is not None:
            sessions = list(mgr.get_sessions() or [])
            target = None
            p_filter = (player or "").strip().lower()
            if p_filter:
                for s in sessions:
                    aumid = _clean_aumid(getattr(s, "source_app_user_model_id", "") or "").lower()
                    if p_filter in aumid:
                        target = s
                        break
            if target is None:
                target = mgr.get_current_session() or (sessions[0] if sessions else None)
            if target is not None:
                method_name = {
                    "play": "try_play_async",
                    "pause": "try_pause_async",
                    "stop": "try_stop_async",
                    "toggle": "try_toggle_play_pause_async",
                    "next": "try_skip_next_async",
                    "previous": "try_skip_previous_async",
                }[norm]
                fn = getattr(target, method_name, None)
                if fn is not None:
                    ok = bool(await fn())
                    if ok:
                        return True, f"Медиа-команда '{act}' выполнена через Windows SMTC."
    except Exception as exc:
        logger.debug("SMTC control fallback to media VK: %s", exc)

    # Hardware media key fallback
    vk_map = {
        "play": VK_MEDIA_PLAY_PAUSE,
        "pause": VK_MEDIA_PLAY_PAUSE,
        "toggle": VK_MEDIA_PLAY_PAUSE,
        "stop": VK_MEDIA_STOP,
        "next": VK_MEDIA_NEXT_TRACK,
        "previous": VK_MEDIA_PREV_TRACK,
    }
    if _send_media_vk(vk_map[norm]):
        return True, f"Медиа-команда '{act}' отправлена (Windows media key)."
    return False, f"Не удалось выполнить медиа-команду '{act}'."


# ---------------------------------------------------------------------------
# Native Windows Game Mode Detection
# ---------------------------------------------------------------------------

_NON_GAME_APPS: frozenset[str] = frozenset({
    "steam",
    "steamwebhelper",
    "epicgameslauncher",
    "battlenet",
    "battle.net",
    "explorer",
    "code",
    "cursor",
    "chrome",
    "msedge",
    "firefox",
    "brave",
    "opera",
    "zen",
    "discord",
    "telegram",
    "obsidian",
    "spotify",
    "vlc",
    "mpv",
    "windowsterminal",
    "wt",
    "powershell",
    "pwsh",
    "cmd",
    "notepad",
    "taskmgr",
    "applicationframehost",
})

_GAME_INSTALL_PATH_MARKERS: tuple[str, ...] = (
    "\\steamapps\\common\\",
    "\\epic games\\",
    "\\riot games\\",
    "\\gog galaxy\\games\\",
    "\\xboxgames\\",
    "\\ubisoft game launcher\\games\\",
    "\\ea games\\",
    "\\origin games\\",
    "\\battle.net\\",
    "\\hoyogame\\",
    "\\mihoyo\\",
    "\\wuthering waves\\",
)


def query_user_notification_state() -> int:
    """Query Windows `SHQueryUserNotificationState` (`3` = D3D Fullscreen game)."""
    if not IS_WINDOWS:
        return QUNS_ACCEPTS_NOTIFICATIONS
    try:
        state = ctypes.c_int(QUNS_ACCEPTS_NOTIFICATIONS)
        hr = _shell32.SHQueryUserNotificationState(ctypes.byref(state))
        if hr == 0:
            return int(state.value)
    except Exception:
        pass
    return QUNS_ACCEPTS_NOTIFICATIONS


def is_windows_game_window(app_id: str, title: str = "", exe_path: str = "") -> bool:
    """Return True if a Windows process/window clearly represents a running game."""
    aid = (app_id or "").strip().lower()
    if aid.endswith(".exe"):
        aid = aid[:-4]
    if not aid or aid in _CAPRI_OWN_APPS or aid in _NON_GAME_APPS:
        return False
    if aid in _KNOWN_GAME_EXES:
        return True
    if any(aid.endswith(suf) for suf in _GAME_EXE_SUFFIXES):
        return True
    if aid.startswith("steam_app_"):
        return True
    low_path = (exe_path or "").replace("/", "\\").lower()
    if low_path and any(marker in low_path for marker in _GAME_INSTALL_PATH_MARKERS):
        return True
    return False


def detect_game_mode(
    manual_override: Optional[bool] = None,
    backend: Optional[WinDesktopBackend] = None,
) -> GameModeState:
    """Detect Windows 11 Game Mode via `SHQueryUserNotificationState` + game executable/path."""
    if manual_override is True:
        return GameModeState(active=True, reason="manual_override")
    if manual_override is False:
        return GameModeState(active=False, reason="manual_off")

    be = backend if backend is not None else desktop_backend
    fw = be.get_focused_window() if be.is_available else None
    app_id = str(fw.get("app_id") or "").strip() if isinstance(fw, dict) else ""
    title = str(fw.get("title") or "").strip() if isinstance(fw, dict) else ""
    exe_path = str(fw.get("exe_path") or "").strip() if isinstance(fw, dict) else ""
    is_fs = bool(fw.get("is_fullscreen", False)) if isinstance(fw, dict) else False

    low_app = app_id.lower().removesuffix(".exe")
    if low_app in _CAPRI_OWN_APPS or title.lower() in _CAPRI_OWN_TITLES:
        return GameModeState(active=False, app_id=app_id, title=title, is_fullscreen=is_fs)

    quns = query_user_notification_state()
    if quns == QUNS_RUNNING_D3D_FULL_SCREEN and low_app not in _NON_GAME_APPS:
        return GameModeState(
            active=True,
            reason="d3d_fullscreen",
            app_id=app_id,
            title=title,
            is_fullscreen=True,
        )

    game_hit = is_windows_game_window(app_id, title, exe_path=exe_path)
    if game_hit:
        return GameModeState(
            active=True,
            reason="fullscreen_game" if is_fs else "windowed_game",
            app_id=app_id,
            title=title,
            is_fullscreen=is_fs,
        )
    return GameModeState(active=False, app_id=app_id, title=title, is_fullscreen=is_fs)


# ---------------------------------------------------------------------------
# System Telemetry, Volume & Notifications
# ---------------------------------------------------------------------------

_LAST_CPU_TIMES: Optional[tuple[int, int, int]] = None


def _filetime_to_int(ft: wt.FILETIME) -> int:
    return (int(ft.dwHighDateTime) << 32) | int(ft.dwLowDateTime)


def get_cpu_usage_percent(sample_interval: float = 0.08) -> Optional[float]:
    """Return live Windows 11 CPU utilization % via native `GetSystemTimes` (zero deps)."""
    global _LAST_CPU_TIMES
    if not IS_WINDOWS:
        return None
    try:
        idle, kernel, user = wt.FILETIME(), wt.FILETIME(), wt.FILETIME()
        if not _kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user)):
            return None
        cur = (_filetime_to_int(idle), _filetime_to_int(kernel), _filetime_to_int(user))
        prev = _LAST_CPU_TIMES
        if prev is None:
            time.sleep(max(0.03, min(0.2, float(sample_interval))))
            idle2, kernel2, user2 = wt.FILETIME(), wt.FILETIME(), wt.FILETIME()
            if not _kernel32.GetSystemTimes(ctypes.byref(idle2), ctypes.byref(kernel2), ctypes.byref(user2)):
                return None
            prev = cur
            cur = (_filetime_to_int(idle2), _filetime_to_int(kernel2), _filetime_to_int(user2))
        _LAST_CPU_TIMES = cur
        d_idle = cur[0] - prev[0]
        d_total = (cur[1] - prev[1]) + (cur[2] - prev[2])
        if d_total <= 0:
            return 0.0
        busy = max(0.0, min(100.0, (1.0 - (d_idle / float(d_total))) * 100.0))
        return round(busy, 1)
    except Exception:
        return None


def get_memory_status() -> Optional[tuple[float, float, int]]:
    """Return `(used_gb, total_gb, percent)` via Windows `GlobalMemoryStatusEx`."""
    if not IS_WINDOWS:
        return None
    try:
        ms = _MEMORYSTATUSEX()
        ms.dwLength = ctypes.sizeof(_MEMORYSTATUSEX)
        if _kernel32.GlobalMemoryStatusEx(ctypes.byref(ms)):
            total_gb = ms.ullTotalPhys / (1024.0 ** 3)
            used_gb = (ms.ullTotalPhys - ms.ullAvailPhys) / (1024.0 ** 3)
            pct = int(ms.dwMemoryLoad)
            return used_gb, total_gb, pct
    except Exception:
        pass
    return None


def get_uptime_str() -> str:
    """Return human-readable Windows uptime via `GetTickCount64`."""
    if not IS_WINDOWS:
        return ""
    try:
        _kernel32.GetTickCount64.restype = ctypes.c_uint64
        ms = int(_kernel32.GetTickCount64())
        secs = ms // 1000
        days, rem = divmod(secs, 86400)
        hours, rem = divmod(rem, 3600)
        mins, _ = divmod(rem, 60)
        parts = []
        if days:
            parts.append(f"{days} дн.")
        if hours:
            parts.append(f"{hours} ч.")
        parts.append(f"{mins} мин.")
        return " ".join(parts)
    except Exception:
        return ""


def _get_pycaw_volume_interface():
    """Return Windows Core Audio IAudioEndpointVolume via `pycaw` if installed."""
    from pycaw.pycaw import AudioUtilities

    device = AudioUtilities.GetSpeakers()
    if hasattr(device, "EndpointVolume"):
        return device.EndpointVolume
    from comtypes import CLSCTX_ALL
    from pycaw.pycaw import IAudioEndpointVolume

    interface = device.Activate(IAudioEndpointVolume._iid_, CLSCTX_ALL, None)
    return ctypes.cast(interface, ctypes.POINTER(IAudioEndpointVolume))


def get_system_volume() -> str:
    """Read current Windows master output volume and mute status."""
    if not IS_WINDOWS:
        return "Windows Audio недоступен."
    try:
        import comtypes
        comtypes.CoInitialize()
        try:
            vol = _get_pycaw_volume_interface()
            scalar = float(vol.GetMasterVolumeLevelScalar())
            muted = bool(vol.GetMute())
            pct = int(round(scalar * 100))
            return f"Текущий статус звука: {pct}%{' [MUTED]' if muted else ''}"
        finally:
            comtypes.CoUninitialize()
    except Exception as exc:
        return f"Не удалось получить громкость Windows: {exc}"


def set_system_volume(level: str) -> str:
    """Adjust Windows master volume via Core Audio (`pycaw`) or Win32 volume keys."""
    if not IS_WINDOWS:
        return "Windows Audio недоступен."
    lvl = (level or "").strip().lower()
    try:
        import comtypes
        comtypes.CoInitialize()
        try:
            vol = _get_pycaw_volume_interface()
            if lvl in ("mute", "unmute", "toggle"):
                if lvl == "mute":
                    vol.SetMute(1, None)
                elif lvl == "unmute":
                    vol.SetMute(0, None)
                else:
                    vol.SetMute(0 if vol.GetMute() else 1, None)
                return f"Звук переключён: {lvl}."

            cur = float(vol.GetMasterVolumeLevelScalar())
            if lvl in ("тише", "потише", "снизить", "убавить"):
                target = max(0.0, cur - 0.10)
            elif lvl in ("громче", "погромче", "прибавить", "добавить"):
                target = min(1.0, cur + 0.10)
            elif lvl in ("максимум", "макс", "100", "100%"):
                target = 1.0
            elif lvl in ("минимум", "мин", "0", "0%"):
                target = 0.0
            elif lvl.endswith("%"):
                raw_v = float(lvl[:-1]) / 100.0
                if lvl.startswith("+"):
                    target = min(1.0, cur + abs(raw_v))
                elif lvl.startswith("-"):
                    target = max(0.0, cur - abs(raw_v))
                else:
                    target = max(0.0, min(1.0, raw_v))
            else:
                val = float(lvl)
                if val > 1.5:
                    val /= 100.0
                target = max(0.0, min(1.0, val))

            vol.SetMute(0, None)
            vol.SetMasterVolumeLevelScalar(float(target), None)
            return f"Громкость изменена на {int(round(target * 100))}%."
        finally:
            comtypes.CoUninitialize()
    except Exception:
        # Fallback to hardware volume keys
        if lvl in ("mute", "unmute", "toggle"):
            _send_media_vk(VK_VOLUME_MUTE)
            return f"Звук переключён: {lvl}."
        if lvl in ("тише", "потише", "снизить", "убавить") or lvl.startswith("-"):
            for _ in range(5):
                _send_media_vk(VK_VOLUME_DOWN)
            return "Громкость уменьшена."
        if lvl in ("громче", "погромче", "прибавить", "добавить") or lvl.startswith("+"):
            for _ in range(5):
                _send_media_vk(VK_VOLUME_UP)
            return "Громкость увеличена."
        return f"Не удалось точно установить громкость '{level}' (установи pycaw для точного управления)."


def send_windows_notification(title: str, message: str) -> bool:
    """Send a lightweight non-blocking Windows toast notification."""
    if not IS_WINDOWS or os.environ.get("PYTEST_CURRENT_TEST") or os.environ.get("QT_QPA_PLATFORM") == "offscreen":
        return False
    safe_t = (title or "Capri").replace("'", "''").replace("\n", " ")[:120]
    safe_m = (message or "").replace("'", "''").replace("\n", " ")[:240]
    ps_script = (
        "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] > $null; "
        "[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] > $null; "
        f"$t = [System.Security.SecurityElement]::Escape('{safe_t}'); "
        f"$m = [System.Security.SecurityElement]::Escape('{safe_m}'); "
        "$xml = New-Object Windows.Data.Xml.Dom.XmlDocument; "
        "$xml.LoadXml(\"<toast><visual><binding template='ToastText02'><text id='1'>$t</text><text id='2'>$m</text></binding></visual></toast>\"); "
        "$toast = New-Object Windows.UI.Notifications.ToastNotification $xml; "
        "[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('Capri').Show($toast)"
    )
    try:
        creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        proc = subprocess.Popen(
            ["powershell", "-NoProfile", "-WindowStyle", "Hidden", "-Command", ps_script],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=creationflags,
        )
        threading.Thread(target=proc.wait, daemon=True).start()
        return True
    except Exception:
        return False


# ---------------------------------------------------------------------------
# Native Windows Audio Playback (UI SFX + Interruptible TTS)
# ---------------------------------------------------------------------------

def play_wav_async(sound_path: str | Path) -> bool:
    """Play a short `.wav` UI sound asynchronously via stdlib `winsound` (zero subprocesses)."""
    if os.environ.get("QT_QPA_PLATFORM") == "offscreen" or os.environ.get("PYTEST_CURRENT_TEST"):
        return False
    p = Path(sound_path)
    if not p.exists():
        return False
    if IS_WINDOWS:
        try:
            import winsound
            winsound.PlaySound(
                str(p),
                winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT,
            )
            return True
        except Exception:
            return False
    return False


def _decode_audio_to_float32_mono(audio_path: Path) -> Optional[tuple[Any, int]]:
    """
    Decode `.wav`, `.mp3`, `.ogg`, or `.flac` to contiguous float32 mono PCM + sample_rate.
    Uses stdlib `wave` for PCM WAV and `miniaudio` for compressed formats (zero FFmpeg/MCI deadlocks).
    """
    import numpy as np

    suffix = audio_path.suffix.lower()
    if suffix == ".wav":
        try:
            import wave

            with wave.open(str(audio_path), "rb") as wf:
                n_ch = max(1, wf.getnchannels())
                sw = wf.getsampwidth()
                sr = int(wf.getframerate())
                raw = wf.readframes(wf.getnframes())
            if sr <= 0 or not raw:
                return None
            if sw == 2:
                usable = (len(raw) // 2) * 2
                arr = np.frombuffer(raw[:usable], dtype="<i2").astype(np.float32) / 32768.0
            elif sw == 1:
                arr = (np.frombuffer(raw, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0
            elif sw == 4:
                usable = (len(raw) // 4) * 4
                arr = np.frombuffer(raw[:usable], dtype="<i4").astype(np.float32) / 2147483648.0
            elif sw == 3:
                usable = (len(raw) // 3) * 3
                b = np.frombuffer(raw[:usable], dtype=np.uint8).reshape(-1, 3)
                s32 = (
                    b[:, 0].astype(np.int32)
                    | (b[:, 1].astype(np.int32) << 8)
                    | (b[:, 2].astype(np.int8).astype(np.int32) << 16)
                )
                arr = s32.astype(np.float32) / 8388608.0
            else:
                arr = None
            if arr is not None and arr.size > 0:
                if n_ch > 1:
                    usable = (arr.size // n_ch) * n_ch
                    arr = arr[:usable].reshape(-1, n_ch).mean(axis=1)
                return np.ascontiguousarray(arr, dtype=np.float32), sr
        except Exception:
            pass

    try:
        import miniaudio  # type: ignore[import-not-found]

        decoded = miniaudio.decode_file(
            str(audio_path),
            output_format=miniaudio.SampleFormat.FLOAT32,
            nchannels=1,
        )
        pcm = np.frombuffer(decoded.samples, dtype=np.float32).copy()
        sr = int(decoded.sample_rate or 44100)
        if pcm.size > 0 and sr > 0:
            return pcm, sr
    except Exception as exc:
        logger.debug("miniaudio decode failed for %s: %s", audio_path, exc)
    return None


class WindowsAudioPlayer:
    """
    Interruptible native Windows 11 audio player for `.mp3` and `.wav` TTS chunks.
    Primary path: in-process `miniaudio`/`wave` decode + `sounddevice.OutputStream` (WASAPI/PortAudio),
    streaming in 40ms blocks for instant barge-in cancellation with ZERO MCI deadlocks and ZERO external binaries.
    Optional fallback: `mpv` if `sounddevice` is unavailable.
    """

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._active_proc: Optional[subprocess.Popen] = None
        self._stop_event = threading.Event()

    def stop(self) -> None:
        self._stop_event.set()
        with self._lock:
            proc = self._active_proc
            self._active_proc = None
        if proc is not None and proc.poll() is None:
            try:
                proc.kill()
            except Exception:
                pass

    def _play_via_sounddevice(self, audio_path: Path) -> Optional[bool]:
        """Decode and stream PCM in 40ms blocks via PortAudio/WASAPI. Returns None if libs unavailable."""
        try:
            import sounddevice as sd
        except Exception:
            return None

        decoded = _decode_audio_to_float32_mono(audio_path)
        if decoded is None:
            return None
        pcm, sr = decoded
        if pcm.size == 0 or sr <= 0:
            return False

        block = max(256, int(sr * 0.04))  # 40ms blocks -> instant barge-in response
        try:
            with sd.OutputStream(samplerate=sr, channels=1, dtype="float32", blocksize=block) as stream:
                for offset in range(0, pcm.size, block):
                    if self._stop_event.is_set():
                        try:
                            stream.abort()
                        except Exception:
                            pass
                        return False
                    chunk = pcm[offset : offset + block]
                    if chunk.size == 0:
                        break
                    stream.write(chunk.reshape(-1, 1))
            return not self._stop_event.is_set()
        except Exception as exc:
            logger.debug("sounddevice playback error: %s", exc)
            return False

    def play_blocking(self, audio_path: str | Path) -> bool:
        """Play `audio_path` synchronously until finished or `stop()` is called."""
        p = Path(audio_path)
        if not p.exists() or p.stat().st_size == 0:
            return False
        self._stop_event.clear()

        # 1. Preferred zero-dependency Windows 11 path: miniaudio/wave + sounddevice OutputStream
        sd_res = self._play_via_sounddevice(p)
        if sd_res is not None:
            return sd_res

        # 2. Fallback: mpv CLI if available on PATH
        mpv_bin = shutil.which("mpv")
        if mpv_bin:
            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0) if IS_WINDOWS else 0
            try:
                proc = subprocess.Popen(
                    [mpv_bin, "--no-config", "--keep-open=no", "--terminal=no", "--no-video", "--really-quiet", str(p)],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    stdin=subprocess.DEVNULL,
                    creationflags=creationflags,
                )
                with self._lock:
                    self._active_proc = proc
                while proc.poll() is None:
                    if self._stop_event.is_set():
                        try:
                            proc.kill()
                        except Exception:
                            pass
                        return False
                    time.sleep(0.03)
                return proc.returncode == 0
            finally:
                with self._lock:
                    self._active_proc = None

        return False


# ---------------------------------------------------------------------------
# Native Screen Capture & Qt6 Region Selector
# ---------------------------------------------------------------------------

def capture_fullscreen_to_file(out_path: str | Path) -> bool:
    """Capture the Windows screen to `out_path` using Qt6 primaryScreen or Pillow ImageGrab."""
    target = Path(out_path)
    target.parent.mkdir(parents=True, exist_ok=True)
    # Try Pillow ImageGrab first (thread-safe across asyncio worker threads and multi-monitor)
    try:
        from PIL import ImageGrab

        img = ImageGrab.grab(all_screens=True)
        img.save(str(target), format="PNG")
        return target.exists() and target.stat().st_size > 0
    except Exception:
        pass
    # Fallback: Qt6 QGuiApplication primaryScreen (main GUI thread)
    try:
        from PySide6.QtGui import QGuiApplication

        screen = QGuiApplication.primaryScreen()
        if screen is not None:
            pix = screen.grabWindow(0)
            if not pix.isNull() and pix.save(str(target), "PNG"):
                return target.exists() and target.stat().st_size > 0
    except Exception:
        pass
    return False


def capture_screen_region_qt(parent=None) -> tuple[Optional[str], str]:
    """
    Launch a fullscreen Crimson Graphite PySide6 snipping overlay across the virtual desktop.
    Must be called on the Qt GUI thread.
    Returns `(temp_png_path, status)` where status is `'ok' | 'cancelled' | 'error'`.
    """
    try:
        from PySide6.QtCore import QPoint, QRect, Qt
        from PySide6.QtGui import QColor, QCursor, QGuiApplication, QPainter, QPen, QPixmap
        from PySide6.QtWidgets import QDialog
    except Exception:
        return None, "error"

    app = QGuiApplication.instance()
    if app is None:
        return None, "error"

    screens = QGuiApplication.screens()
    if not screens:
        return None, "error"

    # Compute virtual desktop bounding rect and grab full desktop screenshot beforehand
    vrect = QRect()
    for sc in screens:
        vrect = vrect.united(sc.geometry())

    # Stitch screens into one crisp QPixmap
    desktop_pix = QPixmap(vrect.size())
    desktop_pix.fill(QColor(10, 11, 14))
    sp = QPainter(desktop_pix)
    for sc in screens:
        g = sc.geometry()
        grab = sc.grabWindow(0)
        sp.drawPixmap(g.topLeft() - vrect.topLeft(), grab)
    sp.end()

    class _RegionSnipDialog(QDialog):
        def __init__(self):
            super().__init__(parent)
            self.setWindowFlags(
                Qt.WindowType.FramelessWindowHint
                | Qt.WindowType.WindowStaysOnTopHint
                | Qt.WindowType.Tool
            )
            self.setCursor(QCursor(Qt.CursorShape.CrossCursor))
            self.setGeometry(vrect)
            self._origin: Optional[QPoint] = None
            self._current: Optional[QPoint] = None
            self.selected_rect: Optional[QRect] = None

        def keyPressEvent(self, event):
            if event.key() == Qt.Key.Key_Escape:
                self.selected_rect = None
                self.reject()
                return
            super().keyPressEvent(event)

        def mousePressEvent(self, event):
            if event.button() == Qt.MouseButton.RightButton:
                self.selected_rect = None
                self.reject()
                return
            if event.button() == Qt.MouseButton.LeftButton:
                self._origin = event.position().toPoint()
                self._current = self._origin
                self.update()

        def mouseMoveEvent(self, event):
            if self._origin is not None:
                self._current = event.position().toPoint()
                self.update()

        def mouseReleaseEvent(self, event):
            if event.button() == Qt.MouseButton.LeftButton and self._origin is not None:
                end = event.position().toPoint()
                rect = QRect(self._origin, end).normalized()
                if rect.width() >= 10 and rect.height() >= 10:
                    self.selected_rect = rect
                    self.accept()
                else:
                    self.selected_rect = None
                    self.reject()

        def paintEvent(self, _event):
            p = QPainter(self)
            p.drawPixmap(0, 0, desktop_pix)
            p.fillRect(self.rect(), QColor(8, 10, 14, 135))
            if self._origin is not None and self._current is not None:
                sel = QRect(self._origin, self._current).normalized()
                p.drawPixmap(sel, desktop_pix, sel)
                p.setPen(QPen(QColor("#E12D53"), 2.0))
                p.drawRect(sel)
                badge = f"{sel.width()} × {sel.height()}"
                p.setPen(QColor("#F4F6FA"))
                p.drawText(sel.left() + 6, max(18, sel.top() - 8), badge)
            else:
                p.setPen(QColor("#E4E8F0"))
                p.drawText(24, 36, "CAPRI // Выдели область экрана ЛКМ · Esc или ПКМ для отмены")
            p.end()

    dlg = _RegionSnipDialog()
    res = dlg.exec()
    if res != QDialog.DialogCode.Accepted or dlg.selected_rect is None:
        return None, "cancelled"

    cropped = desktop_pix.copy(dlg.selected_rect)
    if cropped.isNull():
        return None, "error"
    with tempfile.NamedTemporaryFile(prefix="capri_region_", suffix=".png", delete=False) as tmp:
        out_path = tmp.name
    if not cropped.save(out_path, "PNG"):
        try:
            os.remove(out_path)
        except OSError:
            pass
        return None, "error"
    return out_path, "ok"


# ---------------------------------------------------------------------------
# Native Windows Global Hotkeys (RegisterHotKey + QAbstractNativeEventFilter)
# ---------------------------------------------------------------------------

_VK_TABLE: dict[str, int] = {
    "SPACE": 0x20,
    "TAB": 0x09,
    "RETURN": 0x0D,
    "ENTER": 0x0D,
    "ESC": 0x1B,
    "ESCAPE": 0x1B,
    "BACKSPACE": 0x08,
    "DELETE": 0x2E,
    "INSERT": 0x2D,
    "HOME": 0x24,
    "END": 0x23,
    "PAGEUP": 0x21,
    "PAGEDOWN": 0x22,
    "UP": 0x26,
    "DOWN": 0x28,
    "LEFT": 0x25,
    "RIGHT": 0x27,
    "OEM_3": 0xC0,
    "GRAVE": 0xC0,
    "`": 0xC0,
}
for _ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ":
    _VK_TABLE[_ch] = ord(_ch)
for _d in "0123456789":
    _VK_TABLE[_d] = ord(_d)
for _fn in range(1, 13):
    _VK_TABLE[f"F{_fn}"] = 0x6F + _fn


def parse_hotkey_combo(combo: str) -> Optional[tuple[int, int]]:
    """Parse `'Alt+Space'` or `'Ctrl+Alt+C'` into `(win32_modifiers, vk_code)`."""
    if not combo or not combo.strip():
        return None
    mods = MOD_NOREPEAT
    vk: Optional[int] = None
    for part in combo.replace(" ", "").split("+"):
        tok = part.upper()
        if tok in ("CTRL", "CONTROL"):
            mods |= MOD_CONTROL
        elif tok == "ALT":
            mods |= MOD_ALT
        elif tok == "SHIFT":
            mods |= MOD_SHIFT
        elif tok in ("WIN", "SUPER", "META"):
            mods |= MOD_WIN
        elif tok in _VK_TABLE:
            vk = _VK_TABLE[tok]
        else:
            return None
    if vk is None:
        return None
    return mods, vk


class WinGlobalHotkeyManager:
    """
    Zero-polling Windows global hotkey manager built on `RegisterHotKey` + Qt `QAbstractNativeEventFilter`.
    Calls registered callbacks directly on the Qt GUI thread when `WM_HOTKEY` fires.
    """

    def __init__(self) -> None:
        self._next_id = 0xC400
        self._bindings: dict[int, tuple[str, str, Callable[[], None]]] = {}
        self._filter = None
        self._installed = False

    def install(self) -> bool:
        if not IS_WINDOWS or self._installed:
            return self._installed
        try:
            from PySide6.QtCore import QAbstractNativeEventFilter
            from PySide6.QtWidgets import QApplication
        except Exception:
            return False

        app = QApplication.instance()
        if app is None:
            return False

        manager = self

        class _WinHotkeyEventFilter(QAbstractNativeEventFilter):
            def nativeEventFilter(self, eventType, message):
                try:
                    ev_bytes = bytes(eventType)
                    if ev_bytes in (b"windows_generic_MSG", b"windows_dispatcher_MSG"):
                        msg = _MSG.from_address(int(message))
                        if msg.message == WM_HOTKEY:
                            hk_id = int(msg.wParam)
                            entry = manager._bindings.get(hk_id)
                            if entry is not None:
                                _, _, cb = entry
                                cb()
                                return True, 0
                except Exception:
                    pass
                return False, 0

        self._filter = _WinHotkeyEventFilter()
        app.installNativeEventFilter(self._filter)
        self._installed = True
        return True

    def register(self, name: str, combo: str, callback: Callable[[], None]) -> bool:
        if not IS_WINDOWS:
            return False
        parsed = parse_hotkey_combo(combo)
        if parsed is None:
            return False
        if not self._installed:
            self.install()
        mods, vk = parsed
        hk_id = self._next_id
        self._next_id += 1
        try:
            ok = bool(_user32.RegisterHotKey(None, hk_id, mods, vk))
            if ok:
                self._bindings[hk_id] = (name, combo, callback)
                logger.info("Registered Windows global hotkey %s -> %s", combo, name)
            else:
                logger.debug("RegisterHotKey busy/rejected for %s (%s)", combo, name)
            return ok
        except Exception as exc:
            logger.debug("RegisterHotKey error for %s: %s", combo, exc)
            return False

    def unregister_all(self) -> None:
        if IS_WINDOWS:
            for hk_id in list(self._bindings.keys()):
                try:
                    _user32.UnregisterHotKey(None, hk_id)
                except Exception:
                    pass
        self._bindings.clear()
        if self._installed and self._filter is not None:
            try:
                from PySide6.QtWidgets import QApplication

                app = QApplication.instance()
                if app is not None:
                    app.removeNativeEventFilter(self._filter)
            except Exception:
                pass
        self._installed = False
        self._filter = None

    @property
    def registered_hotkeys(self) -> dict[str, str]:
        return {name: combo for (name, combo, _cb) in self._bindings.values()}


# ---------------------------------------------------------------------------
# Windows 11 Autostart (HKCU\Software\Microsoft\Windows\CurrentVersion\Run)
# ---------------------------------------------------------------------------

_WINDOWS_RUN_REG_PATH = r"Software\Microsoft\Windows\CurrentVersion\Run"
_DEFAULT_AUTOSTART_NAME = "Capri"


def get_windows_autostart_command() -> str:
    """Return the exact Windows startup command line for frozen `Capri.exe` or venv `pythonw.exe`."""
    if getattr(sys, "frozen", False):
        return f'"{Path(sys.executable).resolve()}"'
    exe = Path(sys.executable).resolve()
    pythonw = exe.with_name("pythonw.exe")
    if pythonw.exists():
        exe = pythonw
    return f'"{exe}" -m capri.ui.cyberdeck'


def is_windows_autostart_enabled(value_name: str = _DEFAULT_AUTOSTART_NAME) -> bool:
    """Return True if Capri is registered under HKCU Run for current-user Windows sign-in."""
    if not IS_WINDOWS:
        return False
    try:
        import winreg

        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, _WINDOWS_RUN_REG_PATH, 0, winreg.KEY_READ) as key:
            val, _kind = winreg.QueryValueEx(key, value_name)
            return bool(str(val or "").strip())
    except FileNotFoundError:
        return False
    except Exception:
        return False


def set_windows_autostart(
    enabled: bool,
    command: Optional[str] = None,
    *,
    value_name: str = _DEFAULT_AUTOSTART_NAME,
) -> tuple[bool, str]:
    """Enable or disable current-user Windows startup entry (zero admin privileges required)."""
    if not IS_WINDOWS:
        return False, "Windows Registry недоступен."
    try:
        import winreg

        if enabled:
            cmd = (command or "").strip() or get_windows_autostart_command()
            with winreg.CreateKeyEx(
                winreg.HKEY_CURRENT_USER,
                _WINDOWS_RUN_REG_PATH,
                0,
                winreg.KEY_SET_VALUE,
            ) as key:
                winreg.SetValueEx(key, value_name, 0, winreg.REG_SZ, cmd)
            return True, cmd

        try:
            with winreg.OpenKey(
                winreg.HKEY_CURRENT_USER,
                _WINDOWS_RUN_REG_PATH,
                0,
                winreg.KEY_SET_VALUE,
            ) as key:
                winreg.DeleteValue(key, value_name)
        except FileNotFoundError:
            pass
        return True, "disabled"
    except Exception as exc:
        logger.warning("Failed to update Windows autostart (%s): %s", value_name, exc)
        return False, str(exc)
