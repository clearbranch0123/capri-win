"""
IPC-клиент (Windows Named Pipes) для отправки событий в плавающий аватар и Cyberdeck.
Если целевое окно не запущено, вызовы безопасно и мгновенно игнорируются.
"""

from __future__ import annotations

import json
import time
from typing import Callable, Optional

from .avatar_ipc import (
    encode_avatar_ipc_message,
    get_avatar_pipe_name,
    get_cyberdeck_pipe_name,
    send_named_pipe_payload,
)

_DEFAULT_PIPE_SENTINEL = get_avatar_pipe_name()
SOCKET_PATH = _DEFAULT_PIPE_SENTINEL

# In-process Cyberdeck IPC dispatchers keyed by pipe name (eliminates self-pipe UI deadlocks)
_IN_PROCESS_CYBERDECK_DISPATCHERS: dict[str, Callable[[str, dict], None]] = {}


def register_in_process_cyberdeck_dispatcher(pipe_name: str, dispatcher: Callable[[str, dict], None]) -> None:
    if pipe_name:
        _IN_PROCESS_CYBERDECK_DISPATCHERS[str(pipe_name)] = dispatcher


def unregister_in_process_cyberdeck_dispatcher(pipe_name: Optional[str] = None) -> None:
    if pipe_name is None:
        _IN_PROCESS_CYBERDECK_DISPATCHERS.clear()
    else:
        _IN_PROCESS_CYBERDECK_DISPATCHERS.pop(str(pipe_name), None)


def _resolve_target_pipe() -> str:
    if SOCKET_PATH != _DEFAULT_PIPE_SENTINEL:
        return SOCKET_PATH
    return get_avatar_pipe_name()


def _send_avatar_ipc(
    payload: dict,
    *,
    timeout: float = 0.08,
    retries: int = 1,
    cleanup_stale: bool = False,
) -> bool:
    try:
        raw_data = encode_avatar_ipc_message(payload)
    except Exception:
        return False

    pipe_name = _resolve_target_pipe()
    for attempt in range(max(1, int(retries))):
        if send_named_pipe_payload(pipe_name, raw_data, timeout=timeout, expect_reply=False):
            return True
        if attempt + 1 < retries:
            time.sleep(0.05)
    return False


def get_cyberdeck_ipc_socket_path() -> str:
    """Return per-user Windows Named Pipe name for running Capri Cyberdeck IPC."""
    return get_cyberdeck_pipe_name()


def send_cyberdeck_command(
    cmd: str,
    socket_path: Optional[str] = None,
    timeout: float = 0.25,
    extra: Optional[dict] = None,
) -> bool:
    """Send a lightweight JSON command ('toggle'|'show'|'hide'|'ask'|'quit'|'look_region'|'voice_toggle'|'voice_stop') to Cyberdeck."""
    target = socket_path or get_cyberdeck_pipe_name()
    clean_cmd = str(cmd).strip().lower()
    body: dict = {"cmd": clean_cmd}
    if isinstance(extra, dict):
        body.update(extra)

    local_dispatcher = _IN_PROCESS_CYBERDECK_DISPATCHERS.get(str(target))
    if local_dispatcher is not None:
        try:
            local_dispatcher(clean_cmd, body)
            return True
        except Exception:
            return False

    raw = (json.dumps(body) + "\n").encode("utf-8")
    return send_named_pipe_payload(target, raw, timeout=timeout, expect_reply=True)


def notify_avatar(state: Optional[str], text: Optional[str] = "", metadata: Optional[dict] = None) -> bool:
    payload: dict = {"metadata": metadata or {}}
    if state is not None:
        payload["state"] = state
    if text is not None:
        payload["text"] = text
    return _send_avatar_ipc(payload, timeout=0.06)


def set_avatar_mode(mode: str) -> bool:
    return _send_avatar_ipc({"mode": mode}, timeout=0.06)


def notify_avatar_locomotion(action: str, retries: int = 3, **kwargs) -> bool:
    payload = {
        "type": "locomotion",
        "action": action,
        **kwargs,
    }
    return _send_avatar_ipc(payload, timeout=0.12, retries=retries)


def send_avatar_control(payload: dict) -> bool:
    return _send_avatar_ipc(payload, timeout=0.08)


def notify_avatar_audio_level(level: float, source: str = "mic") -> bool:
    clamped = max(0.0, min(1.0, float(level)))
    payload = {"type": "audio_level", "level": round(clamped, 3), "source": str(source or "mic")}
    return _send_avatar_ipc(payload, timeout=0.03)
