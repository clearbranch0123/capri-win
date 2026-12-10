"""
Versioned, per-user Windows Named Pipe IPC contract for `capri-avatar` & `capri-cyberdeck`.

Guarantees:
- Runtime directory: `%LOCALAPPDATA%\\Capri\\runtime` for PID and singleton lock files.
- Named Pipe IPC: `capri-avatar-<user>` (`\\\\.\\pipe\\capri-avatar-<user>`) matching Qt `QLocalServer`.
- Wire format: newline-delimited JSON objects (NDJSON, max 64 KiB/line) carrying `"v": 1`.
- Non-blocking `msvcrt` singleton lock (`avatar.lock`) released automatically by Windows on crash.
"""

from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import getpass
import json
import os
import re
import stat
import sys
import time
from pathlib import Path
from typing import Any, Optional

AVATAR_IPC_SCHEMA_VERSION = 1
AVATAR_IPC_MAX_LINE_BYTES = 65536


def _safe_user_slug() -> str:
    try:
        raw = getpass.getuser() or os.environ.get("USERNAME") or "user"
    except Exception:
        raw = os.environ.get("USERNAME") or "user"
    slug = re.sub(r"[^A-Za-z0-9_.-]+", "_", raw).strip("_")
    return slug or "user"


def get_avatar_runtime_dir() -> Path:
    """Return the per-user runtime directory for Capri PID and lock files (`%LOCALAPPDATA%\\Capri\\runtime`)."""
    override = os.environ.get("CAPRI_RUNTIME_DIR", "").strip()
    if override:
        return Path(override).expanduser()
    local_app = (os.environ.get("LOCALAPPDATA") or "").strip()
    if local_app:
        return Path(local_app) / "Capri" / "runtime"
    return Path.home() / "AppData" / "Local" / "Capri" / "runtime"


def ensure_avatar_runtime_dir(target_dir: Optional[Path] = None) -> Path:
    """Create and validate the per-user runtime directory."""
    target = Path(target_dir) if target_dir is not None else get_avatar_runtime_dir()
    if target.is_symlink():
        raise PermissionError(f"Refusing symlinked IPC runtime directory: {target}")
    target.mkdir(parents=True, exist_ok=True)
    return target


def get_avatar_pipe_name() -> str:
    """Return the Qt `QLocalServer` pipe name for `capri-avatar`."""
    override = os.environ.get("CAPRI_AVATAR_SOCKET", "").strip()
    if override:
        return override
    return f"capri-avatar-{_safe_user_slug()}"


def get_cyberdeck_pipe_name() -> str:
    """Return the Qt `QLocalServer` pipe name for `capri-cyberdeck`."""
    override = os.environ.get("CAPRI_CYBERDECK_SOCKET", "").strip()
    if override:
        return override
    return f"capri-cyberdeck-{_safe_user_slug()}"


# Compatibility alias
get_avatar_socket_path = get_avatar_pipe_name


def get_avatar_pid_path() -> str:
    override = os.environ.get("CAPRI_AVATAR_PID", "").strip()
    if override:
        return override
    return str(get_avatar_runtime_dir() / "avatar.pid")


def get_avatar_lock_path(pid_path: Optional[str | Path] = None) -> str:
    base = Path(pid_path).parent if pid_path is not None else get_avatar_runtime_dir()
    return str(base / "avatar.lock")


def format_windows_pipe_path(name: str) -> str:
    """Convert a Qt `QLocalServer` name into a full `\\\\.\\pipe\\...` Windows path."""
    s = (name or "").strip()
    if s.startswith("\\\\.\\pipe\\"):
        return s
    clean = s.lstrip("\\/")
    return f"\\\\.\\pipe\\{clean}"


