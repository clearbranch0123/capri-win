"""
CAPRI-WIN // Unified Standalone Executable Entrypoint (`Capri.exe`).

Dispatches cleanly for PyInstaller Windows 11 builds (and direct `python -m capri.app_entry`):
- `Capri.exe --avatar [--mode 2d|3d] [--parent-pid N]` -> launches transparent desktop avatar overlay.
- `Capri.exe --doctor | --bugreport | --watch ... | --cli ...` -> launches CLI utility.
- `Capri.exe [--toggle | --ask | --show | --hide | --look-region | --quit]` -> launches Cyberdeck GUI.
"""

from __future__ import annotations

import multiprocessing
import os
import sys
from pathlib import Path


def _ensure_gui_stdio() -> None:
    """Prevent crashes when running windowed `Capri.exe` / `pythonw.exe` where stdout/stderr are None or cp1251."""
    for stream_name in ("stdout", "stderr"):
        stream = getattr(sys, stream_name, None)
        if stream is not None and hasattr(stream, "reconfigure"):
            try:
                stream.reconfigure(encoding="utf-8", errors="replace")
            except Exception:
                pass
    if sys.stdout is not None and sys.stderr is not None:
        return
    try:
        local_app = (os.environ.get("LOCALAPPDATA") or "").strip()
        log_dir = (Path(local_app) / "Capri" / "runtime") if local_app else (Path.home() / "AppData" / "Local" / "Capri" / "runtime")
        log_dir.mkdir(parents=True, exist_ok=True)
        fh = open(log_dir / "capri.log", "a", encoding="utf-8", errors="replace")
    except Exception:
        fh = open(os.devnull, "w", encoding="utf-8")
    if sys.stdout is None:
        sys.stdout = fh
    if sys.stderr is None:
        sys.stderr = fh


def main(argv: list[str] | None = None) -> int:
    multiprocessing.freeze_support()
    _ensure_gui_stdio()
    args = list(sys.argv[1:] if argv is None else argv)

    if "--avatar" in args:
        clean_args = [a for a in args if a != "--avatar"]
        sys.argv = [sys.argv[0], *clean_args]
        from capri.ui.overlay import launch_avatar

        launch_avatar()
        return 0

    cli_flags = {"--cli", "--doctor", "doctor", "--bugreport", "bugreport", "--watch", "watch"}
    if any(a in cli_flags for a in args):
        clean_args = [a for a in args if a != "--cli"]
        from capri.cli import cli_main

        return int(cli_main(clean_args) or 0)

    from capri.ui.cyberdeck import launch_cyberdeck

    return int(launch_cyberdeck(args) or 0)


if __name__ == "__main__":
    raise SystemExit(main())
