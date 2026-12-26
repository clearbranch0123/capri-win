//! Native Windows 11 Multi-Monitor & Desktop Probing:
//! - Multi-monitor work areas via `EnumDisplayMonitors` + `GetMonitorInfoW` (supports negative left/top coordinates)
//! - Active monitor lookup via `MonitorFromPoint(..., MONITOR_DEFAULTTONEAREST)`
//! - Real open window shelves via `EnumWindows` + `DwmGetWindowAttribute` (DWMWA_CLOAKED & DWMWA_EXTENDED_FRAME_BOUNDS)
//! - Native Game Mode via `SHQueryUserNotificationState` (QUNS_RUNNING_D3D_FULL_SCREEN)
//! - Parent process liveness check via `OpenProcess` + `GetExitCodeProcess`.

use crate::physics::{LandingSurface, MonitorWorkArea, SurfaceKind};

#[cfg(windows)]
use std::ffi::c_void;
#[cfg(windows)]
use windows_sys::Win32::Foundation::{CloseHandle, BOOL, HWND, LPARAM, POINT, RECT};
#[cfg(windows)]
use windows_sys::Win32::Graphics::Dwm::{
    DwmGetWindowAttribute, DWMWA_CLOAKED, DWMWA_EXTENDED_FRAME_BOUNDS,
};
#[cfg(windows)]
use windows_sys::Win32::Graphics::Gdi::{
    EnumDisplayMonitors, GetMonitorInfoW, MonitorFromPoint, HDC, HMONITOR, MONITORINFO,
    MONITOR_DEFAULTTONEAREST,
};
#[cfg(windows)]
use windows_sys::Win32::System::Threading::{
    GetExitCodeProcess, OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION,
};
#[cfg(windows)]
use windows_sys::Win32::UI::HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI};
#[cfg(windows)]
use windows_sys::Win32::UI::Shell::{
    SHQueryUserNotificationState, QUNS_RUNNING_D3D_FULL_SCREEN,
};
#[cfg(windows)]
use windows_sys::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetClassNameW, GetForegroundWindow, GetWindowLongPtrW, GetWindowRect,
    GetWindowTextLengthW, GetWindowTextW, GetWindowThreadProcessId, IsIconic, IsWindowVisible,
    SystemParametersInfoW, GWL_EXSTYLE, SPI_GETWORKAREA, WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW,
    WS_EX_TOPMOST,
};

#[cfg(not(windows))]
const WS_EX_TOOLWINDOW: u32 = 0x0000_0080;
#[cfg(not(windows))]
const WS_EX_TOPMOST: u32 = 0x0000_0008;
#[cfg(not(windows))]
const WS_EX_NOACTIVATE: u32 = 0x0800_0000;

/// Returns true when the window title identifies Capri's main Cyberdeck window,
/// which Capri treats as a real physical perch shelf she can sit on and ride with.
pub fn is_cyberdeck_window(title: &str) -> bool {
    title.trim().eq_ignore_ascii_case("capri cyberdeck")
}

/// Pure filter deciding whether a desktop window should be excluded as a perch shelf.
/// Filters out transient overlays (`WS_EX_TOPMOST`, `WS_EX_TOOLWINDOW`, `WS_EX_NOACTIVATE`),
/// system desktop shells, empty-title helper windows, and Capri's transient popup surfaces
/// (while allowing the main `Capri Cyberdeck` window so Capri can perch on it).
pub fn is_excluded_shelf_window(title: &str, class_name: &str, ex_style: u32) -> bool {
    if (ex_style & (WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE)) != 0 {
        return true;
    }
    let trimmed = title.trim();
    if trimmed.is_empty() {
        return true;
    }
    if matches!(
        class_name,
        "Progman"
            | "WorkerW"
            | "Shell_TrayWnd"
            | "Shell_SecondaryTrayWnd"
            | "Windows.UI.Core.CoreWindow"
            | "NotifyIconOverflowWindow"
            | "TaskListThumbnailWnd"
    ) {
        return true;
    }
    let lower = trimmed.to_ascii_lowercase();
    matches!(
        lower.as_str(),
        "capri"
            | "capri avatar"
            | "capri companion"
            | "capri menu"
            | "capri settings"
            | "capri control dashboard"
            | "capri quick ask"
            | "capri quick actions"
    )
}

