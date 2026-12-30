//! Native Windows 11 `WS_EX_LAYERED` 2D desktop avatar overlay window.
//!
//! Uses a persistent 300x420 top-down BGRA32 DIBSection + `UpdateLayeredWindow`
//! for hardware-composited per-pixel alpha, zero Qt overhead, and ~10-20 MB RSS.

#![cfg(windows)]

use std::ffi::c_void;
use std::ptr::{null, null_mut};
use std::sync::atomic::{AtomicBool, AtomicIsize, Ordering};
use std::sync::mpsc::{self, Receiver};
use std::sync::Arc;
use std::time::{Duration, Instant};

use tiny_skia::Pixmap;
use windows_sys::Win32::Foundation::{CloseHandle, HANDLE, HWND, LPARAM, LRESULT, POINT, SIZE, WPARAM};
use windows_sys::Win32::Graphics::Gdi::{
    CreateCompatibleDC, CreateDIBSection, DeleteDC, DeleteObject, SelectObject, AC_SRC_ALPHA,
    AC_SRC_OVER, BITMAPINFO, BITMAPINFOHEADER, BI_RGB, BLENDFUNCTION, DIB_RGB_COLORS, HBITMAP,
    HDC, HGDIOBJ,
};
use windows_sys::Win32::System::LibraryLoader::{GetModuleHandleW, GetProcAddress, LoadLibraryW};
use windows_sys::Win32::System::Threading::{
    CreateWaitableTimerExW, SetWaitableTimer, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
    TIMER_ALL_ACCESS,
};
use windows_sys::Win32::UI::HiDpi::{
    SetProcessDpiAwarenessContext, DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2,
};
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, ReleaseCapture, SetCapture, VK_SHIFT,
};
use windows_sys::Win32::UI::Shell::{DragAcceptFiles, DragFinish, DragQueryFileW, HDROP};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    AppendMenuW, CreatePopupMenu, CreateWindowExW, DefWindowProcW, DestroyMenu, DestroyWindow,
    DispatchMessageW, GetCursorPos, GetWindowLongPtrW, LoadCursorW, MsgWaitForMultipleObjects,
    PeekMessageW, PostMessageW, PostQuitMessage, RegisterClassExW, SetCursor, SetForegroundWindow,
    SetWindowLongPtrW, SetWindowPos, TrackPopupMenuEx, TranslateMessage, UpdateLayeredWindow,
    GWLP_USERDATA, GWL_EXSTYLE, HWND_BOTTOM, HWND_NOTOPMOST, HWND_TOPMOST, IDC_HAND, IDC_SIZEALL,
    MF_CHECKED, MF_POPUP, MF_SEPARATOR, MF_STRING, MSG, PM_REMOVE, QS_ALLINPUT, SWP_NOACTIVATE,
    SWP_NOMOVE, SWP_NOSIZE, SWP_NOZORDER, TPM_BOTTOMALIGN, TPM_LEFTALIGN, TPM_RETURNCMD,
    ULW_ALPHA, WM_APP, WM_CANCELMODE, WM_CAPTURECHANGED, WM_DESTROY, WM_DROPFILES, WM_LBUTTONDOWN,
    WM_LBUTTONUP, WM_MOUSEMOVE, WM_QUIT, WM_RBUTTONUP, WM_SETCURSOR, WM_WINDOWPOSCHANGING,
    WINDOWPOS, WNDCLASSEXW, WS_EX_LAYERED, WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW, WS_EX_TOPMOST,
    WS_EX_TRANSPARENT, WS_POPUP, WS_VISIBLE,
};

use crate::physics::{AvatarPhysics2D, LandingSurface, MonitorWorkArea, PhysicsState, SurfaceKind};
use crate::protocol::{AvatarLayer, IpcCommand};
use crate::renderer::{rgba_to_bgra_into, AvatarRenderer, AvatarVisualState, LocomotionRequest, CANVAS_H, CANVAS_W};
use crate::sprites::SpriteStore;
use crate::win32_ipc::{send_cyberdeck_command, DesktopEventSender};
use crate::win32_shelves::{
    dpi_scale_for_point, enumerate_monitors, enumerate_window_shelves, get_primary_work_area,
    is_parent_alive, query_single_window_shelf, query_windows_game_mode, work_area_for_point,
};

pub const WM_APP_IPC: u32 = WM_APP + 1;

enum ProbeEvent {
    FullSnapshot {
        monitors: Vec<MonitorWorkArea>,
        shelves: Vec<LandingSurface>,
        game_mode: bool,
        parent_dead: bool,
    },
    PerchUpdate {
        hwnd: isize,
        surface: Option<LandingSurface>,
    },
}

// Context menu command IDs
const CMD_OPEN_CHAT: u32 = 1001;
const CMD_QUICK_ASK: u32 = 1002;
const CMD_OPEN_RELIC: u32 = 1003;
const CMD_VOICE: u32 = 1004;
const CMD_REGION: u32 = 1005;
const CMD_TELEPORT_WINDOW: u32 = 1006;
const CMD_TOGGLE_PEEK: u32 = 1007;
const CMD_OPEN_SETTINGS: u32 = 1008;
const CMD_POSE_NORMAL: u32 = 1010;
const CMD_POSE_PERCH: u32 = 1011;
const CMD_POSE_PERCH_MUSIC: u32 = 1012;
const CMD_POSE_SLEEP: u32 = 1014;
const CMD_LAYER_TOPMOST: u32 = 1020;
const CMD_LAYER_NORMAL: u32 = 1021;
const CMD_LAYER_DESKTOP: u32 = 1022;
const CMD_TOGGLE_PHYSICS: u32 = 1030;
const CMD_TOGGLE_AUTONOMOUS: u32 = 1034;
const CMD_TOGGLE_GAMEMODE: u32 = 1031;
const CMD_GO_HOME: u32 = 1032;
const CMD_TOGGLE_PIN: u32 = 1033;
const CMD_QUIT: u32 = 1099;

fn to_wide_null(s: &str) -> Vec<u16> {
    let mut v: Vec<u16> = s.encode_utf16().collect();
    v.push(0);
    v
}

unsafe fn enable_win32_dark_menus(hwnd: HWND) {
    let lib_name = to_wide_null("uxtheme.dll");
    let uxtheme = LoadLibraryW(lib_name.as_ptr());
    if uxtheme.is_null() {
        return;
    }
    type SetPreferredAppModeFn = unsafe extern "system" fn(i32) -> i32;
    type AllowDarkModeForWindowFn = unsafe extern "system" fn(HWND, i32) -> i32;
    type FlushMenuThemesFn = unsafe extern "system" fn();

    if let Some(proc_addr) = GetProcAddress(uxtheme, 135usize as *const u8) {
        let f: SetPreferredAppModeFn = std::mem::transmute::<_, SetPreferredAppModeFn>(proc_addr);
        f(2);
    }
    if let Some(proc_addr) = GetProcAddress(uxtheme, 133usize as *const u8) {
        let f: AllowDarkModeForWindowFn =
            std::mem::transmute::<_, AllowDarkModeForWindowFn>(proc_addr);
        f(hwnd, 1);
    }
    if let Some(proc_addr) = GetProcAddress(uxtheme, 136usize as *const u8) {
        let f: FlushMenuThemesFn = std::mem::transmute::<_, FlushMenuThemesFn>(proc_addr);
        f();
    }
}