def send_named_pipe_payload(
    pipe_name: str,
    raw_data: bytes,
    *,
    timeout: float = 0.15,
    expect_reply: bool = False,
) -> bool:
    """
    Send `raw_data` to a running Qt `QLocalServer` Windows Named Pipe without requiring a Qt event loop.
    Returns False immediately if the pipe does not exist or refuses connection.
    """
    if sys.platform != "win32":
        return False
    full_path = format_windows_pipe_path(pipe_name)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

    GENERIC_READ = 0x80000000
    GENERIC_WRITE = 0x40000000
    OPEN_EXISTING = 3
    FILE_FLAG_OVERLAPPED = 0x40000000
    INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
    ERROR_PIPE_BUSY = 231
    ERROR_IO_PENDING = 997
    ERROR_NOT_FOUND = 1168
    WAIT_OBJECT_0 = 0

    class _OVERLAPPED(ctypes.Structure):
        _fields_ = [
            ("Internal", ctypes.c_size_t),
            ("InternalHigh", ctypes.c_size_t),
            ("Offset", wt.DWORD),
            ("OffsetHigh", wt.DWORD),
            ("hEvent", ctypes.c_void_p),
        ]

    def _cancel_and_drain(h_pipe: ctypes.c_void_p, ov_struct: _OVERLAPPED, xfer: wt.DWORD) -> bool:
        """
        Request cancellation of pending overlapped I/O and synchronously wait for its
        completion via GetOverlappedResult(..., bWait=True) BEFORE freeing OVERLAPPED/buffers
        or closing event/pipe handles (required by Microsoft Win32 CancelIoEx docs).
        """
        cancelled = bool(kernel32.CancelIoEx(h_pipe, ctypes.byref(ov_struct)))
        if not cancelled:
            err_c = ctypes.get_last_error()
            if err_c != ERROR_NOT_FOUND:
                kernel32.CancelIoEx(h_pipe, None)
        return bool(kernel32.GetOverlappedResult(h_pipe, ctypes.byref(ov_struct), ctypes.byref(xfer), True))

    access = (GENERIC_READ | GENERIC_WRITE) if expect_reply else GENERIC_WRITE
    timeout_s = max(0.02, float(timeout))
    timeout_ms = max(20, int(timeout_s * 1000))

    kernel32.CreateFileW.restype = ctypes.c_void_p
    kernel32.CreateFileW.argtypes = [
        wt.LPCWSTR,
        wt.DWORD,
        wt.DWORD,
        ctypes.c_void_p,
        wt.DWORD,
        wt.DWORD,
        ctypes.c_void_p,
    ]
    kernel32.WaitNamedPipeW.restype = wt.BOOL
    kernel32.WaitNamedPipeW.argtypes = [wt.LPCWSTR, wt.DWORD]
    kernel32.CreateEventW.restype = ctypes.c_void_p
    kernel32.CreateEventW.argtypes = [ctypes.c_void_p, wt.BOOL, wt.BOOL, wt.LPCWSTR]
    kernel32.ResetEvent.restype = wt.BOOL
    kernel32.ResetEvent.argtypes = [ctypes.c_void_p]
    kernel32.WaitForSingleObject.restype = wt.DWORD
    kernel32.WaitForSingleObject.argtypes = [ctypes.c_void_p, wt.DWORD]
    kernel32.GetOverlappedResult.restype = wt.BOOL
    kernel32.GetOverlappedResult.argtypes = [
        ctypes.c_void_p,
        ctypes.POINTER(_OVERLAPPED),
        ctypes.POINTER(wt.DWORD),
        wt.BOOL,
    ]
    kernel32.CancelIoEx.restype = wt.BOOL
    kernel32.CancelIoEx.argtypes = [ctypes.c_void_p, ctypes.POINTER(_OVERLAPPED)]
    kernel32.WriteFile.restype = wt.BOOL
    kernel32.WriteFile.argtypes = [
        ctypes.c_void_p,
        ctypes.c_void_p,
        wt.DWORD,
        ctypes.POINTER(wt.DWORD),
        ctypes.POINTER(_OVERLAPPED),
    ]
    kernel32.ReadFile.restype = wt.BOOL
    kernel32.ReadFile.argtypes = [
        ctypes.c_void_p,
        ctypes.c_void_p,
        wt.DWORD,
        ctypes.POINTER(wt.DWORD),
        ctypes.POINTER(_OVERLAPPED),
    ]
    kernel32.CloseHandle.restype = wt.BOOL
    kernel32.CloseHandle.argtypes = [ctypes.c_void_p]

    handle = kernel32.CreateFileW(full_path, access, 0, None, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, None)
    if handle == INVALID_HANDLE_VALUE:
        err = ctypes.get_last_error()
        if err == ERROR_PIPE_BUSY:
            if not kernel32.WaitNamedPipeW(full_path, timeout_ms):
                return False
            handle = kernel32.CreateFileW(full_path, access, 0, None, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, None)
            if handle == INVALID_HANDLE_VALUE:
                return False
        else:
            return False

    ev_handle = kernel32.CreateEventW(None, True, False, None)
    if not ev_handle:
        kernel32.CloseHandle(handle)
        return False

    try:
        deadline = time.monotonic() + timeout_s
        ov = _OVERLAPPED()
        ov.hEvent = ev_handle

        written = wt.DWORD(0)
        ok = bool(kernel32.WriteFile(handle, raw_data, len(raw_data), ctypes.byref(written), ctypes.byref(ov)))
        if not ok:
            err = ctypes.get_last_error()
            if err != ERROR_IO_PENDING:
                return False
            rem_ms = max(1, int((deadline - time.monotonic()) * 1000))
            if kernel32.WaitForSingleObject(ev_handle, rem_ms) != WAIT_OBJECT_0:
                if not _cancel_and_drain(handle, ov, written):
                    return False
            elif not kernel32.GetOverlappedResult(handle, ctypes.byref(ov), ctypes.byref(written), False):
                return False
        if written.value != len(raw_data):
            return False

        if expect_reply:
            kernel32.ResetEvent(ev_handle)
            ov_r = _OVERLAPPED()
            ov_r.hEvent = ev_handle
            buf = ctypes.create_string_buffer(64)
            read_cnt = wt.DWORD(0)
            ok_r = bool(kernel32.ReadFile(handle, buf, 64, ctypes.byref(read_cnt), ctypes.byref(ov_r)))
            if not ok_r:
                err = ctypes.get_last_error()
                if err != ERROR_IO_PENDING:
                    return False
                rem_ms = max(1, int((deadline - time.monotonic()) * 1000))
                if kernel32.WaitForSingleObject(ev_handle, rem_ms) != WAIT_OBJECT_0:
                    if not _cancel_and_drain(handle, ov_r, read_cnt):
                        return False
                elif not kernel32.GetOverlappedResult(handle, ctypes.byref(ov_r), ctypes.byref(read_cnt), False):
                    return False
            return read_cnt.value > 0
        return True
    except Exception:
        return False
    finally:
        try:
            kernel32.CloseHandle(ev_handle)
        except Exception:
            pass
        try:
            kernel32.CloseHandle(handle)
        except Exception:
            pass


