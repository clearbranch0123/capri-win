"""
Win32 duplex overlapped Named Pipe server (`\\\\.\\pipe\\capri-brain-<user>`).

Security guarantees:
- Strict fail-closed owner-only SDDL DACL: `D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)`
  (Creator Owner, Administrators, SYSTEM only) — raises on failure, NEVER falls back to null ACL.
- Remote SMB/network clients blocked via `PIPE_REJECT_REMOTE_CLIENTS`.
- Concurrent reader and writer on duplex handles always use separate `OVERLAPPED` structs
  and separate manual-reset `hEvent` objects, cleanly drained with `CancelIoEx` +
  `GetOverlappedResult(..., True)` prior to closing any handle.
- Zero Qt imports.
"""

from __future__ import annotations

import asyncio
import ctypes
import ctypes.wintypes as wt
import logging
import queue
import sys
import threading
import uuid
from typing import Any, Awaitable, Callable, Optional

from .protocol import (
    BRAIN_IPC_MAX_LINE_BYTES,
    BRAIN_IPC_SDDL,
    encode_frame,
    format_brain_pipe_path,
    make_error,
)

logger = logging.getLogger(__name__)

# Win32 constants
_PIPE_ACCESS_DUPLEX = 0x00000003
_FILE_FLAG_OVERLAPPED = 0x40000000
_PIPE_TYPE_BYTE = 0x00000000
_PIPE_READMODE_BYTE = 0x00000000
_PIPE_WAIT = 0x00000000
_PIPE_REJECT_REMOTE_CLIENTS = 0x00000008

_ERROR_IO_PENDING = 997
_ERROR_PIPE_CONNECTED = 535
_ERROR_BROKEN_PIPE = 109
_ERROR_NO_DATA = 232
_ERROR_NOT_FOUND = 1168
_WAIT_OBJECT_0 = 0
_INFINITE = 0xFFFFFFFF
_INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
_SDDL_REVISION_1 = 1
_WRITE_QUEUE_MAXSIZE = 256
_WRITE_WAIT_TIMEOUT_MS = 5000
_CLOSE_SENTINEL = object()


class _OVERLAPPED(ctypes.Structure):
    _fields_ = [
        ("Internal", ctypes.c_size_t),
        ("InternalHigh", ctypes.c_size_t),
        ("Offset", wt.DWORD),
        ("OffsetHigh", wt.DWORD),
        ("hEvent", ctypes.c_void_p),
    ]


class _SECURITY_ATTRIBUTES(ctypes.Structure):
    _fields_ = [
        ("nLength", wt.DWORD),
        ("lpSecurityDescriptor", ctypes.c_void_p),
        ("bInheritHandle", wt.BOOL),
    ]


