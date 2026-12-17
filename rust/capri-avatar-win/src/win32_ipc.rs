//! Native Windows Named Pipe IPC server (`\\.\pipe\capri-avatar-<user>`)
//! and Cyberdeck command client (`\\.\pipe\capri-cyberdeck-<user>`).
//!
//! Uses Win32 `FILE_FLAG_OVERLAPPED` + `WaitForMultipleObjects` so shutdown is
//! immediate and cancellation strictly drains via `CancelIoEx` + `GetOverlappedResult(..., TRUE)`.

use std::env;
use std::fs::{self, File, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::mpsc::Sender;
#[cfg(windows)]
use std::sync::{
    atomic::{AtomicBool, Ordering},
    Arc,
};

use crate::protocol::{decode_ipc_line, IpcCommand, AVATAR_IPC_MAX_LINE_BYTES};

#[cfg(windows)]
use windows_sys::Win32::Foundation::{
    CloseHandle, GetLastError, LocalFree, ERROR_IO_PENDING, ERROR_NOT_FOUND, ERROR_PIPE_BUSY,
    ERROR_PIPE_CONNECTED, GENERIC_READ, GENERIC_WRITE, HANDLE, INVALID_HANDLE_VALUE,
    WAIT_OBJECT_0,
};
#[cfg(windows)]
use windows_sys::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW;
#[cfg(windows)]
use windows_sys::Win32::Security::{PSECURITY_DESCRIPTOR, SECURITY_ATTRIBUTES};
#[cfg(windows)]
use windows_sys::Win32::Storage::FileSystem::{
    CreateFileW, ReadFile, WriteFile, FILE_FLAG_OVERLAPPED, OPEN_EXISTING, PIPE_ACCESS_INBOUND,
};
#[cfg(windows)]
use windows_sys::Win32::System::IO::{CancelIoEx, GetOverlappedResult, OVERLAPPED};
#[cfg(windows)]
use windows_sys::Win32::System::Pipes::{
    ConnectNamedPipe, CreateNamedPipeW, DisconnectNamedPipe, WaitNamedPipeW, PIPE_READMODE_BYTE,
    PIPE_REJECT_REMOTE_CLIENTS, PIPE_TYPE_BYTE, PIPE_WAIT,
};
#[cfg(windows)]
use windows_sys::Win32::System::Threading::{
    CreateEventW, ResetEvent, SetEvent, WaitForMultipleObjects, WaitForSingleObject,
};

fn safe_user_slug() -> String {
    let raw = env::var("USERNAME")
        .or_else(|_| env::var("USER"))
        .unwrap_or_else(|_| "user".to_string());
    let mut out = String::with_capacity(raw.len());
    for ch in raw.chars() {
        if ch.is_ascii_alphanumeric() || matches!(ch, '_' | '.' | '-') {
            out.push(ch);
        } else {
            out.push('_');
        }
    }
    let trimmed = out.trim_matches('_').to_string();
    if trimmed.is_empty() {
        "user".to_string()
    } else {
        trimmed
    }
}

pub fn default_avatar_pipe_name() -> String {
    if let Ok(v) = env::var("CAPRI_AVATAR_SOCKET") {
        let t = v.trim();
        if !t.is_empty() {
            return t.to_string();
        }
    }
    format!("capri-avatar-{}", safe_user_slug())
}

pub fn default_cyberdeck_pipe_name() -> String {
    if let Ok(v) = env::var("CAPRI_CYBERDECK_SOCKET") {
        let t = v.trim();
        if !t.is_empty() {
            return t.to_string();
        }
    }
    format!("capri-cyberdeck-{}", safe_user_slug())
}

pub fn format_pipe_path(name: &str) -> String {
    let trimmed = name.trim();
    if trimmed.starts_with(r"\\.\pipe\") {
        trimmed.to_string()
    } else {
        let clean = trimmed.trim_start_matches(['\\', '/']);
        format!(r"\\.\pipe\{clean}")
    }
}

pub fn runtime_dir() -> PathBuf {
    if let Ok(v) = env::var("CAPRI_RUNTIME_DIR") {
        let t = v.trim();
        if !t.is_empty() {
            return PathBuf::from(t);
        }
    }
    if let Ok(la) = env::var("LOCALAPPDATA") {
        let t = la.trim();
        if !t.is_empty() {
            return PathBuf::from(t).join("Capri").join("runtime");
        }
    }
    PathBuf::from("runtime")
}

pub fn write_pid_file() -> Option<PathBuf> {
    let pid_path = if let Ok(p) = env::var("CAPRI_AVATAR_PID") {
        let t = p.trim();
        if !t.is_empty() {
            PathBuf::from(t)
        } else {
            runtime_dir().join("avatar.pid")
        }
    } else {
        runtime_dir().join("avatar.pid")
    };
    if let Some(parent) = pid_path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    if let Ok(mut f) = File::create(&pid_path) {
        let _ = write!(f, "{}", std::process::id());
        return Some(pid_path);
    }
    None
}

pub fn remove_pid_file(path: &PathBuf) {
    if let Ok(raw) = fs::read_to_string(path) {
        if raw.trim() == std::process::id().to_string() {
            let _ = fs::remove_file(path);
        }
    }
}

/// Optional best-effort lock file handle held for process lifetime.
pub fn acquire_lock_file() -> Option<File> {
    let dir = runtime_dir();
    let _ = fs::create_dir_all(&dir);
    let path = dir.join("avatar.lock");
    OpenOptions::new()
        .create(true)
        .write(true)
        .truncate(false)
        .open(path)
        .ok()
}

#[cfg(windows)]
fn to_wide_null(s: &str) -> Vec<u16> {
    let mut v: Vec<u16> = s.encode_utf16().collect();
    v.push(0);
    v
}

#[cfg(windows)]
unsafe fn cancel_and_drain(h: HANDLE, ov: &mut OVERLAPPED) {
    let mut xfer: u32 = 0;
    if CancelIoEx(h, ov) == 0 && GetLastError() != ERROR_NOT_FOUND {
        let _ = CancelIoEx(h, std::ptr::null());
    }
    let _ = GetOverlappedResult(h, ov, &mut xfer, 1);
}

#[cfg(windows)]
pub struct PipeServerHandle {
    shutdown_event: usize,
    join_handle: Option<std::thread::JoinHandle<()>>,
}

#[cfg(windows)]
impl PipeServerHandle {
    pub fn shutdown(&mut self) {
        unsafe {
            let ev = self.shutdown_event as HANDLE;
            if !ev.is_null() {
                SetEvent(ev);
            }
        }
        if let Some(jh) = self.join_handle.take() {
            let _ = jh.join();
        }
        unsafe {
            let ev = self.shutdown_event as HANDLE;
            if !ev.is_null() {
                CloseHandle(ev);
            }
            self.shutdown_event = 0;
        }
    }
}

#[cfg(windows)]
impl Drop for PipeServerHandle {
    fn drop(&mut self) {
        self.shutdown();
    }
}

#[cfg(windows)]
pub fn spawn_named_pipe_server<F>(
    pipe_name: String,
    tx: Sender<IpcCommand>,
    wake_ui: F,
) -> Option<PipeServerHandle>
where
    F: Fn() + Send + 'static,
{
    let shutdown_ev = unsafe { CreateEventW(std::ptr::null(), 1, 0, std::ptr::null()) };
    if shutdown_ev.is_null() {
        return None;
    }
    let shutdown_raw = shutdown_ev as usize;
    let full_path = format_pipe_path(&pipe_name);

    let jh = std::thread::Builder::new()
        .name("CapriAvatarPipe".to_string())
        .spawn(move || {
            let shutdown_h = shutdown_raw as HANDLE;
            let io_ev = unsafe { CreateEventW(std::ptr::null(), 1, 0, std::ptr::null()) };
            if io_ev.is_null() {
                return;
            }
            let wide_path = to_wide_null(&full_path);
            // Owner-only + Administrators + SYSTEM DACL (blocks other local users; combined with
            // PIPE_REJECT_REMOTE_CLIENTS to block all network/remote SMB pipe clients).
            let sddl = to_wide_null("D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)");
            let mut sd: PSECURITY_DESCRIPTOR = std::ptr::null_mut();
            let sd_ok = unsafe {
                ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    sddl.as_ptr(),
                    1, // SDDL_REVISION_1
                    &mut sd,
                    std::ptr::null_mut(),
                ) != 0
            };
            // Strict fail-closed: never open an unrestricted default-ACL pipe if SDDL build fails.
            if !sd_ok || sd.is_null() {
                unsafe {
                    CloseHandle(io_ev);
                }
                return;
            }
            let sa = SECURITY_ATTRIBUTES {
                nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
                lpSecurityDescriptor: sd,
                bInheritHandle: 0,
            };
            let sa_ptr = &sa as *const SECURITY_ATTRIBUTES;

            loop {
                unsafe {
                    if WaitForSingleObject(shutdown_h, 0) == WAIT_OBJECT_0 {
                        break;
                    }
                    let h_pipe = CreateNamedPipeW(
                        wide_path.as_ptr(),
                        PIPE_ACCESS_INBOUND | FILE_FLAG_OVERLAPPED,
                        PIPE_TYPE_BYTE
                            | PIPE_READMODE_BYTE
                            | PIPE_WAIT
                            | PIPE_REJECT_REMOTE_CLIENTS,
                        8,
                        0,
                        AVATAR_IPC_MAX_LINE_BYTES as u32,
                        100,
                        sa_ptr,
                    );
                    if h_pipe == INVALID_HANDLE_VALUE || h_pipe.is_null() {
                        if WaitForSingleObject(shutdown_h, 150) == WAIT_OBJECT_0 {
                            break;
                        }
                        continue;
                    }

                    ResetEvent(io_ev);
                    let mut ov: OVERLAPPED = std::mem::zeroed();
                    ov.hEvent = io_ev;

                    let conn_ok = ConnectNamedPipe(h_pipe, &mut ov) != 0;
                    let mut connected = conn_ok;
                    if !connected {
                        let err = GetLastError();
                        if err == ERROR_PIPE_CONNECTED {
                            connected = true;
                        } else if err == ERROR_IO_PENDING {
                            let handles = [shutdown_h, io_ev];
                            let wait = WaitForMultipleObjects(2, handles.as_ptr(), 0, u32::MAX);
                            if wait == WAIT_OBJECT_0 {
                                cancel_and_drain(h_pipe, &mut ov);
                                CloseHandle(h_pipe);
                                break;
                            } else if wait == WAIT_OBJECT_0 + 1 {
                                let mut dummy = 0u32;
                                connected = GetOverlappedResult(h_pipe, &ov, &mut dummy, 0) != 0;
                            } else {
                                cancel_and_drain(h_pipe, &mut ov);
                            }
                        }
                    }

                    if connected {
                        let mut line_buf: Vec<u8> = Vec::with_capacity(2048);
                        let mut chunk = [0u8; 4096];
                        let mut should_exit = false;

                        loop {
                            ResetEvent(io_ev);
                            let mut rov: OVERLAPPED = std::mem::zeroed();
                            rov.hEvent = io_ev;
                            let mut n_read: u32 = 0;
                            let r_ok = ReadFile(
                                h_pipe,
                                chunk.as_mut_ptr(),
                                chunk.len() as u32,
                                &mut n_read,
                                &mut rov,
                            ) != 0;
                            if !r_ok {
                                let err = GetLastError();
                                if err == ERROR_IO_PENDING {
                                    let handles = [shutdown_h, io_ev];
                                    let wait =
                                        WaitForMultipleObjects(2, handles.as_ptr(), 0, 500);
                                    if wait == WAIT_OBJECT_0 {
                                        cancel_and_drain(h_pipe, &mut rov);
                                        should_exit = true;
                                        break;
                                    } else if wait == WAIT_OBJECT_0 + 1 {
                                        if GetOverlappedResult(h_pipe, &rov, &mut n_read, 0) == 0 {
                                            break;
                                        }
                                    } else {
                                        cancel_and_drain(h_pipe, &mut rov);
                                        break;
                                    }
                                } else {
                                    break;
                                }
                            }
                            if n_read == 0 {
                                break;
                            }
                            line_buf.extend_from_slice(&chunk[..n_read as usize]);
                            while let Some(pos) = line_buf.iter().position(|&b| b == b'\n') {
                                let line: Vec<u8> = line_buf.drain(..=pos).collect();
                                if let Some(cmd) = decode_ipc_line(&line) {
                                    let is_quit = cmd == IpcCommand::Quit;
                                    let _ = tx.send(cmd);
                                    wake_ui();
                                    if is_quit {
                                        should_exit = true;
                                    }
                                }
                            }
                            if line_buf.len() > AVATAR_IPC_MAX_LINE_BYTES {
                                line_buf.clear();
                            }
                        }

                        if !line_buf.is_empty() {
                            if let Some(cmd) = decode_ipc_line(&line_buf) {
                                let _ = tx.send(cmd);
                                wake_ui();
                            }
                        }

                        DisconnectNamedPipe(h_pipe);
                        CloseHandle(h_pipe);
                        if should_exit {
                            break;
                        }
                    } else {
                        CloseHandle(h_pipe);
                    }
                }
            }

            unsafe {
                CloseHandle(io_ev);
                if sd_ok && !sd.is_null() {
                    LocalFree(sd);
                }
            }
        })
        .ok()?;

    Some(PipeServerHandle {
        shutdown_event: shutdown_raw,
        join_handle: Some(jh),
    })
}

