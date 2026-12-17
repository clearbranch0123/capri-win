"""
Win32 duplex overlapped Named Pipe client (`BrainIpcClient`) for `capri-brain`.

Uses separate read and write `OVERLAPPED` structs and `hEvent` objects so concurrent
reader/writer access (e.g., streaming `chat.delta` while sending `chat.cancel` or
`approval.respond`) never deadlocks. Pure Python, ZERO Qt imports.
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import json
import sys
import threading
import time
import uuid
from typing import Any, Callable, Optional

from .protocol import (
    BRAIN_IPC_MAX_LINE_BYTES,
    BRAIN_IPC_VERSION,
    encode_frame,
    format_brain_pipe_path,
    get_brain_pipe_name,
)

_GENERIC_READ = 0x80000000
_GENERIC_WRITE = 0x40000000
_OPEN_EXISTING = 3
_FILE_FLAG_OVERLAPPED = 0x40000000
_INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
_ERROR_PIPE_BUSY = 231
_ERROR_IO_PENDING = 997
_ERROR_NOT_FOUND = 1168
_WAIT_OBJECT_0 = 0


class _OVERLAPPED(ctypes.Structure):
    _fields_ = [
        ("Internal", ctypes.c_size_t),
        ("InternalHigh", ctypes.c_size_t),
        ("Offset", wt.DWORD),
        ("OffsetHigh", wt.DWORD),
        ("hEvent", ctypes.c_void_p),
    ]


class BrainIpcClient:
    """Thread-safe Win32 Named Pipe client for talking to `CapriBrainService`."""

    def __init__(self, pipe_name: Optional[str] = None, connect_timeout: float = 1.5):
        if sys.platform != "win32":
            raise RuntimeError("BrainIpcClient requires Windows")
        self.pipe_name = pipe_name or get_brain_pipe_name()
        self.pipe_path = format_brain_pipe_path(self.pipe_name)
        self.connect_timeout = max(0.05, float(connect_timeout))

        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.CreateFileW.restype = ctypes.c_void_p
        k32.CreateFileW.argtypes = [
            wt.LPCWSTR,
            wt.DWORD,
            wt.DWORD,
            ctypes.c_void_p,
            wt.DWORD,
            wt.DWORD,
            ctypes.c_void_p,
        ]
        k32.WaitNamedPipeW.restype = wt.BOOL
        k32.WaitNamedPipeW.argtypes = [wt.LPCWSTR, wt.DWORD]
        k32.CreateEventW.restype = ctypes.c_void_p
        k32.CreateEventW.argtypes = [ctypes.c_void_p, wt.BOOL, wt.BOOL, wt.LPCWSTR]
        k32.ResetEvent.restype = wt.BOOL
        k32.ResetEvent.argtypes = [ctypes.c_void_p]
        k32.WaitForSingleObject.restype = wt.DWORD
        k32.WaitForSingleObject.argtypes = [ctypes.c_void_p, wt.DWORD]
        k32.GetOverlappedResult.restype = wt.BOOL
        k32.GetOverlappedResult.argtypes = [
            ctypes.c_void_p,
            ctypes.POINTER(_OVERLAPPED),
            ctypes.POINTER(wt.DWORD),
            wt.BOOL,
        ]
        k32.CancelIoEx.restype = wt.BOOL
        k32.CancelIoEx.argtypes = [ctypes.c_void_p, ctypes.POINTER(_OVERLAPPED)]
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
        self._k32 = k32

        self._handle: Optional[int] = None
        self._read_ev: Optional[int] = None
        self._write_ev: Optional[int] = None
        self._read_lock = threading.Lock()
        self._write_lock = threading.Lock()
        self._read_buf = bytearray()

    def connect(self) -> None:
        if self._handle is not None:
            return
        deadline = time.monotonic() + self.connect_timeout
        handle = _INVALID_HANDLE_VALUE
        while True:
            handle = self._k32.CreateFileW(
                self.pipe_path,
                _GENERIC_READ | _GENERIC_WRITE,
                0,
                None,
                _OPEN_EXISTING,
                _FILE_FLAG_OVERLAPPED,
                None,
            )
            if handle and handle != _INVALID_HANDLE_VALUE:
                break
            err = ctypes.get_last_error()
            rem_ms = int((deadline - time.monotonic()) * 1000)
            if rem_ms <= 0:
                raise TimeoutError(f"Timed out connecting to {self.pipe_path} (WinError {err})")
            if err == _ERROR_PIPE_BUSY:
                self._k32.WaitNamedPipeW(self.pipe_path, min(150, rem_ms))
            else:
                time.sleep(0.02)

        self._handle = int(handle)
        self._read_ev = self._k32.CreateEventW(None, True, False, None)
        self._write_ev = self._k32.CreateEventW(None, True, False, None)
        if not self._read_ev or not self._write_ev:
            self.close()
            raise RuntimeError("CreateEventW failed on BrainIpcClient")

    def close(self) -> None:
        h = self._handle
        self._handle = None
        if h is not None:
            try:
                self._k32.CancelIoEx(h, None)
            except Exception:
                pass
            try:
                self._k32.CloseHandle(h)
            except Exception:
                pass
        for ev_attr in ("_read_ev", "_write_ev"):
            ev = getattr(self, ev_attr)
            setattr(self, ev_attr, None)
            if ev:
                try:
                    self._k32.CloseHandle(ev)
                except Exception:
                    pass
        self._read_buf.clear()

    def __enter__(self) -> "BrainIpcClient":
        self.connect()
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self.close()

    def _cancel_and_drain(self, handle: int, ov: _OVERLAPPED) -> None:
        xfer = wt.DWORD(0)
        ok = bool(self._k32.CancelIoEx(handle, ctypes.byref(ov)))
        if not ok and ctypes.get_last_error() != _ERROR_NOT_FOUND:
            self._k32.CancelIoEx(handle, None)
        self._k32.GetOverlappedResult(handle, ctypes.byref(ov), ctypes.byref(xfer), True)

    def send_raw(self, raw_bytes: bytes, timeout: float = 2.0) -> None:
        if self._handle is None or not self._write_ev:
            raise ConnectionError("BrainIpcClient is not connected")
        with self._write_lock:
            handle = self._handle
            if handle is None:
                raise ConnectionError("BrainIpcClient is closed")
            self._k32.ResetEvent(self._write_ev)
            ov = _OVERLAPPED()
            ov.hEvent = self._write_ev
            written = wt.DWORD(0)
            ok = bool(self._k32.WriteFile(handle, raw_bytes, len(raw_bytes), ctypes.byref(written), ctypes.byref(ov)))
            if not ok:
                err = ctypes.get_last_error()
                if err != _ERROR_IO_PENDING:
                    raise OSError(f"WriteFile failed: WinError {err}")
                if self._k32.WaitForSingleObject(self._write_ev, max(20, int(timeout * 1000))) != _WAIT_OBJECT_0:
                    self._cancel_and_drain(handle, ov)
                    raise TimeoutError("Timed out writing to Brain pipe")
                if not self._k32.GetOverlappedResult(handle, ctypes.byref(ov), ctypes.byref(written), False):
                    raise OSError(f"WriteFile completion failed: WinError {ctypes.get_last_error()}")
            if written.value != len(raw_bytes):
                raise IOError(f"Short pipe write: {written.value}/{len(raw_bytes)}")

    def send_request(
        self,
        method: str,
        params: Optional[dict[str, Any]] = None,
        *,
        request_id: Optional[str] = None,
        timeout_ms: Optional[int] = None,
    ) -> str:
        rid = request_id or str(uuid.uuid4())
        payload: dict[str, Any] = {
            "v": BRAIN_IPC_VERSION,
            "request_id": rid,
            "method": method,
        }
        if params is not None:
            payload["params"] = params
        if timeout_ms is not None:
            payload["timeout_ms"] = int(timeout_ms)
        self.send_raw(encode_frame(payload))
        return rid

    def read_frame(self, timeout: float = 5.0) -> Optional[dict[str, Any]]:
        if self._handle is None or not self._read_ev:
            raise ConnectionError("BrainIpcClient is not connected")
        deadline = time.monotonic() + max(0.02, float(timeout))
        with self._read_lock:
            chunk = (ctypes.c_ubyte * 4096)()
            while True:
                nl = self._read_buf.find(b"\n")
                if nl != -1:
                    raw = bytes(self._read_buf[:nl]).strip()
                    del self._read_buf[: nl + 1]
                    if raw:
                        return json.loads(raw.decode("utf-8"))
                    continue

                rem_ms = int((deadline - time.monotonic()) * 1000)
                if rem_ms <= 0:
                    raise TimeoutError("Timed out waiting for Brain IPC frame")

                handle = self._handle
                if handle is None:
                    return None
                self._k32.ResetEvent(self._read_ev)
                ov = _OVERLAPPED()
                ov.hEvent = self._read_ev
                n_read = wt.DWORD(0)
                ok = bool(self._k32.ReadFile(handle, chunk, 4096, ctypes.byref(n_read), ctypes.byref(ov)))
                if not ok:
                    err = ctypes.get_last_error()
                    if err != _ERROR_IO_PENDING:
                        return None
                    if self._k32.WaitForSingleObject(self._read_ev, rem_ms) != _WAIT_OBJECT_0:
                        self._cancel_and_drain(handle, ov)
                        raise TimeoutError("Timed out reading Brain IPC frame")
                    if not self._k32.GetOverlappedResult(handle, ctypes.byref(ov), ctypes.byref(n_read), False):
                        return None
                if n_read.value == 0:
                    return None
                if len(self._read_buf) + n_read.value > BRAIN_IPC_MAX_LINE_BYTES * 2:
                    raise BufferError("Brain IPC client receive buffer overflow")
                self._read_buf.extend(bytes(chunk[: n_read.value]))

    def call(
        self,
        method: str,
        params: Optional[dict[str, Any]] = None,
        *,
        request_id: Optional[str] = None,
        timeout: float = 10.0,
        on_event: Optional[Callable[[dict[str, Any]], None]] = None,
    ) -> dict[str, Any]:
        rid = self.send_request(method, params, request_id=request_id)
        deadline = time.monotonic() + timeout
        while True:
            rem = max(0.05, deadline - time.monotonic())
            frame = self.read_frame(timeout=rem)
            if frame is None:
                raise ConnectionError("Brain pipe closed before response")
            if frame.get("request_id") != rid and frame.get("request_id") != "__invalid__":
                if on_event is not None and frame.get("kind") == "event":
                    on_event(frame)
                continue
            if frame.get("kind") == "event":
                if on_event is not None:
                    on_event(frame)
                continue
            return frame