def _load_win32_apis():
    if sys.platform != "win32":
        raise RuntimeError("Win32BrainPipeServer requires Windows")
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    adv = ctypes.WinDLL("advapi32", use_last_error=True)

    adv.ConvertStringSecurityDescriptorToSecurityDescriptorW.restype = wt.BOOL
    adv.ConvertStringSecurityDescriptorToSecurityDescriptorW.argtypes = [
        wt.LPCWSTR,
        wt.DWORD,
        ctypes.POINTER(ctypes.c_void_p),
        ctypes.POINTER(wt.DWORD),
    ]

    k32.LocalFree.restype = ctypes.c_void_p
    k32.LocalFree.argtypes = [ctypes.c_void_p]

    k32.CreateNamedPipeW.restype = ctypes.c_void_p
    k32.CreateNamedPipeW.argtypes = [
        wt.LPCWSTR,
        wt.DWORD,
        wt.DWORD,
        wt.DWORD,
        wt.DWORD,
        wt.DWORD,
        wt.DWORD,
        ctypes.POINTER(_SECURITY_ATTRIBUTES),
    ]
    k32.ConnectNamedPipe.restype = wt.BOOL
    k32.ConnectNamedPipe.argtypes = [ctypes.c_void_p, ctypes.POINTER(_OVERLAPPED)]
    k32.DisconnectNamedPipe.restype = wt.BOOL
    k32.DisconnectNamedPipe.argtypes = [ctypes.c_void_p]

    k32.CreateEventW.restype = ctypes.c_void_p
    k32.CreateEventW.argtypes = [ctypes.c_void_p, wt.BOOL, wt.BOOL, wt.LPCWSTR]
    k32.SetEvent.restype = wt.BOOL
    k32.SetEvent.argtypes = [ctypes.c_void_p]
    k32.ResetEvent.restype = wt.BOOL
    k32.ResetEvent.argtypes = [ctypes.c_void_p]

    k32.WaitForSingleObject.restype = wt.DWORD
    k32.WaitForSingleObject.argtypes = [ctypes.c_void_p, wt.DWORD]
    k32.WaitForMultipleObjects.restype = wt.DWORD
    k32.WaitForMultipleObjects.argtypes = [wt.DWORD, ctypes.POINTER(ctypes.c_void_p), wt.BOOL, wt.DWORD]

    k32.CancelIoEx.restype = wt.BOOL
    k32.CancelIoEx.argtypes = [ctypes.c_void_p, ctypes.POINTER(_OVERLAPPED)]
    k32.GetOverlappedResult.restype = wt.BOOL
    k32.GetOverlappedResult.argtypes = [
        ctypes.c_void_p,
        ctypes.POINTER(_OVERLAPPED),
        ctypes.POINTER(wt.DWORD),
        wt.BOOL,
    ]
    k32.ReadFile.restype = wt.BOOL
    k32.ReadFile.argtypes = [
        ctypes.c_void_p,
        ctypes.c_void_p,
        wt.DWORD,
        ctypes.POINTER(wt.DWORD),
        ctypes.POINTER(_OVERLAPPED),
    ]
    k32.WriteFile.restype = wt.BOOL
    k32.WriteFile.argtypes = [
        ctypes.c_void_p,
        ctypes.c_void_p,
        wt.DWORD,
        ctypes.POINTER(wt.DWORD),
        ctypes.POINTER(_OVERLAPPED),
    ]
    k32.CloseHandle.restype = wt.BOOL
    k32.CloseHandle.argtypes = [ctypes.c_void_p]
    return k32, adv


def _cancel_and_drain(k32, handle: int, ov: _OVERLAPPED) -> None:
    xfer = wt.DWORD(0)
    ok = bool(k32.CancelIoEx(handle, ctypes.byref(ov)))
    if not ok and ctypes.get_last_error() != _ERROR_NOT_FOUND:
        k32.CancelIoEx(handle, None)
    k32.GetOverlappedResult(handle, ctypes.byref(ov), ctypes.byref(xfer), True)


