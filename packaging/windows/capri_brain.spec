# -*- mode: python ; coding: utf-8 -*-
r"""
CAPRI-WIN v0.3 // Zero-Qt Headless Python Brain PyInstaller Spec (`dist/capri-brain/capri-brain.exe`).

Usage:
    .\.venv\Scripts\pyinstaller.exe --clean --noconfirm packaging\windows\capri_brain.spec
"""

from pathlib import Path
from PyInstaller.utils.hooks import collect_all, collect_submodules

ROOT_DIR = Path(SPECPATH).resolve().parent.parent
ENTRY_SCRIPT = ROOT_DIR / "capri" / "brain_entry.py"
ICON_PATH = ROOT_DIR / "capri" / "assets" / "capri.ico"

datas = [
    (str(ROOT_DIR / "CHANGELOG.md"), "."),
    (str(ROOT_DIR / "LICENSE"), "."),
    (str(ROOT_DIR / "ASSETS_NOTICE.md"), "."),
]

binaries = []
hiddenimports = [
    "capri",
    "capri.brain",
    "capri.brain.server",
    "capri.brain.service",
    "capri.brain.protocol",
    "capri.brain.pipe_server",
    "capri.brain.client",
    "capri.ui.client",
    "capri.ui.avatar_ipc",
    "capri.ui.i18n",
    "capri.platform.windows",
    "capri.tools",
    "capri.tools.browser",
    "capri.tools.context",
    "capri.tools.desktop",
    "capri.tools.fs",
    "capri.tools.initiative",
    "capri.tools.media",
    "capri.tools.memory",
    "capri.tools.screen",
    "capri.tools.shell",
    "capri.tools.timers",
    "capri.tools.web",
    "capri.voice.tts",
    "capri.voice.stt",
    "capri.voice.ptt",
    "capri.voice.wake",
    "capri.voice.barge_in",
    "capri.voice.audio_devices",
    "winrt.windows.media.control",
    "winrt.windows.foundation",
    "pycaw.pycaw",
    "comtypes",
    "comtypes.stream",
    "miniaudio",
    "sounddevice",
    "edge_tts",
    "fish_audio_sdk",
    "certifi",
    "openai",
    "httpx",
    "aiohttp",
    "pydantic",
    "pydantic_core",
    "yaml",
    "dotenv",
    "PIL",
    "PIL.Image",
    "PIL.ImageGrab",
    "rich",
]

for pkg in ("sounddevice", "_sounddevice_data", "miniaudio", "winrt", "pycaw", "comtypes", "certifi"):
    try:
        p_datas, p_bins, p_hidden = collect_all(pkg)
        datas += p_datas
        binaries += p_bins
        hiddenimports += p_hidden
    except Exception:
        pass

# Strictly collect only headless runtime packages (NEVER capri.ui)
for sub_pkg in ("capri.brain", "capri.tools", "capri.core", "capri.voice", "capri.platform"):
    try:
        hiddenimports += collect_submodules(sub_pkg)
    except Exception:
        pass

excludes = [
    "PySide6",
    "shiboken6",
    "PyQt5",
    "PyQt6",
    "capri.ui.cyberdeck",
    "capri.ui.overlay",
    "capri.ui.quick_ask",
    "capri.ui.dashboard",
    "capri.ui.avatar_popover",
    "capri.ui.avatar_brain",
    "capri.ui.sprite_view",
    "capri.ui.surface_map",
    "capri.ui.widgets",
    "capri.ui.theme",
    "capri.ui.icons",
    "capri.ui.deck",
    "tkinter",
    "_tkinter",
    "matplotlib",
    "scipy",
    "IPython",
    "jupyter",
    "pytest",
    "av",
    "faster_whisper",
    "ctranslate2",
    "onnxruntime",
    "huggingface_hub",
    "hf_xet",
    "tokenizers",
    "vosk",
]

block_cipher = None

a = Analysis(
    [str(ENTRY_SCRIPT)],
    pathex=[str(ROOT_DIR)],
    binaries=binaries,
    datas=datas,
    hiddenimports=sorted(set(hiddenimports)),
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=excludes,
    win_no_prefer_redirects=False,
    win_private_assemblies=False,
    cipher=block_cipher,
    noarchive=False,
)

# Fail-closed guard: guarantee zero Qt / PySide6 / shiboken6 binaries or data leak into Brain bundle
_FORBIDDEN_QT_MARKERS = ("pyside6", "shiboken6", "pyqt5", "pyqt6", "qt6core", "qt6gui", "qt6widgets")


def _check_and_filter_qt(entries, kind_label: str):
    leaked = []
    for entry in entries:
        name = str(entry[0]).lower()
        src = str(entry[1]).lower() if len(entry) > 1 else ""
        if any(m in name or m in src for m in _FORBIDDEN_QT_MARKERS):
            leaked.append(f"{entry[0]} <- {entry[1]}")
    if leaked:
        raise RuntimeError(f"Zero-Qt violation in capri_brain.spec ({kind_label}): {leaked[:8]}")


_check_and_filter_qt(a.binaries, "binaries")
_check_and_filter_qt(a.datas, "datas")

# Prune non-x64 PortAudio binaries to slim down Windows bundle
_DROP_SUBSTRINGS = (
    "libportaudio.dylib",
    "libportaudio32bit",
    "libportaudioarm64",
)


def _keep_entry(toc_entry) -> bool:
    name = str(toc_entry[0]).lower()
    src = str(toc_entry[1]).lower() if len(toc_entry) > 1 else ""
    return not any(bad in name or bad in src for bad in _DROP_SUBSTRINGS)


a.binaries = [e for e in a.binaries if _keep_entry(e)]
a.datas = [e for e in a.datas if _keep_entry(e)]

pyz = PYZ(a.pure, a.zipped_data, cipher=block_cipher)

exe = EXE(
    pyz,
    a.scripts,
    [],
    exclude_binaries=True,
    name="capri-brain",
    debug=False,
    bootloader_ignore_signals=False,
    strip=False,
    upx=False,
    console=False,
    disable_windowed_traceback=False,
    argv_emulation=False,
    target_arch=None,
    codesign_identity=None,
    entitlements_file=None,
    icon=str(ICON_PATH) if ICON_PATH.exists() else None,
)

coll = COLLECT(
    exe,
    a.binaries,
    a.zipfiles,
    a.datas,
    strip=False,
    upx=False,
    upx_exclude=[],
    name="capri-brain",
)
