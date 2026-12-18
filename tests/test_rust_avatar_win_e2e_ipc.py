"""Zero-Qt End-to-End Windows Named Pipe IPC test between Python and native Rust `capri-avatar-win.exe`."""
from __future__ import annotations

import os
import subprocess
import sys
import time
import uuid
from pathlib import Path

import pytest

from capri.core.resources import build_avatar_spawn_argv, resolve_rust_avatar_binary
from capri.ui.avatar_ipc import encode_avatar_ipc_message, send_named_pipe_payload


def _find_rust_binary() -> Path | None:
    return resolve_rust_avatar_binary()


def test_build_avatar_spawn_argv_defaults_to_rust_when_built():
    rust_bin = _find_rust_binary()
    if rust_bin is None:
        if os.environ.get("CAPRI_REQUIRE_RUST_AVATAR_E2E") == "1":
            pytest.fail("capri-avatar-win.exe must be built when CAPRI_REQUIRE_RUST_AVATAR_E2E=1")
        pytest.skip("capri-avatar-win.exe not built yet")

    argv_rust = build_avatar_spawn_argv(mode="2d", parent_pid=1234, backend="rust", layer="normal", lang="en")
    assert Path(argv_rust[0]).resolve() == rust_bin.resolve()
    assert "--layer" in argv_rust and "normal" in argv_rust
    assert "--lang" in argv_rust and "en" in argv_rust

    argv_py = build_avatar_spawn_argv(mode="2d", parent_pid=1234, backend="python")
    assert "capri.ui.overlay" in argv_py or "--avatar" in argv_py


@pytest.mark.skipif(sys.platform != "win32", reason="Windows Named Pipe E2E test")
def test_rust_avatar_win_named_pipe_e2e_ipc(tmp_path):
    rust_bin = _find_rust_binary()
    if rust_bin is None:
        if os.environ.get("CAPRI_REQUIRE_RUST_AVATAR_E2E") == "1":
            pytest.fail("capri-avatar-win.exe missing")
        pytest.skip("capri-avatar-win.exe not built yet")

    repo_root = Path(__file__).resolve().parent.parent
    sprites_dir = repo_root / "capri" / "assets" / "sprites_v2"
    pipe_name = f"capri-avatar-rust-e2e-{uuid.uuid4().hex[:10]}"
    runtime_dir = tmp_path / "runtime"
    pid_file = runtime_dir / "avatar.pid"

    env = dict(os.environ)
    env["CAPRI_CONFIG_DIR"] = str(tmp_path / "config")
    env["CAPRI_RUNTIME_DIR"] = str(runtime_dir)
    env["CAPRI_AVATAR_PID"] = str(pid_file)
    env["CAPRI_AVATAR_SOCKET"] = pipe_name

    proc = subprocess.Popen(
        [
            str(rust_bin),
            "--headless-ipc",
            "--pipe",
            pipe_name,
            "--sprites-dir",
            str(sprites_dir),
            "--parent-pid",
            str(os.getpid()),
            "--layer",
            "topmost",
            "--lang",
            "ru",
        ],
        env=env,
        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )

    try:
        # Wait for Rust Named Pipe server to come online (should take < 150ms)
        deadline = time.monotonic() + 5.0
        connected = False
        while time.monotonic() < deadline:
            if proc.poll() is not None:
                pytest.fail(f"capri-avatar-win exited prematurely with code {proc.returncode}")
            raw = encode_avatar_ipc_message({"state": "idle"})
            if send_named_pipe_payload(pipe_name, raw, timeout=0.1, expect_reply=False):
                connected = True
                break
            time.sleep(0.05)

        assert connected, "Rust Named Pipe server did not accept connection in time"
        assert pid_file.exists() and pid_file.read_text(encoding="utf-8").strip() == str(proc.pid)

        # Stream full v:1 IPC command set to the live Rust daemon
        commands = [
            {"state": "speaking", "text": "Привет из Rust!", "metadata": {"mouth_envelope": [0, 2, 4, 1]}},
            {"type": "audio_level", "level": 0.65, "source": "tts"},
            {"type": "config_sync", "avatar_layer": "desktop", "physics_enabled": False, "ui_language": "en"},
            {"type": "power_saver", "active": True, "override": True, "reason": "test"},
            {"type": "power_saver", "active": False, "override": None, "reason": "test"},
            {"type": "focus_timer", "action": "start", "minutes": 25},
            {"type": "focus_timer", "action": "stop"},
            {"type": "locomotion", "action": "home"},
            {"type": "control", "command": "quit"},
        ]
        for payload in commands:
            raw = encode_avatar_ipc_message(payload)
            cmd_deadline = time.monotonic() + 1.5
            ok = False
            while time.monotonic() < cmd_deadline:
                if send_named_pipe_payload(pipe_name, raw, timeout=0.5, expect_reply=False):
                    ok = True
                    break
                time.sleep(0.03)
            assert ok is True, f"Failed to deliver IPC command: {payload}"

        rc = proc.wait(timeout=4.0)
        assert rc == 0, f"Expected clean exit code 0 on quit, got {rc}"
        assert not pid_file.exists(), "Rust daemon must clean up its PID file on clean exit"
    finally:
        if proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=2.0)
            except Exception:
                proc.kill()