struct DibSurface {
    hdc: HDC,
    hbmp: HBITMAP,
    old_obj: HGDIOBJ,
    bits: *mut u8,
    byte_len: usize,
}

impl DibSurface {
    fn new(w: u32, h: u32) -> Option<Self> {
        unsafe {
            let hdc = CreateCompatibleDC(null_mut());
            if hdc.is_null() {
                return None;
            }
            let bmi = BITMAPINFO {
                bmiHeader: BITMAPINFOHEADER {
                    biSize: std::mem::size_of::<BITMAPINFOHEADER>() as u32,
                    biWidth: w as i32,
                    biHeight: -(h as i32), // top-down DIB
                    biPlanes: 1,
                    biBitCount: 32,
                    biCompression: BI_RGB,
                    biSizeImage: 0,
                    biXPelsPerMeter: 0,
                    biYPelsPerMeter: 0,
                    biClrUsed: 0,
                    biClrImportant: 0,
                },
                bmiColors: [std::mem::zeroed()],
            };
            let mut bits: *mut c_void = null_mut();
            let hbmp = CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &mut bits, null_mut(), 0);
            if hbmp.is_null() || bits.is_null() {
                DeleteDC(hdc);
                return None;
            }
            let old_obj = SelectObject(hdc, hbmp as HGDIOBJ);
            Some(Self {
                hdc,
                hbmp,
                old_obj,
                bits: bits as *mut u8,
                byte_len: (w as usize) * (h as usize) * 4,
            })
        }
    }

    fn as_slice_mut(&mut self) -> &mut [u8] {
        unsafe { std::slice::from_raw_parts_mut(self.bits, self.byte_len) }
    }
}

impl Drop for DibSurface {
    fn drop(&mut self) {
        unsafe {
            if !self.hdc.is_null() {
                if !self.old_obj.is_null() {
                    SelectObject(self.hdc, self.old_obj);
                }
                if !self.hbmp.is_null() {
                    DeleteObject(self.hbmp as HGDIOBJ);
                }
                DeleteDC(self.hdc);
            }
        }
    }
}

pub struct OverlayRunOptions {
    pub cyberdeck_pipe: String,
    pub parent_pid: u32,
    pub initial_layer: AvatarLayer,
    pub initial_lang: String,
}

struct OverlayApp {
    hwnd: HWND,
    dib: DibSurface,
    pixmap: Pixmap,
    applied_scale: f32,
    renderer: AvatarRenderer,
    sprites: SpriteStore,
    visual: AvatarVisualState,
    physics: AvatarPhysics2D,
    work_area: MonitorWorkArea,
    monitors: Vec<MonitorWorkArea>,
    shelves: Vec<LandingSurface>,
    ipc_rx: Receiver<IpcCommand>,
    probe_rx: Receiver<ProbeEvent>,
    perched_hwnd_shared: Arc<AtomicIsize>,
    cyberdeck_pipe: String,
    desktop_tx: DesktopEventSender,
    last_bounds_sent_at: Instant,
    last_bounds_sig: (i32, i32, i32, i32, i32, i32, i32, bool, u8),

    epoch: Instant,
    dragging: bool,
    drag_start_pt: (i32, i32),
    drag_moved: bool,
    drag_offset_x: f64,
    drag_offset_y: f64,
    last_frame_at: Instant,
    click_through_active: bool,
}

impl OverlayApp {
    fn now_secs(&self) -> f64 {
        self.epoch.elapsed().as_secs_f64()
    }
    fn apply_layer(&self, layer: AvatarLayer) {
        let insert_after = match layer {
            AvatarLayer::Topmost => HWND_TOPMOST,
            AvatarLayer::Normal => HWND_NOTOPMOST,
            AvatarLayer::Desktop => HWND_BOTTOM,
        };
        unsafe {
            SetWindowPos(
                self.hwnd,
                insert_after,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            );
        }
    }

    fn sync_click_through(&mut self, enable: bool) {
        if self.click_through_active == enable {
            return;
        }
        self.click_through_active = enable;
        unsafe {
            let mut ex = GetWindowLongPtrW(self.hwnd, GWL_EXSTYLE) as u32;
            if enable {
                ex |= WS_EX_TRANSPARENT;
            } else {
                ex &= !WS_EX_TRANSPARENT;
            }
            SetWindowLongPtrW(self.hwnd, GWL_EXSTYLE, ex as isize);
            SetWindowPos(
                self.hwnd,
                null_mut(),
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE,
            );
        }
    }

    fn target_frame_period(&self) -> Duration {
        if self.visual.power_saver_active {
            Duration::from_millis(250)
        } else if self.dragging || self.visual.needs_high_fps(&self.physics) {
            Duration::from_micros(16_667) // Exact 60.0 FPS via high-resolution waitable timer
        } else {
            Duration::from_micros(33_333) // Exact 30.0 FPS in calm idle (zero 1.5-tick alternation)
        }
    }

    fn sync_perched_hwnd_atomic(&self) {
        let hwnd = if self.physics.perched && !self.dragging {
            self.physics
                .active_surface
                .as_ref()
                .map(|s| s.hwnd)
                .unwrap_or(0)
        } else {
            0
        };
        self.perched_hwnd_shared.store(hwnd, Ordering::Release);
    }

    fn win_w(&self) -> u32 {
        ((CANVAS_W as f32) * self.applied_scale).round().max(120.0) as u32
    }

    fn win_h(&self) -> u32 {
        ((CANVAS_H as f32) * self.applied_scale).round().max(180.0) as u32
    }

    fn apply_scale(&mut self, new_scale: f32) {
        let s = new_scale.clamp(0.65, 1.35);
        if (s - self.applied_scale).abs() <= 0.005 {
            return;
        }
        let old_w = self.physics.avatar_w;
        let old_h = self.physics.avatar_h;
        let new_w = ((CANVAS_W as f32) * s).round().max(120.0) as u32;
        let new_h = ((CANVAS_H as f32) * s).round().max(180.0) as u32;

        let Some(new_dib) = DibSurface::new(new_w, new_h) else {
            return;
        };
        let Some(new_pixmap) = Pixmap::new(new_w, new_h) else {
            return;
        };

        self.dib = new_dib;
        self.pixmap = new_pixmap;
        self.applied_scale = s;
        self.sprites.set_target_scale(s);

        self.physics.avatar_w = new_w as f64;
        self.physics.avatar_h = new_h as f64;
        self.physics.cfg.perch_seat_offset = 112.0 * (s as f64);
        self.physics.cfg.edge_pad_x = 52.0 * (s as f64);
        self.physics.cfg.edge_pad_top = 74.0 * (s as f64);
        self.physics.cfg.perch_pad_top = 190.0 * (s as f64);
        self.physics.reposition_after_scale(old_w, old_h, self.work_area);
        self.maybe_emit_bounds(true);
    }

    fn refresh_active_monitor(&mut self) {
        let cx = self.physics.x + self.physics.avatar_w * 0.5;
        let cy = self.physics.y + self.physics.avatar_h * 0.5;
        self.work_area = work_area_for_point(cx, cy);
    }

    fn avatar_state_code_and_wire(&self) -> (u8, &'static str) {
        if self.visual.is_teleporting() {
            (7, "teleporting")
        } else if self.visual.peeking {
            (8, "peeking")
        } else {
            match self.physics.state {
                PhysicsState::Idle => (1, "idle"),
                PhysicsState::Grabbed => (2, "grabbed"),
                PhysicsState::Falling => (3, "falling"),
                PhysicsState::Landing => (4, "landing"),
                PhysicsState::WallSplat => (5, "wall_splat"),
                PhysicsState::Gliding => (6, "gliding"),
            }
        }
    }

