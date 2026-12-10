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


def build_avatar_spawn_argv(mode: str = "2d", parent_pid: Optional[int] = None) -> list[str]:
    """
    Build the child process argv to launch Capri's desktop avatar overlay
    in both normal Python venvs (`pythonw.exe -m capri.ui.overlay`) and frozen `Capri.exe` (`Capri.exe --avatar`).
    """
    pid = os.getpid() if parent_pid is None else int(parent_pid)
    if is_frozen_bundle():
        return [
            sys.executable,
            "--avatar",
            "--mode",
            str(mode or "2d"),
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
        str(mode or "2d"),
        "--parent-pid",
        str(pid),
    ]
