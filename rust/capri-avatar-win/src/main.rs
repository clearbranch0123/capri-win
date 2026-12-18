#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod physics;
mod protocol;
mod renderer;
mod sprites;
mod win32_ipc;
#[cfg(windows)]
mod win32_overlay;
mod win32_shelves;

use std::env;
use std::path::PathBuf;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{mpsc, Arc};
use std::time::Duration;

use protocol::{AvatarLayer, IpcCommand};
use sprites::{resolve_bundled_sprites_dir, SpriteStore};
use win32_ipc::{
    acquire_lock_file, default_avatar_pipe_name, default_cyberdeck_pipe_name, remove_pid_file,
    write_pid_file,
};

struct CliArgs {
    sprites_dir: Option<PathBuf>,
    pipe_name: String,
    cyberdeck_pipe: String,
    parent_pid: u32,
    layer: AvatarLayer,
    lang: String,
    headless_ipc: bool,
    show_version: bool,
}

fn parse_args() -> CliArgs {
    let mut args = CliArgs {
        sprites_dir: None,
        pipe_name: default_avatar_pipe_name(),
        cyberdeck_pipe: default_cyberdeck_pipe_name(),
        parent_pid: 0,
        layer: AvatarLayer::Topmost,
        lang: "ru".to_string(),
        headless_ipc: false,
        show_version: false,
    };

    let mut it = env::args().skip(1);
    while let Some(arg) = it.next() {
        match arg.as_str() {
            "--version" | "-V" => args.show_version = true,
            "--headless-ipc" => args.headless_ipc = true,
            "--sprites-dir" => {
                if let Some(v) = it.next() {
                    args.sprites_dir = Some(PathBuf::from(v));
                }
            }
            "--pipe" => {
                if let Some(v) = it.next() {
                    args.pipe_name = v;
                }
            }
            "--cyberdeck-pipe" => {
                if let Some(v) = it.next() {
                    args.cyberdeck_pipe = v;
                }
            }
            "--parent-pid" => {
                if let Some(v) = it.next() {
                    args.parent_pid = v.parse::<u32>().unwrap_or(0);
                }
            }
            "--layer" => {
                if let Some(v) = it.next() {
                    args.layer = AvatarLayer::parse(&v);
                }
            }
            "--lang" => {
                if let Some(v) = it.next() {
                    let low = v.trim().to_ascii_lowercase();
                    if low == "ru" || low == "en" {
                        args.lang = low;
                    }
                }
            }
            "--mode" => {
                let _ = it.next(); // accepted for compatibility with Python avatar CLI
            }
            _ => {}
        }
    }
    args
}

fn main() {
    let cli = parse_args();
    if cli.show_version {
        println!("capri-avatar-win {}", env!("CARGO_PKG_VERSION"));
        return;
    }

    let _lock = acquire_lock_file();
    let pid_file = write_pid_file();

    let bundled_sprites = resolve_bundled_sprites_dir(cli.sprites_dir.as_deref());
    let mut sprites = SpriteStore::new(bundled_sprites, None);

    let (tx, rx) = mpsc::channel::<IpcCommand>();
    let hwnd_atomic = Arc::new(AtomicUsize::new(0));

    #[cfg(windows)]
    let mut pipe_server = {
        let hwnd_ref = Arc::clone(&hwnd_atomic);
        win32_ipc::spawn_named_pipe_server(cli.pipe_name.clone(), tx, move || {
            let h = hwnd_ref.load(Ordering::Acquire);
            if h != 0 {
                win32_overlay::post_ipc_wakeup(h);
            }
        })
    };

    if cli.headless_ipc {
        // Headless IPC loop used for zero-Qt E2E IPC integration testing
        let mut visual = renderer::AvatarVisualState::default();
        visual.avatar_layer = cli.layer;
        visual.ui_language = cli.lang.clone();
        let mut physics = physics::AvatarPhysics2D::new(
            renderer::CANVAS_W as f64,
            renderer::CANVAS_H as f64,
            100.0,
            100.0,
        );
        let rend = renderer::AvatarRenderer::new();
        let mut pm = tiny_skia::Pixmap::new(renderer::CANVAS_W, renderer::CANVAS_H).unwrap();
        loop {
            match rx.recv_timeout(Duration::from_millis(100)) {
                Ok(cmd) => {
                    let (quit, _) = visual.apply_ipc(cmd, &mut sprites, &mut physics);
                    rend.render(&mut pm, &visual, &physics, &mut sprites);
                    if quit {
                        break;
                    }
                }
                Err(mpsc::RecvTimeoutError::Timeout) => {
                    if cli.parent_pid > 0 && !win32_shelves::is_parent_alive(cli.parent_pid) {
                        break;
                    }
                }
                Err(mpsc::RecvTimeoutError::Disconnected) => break,
            }
        }
    } else {
        #[cfg(windows)]
        {
            let hwnd_ref = Arc::clone(&hwnd_atomic);
            let opts = win32_overlay::OverlayRunOptions {
                cyberdeck_pipe: cli.cyberdeck_pipe,
                parent_pid: cli.parent_pid,
                initial_layer: cli.layer,
                initial_lang: cli.lang,
            };
            let _ = win32_overlay::run_win32_overlay(sprites, rx, opts, move |h| {
                hwnd_ref.store(h, Ordering::Release);
            });
        }
    }

    #[cfg(windows)]
    if let Some(ref mut srv) = pipe_server {
        srv.shutdown();
    }

    if let Some(ref p) = pid_file {
        remove_pid_file(p);
    }
}
