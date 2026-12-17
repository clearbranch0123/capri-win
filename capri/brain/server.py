"""
Headless CLI entrypoint for running `CapriBrainService` (`python -m capri.brain.server` or `capri-brain`).
Zero Qt imports.
"""

from __future__ import annotations

import argparse
import asyncio
import ctypes
import logging
import sys
from typing import Optional

from .. import __version__
from .pipe_server import Win32BrainPipeServer
from .protocol import get_brain_pipe_name
from .service import CapriBrainService

logger = logging.getLogger(__name__)


def _is_pid_alive(pid: int) -> bool:
    if pid <= 0:
        return True
    if sys.platform != "win32":
        return True
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    SYNCHRONIZE = 0x00100000
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    STILL_ACTIVE = 259
    h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, False, int(pid))
    if not h:
        return False
    try:
        code = ctypes.c_uint32(0)
        ok = bool(k32.GetExitCodeProcess(h, ctypes.byref(code)))
        return ok and code.value == STILL_ACTIVE
    finally:
        k32.CloseHandle(h)


async def run_brain_server(
    *,
    pipe_name: Optional[str] = None,
    parent_pid: int = 0,
    service: Optional[CapriBrainService] = None,
    ready_event=None,
) -> None:
    loop = asyncio.get_running_loop()
    stop_event = asyncio.Event()

    def _trigger_stop() -> None:
        if not loop.is_closed():
            loop.call_soon_threadsafe(stop_event.set)

    svc = service if service is not None else CapriBrainService(on_shutdown=_trigger_stop)
    if getattr(svc, "_on_shutdown", None) is None:
        svc._on_shutdown = _trigger_stop

    pipe = pipe_name or get_brain_pipe_name()
    server = Win32BrainPipeServer(
        pipe_name=pipe,
        loop=loop,
        on_line=svc.handle_raw_line,
        on_disconnect=svc.on_client_disconnect,
    )
    server.start()
    svc.living.start()
    if ready_event is not None:
        ready_event.set()

    async def _watch_parent() -> None:
        if parent_pid <= 0:
            return
        while not stop_event.is_set():
            await asyncio.sleep(1.5)
            if not _is_pid_alive(parent_pid):
                stop_event.set()
                break

    watcher = asyncio.create_task(_watch_parent())
    try:
        await stop_event.wait()
    finally:
        await svc.living.stop()
        watcher.cancel()
        try:
            await watcher
        except asyncio.CancelledError:
            pass
        server.stop()


def main(argv: Optional[list[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Capri Headless Brain Service")
    parser.add_argument("--version", action="store_true", help="Print version and exit")
    parser.add_argument("--pipe", type=str, default=None, help="Override Named Pipe name")
    parser.add_argument("--parent-pid", type=int, default=0, help="Optional fallback parent PID watchdog")
    args = parser.parse_args(argv)

    if args.version:
        print(f"capri-brain {__version__}")
        return 0

    try:
        asyncio.run(run_brain_server(pipe_name=args.pipe, parent_pid=args.parent_pid))
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