class AvatarSingletonLock:
    """Non-blocking Windows file lock (`msvcrt.locking`) for `capri-avatar` singleton enforcement."""

    def __init__(self, lock_path: str | Path):
        self.lock_path = Path(lock_path)
        self._fd: Optional[int] = None

    def acquire(self) -> bool:
        if self._fd is not None:
            return True
        fd: Optional[int] = None
        try:
            self.lock_path.parent.mkdir(parents=True, exist_ok=True)
            fd = os.open(str(self.lock_path), os.O_RDWR | os.O_CREAT)
            if os.fstat(fd).st_size == 0:
                os.write(fd, b"0")
            os.lseek(fd, 0, os.SEEK_SET)
            if sys.platform == "win32":
                import msvcrt
                msvcrt.locking(fd, msvcrt.LK_NBLCK, 1)
            self._fd = fd
            return True
        except OSError:
            if fd is not None:
                try:
                    os.close(fd)
                except OSError:
                    pass
            return False

    def release(self) -> None:
        fd = self._fd
        self._fd = None
        if fd is None:
            return
        try:
            if sys.platform == "win32":
                import msvcrt
                os.lseek(fd, 0, os.SEEK_SET)
                msvcrt.locking(fd, msvcrt.LK_UNLCK, 1)
        except OSError:
            pass
        try:
            os.close(fd)
        except OSError:
            pass


def enforce_owner_only_file_mode(path: str | Path, mode: int = 0o600) -> None:
    """No-op safe permission helper on Windows (NTFS user profile ACLs isolate %APPDATA%/%LOCALAPPDATA%)."""
    return


def read_owned_pid_file(path: str | Path) -> Optional[int]:
    """Safely read a positive integer PID from `path` without following symlinks."""
    p = Path(path)
    try:
        if p.is_symlink() or not p.is_file():
            return None
        raw = p.read_text(encoding="ascii", errors="ignore").strip()
        pid = int(raw)
        return pid if pid > 1 else None
    except (OSError, ValueError):
        return None