#[cfg(windows)]
const STILL_ACTIVE: u32 = 259;

#[cfg(windows)]
unsafe extern "system" fn enum_monitors_proc(
    hmon: HMONITOR,
    _hdc: HDC,
    _lprc: *mut RECT,
    lparam: LPARAM,
) -> BOOL {
    let out = &mut *(lparam as *mut Vec<MonitorWorkArea>);
    let mut info: MONITORINFO = std::mem::zeroed();
    info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
    if GetMonitorInfoW(hmon, &mut info) != 0 {
        let rc = info.rcWork;
        let w = (rc.right - rc.left).max(300) as f64;
        let h = (rc.bottom - rc.top).max(420) as f64;
        out.push(MonitorWorkArea {
            left: rc.left as f64,
            top: rc.top as f64,
            width: w,
            height: h,
        });
    }
    1
}

#[cfg(windows)]
pub fn enumerate_monitors() -> Vec<MonitorWorkArea> {
    let mut out = Vec::with_capacity(4);
    unsafe {
        let _ = EnumDisplayMonitors(
            std::ptr::null_mut(),
            std::ptr::null(),
            Some(enum_monitors_proc),
            (&mut out as *mut Vec<MonitorWorkArea>) as LPARAM,
        );
    }
    if out.is_empty() {
        out.push(get_primary_work_area());
    }
    out
}

#[cfg(not(windows))]
pub fn enumerate_monitors() -> Vec<MonitorWorkArea> {
    vec![MonitorWorkArea::from_size(1920, 1040)]
}

/// Resolve the work area of the monitor nearest to virtual-screen point `(px, py)`
/// (handles secondary monitors with negative X/Y coordinates).
#[cfg(windows)]
pub fn work_area_for_point(px: f64, py: f64) -> MonitorWorkArea {
    let pt = POINT {
        x: px.round() as i32,
        y: py.round() as i32,
    };
    unsafe {
        let hmon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        if !hmon.is_null() {
            let mut info: MONITORINFO = std::mem::zeroed();
            info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
            if GetMonitorInfoW(hmon, &mut info) != 0 {
                let rc = info.rcWork;
                return MonitorWorkArea {
                    left: rc.left as f64,
                    top: rc.top as f64,
                    width: (rc.right - rc.left).max(300) as f64,
                    height: (rc.bottom - rc.top).max(420) as f64,
                };
            }
        }
    }
    get_primary_work_area()
}

#[cfg(not(windows))]
pub fn work_area_for_point(_px: f64, _py: f64) -> MonitorWorkArea {
    MonitorWorkArea::from_size(1920, 1040)
}

/// Resolve the DPI scale factor (`1.0` = 96 DPI) for the monitor containing `(px, py)`.
#[cfg(windows)]
pub fn dpi_scale_for_point(px: f64, py: f64) -> f64 {
    let pt = POINT {
        x: px.round() as i32,
        y: py.round() as i32,
    };
    unsafe {
        let hmon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        if !hmon.is_null() {
            let mut dpi_x: u32 = 96;
            let mut dpi_y: u32 = 96;
            if GetDpiForMonitor(hmon, MDT_EFFECTIVE_DPI, &mut dpi_x, &mut dpi_y) == 0 && dpi_x > 0 {
                return (dpi_x as f64 / 96.0).clamp(0.5, 5.0);
            }
        }
    }
    1.0
}

#[cfg(not(windows))]
pub fn dpi_scale_for_point(_px: f64, _py: f64) -> f64 {
    1.0
}

/// Pure helper that picks the matching monitor from an explicit slice (used by unit tests & clamping).
pub fn select_monitor_for_point(monitors: &[MonitorWorkArea], px: f64, py: f64) -> MonitorWorkArea {
    if let Some(m) = monitors.iter().find(|m| {
        px >= m.left && px <= m.right() && py >= m.top && py <= m.bottom()
    }) {
        return *m;
    }
    monitors
        .iter()
        .copied()
        .min_by(|a, b| {
            let da = dist_sq_to_area(*a, px, py);
            let db = dist_sq_to_area(*b, px, py);
            da.total_cmp(&db)
        })
        .unwrap_or(MonitorWorkArea {
            left: 0.0,
            top: 0.0,
            width: 1920.0,
            height: 1040.0,
        })
}