/// Send a raw NDJSON line to the running Capri Desktop Host Named Pipe (`expect_reply = true`).
#[cfg(windows)]
pub fn send_cyberdeck_raw_line(pipe_name: &str, raw_line: &str) -> bool {
    let clean_line = raw_line.trim_end_matches(['\r', '\n']);
    if clean_line.is_empty() {
        return false;
    }
    let mut payload = clean_line.as_bytes().to_vec();
    payload.push(b'\n');

    let full_path = format_pipe_path(pipe_name);
    let wide = to_wide_null(&full_path);

    unsafe {
        let mut h_pipe = CreateFileW(
            wide.as_ptr(),
            GENERIC_READ | GENERIC_WRITE,
            0,
            std::ptr::null(),
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            std::ptr::null_mut(),
        );
        if (h_pipe == INVALID_HANDLE_VALUE || h_pipe.is_null())
            && GetLastError() == ERROR_PIPE_BUSY
            && WaitNamedPipeW(wide.as_ptr(), 150) != 0
        {
            h_pipe = CreateFileW(
                wide.as_ptr(),
                GENERIC_READ | GENERIC_WRITE,
                0,
                std::ptr::null(),
                OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED,
                std::ptr::null_mut(),
            );
        }
        if h_pipe == INVALID_HANDLE_VALUE || h_pipe.is_null() {
            return false;
        }

        let ev = CreateEventW(std::ptr::null(), 1, 0, std::ptr::null());
        if ev.is_null() {
            CloseHandle(h_pipe);
            return false;
        }

        let mut ov: OVERLAPPED = std::mem::zeroed();
        ov.hEvent = ev;
        let mut written: u32 = 0;
        let ok = WriteFile(
            h_pipe,
            payload.as_ptr(),
            payload.len() as u32,
            &mut written,
            &mut ov,
        ) != 0;
        let mut write_done = ok;
        if !write_done && GetLastError() == ERROR_IO_PENDING {
            if WaitForSingleObject(ev, 200) == WAIT_OBJECT_0 {
                write_done = GetOverlappedResult(h_pipe, &ov, &mut written, 0) != 0;
            } else {
                cancel_and_drain(h_pipe, &mut ov);
            }
        }

        if write_done {
            ResetEvent(ev);
            let mut rov: OVERLAPPED = std::mem::zeroed();
            rov.hEvent = ev;
            let mut reply = [0u8; 64];
            let mut r_read: u32 = 0;
            let rok = ReadFile(
                h_pipe,
                reply.as_mut_ptr(),
                reply.len() as u32,
                &mut r_read,
                &mut rov,
            ) != 0;
            if !rok && GetLastError() == ERROR_IO_PENDING {
                if WaitForSingleObject(ev, 180) == WAIT_OBJECT_0 {
                    let _ = GetOverlappedResult(h_pipe, &rov, &mut r_read, 0);
                } else {
                    cancel_and_drain(h_pipe, &mut rov);
                }
            }
        }

        CloseHandle(ev);
        CloseHandle(h_pipe);
        write_done
    }
}

