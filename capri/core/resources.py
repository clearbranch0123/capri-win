"""
CAPRI-WIN // Package-safe & PyInstaller frozen runtime asset resolver.
Works identically in source checkouts (`capri/assets`), editable installs,
wheel installs (`site-packages/capri/assets`), and frozen PyInstaller bundles (`Capri.exe`).
"""

from __future__ import annotations

import os
import sys
from pathlib import Path
from typing import Optional

PACKAGE_DIR = Path(__file__).resolve().parent.parent
ROOT_DIR = PACKAGE_DIR.parent


def is_frozen_bundle() -> bool:
    """Return True when running inside a PyInstaller standalone executable (`Capri.exe`)."""
    return bool(getattr(sys, "frozen", False))


def get_bundle_root() -> Path:
    """Return the root directory containing bundled assets/docs (PyInstaller `_MEIPASS` or repo root)."""
    meipass = getattr(sys, "_MEIPASS", None)
    if meipass:
        return Path(meipass)
    if is_frozen_bundle():
        return Path(sys.executable).resolve().parent
    return ROOT_DIR


def get_assets_dir() -> Path:
    """Return the active runtime assets directory (frozen bundle, package `capri/assets`, or repo root)."""
    if is_frozen_bundle():
        base = get_bundle_root()
        for cand in (base / "capri" / "assets", base / "assets", Path(sys.executable).resolve().parent / "capri" / "assets"):
            if cand.exists():
                return cand
    pkg_assets = PACKAGE_DIR / "assets"
    if pkg_assets.exists():
        return pkg_assets
    legacy_assets = ROOT_DIR / "assets"
    if legacy_assets.exists():
        return legacy_assets
    return pkg_assets


def get_asset_path(*parts: str) -> Path:
    """Resolve a relative asset path inside the runtime assets directory."""
    return get_assets_dir().joinpath(*parts)


def resolve_asset_path(path_like: str | Path) -> Path:
    """
    Resolve a configured asset path (e.g. legacy `'assets/capri_voice_clean.wav'`,
    bare `'capri_voice_clean.wav'`, or an absolute path).
    """
    raw = Path(path_like).expanduser()
    if raw.is_absolute() and raw.exists():
        return raw
    if raw.exists():
        return raw
    parts = raw.parts
    if parts and parts[0] == "assets":
        candidate = get_assets_dir().joinpath(*parts[1:])
        if candidate.exists():
            return candidate
    candidate = get_assets_dir() / raw
    if candidate.exists():
        return candidate
    return raw


def resolve_rust_avatar_binary() -> Optional[Path]:
    """Locate the native Rust Win32 avatar binary (`capri-avatar-win.exe`) if built/bundled."""
    exe_name = "capri-avatar-win.exe" if os.name == "nt" else "capri-avatar-win"
    candidates: list[Path] = []
    if is_frozen_bundle():
        exe_dir = Path(sys.executable).resolve().parent
        candidates.extend([
            exe_dir / exe_name,
            get_bundle_root() / exe_name,
            exe_dir / "_internal" / exe_name,
        ])
    candidates.extend([
        ROOT_DIR / "rust" / "capri-avatar-win" / "target" / "release" / exe_name,
        ROOT_DIR / "rust" / "capri-avatar-win" / "target" / "debug" / exe_name,
    ])
    for cand in candidates:
        if cand.is_file():
            return cand
    return None


def build_avatar_spawn_argv(
    mode: str = "2d",
    parent_pid: Optional[int] = None,
    *,
    backend: str = "rust",
    layer: str = "topmost",
    lang: str = "ru",
) -> list[str]:
    """
    Build the child process argv to launch Capri's desktop avatar overlay.
    Defaults to the native Rust Win32 daemon (`capri-avatar-win.exe`) when available,
    falling back transparently to the Python Qt6 overlay if not built or explicitly set to `python`.
    """
    pid = os.getpid() if parent_pid is None else int(parent_pid)
    clean_mode = str(mode or "2d").strip().lower()
    clean_backend = str(backend or "rust").strip().lower()
    clean_layer = str(layer or "topmost").strip().lower()
    clean_lang = str(lang or "ru").strip().lower()

    if clean_backend == "rust" and clean_mode != "3d":
        rust_bin = resolve_rust_avatar_binary()
        if rust_bin is not None:
            sprites_dir = get_assets_dir() / "sprites_v2"
            return [
                str(rust_bin),
                "--sprites-dir",
                str(sprites_dir),
                "--parent-pid",
                str(pid),
                "--layer",
                clean_layer,
                "--lang",
                clean_lang,
            ]

    if is_frozen_bundle():
        return [
            sys.executable,
            "--avatar",
            "--mode",
            clean_mode,
            "--parent-pid",
            str(pid),
        ]
    exe = sys.executable
    pythonw = Path(exe).with_name("pythonw.exe")
    if pythonw.exists():
        exe = str(pythonw)
    return [
        exe,
        "-m",
        "capri.ui.overlay",
        "--mode",
        clean_mode,
        "--parent-pid",
        str(pid),
    ]