fn dist_sq_to_area(area: MonitorWorkArea, px: f64, py: f64) -> f64 {
    let cx = px.clamp(area.left, area.right());
    let cy = py.clamp(area.top, area.bottom());
    let dx = px - cx;
    let dy = py - cy;
    dx * dx + dy * dy
}

#[cfg(windows)]
pub fn get_primary_work_area() -> MonitorWorkArea {
    let mut rc = RECT {
        left: 0,
        top: 0,
        right: 1920,
        bottom: 1040,
    };
    unsafe {
        let _ = SystemParametersInfoW(SPI_GETWORKAREA, 0, (&mut rc as *mut RECT) as *mut c_void, 0);
    }
    MonitorWorkArea {
        left: rc.left as f64,
        top: rc.top as f64,
        width: (rc.right - rc.left).max(300) as f64,
        height: (rc.bottom - rc.top).max(420) as f64,
    }
}

#[cfg(not(windows))]
pub fn get_primary_work_area() -> MonitorWorkArea {
    MonitorWorkArea::from_size(1920, 1040)
}

#[cfg(windows)]
pub fn is_parent_alive(pid: u32) -> bool {
    if pid == 0 {
        return true;
    }
    unsafe {
        let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if h.is_null() {
            return false;
        }
        let mut code: u32 = 0;
        let ok = GetExitCodeProcess(h, &mut code) != 0;
        CloseHandle(h);
        ok && code == STILL_ACTIVE
    }
}

#[cfg(not(windows))]
pub fn is_parent_alive(_pid: u32) -> bool {
    true
}

#[cfg(windows)]
pub fn query_windows_game_mode() -> bool {
    unsafe {
        let mut state: i32 = 0;
        let hr = SHQueryUserNotificationState(&mut state);
        if hr == 0 && state == QUNS_RUNNING_D3D_FULL_SCREEN {
            let fg = GetForegroundWindow();
            if !fg.is_null() {
                let title = read_window_title(fg).to_ascii_lowercase();
                if title.contains("capri") {
                    return false;
                }
            }
            return true;
        }
    }
    false
}

#[cfg(not(windows))]
pub fn query_windows_game_mode() -> bool {
    false
}

#[cfg(windows)]
fn read_window_title(hwnd: HWND) -> String {
    unsafe {
        let len = GetWindowTextLengthW(hwnd);
        if len <= 0 {
            return String::new();
        }
        let mut buf = vec![0u16; (len as usize) + 1];
        let got = GetWindowTextW(hwnd, buf.as_mut_ptr(), buf.len() as i32);
        if got <= 0 {
            return String::new();
        }
        String::from_utf16_lossy(&buf[..got as usize])
    }
}

#[cfg(windows)]
fn read_window_class(hwnd: HWND) -> String {
    unsafe {
        let mut buf = [0u16; 128];
        let got = GetClassNameW(hwnd, buf.as_mut_ptr(), buf.len() as i32);
        if got <= 0 {
            return String::new();
        }
        String::from_utf16_lossy(&buf[..got as usize])
    }
}

#[cfg(windows)]
struct EnumCtx {
    own_hwnd: HWND,
    own_pid: u32,
    parent_pid: u32,
    monitors: Vec<MonitorWorkArea>,
    occluders: Vec<(f64, f64, f64, f64)>,
    shelves: Vec<LandingSurface>,
}