/// Send a JSON command line to the running Capri Cyberdeck Named Pipe (`expect_reply = true`).
#[cfg(windows)]
pub fn send_cyberdeck_command(pipe_name: &str, cmd: &str, extra_json_fields: Option<&str>) -> bool {
    let body = match extra_json_fields {
        Some(extra) if !extra.trim().is_empty() => {
            format!(r#"{{"v":1,"cmd":"{cmd}",{extra}}}"#)
        }
        _ => format!(r#"{{"v":1,"cmd":"{cmd}"}}"#),
    };
    send_cyberdeck_raw_line(pipe_name, &body)
}

#[cfg(windows)]
pub struct DesktopEventSender {
    tx: Option<std::sync::mpsc::SyncSender<String>>,
    stop: Arc<AtomicBool>,
    connected: Arc<AtomicBool>,
    join_handle: Option<std::thread::JoinHandle<()>>,
}

#[cfg(windows)]
impl DesktopEventSender {
    pub fn new(pipe_name: String) -> Self {
        let (tx, rx) = std::sync::mpsc::sync_channel::<String>(32);
        let stop = Arc::new(AtomicBool::new(false));
        let stop_bg = Arc::clone(&stop);
        let connected = Arc::new(AtomicBool::new(false));
        let connected_bg = Arc::clone(&connected);
        let jh = std::thread::Builder::new()
            .name("CapriDesktopClient".to_string())
            .spawn(move || {
                while let Ok(line) = rx.recv() {
                    if stop_bg.load(Ordering::Acquire) {
                        break;
                    }
                    let ok = send_cyberdeck_raw_line(&pipe_name, &line);
                    connected_bg.store(ok, Ordering::Release);
                }
            })
            .ok();
        Self {
            tx: Some(tx),
            stop,
            connected,
            join_handle: jh,
        }
    }

    pub fn is_connected(&self) -> bool {
        self.connected.load(Ordering::Acquire)
    }

    pub fn try_send_line(&self, line: String) {
        if let Some(ref tx) = self.tx {
            let _ = tx.try_send(line);
        }
    }
}

#[cfg(windows)]
impl Drop for DesktopEventSender {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Release);
        drop(self.tx.take());
        if let Some(jh) = self.join_handle.take() {
            let _ = jh.join();
        }
    }
}

#[cfg(not(windows))]
pub fn send_cyberdeck_command(_pipe_name: &str, _cmd: &str, _extra: Option<&str>) -> bool {
    false
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn formats_windows_pipe_paths() {
        assert_eq!(format_pipe_path("capri-avatar-alice"), r"\\.\pipe\capri-avatar-alice");
        assert_eq!(
            format_pipe_path(r"\\.\pipe\capri-avatar-alice"),
            r"\\.\pipe\capri-avatar-alice"
        );
    }
}
