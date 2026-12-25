"""
Headless Python Brain RPC Service (`CapriBrainService`).

Exposes `CapriAgent`, `ToolPolicyEngine`, `SessionManager`, configuration/secrets,
headless slash commands, and diagnostics over `contracts/schemas/brain_ipc.v1.schema.json`.
Strictly ZERO Qt (`PySide6` / `shiboken6`) imports.
"""

from __future__ import annotations

import asyncio
import inspect
import logging
import os
import threading
import time
from pathlib import Path
from typing import Any, Callable, Optional

from .. import __version__
from ..core.agent import CapriAgent
from ..core.config import (
    AppConfig,
    get_user_config_dir,
    load_config,
    save_config,
)
from ..core.sessions import SessionManager
from .handlers_chat import ChatHandlersMixin
from .handlers_config import (
    ConfigHandlersMixin,
    _ALLOWED_CONFIG_SECTIONS,
    _ALLOWED_SECRET_KEYS,
    _deep_merge_dict,
)
from .handlers_memory import MemoryHandlersMixin
from .handlers_sessions import SessionHandlersMixin
from .handlers_v06 import DailyCompanionHandlersMixin
from .handlers_voice import VoiceHandlersMixin
from .living_loop import LivingCompanionController
from .protocol import (
    UNSOLICITED_REQUEST_ID,
    make_error,
    make_event,
    make_response,
    validate_brain_request,
)

logger = logging.getLogger(__name__)