#[cfg(windows)]
unsafe extern "system" fn enum_windows_proc(hwnd: HWND, lparam: LPARAM) -> BOOL {
    let ctx = &mut *(lparam as *mut EnumCtx);
    if hwnd == ctx.own_hwnd || IsWindowVisible(hwnd) == 0 || IsIconic(hwnd) != 0 {
        return 1;
    }

    let mut pid: u32 = 0;
    GetWindowThreadProcessId(hwnd, &mut pid);
    if pid == ctx.own_pid {
        return 1;
    }

    let ex_style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE) as u32;
    if (ex_style & (WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE)) != 0 {
        return 1;
    }

    let mut cloaked: u32 = 0;
    let _ = DwmGetWindowAttribute(
        hwnd,
        DWMWA_CLOAKED as u32,
        (&mut cloaked as *mut u32) as *mut c_void,
        std::mem::size_of::<u32>() as u32,
    );
    if cloaked != 0 {
        return 1;
    }

    let cls = read_window_class(hwnd);
    let title = read_window_title(hwnd);
    let is_cyberdeck = is_cyberdeck_window(&title);
    if ctx.parent_pid != 0 && pid == ctx.parent_pid && !is_cyberdeck {
        return 1;
    }
    if is_excluded_shelf_window(&title, &cls, ex_style) {
        return 1;
    }

    let mut rc = RECT {
        left: 0,
        top: 0,
        right: 0,
        bottom: 0,
    };
    let hr = DwmGetWindowAttribute(
        hwnd,
        DWMWA_EXTENDED_FRAME_BOUNDS as u32,
        (&mut rc as *mut RECT) as *mut c_void,
        std::mem::size_of::<RECT>() as u32,
    );
    if hr != 0 && GetWindowRect(hwnd, &mut rc) == 0 {
        return 1;
    }

    let mut x0 = rc.left as f64;
    let mut y0 = rc.top as f64;
    let mut x1 = rc.right as f64;
    let y1 = rc.bottom as f64;
    if is_cyberdeck {
        // Account for MainWindow's 6 DIP outer shadow margin so Capri sits flush on the neon top edge.
        let pad = 6.0 * dpi_scale_for_point((x0 + x1) * 0.5, (y0 + y1) * 0.5);
        x0 += pad;
        x1 -= pad;
        y0 += pad;
    }
    let w = x1 - x0;
    let h = y1 - y0;
    if w < 160.0 || h < 120.0 {
        return 1;
    }

    let mid_x = (x0 + x1) * 0.5;
    let mon = select_monitor_for_point(&ctx.monitors, mid_x, (y0 + y1) * 0.5);

    // Top edge must leave enough headroom on the window's own monitor for Capri to perch visibly
    let valid_top = y0 >= (mon.top + 60.0) && y0 <= (mon.bottom() - 80.0);

    if valid_top {
        let occluded = ctx
            .occluders
            .iter()
            .any(|&(ox0, oy0, ox1, oy1)| mid_x >= ox0 && mid_x <= ox1 && y0 >= oy0 && y0 <= oy1);
        if !occluded {
            let prio = 100 - (ctx.shelves.len() as i32);
            ctx.shelves.push(LandingSurface {
                kind: SurfaceKind::WindowTop,
                hwnd: hwnd as isize,
                x_min: x0.max(mon.left),
                x_max: x1.min(mon.right()),
                y: y0,
                priority: prio,
            });
        }
    }

    ctx.occluders.push((x0, y0, x1, y1));
    if ctx.shelves.len() >= 24 {
        return 0;
    }
    1
}

#[cfg(windows)]
pub fn enumerate_window_shelves(
    own_hwnd: HWND,
    parent_pid: u32,
    monitors: &[MonitorWorkArea],
) -> Vec<LandingSurface> {
    let mons = if monitors.is_empty() {
        enumerate_monitors()
    } else {
        monitors.to_vec()
    };
    let mut ctx = EnumCtx {
        own_hwnd,
        own_pid: std::process::id(),
        parent_pid,
        monitors: mons,
        occluders: Vec::with_capacity(24),
        shelves: Vec::with_capacity(24),
    };
    unsafe {
        let _ = EnumWindows(Some(enum_windows_proc), (&mut ctx as *mut EnumCtx) as LPARAM);
    }
    ctx.shelves
}

#[cfg(not(windows))]
pub fn enumerate_window_shelves(
    _own_hwnd: isize,
    _parent_pid: u32,
    _monitors: &[MonitorWorkArea],
) -> Vec<LandingSurface> {
    Vec::new()
}