class BrainPipeConnection:
    """Thread-safe non-blocking frame queue + refcounted lifetime for one Named Pipe client."""

    def __init__(
        self,
        *,
        client_id: str,
        pipe_handle: int,
        k32,
        shutdown_event: int,
    ):
        self.client_id = client_id
        self._handle: Optional[int] = pipe_handle
        self._k32 = k32
        self._shutdown_event = shutdown_event
        self._state_lock = threading.Lock()
        self._conn_stop_ev: Optional[int] = k32.CreateEventW(None, True, False, None)
        if not self._conn_stop_ev:
            raise OSError(f"CreateEventW(conn_stop_ev) failed: {ctypes.get_last_error()}")
        self._out_q: queue.Queue[Any] = queue.Queue(maxsize=_WRITE_QUEUE_MAXSIZE)
        self._closed = False
        # One ref for reader thread, one ref for writer thread; handle closes when both exit.
        self._io_refs = 2

    def is_closed(self) -> bool:
        with self._state_lock:
            return self._closed or self._handle is None

    def get_handle(self) -> Optional[int]:
        with self._state_lock:
            if self._closed:
                return None
            return self._handle

    def send_frame(self, frame: dict) -> bool:
        """Encode and enqueue one NDJSON frame without blocking the caller or asyncio loop."""
        try:
            raw = encode_frame(frame)
        except Exception as exc:
            logger.warning("Refusing oversized/unencodable frame for %s: %s", self.client_id, exc)
            return False

        with self._state_lock:
            if self._closed or self._handle is None:
                return False
            try:
                self._out_q.put_nowait(raw)
                return True
            except queue.Full:
                logger.warning(
                    "Outbound pipe queue overflow (%d frames) for slow/stalled client %s; closing connection",
                    _WRITE_QUEUE_MAXSIZE,
                    self.client_id,
                )
                self._request_close_locked()
                return False

    def _request_close_locked(self) -> None:
        if self._closed:
            return
        self._closed = True
        if self._conn_stop_ev:
            try:
                self._k32.SetEvent(self._conn_stop_ev)
            except Exception:
                pass
        try:
            self._out_q.put_nowait(_CLOSE_SENTINEL)
        except queue.Full:
            pass

    def request_close(self) -> None:
        """Signal reader & writer threads for this connection to abort and exit."""
        with self._state_lock:
            self._request_close_locked()

    def release_io_ref(self) -> None:
        """Drop one I/O thread reference; closes the pipe handle once both reader & writer exit."""
        h: Optional[int] = None
        ev: Optional[int] = None
        with self._state_lock:
            self._io_refs -= 1
            if self._io_refs > 0:
                return
            self._closed = True
            h = self._handle
            self._handle = None
            ev = self._conn_stop_ev
            self._conn_stop_ev = None

        if h is not None:
            try:
                self._k32.DisconnectNamedPipe(h)
            except Exception:
                pass
            try:
                self._k32.CloseHandle(h)
            except Exception:
                pass
        if ev:
            try:
                self._k32.CloseHandle(ev)
            except Exception:
                pass

    def close(self) -> None:
        self.request_close()


