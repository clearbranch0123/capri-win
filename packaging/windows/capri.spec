# -*- mode: python ; coding: utf-8 -*-
r"""
CAPRI-WIN // PyInstaller Standalone Windows 11 Build Spec (`dist/Capri/Capri.exe`).

Usage:
    .\.venv\Scripts\pyinstaller.exe --clean --noconfirm packaging\windows\capri.spec
"""

from pathlib import Path
from PyInstaller.utils.hooks import collect_all, collect_submodules

ROOT_DIR = Path(SPECPATH).resolve().parent.parent
ENTRY_SCRIPT = ROOT_DIR / "capri" / "app_entry.py"
ICON_PATH = ROOT_DIR / "capri" / "assets" / "capri.ico"

datas = [
    (str(ROOT_DIR / "capri" / "assets"), "capri/assets"),
    (str(ROOT_DIR / "CHANGELOG.md"), "."),
    (str(ROOT_DIR / "LICENSE"), "."),
    (str(ROOT_DIR / "ASSETS_NOTICE.md"), "."),
]
# Offline Vosk Wake-Word model (~87 MiB extracted) is intentionally excluded from
# the base installer and downloaded on demand with SHA-256 verification via
# Settings -> Voice -> Download model (stored under %APPDATA%\Capri\models\).

binaries = []
rust_avatar_exe = ROOT_DIR / "rust" / "capri-avatar-win" / "target" / "release" / "capri-avatar-win.exe"
if rust_avatar_exe.is_file():
    binaries.append((str(rust_avatar_exe), "."))
hiddenimports = [
    "capri.app_entry",
    "capri.cli",
    "capri.ui.cyberdeck",
    "capri.ui.overlay",
    "capri.ui.quick_ask",
    "capri.ui.dashboard",
    "capri.ui.avatar_popover",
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
    "PySide6.QtSvg",
    "PySide6.QtNetwork",
    "PySide6.QtGui",
    "PySide6.QtWidgets",
    "PySide6.QtCore",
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
    # Explicit hiddenimports for lazy-loaded startup modules
    "openai",
    "httpx",
    "aiohttp",
    "PIL",
    "PIL.Image",
    "PIL.ImageGrab",
    "rich",
]

for pkg in ("sounddevice", "_sounddevice_data", "miniaudio", "vosk", "winrt", "pycaw", "comtypes", "certifi"):
    try:
        p_datas, p_bins, p_hidden = collect_all(pkg)
        datas += p_datas
        binaries += p_bins
        hiddenimports += p_hidden
    except Exception:
        pass

for sub_pkg in ("capri.tools", "capri.core", "capri.ui", "capri.voice", "capri.platform"):
    try:
        hiddenimports += collect_submodules(sub_pkg)
    except Exception:
        pass

excludes = [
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
    "PySide6.QtWebEngineCore",
    "PySide6.QtWebEngineWidgets",
    "PySide6.QtWebEngineQuick",
    "PySide6.Qt3DCore",
    "PySide6.Qt3DRender",
    "PySide6.Qt3DInput",
    "PySide6.Qt3DLogic",
    "PySide6.Qt3DExtras",
    "PySide6.QtCharts",
    "PySide6.QtMultimedia",
    "PySide6.QtMultimediaWidgets",
    "PySide6.QtPdf",
    "PySide6.QtPdfWidgets",
    "PySide6.QtSql",
    "PySide6.QtTest",
    "PySide6.QtQuick",
    "PySide6.QtQuickWidgets",
    "PySide6.QtQuick3D",
    "PySide6.QtQml",
    "PySide6.QtOpenGL",
    "PySide6.QtOpenGLWidgets",
    "PySide6.QtDesigner",
    "PySide6.QtHelp",
    "PySide6.QtPrintSupport",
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

# Prune unused Qt6 WebEngine/QML/3D/Multimedia/PDF DLLs and non-x64 PortAudio binaries
# (keeps Qt6Core, Qt6Gui, Qt6Widgets, Qt6Svg, Qt6Network, platforms/qwindows, imageformats, styles)
_DROP_SUBSTRINGS = (
    "qt6webengine",
    "qtwebengineprocess",
    "qt6quick",
    "qt6qml",
    "qt6pdf",
    "qt63d",
    "qt6multimedia",
    "qt6designer",
    "qt6shadertools",
    "qt6charts",
    "qt6graphs",
    "qt6virtualkeyboard",
    "qt6test",
    "qt6sql",
    "qt6sensors",
    "qt6positioning",
    "qt6location",
    "qt6bluetooth",
    "qt6remoteobjects",
    "qt6scxml",
    "qt6statemachine",
    "qt6texttospeech",
    "qt6webchannel",
    "qt6websockets",
    "qt6datavisualization",
    "qt6opengl",
    "qt6spatialaudio",
    "qt6nfc",
    "qt6serial",
    "qt6httpserver",
    "qt6help",
    "qt6printsupport",
    "qt6labs",
    "qtopengl",
    "qtquick",
    "qtqml",
    "qtwebengine",
    "qtpdf",
    "qtmultimedia",
    "qt3d",
    "qtcharts",
    "qtsql",
    "qttest",
    "qtdesigner",
    "opengl32sw.dll",
    "d3dcompiler_47.dll",
    "pyside6\\qml\\",
    "pyside6/qml/",
    "pyside6\\translations\\",
    "pyside6/translations/",
    "pyside6\\resources\\",
    "pyside6/resources/",
    "libportaudio.dylib",
    "libportaudio32bit",
    "libportaudioarm64",
)


def _keep_entry(toc_entry) -> bool:
    name = str(toc_entry[0]).lower()
    src = str(toc_entry[1]).lower() if len(toc_entry) > 1 else ""
    combined = f"{name} {src}"
    return not any(bad in combined for bad in _DROP_SUBSTRINGS)


a.binaries = [e for e in a.binaries if _keep_entry(e)]
a.datas = [e for e in a.datas if _keep_entry(e)]

pyz = PYZ(a.pure, a.zipped_data, cipher=block_cipher)

exe = EXE(
    pyz,
    a.scripts,
    [],
    exclude_binaries=True,
    name="Capri",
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
    name="Capri",
)