class CapriBrainService(
    ChatHandlersMixin,
    SessionHandlersMixin,
    ConfigHandlersMixin,
    VoiceHandlersMixin,
    MemoryHandlersMixin,
    DailyCompanionHandlersMixin,
):
    r"""Async headless RPC dispatcher backing `\\.\pipe\capri-brain-<user>`."""

    def __init__(
        self,
        *,
        config: Optional[AppConfig] = None,
        session_manager: Optional[SessionManager] = None,
        agent: Optional[CapriAgent] = None,
        on_shutdown: Optional[Callable[[], None]] = None,
    ):
        self._cfg_dir: Path = get_user_config_dir()
        if config is not None:
            self.config = config
        else:
            self.config = load_config(self._cfg_dir / "config.yaml")

        if session_manager is not None:
            self.session_manager = session_manager
        else:
            self.session_manager = SessionManager(db_path=self._cfg_dir / "sessions.db")

        self.agent = agent if agent is not None else CapriAgent(self.config, session_manager=self.session_manager)
        self._on_shutdown = on_shutdown

        # Active streamed chat turns keyed by `request_id`: (client_id, asyncio.Task, send_fn)
        self._active_chats: dict[str, tuple[str, asyncio.Task[Any], Callable[[dict[str, Any]], bool]]] = {}
        # Active voice capture tasks keyed by `client_id`: (stop_event, asyncio.Task)
        self._active_voice: dict[str, tuple[threading.Event, asyncio.Task[Any]]] = {}
        # Active continuous Wake-Word listener (singleton across service)
        self._wake_listener: Optional[Any] = None
        self._wake_owner_client_id: Optional[str] = None
        self._wake_lock = asyncio.Lock()
        self._wake_starting = False
        self._wake_start_cancel: Optional[threading.Event] = None
        # Active Vosk model download: (owner_client_id, cancel_event, asyncio.Task)
        self._active_model_download: Optional[tuple[str, threading.Event, asyncio.Task[Any]]] = None
        # Pending ASK approvals keyed by `approval_id`: (client_id, request_id, tool_name, Future)
        self._pending_approvals: dict[str, tuple[str, str, str, asyncio.Future[bool]]] = {}
        # Connected pipe client senders keyed by `client_id` for unsolicited broadcast events
        self._client_senders: dict[str, Callable[[dict[str, Any]], bool]] = {}
        self._turn_lock = asyncio.Lock()
        self.living = LivingCompanionController(self)
        try:
            from ..tools.desktop import register_brain_service_for_self_control
            register_brain_service_for_self_control(self)
        except Exception:
            pass
        if hasattr(self.agent, "set_situational_context_provider"):
            self.agent.set_situational_context_provider(self.living.get_situational_summary)
        if hasattr(self.agent, "set_tts_state_callback"):
            def _on_tts_state(active: bool) -> None:
                listener = self._wake_listener
                if listener is not None:
                    try:
                        if hasattr(listener, "set_pause_reason"):
                            listener.set_pause_reason("tts", bool(active), wait_closed=False)
                        else:
                            listener._paused = bool(active)
                    except Exception:
                        pass
                self.broadcast_event(
                    "voice.state",
                    {"state": "speaking" if active else "idle", "source": "tts", "speaking": bool(active)},
                )

            self.agent.set_tts_state_callback(_on_tts_state)

    def apply_self_companion_mode(self, new_mode: str) -> None:
        clean = str(new_mode or "").strip().lower()
        if clean not in ("focus", "normal", "quiet", "playful"):
            return
        self.config.companion.mode = clean
        cfg_path = self._config_file_path()
        save_config(self.config, cfg_path)
        self.agent.config.companion.mode = clean
        from ..core.prompts import get_system_prompt
        self.agent.system_prompt = get_system_prompt(self.config)
        self.broadcast_event("system.status", {"companion_mode": clean})

    def _stt_processing_mode(self) -> str:
        raw = str(getattr(getattr(self.config, "voice", None), "stt_mode", "groq") or "").strip().lower()
        return "local" if raw == "local" else "cloud"


    def is_busy(self) -> bool:
        return self._turn_lock.locked() or bool(self._active_chats)

    def broadcast_event(
        self,
        event_type: str,
        data: dict[str, Any],
        *,
        exclude_client_id: Optional[str] = None,
    ) -> int:
        frame = make_event(UNSOLICITED_REQUEST_ID, event_type, data)
        delivered = 0
        for cid, sender in list(self._client_senders.items()):
            if exclude_client_id is not None and cid == exclude_client_id:
                continue
            try:
                if sender(frame):
                    delivered += 1
            except Exception:
                self._client_senders.pop(cid, None)
        return delivered

    def _config_file_path(self) -> Path:
        return get_user_config_dir() / "config.yaml"

    def _env_file_path(self) -> Path:
        return get_user_config_dir() / ".env"

    async def handle_raw_line(
        self,
        client_id: str,
        raw_line: bytes,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        self._client_senders[client_id] = send_fn
        try:
            req, err = validate_brain_request(raw_line)
        except Exception as exc:
            logger.exception("Unexpected request validation failure: %s", exc)
            send_fn(make_error("__invalid__", "invalid_params", f"Validation failed: {exc}"))
            return
        if err is not None:
            req_id, code, msg = err
            send_fn(make_error(req_id, code, msg))
            return

        assert req is not None
        request_id: str = req["request_id"]
        method: str = req["method"]
        params: dict[str, Any] = req.get("params") or {}

        try:
            await self._dispatch(client_id, request_id, method, params, send_fn)
        except Exception as exc:
            logger.exception("Unhandled error in Brain method %s: %s", method, exc)
            send_fn(make_error(request_id, "internal_error", str(exc)))

    async def _dispatch(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        if method == "ping":
            send_fn(
                make_response(
                    request_id,
                    {
                        "pong": True,
                        "version": __version__,
                        "pid": os.getpid(),
                        "active_session_id": self.agent.current_session_id,
                    },
                )
            )
            return

        if method == "shutdown":
            if self._wake_listener is not None or self._wake_starting:
                await self._stop_wake_listener(broadcast_idle=False)
            dl = self._active_model_download
            if dl is not None:
                dl[1].set()
            if hasattr(self.agent, "stop_speaking"):
                self.agent.stop_speaking()
            send_fn(make_response(request_id, {"shutting_down": True}))
            if self._on_shutdown is not None:
                self._on_shutdown()
            return


        for handler in (
            self._handle_chat_rpc,
            self._handle_session_rpc,
            self._handle_config_rpc,
            self._handle_voice_rpc,
            self._handle_memory_rpc,
            self._handle_v06_rpc,
        ):
            if await handler(client_id, request_id, method, params, send_fn):
                return

        send_fn(make_error(request_id, "unknown_method", f"Unhandled method: {method}"))

    async def on_client_disconnect(self, client_id: str) -> None:
        """Fail-closed cleanup when a client disconnects unexpectedly."""
        self._client_senders.pop(client_id, None)
        # 1. Auto-deny ALL pending ASK approvals owned by this client
        for aid, (owner_cid, _req_id, _tool, fut) in list(self._pending_approvals.items()):
            if owner_cid == client_id:
                if not fut.done():
                    fut.set_result(False)
                self._pending_approvals.pop(aid, None)

        # 2. Abort & cancel ALL active chat turns owned by this client
        owned_reqs = [rid for rid, (cid, _t, _s) in self._active_chats.items() if cid == client_id]
        for rid in owned_reqs:
            await self._cancel_chat_request(rid)

        # 3. Stop active voice capture owned by this client
        active_voice = self._active_voice.get(client_id)
        if active_voice is not None:
            stop_ev, vtask = active_voice
            stop_ev.set()
            if not vtask.done():
                vtask.cancel()
            try:
                await asyncio.wait_for(asyncio.shield(vtask), timeout=2.0)
            except (asyncio.CancelledError, asyncio.TimeoutError, Exception):
                pass

        # 4. Stop continuous wake listener / model download owned by this client
        if (self._wake_listener is not None or self._wake_starting) and self._wake_owner_client_id in (None, client_id):
            await self._stop_wake_listener(broadcast_idle=True)
        dl = self._active_model_download
        if dl is not None and dl[0] == client_id:
            _dl_cid, dl_cancel_ev, dl_task = dl
            dl_cancel_ev.set()
            if not dl_task.done():
                dl_task.cancel()
            try:
                await asyncio.wait_for(asyncio.shield(dl_task), timeout=2.0)
            except (asyncio.CancelledError, asyncio.TimeoutError, Exception):
                pass