    fn emit_interaction(&self, kind: &str, intensity: Option<f64>) {
        let line = match intensity {
            Some(v) if v.is_finite() => format!(
                r#"{{"v":1,"cmd":"avatar_interaction","interaction":"{kind}","intensity":{:.3}}}"#,
                v.max(0.0)
            ),
            _ => format!(r#"{{"v":1,"cmd":"avatar_interaction","interaction":"{kind}"}}"#),
        };
        self.desktop_tx.try_send_line(line);
    }

    fn emit_dropped_files(&self, files: Vec<String>) {
        if files.is_empty() {
            return;
        }
        let payload = serde_json::json!({
            "v": 1,
            "cmd": "avatar_drop_files",
            "files": files,
        });
        if let Ok(line) = serde_json::to_string(&payload) {
            if line.len() < 65_536 {
                self.desktop_tx.try_send_line(line);
            }
        }
    }

    fn maybe_emit_bounds(&mut self, force: bool) {
        let (code, state_wire) = self.avatar_state_code_and_wire();
        let x = self.physics.x.round() as i32;
        let y = self.physics.y.round() as i32;
        let wl = self.work_area.left.round() as i32;
        let wt = self.work_area.top.round() as i32;
        let ww = (self.work_area.width.round() as i32).max(1);
        let wh = (self.work_area.height.round() as i32).max(1);
        let cx = self.physics.x + self.physics.avatar_w * 0.5;
        let cy = self.physics.y + self.physics.avatar_h * 0.5;
        let dpi_scale = dpi_scale_for_point(cx, cy);
        let dpi_pct = (dpi_scale * 100.0).round() as i32;
        let ww_av = self.win_w();
        let wh_av = self.win_h();
        let sig = (x, y, wl, wt, ww, wh, dpi_pct ^ ((ww_av as i32) << 16), self.physics.perched, code);
        if !force && (sig == self.last_bounds_sig || self.last_bounds_sent_at.elapsed() < Duration::from_millis(80)) {
            return;
        }
        self.last_bounds_sig = sig;
        self.last_bounds_sent_at = Instant::now();
        let perched_str = if self.physics.perched { "true" } else { "false" };
        let line = format!(
            r#"{{"v":1,"cmd":"avatar_bounds","x":{x},"y":{y},"width":{w},"height":{h},"work_left":{wl},"work_top":{wt},"work_width":{ww},"work_height":{wh},"avatar_state":"{state_wire}","perched":{perched_str},"dpi_scale":{dpi_scale:.3}}}"#,
            w = ww_av,
            h = wh_av,
        );
        self.desktop_tx.try_send_line(line);
    }

    fn emit_open_avatar_menu(&self) {
        let mut pt = POINT { x: 0, y: 0 };
        unsafe {
            GetCursorPos(&mut pt);
        }
        let area = work_area_for_point(pt.x as f64, pt.y as f64);
        let dpi_scale = dpi_scale_for_point(pt.x as f64, pt.y as f64);
        let wl = area.left.round() as i32;
        let wt = area.top.round() as i32;
        let ww = (area.width.round() as i32).max(1);
        let wh = (area.height.round() as i32).max(1);
        let pose = match self.visual.pose.as_str() {
            "normal" | "perch" | "perch_music" | "sleep" => self.visual.pose.as_str(),
            _ => "normal",
        };
        let layer = self.visual.avatar_layer.as_str();
        let b = |v: bool| if v { "true" } else { "false" };
        let line = format!(
            r#"{{"v":1,"cmd":"open_avatar_menu","x":{x},"y":{y},"work_left":{wl},"work_top":{wt},"work_width":{ww},"work_height":{wh},"dpi_scale":{dpi_scale:.3},"pinned":{pin},"physics_enabled":{phys},"autonomous_life":{auto_l},"game_mode":{gm},"peeking":{pk},"pose":"{pose}","avatar_layer":"{layer}"}}"#,
            x = pt.x,
            y = pt.y,
            pin = b(self.physics.pinned),
            phys = b(self.physics.physics_enabled),
            auto_l = b(self.visual.autonomous_life_enabled),
            gm = b(self.visual.power_saver_active),
            pk = b(self.visual.peeking),
        );
        self.desktop_tx.try_send_line(line);
    }

    fn clear_peek_if_active(&mut self) {
        if self.visual.peeking {
            self.visual.peeking = false;
            self.visual.pre_peek_pos = None;
            self.physics.peeking_edge_clamp = false;
            self.emit_interaction("peek_out", Some(1.0));
            self.maybe_emit_bounds(true);
        } else {
            self.visual.pre_peek_pos = None;
            self.physics.peeking_edge_clamp = false;
        }
    }

    fn execute_teleport_window(&mut self) {
        self.clear_peek_if_active();
        self.visual.follow_cursor = false;
        let cur_hwnd = self
            .physics
            .active_surface
            .as_ref()
            .filter(|s| s.kind == SurfaceKind::WindowTop)
            .map(|s| s.hwnd)
            .unwrap_or(0);
        let cur_x = self.physics.x;
        let cur_y = self.physics.y;

        let candidates: Vec<&LandingSurface> = self
            .shelves
            .iter()
            .filter(|s| {
                if s.kind != SurfaceKind::WindowTop || (cur_hwnd != 0 && s.hwnd == cur_hwnd) {
                    return false;
                }
                if (s.x_max - s.x_min) < 180.0 {
                    return false;
                }
                let av_w = self.physics.avatar_w;
                let cand_x = s.clamp_avatar_x(
                    s.x_min + (s.x_max - s.x_min - av_w) * 0.5,
                    av_w,
                );
                let cand_area = work_area_for_point(s.x_min + (s.x_max - s.x_min) * 0.5, s.y);
                if s.y < cand_area.top + 140.0 || s.y > cand_area.bottom() - 120.0 {
                    return false;
                }
                let cand_y = self.physics.y_for_surface(s, cand_area);
                let dist = ((cand_x - cur_x).powi(2) + (cand_y - cur_y).powi(2)).sqrt();
                dist >= 120.0
            })
            .collect();

        if !candidates.is_empty() {
            let pick = ((self.visual.next_rand_f32() * candidates.len() as f32) as usize)
                .min(candidates.len() - 1);
            let shelf = candidates[pick].clone();
            let target_area = work_area_for_point(
                shelf.x_min + (shelf.x_max - shelf.x_min) * 0.5,
                shelf.y,
            );
            let av_w = self.physics.avatar_w;
            let tx = shelf.clamp_avatar_x(
                shelf.x_min + (shelf.x_max - shelf.x_min - av_w) * 0.5,
                av_w,
            );
            let ty = self.physics.y_for_surface(&shelf, target_area);
            self.work_area = target_area;
            self.visual.start_teleport(
                tx,
                ty,
                Some(shelf),
                &mut self.physics,
                &mut self.sprites,
            );
            return;
        }

        // No real open windows available: never teleport into empty mid-air.
        if cur_hwnd != 0 {
            let (hx, hy) = self.physics.home_position(self.work_area);
            self.visual.start_teleport(
                hx,
                hy,
                None,
                &mut self.physics,
                &mut self.sprites,
            );
        } else {
            self.visual.trigger_glitch(&mut self.sprites);
            self.physics.scale_x = 1.08;
            self.physics.scale_y = 0.92;
        }
    }

    fn execute_peek(&mut self, desired: Option<bool>) {
        let target_peek = desired.unwrap_or(!self.visual.peeking);
        if target_peek == self.visual.peeking {
            return;
        }
        if target_peek {
            self.visual.wake_up(&mut self.sprites);
            self.visual.follow_cursor = false;
            self.visual.pre_peek_pos = Some((self.physics.x, self.physics.y));
            let av_w = self.physics.avatar_w;
            let av_h = self.physics.avatar_h;
            let center_x = self.physics.x + av_w * 0.5;
            let dist_left = (center_x - self.work_area.left).abs();
            let dist_right = (self.work_area.right() - center_x).abs();
            self.visual.peek_side_right = dist_right <= dist_left;

            let tx = if self.visual.peek_side_right {
                self.work_area.right() - av_w * 0.55
            } else {
                self.work_area.left - av_w * 0.45
            };
            let min_y = self.work_area.top + 24.0;
            let max_y = (self.work_area.bottom() - av_h + 2.0).max(min_y);
            let ty = self.physics.y.clamp(min_y, max_y);

            self.visual.peeking = true;
            self.physics.glide_to(tx, ty);
            self.physics.peeking_edge_clamp = true;
            self.physics.pinned = true;
            self.emit_interaction("peek_in", Some(1.0));
            self.maybe_emit_bounds(true);
        } else {
            self.visual.peeking = false;
            self.visual.follow_cursor = false;
            self.physics.peeking_edge_clamp = false;
            self.physics.pinned = false;
            let (tx, ty) = self
                .visual
                .pre_peek_pos
                .take()
                .unwrap_or_else(|| self.physics.home_position(self.work_area));
            self.physics.glide_to(tx, ty);
            self.emit_interaction("peek_out", Some(1.0));
            self.maybe_emit_bounds(true);
        }
    }

    fn process_pending_locomotion(&mut self) {
        while let Some(req) = self.visual.pending_locomotion.take() {
            match req {
                LocomotionRequest::Home => {
                    self.clear_peek_if_active();
                    let (hx, hy) = self.physics.home_position(self.work_area);
                    self.physics.glide_to(hx, hy);
                }
                LocomotionRequest::Come {
                    target_x,
                    target_y,
                    respect_pin,
                } => {
                    if self.visual.power_saver_active
                        || (respect_pin && (self.physics.pinned || self.visual.peeking))
                    {
                        return;
                    }
                    self.clear_peek_if_active();
                    let mut pt = POINT { x: 0, y: 0 };
                    unsafe {
                        GetCursorPos(&mut pt);
                    }
                    let av_w = self.physics.avatar_w;
                    let av_h = self.physics.avatar_h;
                    let tx = target_x.unwrap_or(pt.x as f64 - av_w * 0.5);
                    let ty = target_y.unwrap_or(pt.y as f64 - av_h * 0.5);
                    self.work_area = work_area_for_point(
                        tx + av_w * 0.5,
                        ty + av_h * 0.5,
                    );
                    self.physics.glide_to(tx, ty);
                }
                LocomotionRequest::Teleport { target_x, target_y } => {
                    self.clear_peek_if_active();
                    let mut pt = POINT { x: 0, y: 0 };
                    unsafe {
                        GetCursorPos(&mut pt);
                    }
                    let av_w = self.physics.avatar_w;
                    let av_h = self.physics.avatar_h;
                    let raw_x = target_x.unwrap_or(pt.x as f64 - av_w * 0.5);
                    let raw_y = target_y.unwrap_or(pt.y as f64 - av_h * 0.5);
                    let area = work_area_for_point(
                        raw_x + av_w * 0.5,
                        raw_y + av_h * 0.5,
                    );
                    self.work_area = area;
                    let min_x = area.left - self.physics.cfg.edge_pad_x;
                    let max_x = (area.right() - av_w + self.physics.cfg.edge_pad_x).max(min_x);
                    let min_y = area.top - self.physics.cfg.edge_pad_top;
                    let max_y = (area.bottom() - av_h + 2.0).max(min_y);
                    self.visual.start_teleport(
                        raw_x.clamp(min_x, max_x),
                        raw_y.clamp(min_y, max_y),
                        None,
                        &mut self.physics,
                        &mut self.sprites,
                    );
                }
                LocomotionRequest::TeleportWindow => {
                    self.execute_teleport_window();
                }
                LocomotionRequest::Peek { enabled } => {
                    self.execute_peek(enabled);
                }
            }
        }
    }

    fn drain_ipc(&mut self) -> bool {
        let mut should_quit = false;
        while let Ok(cmd) = self.ipc_rx.try_recv() {
            let was_peeking = self.visual.peeking;
            let (q, layer_changed) =
                self.visual
                    .apply_ipc(cmd, &mut self.sprites, &mut self.physics);
            if q {
                should_quit = true;
            }
            if layer_changed {
                self.apply_layer(self.visual.avatar_layer);
            }
            if (self.visual.avatar_scale - self.applied_scale).abs() > 0.005 {
                self.apply_scale(self.visual.avatar_scale);
            }
            if was_peeking && !self.visual.peeking && self.visual.pending_locomotion.is_none() {
                self.emit_interaction("peek_out", Some(1.0));
                self.maybe_emit_bounds(true);
            }
            self.process_pending_locomotion();
        }
        self.sync_click_through(self.visual.power_saver_active);
        should_quit
    }

    fn drain_desktop_probe(&mut self, dt: f64) -> bool {
        let mut latest_full: Option<(Vec<MonitorWorkArea>, Vec<LandingSurface>, bool, bool)> = None;
        let mut latest_perch: Option<(isize, Option<LandingSurface>)> = None;

        while let Ok(ev) = self.probe_rx.try_recv() {
            match ev {
                ProbeEvent::FullSnapshot {
                    monitors,
                    shelves,
                    game_mode,
                    parent_dead,
                } => {
                    latest_full = Some((monitors, shelves, game_mode, parent_dead));
                }
                ProbeEvent::PerchUpdate { hwnd, surface } => {
                    latest_perch = Some((hwnd, surface));
                }
            }
        }

        if let Some((monitors, shelves, game_mode, parent_dead)) = latest_full {
            if parent_dead {
                return true;
            }
            self.monitors = monitors;
            self.shelves = shelves;
            self.refresh_active_monitor();
            if self.visual.apply_game_mode_probe(game_mode) {
                self.physics.game_mode = self.visual.power_saver_active;
                self.sync_click_through(self.visual.power_saver_active);
                self.present_frame();
            }
        }

        // Apply off-thread single-HWND perch update (ZERO DWM calls on the UI thread!)
        if let Some((hwnd, surface)) = latest_perch {
            if self.physics.perched && !self.dragging {
                let cur_hwnd = self
                    .physics
                    .active_surface
                    .as_ref()
                    .map(|s| s.hwnd)
                    .unwrap_or(0);
                if cur_hwnd == hwnd && hwnd != 0 {
                    self.physics.sync_perched_single(surface, self.work_area, dt);
                }
            }
        }
        false
    }

    fn tick_and_render(&mut self) -> bool {
        let now = Instant::now();
        let dt = now
            .duration_since(self.last_frame_at)
            .min(Duration::from_millis(50))
            .as_secs_f64();
        self.last_frame_at = now;

        if self.drain_ipc() || self.drain_desktop_probe(dt) {
            return true;
        }

        // If cursor-follow is enabled, steer gently toward cursor (multi-monitor aware)
        if self.visual.follow_cursor && !self.dragging && !self.visual.power_saver_active {
            let mut pt = POINT { x: 0, y: 0 };
            unsafe {
                GetCursorPos(&mut pt);
            }
            let target_x = pt.x as f64 - self.physics.avatar_w * 0.5;
            let target_y = pt.y as f64 - self.physics.avatar_h * 0.5;
            let dist = ((target_x - self.physics.x).powi(2) + (target_y - self.physics.y).powi(2)).sqrt();
            if dist > 90.0 {
                self.work_area = work_area_for_point(pt.x as f64, pt.y as f64);
                self.physics.glide_to(target_x, target_y);
            }
        }

        let ev = self.physics.step(dt, self.work_area, &self.shelves);
        if ev.wall_hit {
            if !self.visual.reduced_motion {
                self.visual.trigger_glitch(&mut self.sprites);
            }
            let intensity = (self.physics.vx.abs() / self.physics.cfg.max_throw_speed).clamp(0.1, 1.0);
            self.emit_interaction("wall_hit", Some(intensity));
        }
        self.sync_perched_hwnd_atomic();
        self.visual.tick(dt, &mut self.sprites, &mut self.physics);
        self.process_pending_locomotion();
        if self.visual.teleport_just_landed {
            self.visual.teleport_just_landed = false;
            self.sync_perched_hwnd_atomic();
            self.emit_interaction("teleport", Some(1.0));
            self.maybe_emit_bounds(true);
        } else {
            self.maybe_emit_bounds(false);
        }
        self.present_frame();
        false
    }

    fn present_frame(&mut self) {
        let pw = self.win_w() as f64;
        let vis_min = (self.work_area.left - self.physics.x).clamp(0.0, (pw - 100.0).max(0.0));
        let vis_max = (self.work_area.right() - self.physics.x)
            .clamp((vis_min + 100.0).min(pw), pw);
        self.visual.visible_x_min = vis_min as f32;
        self.visual.visible_x_max = vis_max as f32;
        self.renderer
            .render(&mut self.pixmap, &self.visual, &self.physics, &mut self.sprites);
        rgba_to_bgra_into(&self.pixmap, self.dib.as_slice_mut());

        let dst_pt = POINT {
            x: self.physics.x.round() as i32,
            y: self.physics.y.round() as i32,
        };
        let size = SIZE {
            cx: self.win_w() as i32,
            cy: self.win_h() as i32,
        };
        let src_pt = POINT { x: 0, y: 0 };
        let blend = BLENDFUNCTION {
            BlendOp: AC_SRC_OVER as u8,
            BlendFlags: 0,
            SourceConstantAlpha: 255,
            AlphaFormat: AC_SRC_ALPHA as u8,
        };
        unsafe {
            UpdateLayeredWindow(
                self.hwnd,
                null_mut(),
                &dst_pt,
                &size,
                self.dib.hdc,
                &src_pt,
                0,
                &blend,
                ULW_ALPHA,
            );
        }
    }

    fn show_context_menu(&mut self) {
        let ru = self.visual.ui_language != "en";
        let tr = |r: &'static str, e: &'static str| if ru { r } else { e };

        unsafe {
            let menu = CreatePopupMenu();
            if menu.is_null() {
                return;
            }
            let add_item = |m, id: u32, label: &str, checked: bool| {
                let w = to_wide_null(label);
                let flags = MF_STRING | if checked { MF_CHECKED } else { 0 };
                AppendMenuW(m, flags, id as usize, w.as_ptr());
            };
            let add_sep = |m| {
                AppendMenuW(m, MF_SEPARATOR, 0, null());
            };

            add_item(menu, CMD_QUICK_ASK, tr("Написать Капри", "Quick Chat"), false);
            add_item(menu, CMD_OPEN_CHAT, tr("Открыть Cyberdeck", "Open Cyberdeck"), false);
            add_item(menu, CMD_VOICE, tr("Голос", "Voice"), false);
            add_item(menu, CMD_REGION, tr("Область экрана (Snip)", "Screen Snip"), false);
            add_sep(menu);
            add_item(menu, CMD_TELEPORT_WINDOW, tr("Телепорт на окно", "Teleport to Window"), false);
            add_item(menu, CMD_TOGGLE_PEEK, tr("Спрятаться у края (Peek)", "Peek at Edge"), self.visual.peeking);
            add_item(menu, CMD_GO_HOME, tr("На базу", "Go Home"), false);
            add_item(menu, CMD_TOGGLE_PIN, tr("Закрепить тут", "Pin Here"), self.physics.pinned);
            add_sep(menu);

            // Poses submenu
            let poses = CreatePopupMenu();
            if !poses.is_null() {
                add_item(poses, CMD_POSE_NORMAL, tr("Обычная", "Normal"), self.visual.pose == "normal");
                add_item(poses, CMD_POSE_PERCH, tr("Сидеть", "Perch"), self.visual.pose == "perch");
                add_item(poses, CMD_POSE_PERCH_MUSIC, tr("Вайб под музыку", "Music Vibe"), self.visual.pose == "perch_music");
                add_item(poses, CMD_POSE_SLEEP, tr("Сон", "Sleep"), self.visual.pose == "sleep");
                let lbl = to_wide_null(tr("Поза", "Pose"));
                AppendMenuW(menu, MF_POPUP, poses as usize, lbl.as_ptr());
            }

            // Window Layer submenu (3 modes)
            let layers = CreatePopupMenu();
            if !layers.is_null() {
                add_item(
                    layers,
                    CMD_LAYER_TOPMOST,
                    tr("Поверх всех окон", "Always on top"),
                    self.visual.avatar_layer == AvatarLayer::Topmost,
                );
                add_item(
                    layers,
                    CMD_LAYER_NORMAL,
                    tr("Можно закрыть окнами", "Normal (coverable)"),
                    self.visual.avatar_layer == AvatarLayer::Normal,
                );
                add_item(
                    layers,
                    CMD_LAYER_DESKTOP,
                    tr("На рабочем столе", "Desktop (behind)"),
                    self.visual.avatar_layer == AvatarLayer::Desktop,
                );
                let lbl = to_wide_null(tr("Слой окон", "Window Layer"));
                AppendMenuW(menu, MF_POPUP, layers as usize, lbl.as_ptr());
            }

            add_sep(menu);
            add_item(
                menu,
                CMD_TOGGLE_PHYSICS,
                tr("Физика и гравитация", "Physics & Gravity"),
                self.physics.physics_enabled,
            );
            add_item(
                menu,
                CMD_TOGGLE_AUTONOMOUS,
                tr("Свободная жизнь", "Autonomous Life"),
                self.visual.autonomous_life_enabled,
            );
            add_item(
                menu,
                CMD_TOGGLE_GAMEMODE,
                tr("Игровой режим (Game Mode)", "Game Mode"),
                self.visual.power_saver_active,
            );
            add_sep(menu);
            add_item(menu, CMD_OPEN_SETTINGS, tr("Настройки", "Settings"), false);
            add_item(menu, CMD_OPEN_RELIC, tr("Dashboard", "Dashboard"), false);
            add_item(menu, CMD_QUIT, tr("Выход", "Quit Capri"), false);

            let mut pt = POINT { x: 0, y: 0 };
            GetCursorPos(&mut pt);
            SetForegroundWindow(self.hwnd);
            let cmd = TrackPopupMenuEx(
                menu,
                TPM_LEFTALIGN | TPM_BOTTOMALIGN | TPM_RETURNCMD,
                pt.x,
                pt.y,
                self.hwnd,
                null(),
            ) as u32;
            DestroyMenu(menu);

            self.handle_menu_command(cmd);
        }
    }

    fn handle_menu_command(&mut self, cmd: u32) {
        let pipe = self.cyberdeck_pipe.clone();
        match cmd {
            CMD_OPEN_CHAT => {
                std::thread::spawn(move || {
                    send_cyberdeck_command(&pipe, "show", None);
                });
            }
            CMD_QUICK_ASK => {
                std::thread::spawn(move || {
                    send_cyberdeck_command(&pipe, "ask", None);
                });
            }
            CMD_OPEN_RELIC => {
                std::thread::spawn(move || {
                    send_cyberdeck_command(&pipe, "open_dashboard", None);
                });
            }
            CMD_VOICE => {
                std::thread::spawn(move || {
                    send_cyberdeck_command(&pipe, "voice_toggle", None);
                });
            }
            CMD_REGION => {
                std::thread::spawn(move || {
                    send_cyberdeck_command(&pipe, "look_region", None);
                });
            }
            CMD_TELEPORT_WINDOW => {
                self.execute_teleport_window();
            }
            CMD_TOGGLE_PEEK => {
                self.execute_peek(None);
            }
            CMD_OPEN_SETTINGS => {
                self.desktop_tx
                    .try_send_line(r#"{"v":1,"cmd":"open_settings"}"#.to_string());
            }
            CMD_POSE_NORMAL => {
                self.visual.request_manual_pose("normal", &mut self.sprites);
            }
            CMD_POSE_PERCH => {
                self.visual.request_manual_pose("perch", &mut self.sprites);
            }
            CMD_POSE_PERCH_MUSIC => {
                self.visual.request_manual_pose("perch_music", &mut self.sprites);
            }
            CMD_POSE_SLEEP => {
                self.visual.request_manual_pose("sleep", &mut self.sprites);
            }
            CMD_LAYER_TOPMOST | CMD_LAYER_NORMAL | CMD_LAYER_DESKTOP => {
                let layer = match cmd {
                    CMD_LAYER_NORMAL => AvatarLayer::Normal,
                    CMD_LAYER_DESKTOP => AvatarLayer::Desktop,
                    _ => AvatarLayer::Topmost,
                };
                self.visual.avatar_layer = layer;
                self.apply_layer(layer);
                let lstr = layer.as_str();
                std::thread::spawn(move || {
                    let extra = format!(r#""avatar_layer":"{lstr}""#);
                    send_cyberdeck_command(&pipe, "set_avatar_layer", Some(&extra));
                });
            }
            CMD_TOGGLE_PHYSICS => {
                self.physics.physics_enabled = !self.physics.physics_enabled;
            }
            CMD_TOGGLE_AUTONOMOUS => {
                self.visual.autonomous_life_enabled = !self.visual.autonomous_life_enabled;
            }
            CMD_TOGGLE_GAMEMODE => {
                let next = !self.visual.power_saver_active;
                self.visual.game_mode_override = Some(next);
                self.visual.power_saver_active = next;
                self.physics.game_mode = next;
                self.sync_click_through(next);
            }
            CMD_TOGGLE_PIN => {
                self.physics.pinned = !self.physics.pinned;
                if !self.physics.pinned && self.physics.physics_enabled {
                    self.physics.state = PhysicsState::Falling;
                }
            }
            CMD_GO_HOME => {
                self.visual.follow_cursor = false;
                self.clear_peek_if_active();
                let (hx, hy) = self.physics.home_position(self.work_area);
                self.physics.glide_to(hx, hy);
            }
            CMD_QUIT if !send_cyberdeck_command(&pipe, "quit", None) => unsafe {
                DestroyWindow(self.hwnd);
            }
            _ => {}
        }
        self.present_frame();
    }
}

unsafe extern "system" fn wnd_proc(hwnd: HWND, msg: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let ptr = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut OverlayApp;
    if ptr.is_null() {
        return DefWindowProcW(hwnd, msg, wparam, lparam);
    }
    let app = &mut *ptr;

    match msg {
        WM_APP_IPC => {
            if app.drain_ipc() {
                DestroyWindow(hwnd);
            } else {
                app.sync_perched_hwnd_atomic();
                app.present_frame();
            }
            0
        }
        WM_LBUTTONDOWN => {
            if app.visual.power_saver_active {
                return 0;
            }
            let mut pt = POINT { x: 0, y: 0 };
            GetCursorPos(&mut pt);
            app.dragging = true;
            app.drag_start_pt = (pt.x, pt.y);
            app.drag_offset_x = pt.x as f64 - app.physics.x;
            app.drag_offset_y = pt.y as f64 - app.physics.y;
            if app.visual.is_teleporting() {
                app.visual.teleport_phase = crate::renderer::TeleportPhase::None;
                app.visual.teleport_progress = 0.0;
                app.visual.teleport_target = None;
            }
            SetCapture(hwnd);
            // Catching Capri mid-air immediately grabs her in place instead of letting gravity
            // drop her to the floor while LMB is held still (which caused a teleport on next move).
            let airborne = matches!(
                app.physics.state,
                PhysicsState::Falling | PhysicsState::WallSplat | PhysicsState::Gliding
            );
            if airborne {
                app.drag_moved = true;
                app.clear_peek_if_active();
                app.visual.wake_up(&mut app.sprites);
                let now_s = app.now_secs();
                app.physics.begin_grab(app.physics.x, app.physics.y, now_s);
                app.sync_perched_hwnd_atomic();
                app.last_frame_at = Instant::now();
                app.present_frame();
            } else {
                app.drag_moved = false;
            }
            0
        }
        WM_MOUSEMOVE => {
            if app.dragging {
                let mut pt = POINT { x: 0, y: 0 };
                GetCursorPos(&mut pt);
                if !app.drag_moved {
                    if (pt.x - app.drag_start_pt.0).abs() <= 5
                        && (pt.y - app.drag_start_pt.1).abs() <= 5
                    {
                        return 0;
                    }
                    app.drag_moved = true;
                    // Refresh grab offset against current physics position so any movement
                    // between LBUTTONDOWN and drag start (e.g. perched window shift) never teleports.
                    app.drag_offset_x = app.drag_start_pt.0 as f64 - app.physics.x;
                    app.drag_offset_y = app.drag_start_pt.1 as f64 - app.physics.y;
                    app.clear_peek_if_active();
                    app.visual.wake_up(&mut app.sprites);
                    let now_s = app.now_secs();
                    app.physics.begin_grab(app.physics.x, app.physics.y, now_s);
                    app.sync_perched_hwnd_atomic();
                }
                let nx = pt.x as f64 - app.drag_offset_x;
                let ny = pt.y as f64 - app.drag_offset_y;
                let now_s = app.now_secs();
                app.physics.update_grab(nx, ny, now_s);
                // Move window immediately at native monitor/mouse refresh rate (zero CPU render cost),
                // and throttle software sprite redraws to rock-steady 60 FPS.
                let now = Instant::now();
                let elapsed = now.duration_since(app.last_frame_at);
                if elapsed >= Duration::from_millis(15) {
                    let dt = elapsed.min(Duration::from_millis(50)).as_secs_f64();
                    app.last_frame_at = now;
                    app.refresh_active_monitor();
                    app.physics.step(dt, app.work_area, &app.shelves);
                    app.visual.tick(dt, &mut app.sprites, &mut app.physics);
                    app.present_frame();
                } else {
                    SetWindowPos(
                        hwnd,
                        null_mut(),
                        nx.round() as i32,
                        ny.round() as i32,
                        0,
                        0,
                        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE,
                    );
                }
            }
            0
        }
        WM_LBUTTONUP => {
            if app.dragging {
                app.dragging = false;
                ReleaseCapture();
                app.refresh_active_monitor();
                let shift_down = (GetAsyncKeyState(VK_SHIFT as i32) as u16 & 0x8000) != 0;
                if !app.drag_moved && !shift_down {
                    // Quick tap without drag: exit peek quietly, or playful bounce & notify host
                    if app.visual.peeking {
                        app.execute_peek(Some(false));
                    } else {
                        app.visual.trigger_tap_reaction(&mut app.sprites, &mut app.physics);
                        app.emit_interaction("tap", Some(1.0));
                    }
                } else if !app.drag_moved && shift_down {
                    app.physics.pinned = !app.physics.pinned;
                } else if app.drag_moved {
                    let now_s = app.now_secs();
                    app.clear_peek_if_active();
                    app.physics
                        .release_grab(shift_down, now_s, app.work_area, &app.shelves);
                    if app.physics.state == PhysicsState::Falling {
                        let spd = (app.physics.vx * app.physics.vx + app.physics.vy * app.physics.vy).sqrt();
                        if spd >= app.physics.cfg.min_throw_speed {
                            let intensity = (spd / app.physics.cfg.max_throw_speed).clamp(0.1, 1.0);
                            app.emit_interaction("throw", Some(intensity));
                        }
                    }
                }
                app.sync_perched_hwnd_atomic();
                app.maybe_emit_bounds(true);
                app.last_frame_at = Instant::now();
                app.present_frame();
            }
            0
        }
        WM_CAPTURECHANGED | WM_CANCELMODE => {
            if app.dragging {
                let was_grabbed = app.drag_moved;
                app.dragging = false;
                app.drag_moved = false;
                if msg == WM_CANCELMODE {
                    ReleaseCapture();
                }
                if was_grabbed {
                    app.clear_peek_if_active();
                    let now_s = app.now_secs();
                    app.physics
                        .release_grab(false, now_s, app.work_area, &app.shelves);
                    app.sync_perched_hwnd_atomic();
                    app.maybe_emit_bounds(true);
                    app.last_frame_at = Instant::now();
                    app.present_frame();
                }
            }
            0
        }
        WM_DROPFILES => {
            let hdrop = wparam as HDROP;
            let mut dropped: Vec<String> = Vec::new();
            if !hdrop.is_null() {
                if !app.visual.power_saver_active {
                    let count = DragQueryFileW(hdrop, 0xFFFF_FFFF, null_mut(), 0);
                    for idx in 0..count.min(8) {
                        let needed = DragQueryFileW(hdrop, idx, null_mut(), 0);
                        if needed == 0 || needed > 2048 {
                            continue;
                        }
                        let mut buf = vec![0u16; (needed as usize) + 1];
                        let written = DragQueryFileW(hdrop, idx, buf.as_mut_ptr(), buf.len() as u32);
                        if written > 0 {
                            let path_str = String::from_utf16_lossy(&buf[..written as usize]);
                            let trimmed = path_str.trim();
                            let is_unc_like = trimmed.as_bytes().get(..2).is_some_and(|b| {
                                matches!(b[0], b'\\' | b'/') && matches!(b[1], b'\\' | b'/')
                            });
                            let is_regular_local_file = !trimmed.is_empty()
                                && !is_unc_like
                                && std::fs::symlink_metadata(trimmed)
                                    .map(|m| m.file_type().is_file())
                                    .unwrap_or(false)
                                && !std::path::Path::new(trimmed)
                                    .ancestors()
                                    .skip(1)
                                    .any(|anc| {
                                        anc.parent().is_some()
                                            && std::fs::symlink_metadata(anc)
                                                .map(|m| m.file_type().is_symlink())
                                                .unwrap_or(false)
                                    });
                            if is_regular_local_file {
                                dropped.push(trimmed.to_string());
                            }
                        }
                    }
                }
                DragFinish(hdrop);
            }
            if !dropped.is_empty() {
                app.visual.wake_up(&mut app.sprites);
                app.visual.trigger_tap_reaction(&mut app.sprites, &mut app.physics);
                app.emit_dropped_files(dropped);
                app.present_frame();
            }
            0
        }
        WM_RBUTTONUP => {
            if !app.visual.power_saver_active {
                if app.desktop_tx.is_connected() {
                    app.emit_open_avatar_menu();
                } else {
                    app.show_context_menu();
                }
            }
            0
        }
        WM_SETCURSOR => {
            let cur_id = if app.dragging { IDC_SIZEALL } else { IDC_HAND };
            let hcur = LoadCursorW(null_mut(), cur_id);
            if !hcur.is_null() {
                SetCursor(hcur);
                return 1;
            }
            DefWindowProcW(hwnd, msg, wparam, lparam)
        }
        WM_WINDOWPOSCHANGING => {
            if app.visual.avatar_layer == AvatarLayer::Desktop && !app.dragging && lparam != 0 {
                let wp = &mut *(lparam as *mut WINDOWPOS);
                wp.hwndInsertAfter = HWND_BOTTOM;
            }
            0
        }
        WM_DESTROY => {
            PostQuitMessage(0);
            0
        }
        _ => DefWindowProcW(hwnd, msg, wparam, lparam),
    }
}

pub fn run_win32_overlay(
    mut sprites: SpriteStore,
    ipc_rx: Receiver<IpcCommand>,
    opts: OverlayRunOptions,
    on_hwnd_ready: impl FnOnce(usize),
) -> Result<(), String> {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let hinst = GetModuleHandleW(null());
        let cls_name = to_wide_null("CapriAvatarWinOverlayClass");
        let wc = WNDCLASSEXW {
            cbSize: std::mem::size_of::<WNDCLASSEXW>() as u32,
            style: 0,
            lpfnWndProc: Some(wnd_proc),
            cbClsExtra: 0,
            cbWndExtra: 0,
            hInstance: hinst,
            hIcon: null_mut(),
            hCursor: LoadCursorW(null_mut(), IDC_HAND),
            hbrBackground: null_mut(),
            lpszMenuName: null(),
            lpszClassName: cls_name.as_ptr(),
            hIconSm: null_mut(),
        };
        RegisterClassExW(&wc);

        let mut ex_style = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        if opts.initial_layer == AvatarLayer::Topmost {
            ex_style |= WS_EX_TOPMOST;
        }
        let title = to_wide_null("Capri Avatar");
        let work_area = get_primary_work_area();
        let init_x = (work_area.right() - CANVAS_W as f64 + 38.0).round() as i32;
        let init_y = (work_area.bottom() - CANVAS_H as f64 + 2.0).round() as i32;

        let hwnd = CreateWindowExW(
            ex_style,
            cls_name.as_ptr(),
            title.as_ptr(),
            WS_POPUP | WS_VISIBLE,
            init_x,
            init_y,
            CANVAS_W as i32,
            CANVAS_H as i32,
            null_mut(),
            null_mut(),
            hinst,
            null(),
        );
        if hwnd.is_null() {
            return Err("CreateWindowExW failed".to_string());
        }
        enable_win32_dark_menus(hwnd);
        DragAcceptFiles(hwnd, 1);

        let dib = DibSurface::new(CANVAS_W, CANVAS_H)
            .ok_or_else(|| "CreateDIBSection failed".to_string())?;
        let pixmap =
            Pixmap::new(CANVAS_W, CANVAS_H).ok_or_else(|| "Pixmap::new failed".to_string())?;

        let mut visual = AvatarVisualState::default();
        visual.avatar_layer = opts.initial_layer;
        visual.ui_language = opts.initial_lang;
        visual.start_spawn_materialize(&mut sprites);

        let mut physics = AvatarPhysics2D::new(
            CANVAS_W as f64,
            CANVAS_H as f64,
            init_x as f64,
            init_y as f64,
        );
        physics.clamp_to_area(work_area);

        let monitors = enumerate_monitors();
        let parent_pid = opts.parent_pid;
        let initial_shelves = enumerate_window_shelves(hwnd, parent_pid, &monitors);
        let (probe_tx, probe_rx) = mpsc::channel::<ProbeEvent>();
        let probe_stop = Arc::new(AtomicBool::new(false));
        let probe_stop_bg = Arc::clone(&probe_stop);
        let perched_hwnd_shared = Arc::new(AtomicIsize::new(0));
        let perched_hwnd_bg = Arc::clone(&perched_hwnd_shared);
        let initial_mons_bg = monitors.clone();
        let hwnd_raw = hwnd as usize;
        let probe_thread = std::thread::Builder::new()
            .name("CapriAvatarProbe".to_string())
            .spawn(move || {
                let mut cached_mons = initial_mons_bg;
                let mut last_full = Instant::now();
                while !probe_stop_bg.load(Ordering::Acquire) {
                    let perch_hwnd = perched_hwnd_bg.load(Ordering::Acquire);
                    let sleep_ms = if perch_hwnd != 0 { 16 } else { 50 };
                    std::thread::sleep(Duration::from_millis(sleep_ms));
                    if probe_stop_bg.load(Ordering::Acquire) {
                        return;
                    }
                    if perch_hwnd != 0 {
                        let surf = query_single_window_shelf(perch_hwnd, &cached_mons);
                        if probe_tx
                            .send(ProbeEvent::PerchUpdate {
                                hwnd: perch_hwnd,
                                surface: surf,
                            })
                            .is_err()
                        {
                            break;
                        }
                    }
                    if last_full.elapsed() >= Duration::from_millis(420) {
                        last_full = Instant::now();
                        let parent_dead = parent_pid > 0 && !is_parent_alive(parent_pid);
                        let mons = enumerate_monitors();
                        cached_mons = mons.clone();
                        let shelves = if parent_dead {
                            Vec::new()
                        } else {
                            enumerate_window_shelves(hwnd_raw as HWND, parent_pid, &mons)
                        };
                        let game_mode = if parent_dead {
                            false
                        } else {
                            query_windows_game_mode()
                        };
                        if probe_tx
                            .send(ProbeEvent::FullSnapshot {
                                monitors: mons,
                                shelves,
                                game_mode,
                                parent_dead,
                            })
                            .is_err()
                        {
                            break;
                        }
                        if parent_dead {
                            break;
                        }
                    }
                }
            })
            .ok();

        // High-resolution Win32 waitable timer (Windows 10 1803+ / Windows 11):
        // delivers exact 16.67ms (60.0 FPS) pacing WITHOUT SetTimer 15.6ms double-tick judder
        // and WITHOUT calling timeBeginPeriod(1) globally!
        let mut frame_timer: HANDLE = CreateWaitableTimerExW(
            null(),
            null(),
            CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            TIMER_ALL_ACCESS,
        );
        if frame_timer.is_null() {
            frame_timer = CreateWaitableTimerExW(null(), null(), 0, TIMER_ALL_ACCESS);
        }

        let now = Instant::now();
        let desktop_tx = DesktopEventSender::new(opts.cyberdeck_pipe.clone());
        let app = Box::new(OverlayApp {
            hwnd,
            dib,
            pixmap,
            applied_scale: 1.0,
            renderer: AvatarRenderer::new(),
            sprites,
            visual,
            physics,
            work_area,
            monitors,
            shelves: initial_shelves,
            ipc_rx,
            probe_rx,
            perched_hwnd_shared,
            cyberdeck_pipe: opts.cyberdeck_pipe,
            desktop_tx,
            last_bounds_sent_at: now,
            last_bounds_sig: (i32::MIN, i32::MIN, 0, 0, 0, 0, 100, false, 0),
            epoch: now,
            dragging: false,
            drag_start_pt: (0, 0),
            drag_moved: false,
            drag_offset_x: 0.0,
            drag_offset_y: 0.0,
            last_frame_at: now,
            click_through_active: false,
        });

        let app_ptr = Box::into_raw(app);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, app_ptr as isize);

        {
            let a = &mut *app_ptr;
            a.apply_layer(a.visual.avatar_layer);
            a.present_frame();
            a.maybe_emit_bounds(true);
        }

        on_hwnd_ready(hwnd as usize);

        let mut msg: MSG = std::mem::zeroed();
        let mut next_frame_at = Instant::now() + (*app_ptr).target_frame_period();
        let mut running = true;
        const MAX_MESSAGES_PER_TICK: usize = 64;

        while running {
            let mut drained = 0usize;
            while drained < MAX_MESSAGES_PER_TICK
                && PeekMessageW(&mut msg, null_mut(), 0, 0, PM_REMOVE) != 0
            {
                if msg.message == WM_QUIT {
                    running = false;
                    break;
                }
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
                drained += 1;
            }
            if !running {
                break;
            }

            let now_loop = Instant::now();
            if now_loop >= next_frame_at {
                let app_ref = &mut *app_ptr;
                if app_ref.tick_and_render() {
                    DestroyWindow(hwnd);
                    continue;
                }
                let period = app_ref.target_frame_period();
                next_frame_at += period;
                let after = Instant::now();
                if next_frame_at <= after {
                    // Resync cleanly after modal menus / sleep without bursting frames
                    next_frame_at = after + period;
                }
            }

            // If we hit the per-tick message cap, keep draining immediately without sleeping
            if drained >= MAX_MESSAGES_PER_TICK {
                continue;
            }

            let wait_dur = next_frame_at.saturating_duration_since(Instant::now());
            if !frame_timer.is_null() {
                let due_100ns = -((wait_dur.as_nanos() / 100).max(1) as i64);
                SetWaitableTimer(frame_timer, &due_100ns, 0, None, null(), 0);
                MsgWaitForMultipleObjects(1, &frame_timer, 0, 260, QS_ALLINPUT);
            } else {
                let wait_ms = (wait_dur.as_millis() as u32).clamp(1, 260);
                MsgWaitForMultipleObjects(0, null(), 0, wait_ms, QS_ALLINPUT);
            }
        }

        if !frame_timer.is_null() {
            CloseHandle(frame_timer);
        }
        probe_stop.store(true, Ordering::Release);
        if let Some(jh) = probe_thread {
            let _ = jh.join();
        }
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, 0);
        drop(Box::from_raw(app_ptr));
    }
    Ok(())
}

pub fn post_ipc_wakeup(hwnd_raw: usize) {
    if hwnd_raw != 0 {
        unsafe {
            let _ = PostMessageW(hwnd_raw as HWND, WM_APP_IPC, 0, 0);
        }
    }
}