def write_owned_pid_file(path: str | Path, pid: int) -> bool:
    """Write `pid` to a regular file safely."""
    p = Path(path)
    try:
        p.parent.mkdir(parents=True, exist_ok=True)
        if p.is_symlink():
            return False
        p.write_text(f"{int(pid)}\n", encoding="ascii")
        return True
    except OSError:
        return False


def safe_unlink_owned_path(path: str | Path) -> bool:
    """Unlink a PID/runtime file safely if it exists and is not a symlink."""
    p = Path(path)
    try:
        st = os.lstat(p)
    except OSError:
        return False
    if stat.S_ISLNK(st.st_mode):
        return False
    try:
        os.unlink(p)
        return True
    except OSError:
        return False


def encode_avatar_ipc_message(payload: dict[str, Any]) -> bytes:
    """Encode a versioned (`v: 1`) NDJSON frame for `capri-avatar` IPC."""
    if not isinstance(payload, dict):
        raise TypeError("Avatar IPC payload must be a dict")
    envelope = dict(payload)
    if "v" not in envelope:
        envelope["v"] = AVATAR_IPC_SCHEMA_VERSION
    raw = (json.dumps(envelope, ensure_ascii=False) + "\n").encode("utf-8")
    if len(raw) > AVATAR_IPC_MAX_LINE_BYTES:
        raise ValueError(f"Avatar IPC payload exceeds max line size ({len(raw)} > {AVATAR_IPC_MAX_LINE_BYTES} bytes)")
    return raw


def decode_avatar_ipc_line(raw_line: str | bytes) -> Optional[dict[str, Any]]:
    """Validate and decode one NDJSON line from the `capri-avatar` Named Pipe."""
    if isinstance(raw_line, bytes):
        if len(raw_line) > AVATAR_IPC_MAX_LINE_BYTES:
            return None
        text = raw_line.decode("utf-8", errors="ignore").strip()
    else:
        if len(raw_line.encode("utf-8", errors="ignore")) > AVATAR_IPC_MAX_LINE_BYTES:
            return None
        text = raw_line.strip()
    if not text:
        return None
    try:
        data = json.loads(text)
    except (ValueError, TypeError):
        return None
    if not isinstance(data, dict):
        return None
    if "v" in data:
        ver = data.get("v")
        if isinstance(ver, bool) or not isinstance(ver, int) or ver < 1 or ver > AVATAR_IPC_SCHEMA_VERSION:
            return None
    return data


class AvatarIPCStreamBuffer:
    """Per-connection NDJSON framing buffer for stream IPC."""

    def __init__(self, max_line_bytes: int = AVATAR_IPC_MAX_LINE_BYTES):
        self.max_line_bytes = max(256, int(max_line_bytes))
        self._buf = bytearray()
        self._discarding_oversized = False

    def feed(self, chunk: bytes) -> list[dict[str, Any]]:
        if not chunk:
            return []
        messages: list[dict[str, Any]] = []
        view = memoryview(chunk)
        pos = 0
        total = len(view)

        while pos < total:
            nl_idx = chunk.find(b"\n", pos)
            if self._discarding_oversized:
                if nl_idx == -1:
                    return messages
                self._discarding_oversized = False
                pos = nl_idx + 1
                continue

            if nl_idx == -1:
                rem = total - pos
                if len(self._buf) + rem > self.max_line_bytes:
                    self._buf.clear()
                    self._discarding_oversized = True
                    return messages
                self._buf.extend(view[pos:total])
                break

            seg_len = nl_idx - pos
            if len(self._buf) + seg_len > self.max_line_bytes:
                self._buf.clear()
                pos = nl_idx + 1
                continue

            if self._buf:
                self._buf.extend(view[pos:nl_idx])
                raw_line = bytes(self._buf)
                self._buf.clear()
            else:
                raw_line = bytes(view[pos:nl_idx])
            pos = nl_idx + 1

            decoded = decode_avatar_ipc_line(raw_line)
            if decoded is not None:
                messages.append(decoded)

        return messages

    def flush_eof(self) -> list[dict[str, Any]]:
        if self._discarding_oversized or not self._buf:
            self._buf.clear()
            self._discarding_oversized = False
            return []
        raw_line = bytes(self._buf)
        self._buf.clear()
        decoded = decode_avatar_ipc_line(raw_line)
        return [decoded] if decoded is not None else []