class Win32BrainPipeServer:
    """
    Fail-closed Windows Named Pipe server driving a headless asyncio Brain service.

    Each connected client gets its own `BrainPipeConnection` reader thread feeding
    `on_line(client_id, raw_line, send_fn)` onto the owning `asyncio` event loop.
    """

    def __init__(
        self,
        *,
        pipe_name: str,
        loop: asyncio.AbstractEventLoop,
        on_line: Callable[[str, bytes, Callable[[dict], bool]], Awaitable[None]],
        on_disconnect: Callable[[str], Awaitable[None]],
        sddl: str = BRAIN_IPC_SDDL,
    ):
        self.pipe_name = pipe_name
        self.pipe_path = format_brain_pipe_path(pipe_name)
        self.loop = loop
        self.on_line = on_line
        self.on_disconnect = on_disconnect
        self.sddl = sddl

        self._k32, self._adv = _load_win32_apis()
        self._shutdown_ev: Optional[int] = None
        self._accept_thread: Optional[threading.Thread] = None
        self._client_threads: list[threading.Thread] = []
        self._connections: dict[str, BrainPipeConnection] = {}
        self._lock = threading.Lock()
        self._started = False

    def _create_secured_pipe_instance(self) -> int:
        sd = ctypes.c_void_p()
        ok = bool(
            self._adv.ConvertStringSecurityDescriptorToSecurityDescriptorW(
                self.sddl,
                _SDDL_REVISION_1,
                ctypes.byref(sd),
                None,
            )
        )
        # Strict fail-closed: NEVER fall back to NULL SecurityDescriptor!
        if not ok or not sd.value:
            err = ctypes.get_last_error()
            raise RuntimeError(f"Failed to construct owner-only pipe SDDL security descriptor (err={err})")

        try:
            sa = _SECURITY_ATTRIBUTES(
                nLength=ctypes.sizeof(_SECURITY_ATTRIBUTES),
                lpSecurityDescriptor=sd.value,
                bInheritHandle=False,
            )
            handle = self._k32.CreateNamedPipeW(
                self.pipe_path,
                _PIPE_ACCESS_DUPLEX | _FILE_FLAG_OVERLAPPED,
                _PIPE_TYPE_BYTE | _PIPE_READMODE_BYTE | _PIPE_WAIT | _PIPE_REJECT_REMOTE_CLIENTS,
                16,
                BRAIN_IPC_MAX_LINE_BYTES,
                BRAIN_IPC_MAX_LINE_BYTES,
                100,
                ctypes.byref(sa),
            )
            if not handle or handle == _INVALID_HANDLE_VALUE:
                err = ctypes.get_last_error()
                raise OSError(f"CreateNamedPipeW({self.pipe_path}) failed with WinError {err}")
            return int(handle)
        finally:
            self._k32.LocalFree(sd)

    def start(self) -> None:
        if self._started:
            return
        self._shutdown_ev = self._k32.CreateEventW(None, True, False, None)
        if not self._shutdown_ev:
            raise RuntimeError("CreateEventW failed for shutdown signal")
        # Eagerly verify/bind the first pipe instance synchronously so callers know the pipe
        # is immediately connectable and fail-closed SDDL succeeded before returning.
        first_handle = self._create_secured_pipe_instance()
        self._started = True
        self._accept_thread = threading.Thread(
            target=self._accept_loop,
            args=(first_handle,),
            name="CapriBrainPipeAccept",
            daemon=True,
        )
        self._accept_thread.start()

    def _accept_loop(self, prebound_handle: Optional[int]) -> None:
        assert self._shutdown_ev is not None
        conn_ev = self._k32.CreateEventW(None, True, False, None)
        if not conn_ev:
            if prebound_handle is not None:
                self._k32.CloseHandle(prebound_handle)
            return

        pending_handle = prebound_handle
        try:
            while self._k32.WaitForSingleObject(self._shutdown_ev, 0) != _WAIT_OBJECT_0:
                if pending_handle is None:
                    try:
                        pending_handle = self._create_secured_pipe_instance()
                    except Exception as exc:
                        logger.error("Brain pipe bind error: %s", exc)
                        if self._k32.WaitForSingleObject(self._shutdown_ev, 150) == _WAIT_OBJECT_0:
                            break
                        continue

                h_pipe = pending_handle
                pending_handle = None

                self._k32.ResetEvent(conn_ev)
                ov = _OVERLAPPED()
                ov.hEvent = conn_ev
                connected = bool(self._k32.ConnectNamedPipe(h_pipe, ctypes.byref(ov)))
                if not connected:
                    err = ctypes.get_last_error()
                    if err == _ERROR_PIPE_CONNECTED:
                        connected = True
                    elif err == _ERROR_IO_PENDING:
                        handles = (ctypes.c_void_p * 2)(self._shutdown_ev, conn_ev)
                        wait = self._k32.WaitForMultipleObjects(2, handles, False, _INFINITE)
                        if wait == _WAIT_OBJECT_0:
                            _cancel_and_drain(self._k32, h_pipe, ov)
                            self._k32.CloseHandle(h_pipe)
                            break
                        if wait == _WAIT_OBJECT_0 + 1:
                            dummy = wt.DWORD(0)
                            connected = bool(self._k32.GetOverlappedResult(h_pipe, ctypes.byref(ov), ctypes.byref(dummy), False))
                        else:
                            _cancel_and_drain(self._k32, h_pipe, ov)

                if not connected:
                    self._k32.CloseHandle(h_pipe)
                    continue

                client_id = str(uuid.uuid4())
                try:
                    conn = BrainPipeConnection(
                        client_id=client_id,
                        pipe_handle=h_pipe,
                        k32=self._k32,
                        shutdown_event=self._shutdown_ev,
                    )
                except Exception as exc:
                    logger.warning("Failed to initialize pipe connection %s: %s", client_id, exc)
                    self._k32.DisconnectNamedPipe(h_pipe)
                    self._k32.CloseHandle(h_pipe)
                    continue

                t_read = threading.Thread(
                    target=self._client_reader_loop,
                    args=(conn,),
                    name=f"CapriBrainReader-{client_id[:8]}",
                    daemon=True,
                )
                t_write = threading.Thread(
                    target=self._client_writer_loop,
                    args=(conn,),
                    name=f"CapriBrainWriter-{client_id[:8]}",
                    daemon=True,
                )
                with self._lock:
                    self._connections[client_id] = conn
                    self._client_threads = [th for th in self._client_threads if th.is_alive()]
                    self._client_threads.extend([t_read, t_write])
                t_write.start()
                t_read.start()
        finally:
            self._k32.CloseHandle(conn_ev)

    def _client_writer_loop(self, conn: BrainPipeConnection) -> None:
        assert self._shutdown_ev is not None
        write_ev = self._k32.CreateEventW(None, True, False, None)
        if not write_ev:
            conn.request_close()
            conn.release_io_ref()
            return

        try:
            while self._k32.WaitForSingleObject(self._shutdown_ev, 0) != _WAIT_OBJECT_0:
                if conn.is_closed():
                    break
                try:
                    item = conn._out_q.get(timeout=0.05)
                except queue.Empty:
                    continue

                if item is _CLOSE_SENTINEL or conn.is_closed():
                    break

                raw: bytes = item
                h_pipe = conn.get_handle()
                stop_ev = conn._conn_stop_ev
                if h_pipe is None or not stop_ev:
                    break

                self._k32.ResetEvent(write_ev)
                ov = _OVERLAPPED()
                ov.hEvent = write_ev
                written = wt.DWORD(0)

                ok = bool(self._k32.WriteFile(h_pipe, raw, len(raw), ctypes.byref(written), ctypes.byref(ov)))
                if not ok:
                    err = ctypes.get_last_error()
                    if err != _ERROR_IO_PENDING:
                        if err not in (_ERROR_BROKEN_PIPE, _ERROR_NO_DATA):
                            logger.debug("Brain pipe write error (%s): %s", conn.client_id, err)
                        conn.request_close()
                        break
                    handles = (ctypes.c_void_p * 3)(self._shutdown_ev, stop_ev, write_ev)
                    wait = self._k32.WaitForMultipleObjects(3, handles, False, _WRITE_WAIT_TIMEOUT_MS)
                    if wait in (_WAIT_OBJECT_0, _WAIT_OBJECT_0 + 1):
                        _cancel_and_drain(self._k32, h_pipe, ov)
                        break
                    if wait == _WAIT_OBJECT_0 + 2:
                        if not self._k32.GetOverlappedResult(h_pipe, ctypes.byref(ov), ctypes.byref(written), False):
                            err2 = ctypes.get_last_error()
                            if err2 not in (_ERROR_BROKEN_PIPE, _ERROR_NO_DATA):
                                logger.debug("Brain pipe overlapped write failed (%s): %s", conn.client_id, err2)
                            conn.request_close()
                            break
                    else:
                        _cancel_and_drain(self._k32, h_pipe, ov)
                        logger.warning(
                            "Brain pipe write timed out/failed (wait=%s) for %s; closing connection",
                            wait,
                            conn.client_id,
                        )
                        conn.request_close()
                        break

                if written.value != len(raw):
                    logger.warning(
                        "Short pipe write (%d/%d bytes) for %s; closing connection",
                        written.value,
                        len(raw),
                        conn.client_id,
                    )
                    conn.request_close()
                    break
        finally:
            self._k32.CloseHandle(write_ev)
            conn.request_close()
            conn.release_io_ref()

    def _client_reader_loop(self, conn: BrainPipeConnection) -> None:
        assert self._shutdown_ev is not None
        read_ev = self._k32.CreateEventW(None, True, False, None)
        if not read_ev:
            conn.request_close()
            with self._lock:
                self._connections.pop(conn.client_id, None)
            conn.release_io_ref()
            self._notify_disconnect(conn.client_id)
            return

        buf = bytearray()
        discard_oversized = False
        chunk = (ctypes.c_ubyte * 4096)()

        try:
            while self._k32.WaitForSingleObject(self._shutdown_ev, 0) != _WAIT_OBJECT_0:
                h_pipe = conn.get_handle()
                stop_ev = conn._conn_stop_ev
                if h_pipe is None or not stop_ev:
                    break

                self._k32.ResetEvent(read_ev)
                ov = _OVERLAPPED()
                ov.hEvent = read_ev
                n_read = wt.DWORD(0)

                ok = bool(self._k32.ReadFile(h_pipe, chunk, 4096, ctypes.byref(n_read), ctypes.byref(ov)))
                if not ok:
                    err = ctypes.get_last_error()
                    if err == _ERROR_IO_PENDING:
                        handles = (ctypes.c_void_p * 3)(self._shutdown_ev, stop_ev, read_ev)
                        wait = self._k32.WaitForMultipleObjects(3, handles, False, _INFINITE)
                        if wait in (_WAIT_OBJECT_0, _WAIT_OBJECT_0 + 1):
                            _cancel_and_drain(self._k32, h_pipe, ov)
                            break
                        if wait == _WAIT_OBJECT_0 + 2:
                            if not self._k32.GetOverlappedResult(h_pipe, ctypes.byref(ov), ctypes.byref(n_read), False):
                                err2 = ctypes.get_last_error()
                                if err2 not in (_ERROR_BROKEN_PIPE, _ERROR_NO_DATA):
                                    logger.debug("Brain pipe read error (%s): %s", conn.client_id, err2)
                                break
                        else:
                            _cancel_and_drain(self._k32, h_pipe, ov)
                            break
                    else:
                        if err not in (_ERROR_BROKEN_PIPE, _ERROR_NO_DATA):
                            logger.debug("Brain pipe immediate read error (%s): %s", conn.client_id, err)
                        break

                if n_read.value == 0:
                    break

                incoming = bytes(chunk[: n_read.value])
                start = 0
                while True:
                    nl = incoming.find(b"\n", start)
                    if nl == -1:
                        tail = incoming[start:]
                        if not discard_oversized:
                            if len(buf) + len(tail) > BRAIN_IPC_MAX_LINE_BYTES:
                                buf.clear()
                                discard_oversized = True
                            else:
                                buf.extend(tail)
                        break

                    seg = incoming[start:nl]
                    start = nl + 1
                    if discard_oversized:
                        discard_oversized = False
                        buf.clear()
                        conn.send_frame(
                            make_error(
                                "__invalid__",
                                "oversized_line",
                                f"Request line exceeded {BRAIN_IPC_MAX_LINE_BYTES} byte limit",
                            )
                        )
                        continue

                    if len(buf) + len(seg) + 1 > BRAIN_IPC_MAX_LINE_BYTES:
                        buf.clear()
                        conn.send_frame(
                            make_error(
                                "__invalid__",
                                "oversized_line",
                                f"Request line exceeded {BRAIN_IPC_MAX_LINE_BYTES} byte limit",
                            )
                        )
                        continue

                    full_line = bytes(buf) + seg
                    buf.clear()
                    if full_line.strip():
                        self._dispatch_line(conn, full_line)
        finally:
            self._k32.CloseHandle(read_ev)
            with self._lock:
                self._connections.pop(conn.client_id, None)
            conn.request_close()
            conn.release_io_ref()
            self._notify_disconnect(conn.client_id)

    def _dispatch_line(self, conn: BrainPipeConnection, raw_line: bytes) -> None:
        if self.loop.is_closed():
            return
        try:
            asyncio.run_coroutine_threadsafe(
                self.on_line(conn.client_id, raw_line, conn.send_frame),
                self.loop,
            )
        except RuntimeError:
            pass

    def _notify_disconnect(self, client_id: str) -> None:
        if self.loop.is_closed():
            return
        try:
            asyncio.run_coroutine_threadsafe(self.on_disconnect(client_id), self.loop)
        except RuntimeError:
            pass

    def stop(self) -> None:
        if not self._started:
            return
        self._started = False
        if self._shutdown_ev:
            self._k32.SetEvent(self._shutdown_ev)

        if self._accept_thread and self._accept_thread.is_alive():
            self._accept_thread.join(timeout=2.0)

        with self._lock:
            threads = list(self._client_threads)
            conns = list(self._connections.values())
        for c in conns:
            c.request_close()

        for th in threads:
            if th.is_alive():
                th.join(timeout=2.0)

        with self._lock:
            self._connections.clear()

        if self._shutdown_ev:
            self._k32.CloseHandle(self._shutdown_ev)
            self._shutdown_ev = None