#[cfg(windows)]
pub fn query_single_window_shelf(hwnd_raw: isize, monitors: &[MonitorWorkArea]) -> Option<LandingSurface> {
    if hwnd_raw == 0 {
        return None;
    }
    let hwnd = hwnd_raw as HWND;
    unsafe {
        if IsWindowVisible(hwnd) == 0 || IsIconic(hwnd) != 0 {
            return None;
        }
        let mut cloaked: u32 = 0;
        let _ = DwmGetWindowAttribute(
            hwnd,
            DWMWA_CLOAKED as u32,
            (&mut cloaked as *mut u32) as *mut c_void,
            std::mem::size_of::<u32>() as u32,
        );
        if cloaked != 0 {
            return None;
        }
        let mut rc = RECT {
            left: 0,
            top: 0,
            right: 0,
            bottom: 0,
        };
        let hr = DwmGetWindowAttribute(
            hwnd,
            DWMWA_EXTENDED_FRAME_BOUNDS as u32,
            (&mut rc as *mut RECT) as *mut c_void,
            std::mem::size_of::<RECT>() as u32,
        );
        if hr != 0 && GetWindowRect(hwnd, &mut rc) == 0 {
            return None;
        }
        let mut x0 = rc.left as f64;
        let mut y0 = rc.top as f64;
        let mut x1 = rc.right as f64;
        let y1 = rc.bottom as f64;
        let title = read_window_title(hwnd);
        if is_cyberdeck_window(&title) {
            let pad = 6.0 * dpi_scale_for_point((x0 + x1) * 0.5, (y0 + y1) * 0.5);
            x0 += pad;
            x1 -= pad;
            y0 += pad;
        }
        if (x1 - x0) < 160.0 || (y1 - y0) < 120.0 {
            return None;
        }
        let mon = select_monitor_for_point(monitors, (x0 + x1) * 0.5, (y0 + y1) * 0.5);
        if y0 < (mon.top + 60.0) || y0 > (mon.bottom() - 80.0) {
            return None;
        }
        Some(LandingSurface {
            kind: SurfaceKind::WindowTop,
            hwnd: hwnd_raw,
            x_min: x0.max(mon.left),
            x_max: x1.min(mon.right()),
            y: y0,
            priority: 100,
        })
    }
}

#[cfg(not(windows))]
pub fn query_single_window_shelf(_hwnd_raw: isize, _monitors: &[MonitorWorkArea]) -> Option<LandingSurface> {
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn selects_secondary_monitor_with_negative_coordinates() {
        let monitors = vec![
            MonitorWorkArea {
                left: -1920.0,
                top: -120.0,
                width: 1920.0,
                height: 1040.0,
            },
            MonitorWorkArea {
                left: 0.0,
                top: 0.0,
                width: 2560.0,
                height: 1400.0,
            },
        ];
        let left_mon = select_monitor_for_point(&monitors, -800.0, 300.0);
        assert_eq!(left_mon.left, -1920.0);
        assert_eq!(left_mon.top, -120.0);

        let right_mon = select_monitor_for_point(&monitors, 1200.0, 600.0);
        assert_eq!(right_mon.left, 0.0);
        assert_eq!(right_mon.width, 2560.0);
    }

    #[test]
    fn excludes_capri_surfaces_and_topmost_overlays_from_shelves() {
        assert!(is_excluded_shelf_window("Capri Companion", "HwndWrapper", 0));
        assert!(is_excluded_shelf_window("Capri Menu", "HwndWrapper", 0));
        assert!(is_excluded_shelf_window("Capri Quick Ask", "HwndWrapper", 0));
        assert!(is_excluded_shelf_window("Capri Quick Actions", "HwndWrapper", 0));
        assert!(is_excluded_shelf_window("Capri Settings", "HwndWrapper", 0));
        assert!(!is_excluded_shelf_window("Capri Cyberdeck", "HwndWrapper", 0));
        assert!(is_cyberdeck_window("Capri Cyberdeck"));
        assert!(is_excluded_shelf_window("Some Overlay", "CustomClass", WS_EX_TOPMOST));
        assert!(is_excluded_shelf_window("Tooltip", "CustomClass", WS_EX_TOOLWINDOW));
        assert!(is_excluded_shelf_window("Popup", "CustomClass", WS_EX_NOACTIVATE));
        assert!(is_excluded_shelf_window("   ", "Chrome_WidgetWin_1", 0));
        assert!(is_excluded_shelf_window("Program Manager", "Progman", 0));

        assert!(!is_excluded_shelf_window("Visual Studio Code", "Chrome_WidgetWin_1", 0));
        assert!(!is_excluded_shelf_window("Mozilla Firefox", "MozillaWindowClass", 0));
    }
}
