"""
Headless Python Brain RPC Service (`CapriBrainService`).

Exposes `CapriAgent`, `ToolPolicyEngine`, `SessionManager`, configuration/secrets,
headless slash commands, and diagnostics over `contracts/schemas/brain_ipc.v1.schema.json`.
Strictly ZERO Qt (`PySide6` / `shiboken6`) imports.
"""

from __future__ import annotations

import asyncio
import copy
import inspect
import logging
import os
import threading
import time
import uuid
from dataclasses import asdict
from pathlib import Path
from typing import Any, Callable, Optional

from .. import __version__
from ..core.agent import CapriAgent
from ..core.config import (
    AppConfig,
    PROVIDER_DEFAULTS,
    delete_env_value,
    get_user_config_dir,
    load_config,
    save_config,
    scrub_config_secrets,
    update_env_value,
)
from ..core.doctor import (
    format_diagnostics_markdown,
    generate_bug_report,
    run_diagnostics,
)
from ..core.policy import ApprovalRequest, VALID_POLICY_MODES
from ..core.sessions import SessionManager
from .living_loop import LivingCompanionController
from .protocol import (
    UNSOLICITED_REQUEST_ID,
    make_error,
    make_event,
    make_response,
    validate_brain_request,
)

logger = logging.getLogger(__name__)

_ALLOWED_CONFIG_SECTIONS = frozenset({"llm", "voice", "vision", "companion", "ui", "safety", "mcp"})

_ALLOWED_SECRET_KEYS = frozenset(
    {
        "DEEPSEEK_API_KEY",
        "GROQ_API_KEY",
        "SAMBANOVA_API_KEY",
        "GEMINI_API_KEY",
        "OPENROUTER_API_KEY",
        "OPENAI_API_KEY",
        "OLLAMA_API_KEY",
        "LMSTUDIO_API_KEY",
        "CAPRI_API_KEY",
        "FISH_AUDIO_API_KEY",
        "FISH_AUDIO_VOICE_ID",
        "ELEVENLABS_API_KEY",
        "ELEVENLABS_VOICE_ID",
    }
)


def _deep_merge_dict(base: dict[str, Any], patch: dict[str, Any]) -> dict[str, Any]:
    out = copy.deepcopy(base)
    for k, v in patch.items():
        if isinstance(v, dict) and isinstance(out.get(k), dict):
            out[k] = _deep_merge_dict(out[k], v)
        else:
            out[k] = copy.deepcopy(v)
    return out


class CapriBrainService:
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

    async def _stop_wake_listener(self, *, broadcast_idle: bool = True) -> bool:
        pending_cancel = self._wake_start_cancel
        if pending_cancel is not None:
            pending_cancel.set()
        async with self._wake_lock:
            listener = self._wake_listener
            self._wake_listener = None
            self._wake_owner_client_id = None
            if listener is not None:
                try:
                    await asyncio.to_thread(listener.stop)
                except Exception as exc:
                    logger.warning("Failed to stop WakeWordListener cleanly: %s", exc)
        if broadcast_idle:
            self.broadcast_event(
                "voice.state",
                {"state": "idle", "mode": "continuous", "source": "wake", "processing": "idle"},
            )
        return listener is not None or pending_cancel is not None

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

        if method == "chat.send":
            if self.is_busy():
                send_fn(
                    make_error(
                        request_id,
                        "busy",
                        "Another chat turn is currently running",
                        retryable=True,
                    )
                )
                return
            if getattr(self.agent, "initiative_engine", None) is not None:
                self.agent.initiative_engine.record_user_activity()
            task = asyncio.create_task(
                self._run_chat_turn(client_id, request_id, params, send_fn),
                name=f"brain-chat-{request_id[:8]}",
            )
            self._active_chats[request_id] = (client_id, task, send_fn)
            return

        if method == "chat.cancel":
            target_id = params["target_request_id"]
            cancelled = await self._cancel_chat_request(target_id, client_id=client_id)
            if not cancelled and hasattr(self.agent, "is_speaking") and self.agent.is_speaking():
                cancelled = bool(self.agent.stop_speaking(notify_idle=True))
            send_fn(
                make_response(
                    request_id,
                    {"cancelled": cancelled, "target_request_id": target_id},
                )
            )
            return

        if method == "approval.respond":
            approval_id = params["approval_id"]
            approved = bool(params["approved"])
            remember = bool(params.get("remember_for_session", False))
            resolved = self._resolve_approval(
                client_id=client_id,
                approval_id=approval_id,
                approved=approved,
                remember=remember,
            )
            send_fn(
                make_response(
                    request_id,
                    {"resolved": resolved, "approval_id": approval_id, "approved": approved},
                )
            )
            return

        if method == "session.list":
            limit = int(params.get("limit", 50))
            query = str(params.get("query") or "").strip()
            if query:
                rows = self.session_manager.search_sessions(query, limit=limit)
            else:
                rows = self.session_manager.list_sessions(limit=limit)
            send_fn(
                make_response(
                    request_id,
                    {
                        "sessions": [asdict(r) for r in rows],
                        "active_session_id": self.agent.current_session_id,
                    },
                )
            )
            return

        if method == "session.create":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            title = params.get("title")
            sess = self.agent.start_new_session(title=title)
            send_fn(make_response(request_id, {"session": asdict(sess)}))
            return

        if method == "session.load":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            sid = params["session_id"]
            sess = self.session_manager.get_session(sid)
            if sess is None or getattr(sess, "is_deleted", False):
                send_fn(make_error(request_id, "session_not_found", f"Session '{sid}' not found"))
                return
            ok = self.agent.resume_session(sid)
            if not ok:
                send_fn(make_error(request_id, "session_not_found", f"Failed to load session '{sid}'"))
                return
            turns = self.session_manager.get_turns(sid)
            send_fn(
                make_response(
                    request_id,
                    {
                        "session": asdict(sess),
                        "turns": [asdict(t) for t in turns],
                    },
                )
            )
            return

        if method == "session.delete":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            sid = params["session_id"]
            was_current = sid == self.agent.current_session_id
            deleted = bool(self.session_manager.soft_delete_session(sid))
            next_session_id: Optional[str] = None
            if deleted and was_current:
                remaining = self.session_manager.list_sessions(limit=1)
                if remaining:
                    next_session_id = remaining[0].id
                    self.agent.resume_session(next_session_id)
                else:
                    self.agent.current_session_id = ""
                    self.agent.clear_history()
            send_fn(
                make_response(
                    request_id,
                    {"deleted": deleted, "session_id": sid, "next_session_id": next_session_id},
                )
            )
            return

        if method == "session.rename":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            sid = str(params.get("session_id") or "").strip()
            title_clean = " ".join(str(params.get("title") or "").split())[:80].strip()
            if not sid:
                send_fn(make_error(request_id, "session_not_found", "Session ID is required"))
                return
            if not title_clean:
                send_fn(make_error(request_id, "invalid_title", "Session title cannot be empty"))
                return
            renamed = bool(self.session_manager.rename_session(sid, title_clean))
            if not renamed:
                send_fn(make_error(request_id, "session_not_found", f"Session '{sid}' not found"))
                return
            send_fn(
                make_response(
                    request_id,
                    {"renamed": True, "session_id": sid, "title": title_clean},
                )
            )
            return

        if method == "session.delete_turn":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            sid = params["session_id"]
            tid = params["turn_id"]
            res = self.session_manager.delete_turn_in_session(sid, tid)
            if res is None:
                send_fn(make_error(request_id, "turn_not_found", f"Turn '{tid}' not found in session '{sid}'"))
                return
            if sid == self.agent.current_session_id:
                self.agent.resume_session(sid)
            sess = self.session_manager.get_session(sid)
            turns = self.session_manager.get_turns(sid)
            res["session"] = asdict(sess) if sess else None
            res["turns"] = [asdict(t) for t in turns]
            send_fn(make_response(request_id, res))
            return

        if method == "session.rewind":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return
            sid = params["session_id"]
            tid = params["turn_id"]
            inclusive = bool(params.get("inclusive", True))
            res = self.session_manager.rewind_session(sid, tid, inclusive=inclusive)
            if res is None:
                send_fn(make_error(request_id, "turn_not_found", f"Turn '{tid}' not found in session '{sid}'"))
                return
            if sid == self.agent.current_session_id:
                self.agent.resume_session(sid)
            sess = self.session_manager.get_session(sid)
            turns = self.session_manager.get_turns(sid)
            res["session"] = asdict(sess) if sess else None
            res["turns"] = [asdict(t) for t in turns]
            send_fn(make_response(request_id, res))
            return

        if method == "config.get":
            from ..voice import wake as wake_mod

            model_dir = self._cfg_dir / "models" / wake_mod.VOSK_MODEL_NAME
            send_fn(
                make_response(
                    request_id,
                    {
                        "config": scrub_config_secrets(self.config.model_dump()),
                        "providers": list(PROVIDER_DEFAULTS.keys()),
                        "vosk_model_ready": bool(wake_mod.is_vosk_model_ready(model_dir)),
                        "continuous_voice_active": bool(
                            self._wake_listener is not None and getattr(self._wake_listener, "running", False)
                        ),
                    },
                )
            )
            return

        if method == "config.update":
            patch = params["patch"]
            unknown_sections = set(patch.keys()) - _ALLOWED_CONFIG_SECTIONS
            if unknown_sections:
                send_fn(
                    make_error(
                        request_id,
                        "invalid_patch",
                        (
                            f"Unknown top-level config section(s): {sorted(unknown_sections)}. "
                            "Host/WPF settings belong in desktop_v03.json."
                        ),
                    )
                )
                return

            cur_dump = scrub_config_secrets(self.config.model_dump())
            merged = scrub_config_secrets(_deep_merge_dict(cur_dump, patch))
            try:
                new_cfg = AppConfig(**merged)
            except Exception as exc:
                send_fn(make_error(request_id, "invalid_config", f"Config validation error: {exc}"))
                return

            # Preserve live loaded API keys in memory after YAML-safe reconstruction
            new_cfg.llm.api_key = self.config.llm.api_key
            new_cfg.vision.gemini_api_key = self.config.vision.gemini_api_key
            new_cfg.voice.gemini_api_key = self.config.voice.gemini_api_key
            new_cfg.voice.fish_audio_api_key = self.config.voice.fish_audio_api_key
            new_cfg.voice.elevenlabs_api_key = self.config.voice.elevenlabs_api_key

            cfg_path = self._config_file_path()
            if not save_config(new_cfg, cfg_path):
                send_fn(make_error(request_id, "save_failed", "Failed to persist config.yaml"))
                return

            self.config = new_cfg
            self.agent.reload_config(new_cfg)
            if not getattr(new_cfg.voice, "wake_word_enabled", True) and (
                self._wake_listener is not None or self._wake_starting
            ):
                await self._stop_wake_listener(broadcast_idle=True)
            send_fn(make_response(request_id, {"config": scrub_config_secrets(self.config.model_dump())}))
            return

        if method == "secrets.set":
            key = params["key"].strip()
            value = params["value"].strip()
            if key not in _ALLOWED_SECRET_KEYS:
                send_fn(make_error(request_id, "invalid_secret_key", f"Unsupported secret key: {key}"))
                return

            env_path = self._env_file_path()
            ok = update_env_value(key, value, env_path) if value else delete_env_value(key, env_path)
            if not ok:
                send_fn(make_error(request_id, "secret_write_failed", f"Failed to update {key} in .env"))
                return

            reloaded = load_config(self._config_file_path())
            self.config = reloaded
            self.agent.reload_config(reloaded)
            send_fn(make_response(request_id, {"key": key, "configured": bool(value)}))
            return

        if method == "voice.start":
            mode = str(params.get("mode", "ptt"))
            if mode == "continuous":
                from ..voice import wake as wake_mod
                from ..voice.stt import SpeechRecognizer

                if self._active_voice:
                    send_fn(
                        make_error(
                            request_id,
                            "voice_busy",
                            "Push-to-Talk voice capture is currently active",
                            retryable=True,
                        )
                    )
                    return

                if not getattr(getattr(self.config, "voice", None), "wake_word_enabled", True):
                    send_fn(
                        make_error(
                            request_id,
                            "wake_disabled",
                            "Wake-Word is disabled in settings",
                            retryable=False,
                        )
                    )
                    return

                if self._wake_starting:
                    send_fn(
                        make_error(
                            request_id,
                            "voice_already_running",
                            "Continuous voice listener is already starting",
                            retryable=True,
                        )
                    )
                    return

                async with self._wake_lock:
                    if self._wake_listener is not None and getattr(self._wake_listener, "running", False):
                        send_fn(
                            make_response(
                                request_id,
                                {
                                    "mode": "continuous",
                                    "active": True,
                                    "already_running": True,
                                    "processing": "local",
                                    "stt_processing": self._stt_processing_mode(),
                                },
                            )
                        )
                        return

                    if not getattr(getattr(self.config, "voice", None), "wake_word_enabled", True):
                        send_fn(
                            make_error(
                                request_id,
                                "wake_disabled",
                                "Wake-Word is disabled in settings",
                                retryable=False,
                            )
                        )
                        return

                    model_dir = (self._cfg_dir / "models" / wake_mod.VOSK_MODEL_NAME).resolve()
                    if not wake_mod.is_vosk_model_ready(model_dir):
                        send_fn(
                            make_error(
                                request_id,
                                "vosk_model_missing",
                                "Offline Vosk wake-word model is not installed. Download it first via voice.model_download.",
                                retryable=False,
                            )
                        )
                        return

                    loop = asyncio.get_running_loop()
                    stt = SpeechRecognizer(self.config.voice)
                    start_cancel = threading.Event()
                    self._wake_starting = True
                    self._wake_start_cancel = start_cancel
                    self._wake_owner_client_id = client_id
                    listener_ref: list[Any] = [None]

                    def _emit_listening() -> None:
                        active_l = listener_ref[0]
                        if active_l is None:
                            return
                        if not (
                            self._wake_listener is active_l
                            or (self._wake_starting and not start_cancel.is_set())
                        ) or not getattr(active_l, "running", False):
                            return
                        self.living.emit_avatar_state("listening", text=None)
                        self.broadcast_event(
                            "voice.state",
                            {"state": "listening", "mode": "continuous", "source": "wake", "processing": "local"},
                        )

                    def _emit_transcribing() -> None:
                        active_l = listener_ref[0]
                        if active_l is None:
                            return
                        if not (
                            self._wake_listener is active_l
                            or (self._wake_starting and not start_cancel.is_set())
                        ) or not getattr(active_l, "running", False):
                            return
                        self.broadcast_event(
                            "voice.state",
                            {
                                "state": "transcribing",
                                "mode": "continuous",
                                "source": "wake",
                                "processing": self._stt_processing_mode(),
                            },
                        )

                    async def _on_wake_text(text: str) -> None:
                        active_l = listener_ref[0]
                        if active_l is None or self._wake_listener is not active_l or not getattr(active_l, "running", False):
                            return
                        cleaned = (text or "").strip()
                        if cleaned:
                            self.broadcast_event(
                                "voice.state",
                                {
                                    "state": "wake_ready",
                                    "mode": "continuous",
                                    "source": "wake",
                                    "processing": self._stt_processing_mode(),
                                    "text": cleaned,
                                },
                            )
                        if self._wake_listener is active_l and getattr(active_l, "running", False):
                            self.broadcast_event(
                                "voice.state",
                                {"state": "standby", "mode": "continuous", "source": "wake", "processing": "local"},
                            )

                    def _safe_schedule(fn: Callable[[], None]) -> None:
                        try:
                            loop.call_soon_threadsafe(fn)
                        except RuntimeError:
                            pass

                    listener = wake_mod.WakeWordListener(
                        stt_instance=stt,
                        on_text_ready=_on_wake_text,
                        on_wake=lambda: _safe_schedule(_emit_listening),
                        on_transcribing=lambda: _safe_schedule(_emit_transcribing),
                        model_path=model_dir,
                        loop=loop,
                        wake_words=list(getattr(self.config.voice, "wake_words", []) or []),
                    )
                    listener_ref[0] = listener
                    try:
                        started = await asyncio.to_thread(
                            listener.start, auto_download=False, cancel_event=start_cancel
                        )
                        if start_cancel.is_set() or client_id not in self._client_senders:
                            if started:
                                try:
                                    await asyncio.to_thread(listener.stop)
                                except Exception:
                                    pass
                            send_fn(
                                make_error(
                                    request_id,
                                    "cancelled",
                                    "Continuous voice start was cancelled",
                                    retryable=True,
                                )
                            )
                            return

                        if not started:
                            send_fn(
                                make_error(
                                    request_id,
                                    "wake_start_failed",
                                    "Failed to start offline wake-word listener (check vosk installation and audio input device).",
                                    retryable=True,
                                )
                            )
                            return

                        self._wake_listener = listener
                        self._wake_owner_client_id = client_id
                        if self._active_voice and hasattr(listener, "set_pause_reason"):
                            for ptt_cid in list(self._active_voice.keys()):
                                listener.set_pause_reason(f"ptt:{ptt_cid}", True, False)
                    finally:
                        self._wake_starting = False
                        if self._wake_listener is None and self._wake_owner_client_id == client_id:
                            self._wake_owner_client_id = None
                        if self._wake_start_cancel is start_cancel:
                            self._wake_start_cancel = None

                self.broadcast_event(
                    "voice.state",
                    {"state": "standby", "mode": "continuous", "source": "wake", "processing": "local"},
                )
                send_fn(
                    make_response(
                        request_id,
                        {
                            "mode": "continuous",
                            "active": True,
                            "processing": "local",
                            "stt_processing": self._stt_processing_mode(),
                        },
                    )
                )
                return

            if self._wake_starting:
                send_fn(
                    make_error(
                        request_id,
                        "voice_busy",
                        "Continuous voice listener is currently starting",
                        retryable=True,
                    )
                )
                return

            if client_id in self._active_voice:
                send_fn(
                    make_error(
                        request_id,
                        "voice_busy",
                        "Voice capture is already active for this client",
                        retryable=True,
                    )
                )
                return
            stop_ev = threading.Event()
            task = asyncio.create_task(
                self._run_voice_capture(
                    client_id=client_id,
                    request_id=request_id,
                    mode=mode,
                    stop_ev=stop_ev,
                    send_fn=send_fn,
                ),
                name=f"capri-voice-{request_id[:8]}",
            )
            self._active_voice[client_id] = (stop_ev, task)
            return

        if method == "voice.stop":
            active = self._active_voice.get(client_id)
            if active is not None:
                stop_ev, _vtask = active
                stop_ev.set()
            if (self._wake_listener is not None or self._wake_starting) and self._wake_owner_client_id in (None, client_id):
                await self._stop_wake_listener(broadcast_idle=True)
            if hasattr(self.agent, "stop_speaking"):
                self.agent.stop_speaking(notify_idle=True)
            elif getattr(self.agent, "tts", None) is not None:
                self.agent.tts.stop_sync()
            send_fn(make_response(request_id, {"stopped": True}))
            return

        if method == "voice.wake_toggle":
            enabled = bool(params["enabled"])
            self.config.voice.wake_word_enabled = enabled
            save_config(self.config, self._config_file_path())
            if not enabled and (self._wake_listener is not None or self._wake_starting):
                await self._stop_wake_listener(broadcast_idle=True)
            send_fn(make_response(request_id, {"wake_word_enabled": enabled}))
            return

        if method == "voice.model_download":
            from ..voice import wake as wake_mod

            model_id = str(params.get("model_id") or wake_mod.VOSK_MODEL_NAME).strip()
            spec = wake_mod.SUPPORTED_VOSK_MODELS.get(model_id)
            if spec is None:
                send_fn(
                    make_error(
                        request_id,
                        "unknown_model",
                        f"Unsupported Vosk model '{model_id}'",
                        retryable=False,
                    )
                )
                return

            if self._active_model_download is not None and not self._active_model_download[2].done():
                send_fn(
                    make_error(
                        request_id,
                        "download_in_progress",
                        "Model download is already running",
                        retryable=True,
                    )
                )
                return

            cfg_root = self._cfg_dir.resolve()
            dest_dir = (cfg_root / "models" / model_id).resolve()
            try:
                dest_dir.relative_to(cfg_root)
            except ValueError:
                send_fn(make_error(request_id, "invalid_params", "Invalid model destination path", retryable=False))
                return

            cancel_ev = threading.Event()
            task = asyncio.create_task(
                self._run_model_download(
                    client_id=client_id,
                    request_id=request_id,
                    model_id=model_id,
                    dest_dir=dest_dir,
                    spec=spec,
                    cancel_ev=cancel_ev,
                    send_fn=send_fn,
                ),
                name=f"capri-vosk-dl-{request_id[:8]}",
            )
            self._active_model_download = (client_id, cancel_ev, task)
            return

        if method == "command.run":
            out = self._run_headless_command(params["command"], params.get("session_id"))
            send_fn(make_response(request_id, {"command": params["command"], "output": out}))
            return

        if method == "companion.event":
            emitted = self.living.handle_companion_event(params)
            send_fn(make_response(request_id, {"accepted": True, "proactive_emitted": emitted is not None}))
            return

        if method == "memory.snapshot":
            mem = getattr(self.agent, "memory_store", None)
            emo = getattr(self.agent, "emotions", None)
            ctx = getattr(self.agent, "context_store", None)
            ui_lang = str(getattr(getattr(self.config, "ui", None), "language", "ru") or "ru")

            entries_out: list[dict[str, Any]] = []
            pending_out: list[dict[str, Any]] = []
            if mem is not None:
                mem.prune_expired()
                for entry in sorted(mem.entries.values(), key=lambda e: float(getattr(e, "updated_at", 0.0)), reverse=True):
                    entries_out.append(
                        {
                            "key": entry.key,
                            "fact": entry.fact,
                            "category": entry.category,
                            "importance": entry.importance,
                            "source": entry.source,
                            "updated_at": entry.updated_at,
                        }
                    )
                for cand in mem.list_pending():
                    pending_out.append(
                        {
                            "id": cand.id,
                            "key": cand.key,
                            "fact": cand.fact,
                            "category": cand.category,
                            "importance": cand.importance,
                        }
                    )

            ctx_out: list[dict[str, Any]] = []
            if ctx is not None:
                for item in ctx.get_active_items():
                    ctx_out.append(
                        {
                            "id": item.id,
                            "kind": item.kind,
                            "content": item.content,
                            "project": item.project,
                        }
                    )

            emo_out: dict[str, Any] = {
                "mood": str(getattr(emo, "mood", "neutral") or "neutral") if emo else "neutral",
                "trust": int(getattr(emo, "trust", 25)) if emo else 25,
                "irritation": int(getattr(emo, "irritation", 0)) if emo else 0,
                "relationship_stage": str(getattr(emo, "relationship_stage", "cautious_ally")) if emo else "cautious_ally",
                "relationship_label": emo.get_relationship_stage_label(ui_lang) if emo else "",
                "interaction_counter": int(getattr(emo, "interaction_counter", 0)) if emo else 0,
            }
            send_fn(
                make_response(
                    request_id,
                    {
                        "emotions": emo_out,
                        "entries": entries_out,
                        "pending": pending_out,
                        "context_items": ctx_out,
                    },
                )
            )
            return

        if method == "memory.upsert":
            from ..core.memory import memory_payload_contains_secret

            mem = getattr(self.agent, "memory_store", None)
            if mem is None:
                send_fn(make_error(request_id, "internal_error", "MemoryStore is not initialized"))
                return
            fact = params["fact"].strip()
            cat = str(params.get("category") or "general").strip().lower()
            imp = int(params.get("importance") or 3)
            raw_key = str(params.get("key") or "").strip()
            if not raw_key:
                raw_key = f"user_{uuid.uuid4().hex[:10]}"
            if memory_payload_contains_secret(key=raw_key, fact=fact):
                send_fn(make_error(request_id, "invalid_params", "Refusing to store secret/credential text in memory"))
                return
            entry = mem.add_or_update(key=raw_key, fact=fact, category=cat, importance=imp, source="user")
            if self.agent.history:
                self.agent.history[0] = {"role": "system", "content": self.agent._build_full_prompt()}
            send_fn(
                make_response(
                    request_id,
                    {
                        "entry": {
                            "key": entry.key,
                            "fact": entry.fact,
                            "category": entry.category,
                            "importance": entry.importance,
                            "source": entry.source,
                        }
                    },
                )
            )
            return

        if method == "memory.delete":
            mem = getattr(self.agent, "memory_store", None)
            key = params["key"]
            deleted = bool(mem.delete(key)) if mem is not None else False
            if deleted and self.agent.history:
                self.agent.history[0] = {"role": "system", "content": self.agent._build_full_prompt()}
            send_fn(make_response(request_id, {"deleted": deleted, "key": key}))
            return

        if method == "memory.pending_decide":
            mem = getattr(self.agent, "memory_store", None)
            cid = params["candidate_id"]
            approve = bool(params["approve"])
            ok = False
            if mem is not None:
                if approve:
                    ok = mem.approve_candidate(cid) is not None
                else:
                    ok = bool(mem.reject_candidate(cid))
            if ok and self.agent.history:
                self.agent.history[0] = {"role": "system", "content": self.agent._build_full_prompt()}
            send_fn(make_response(request_id, {"handled": ok, "candidate_id": cid, "approved": approve}))
            return

        if method == "companion.reset":
            scope = params["scope"]
            mem = getattr(self.agent, "memory_store", None)
            emo = getattr(self.agent, "emotions", None)
            ctx = getattr(self.agent, "context_store", None)

            cleared_memory = 0
            cleared_sessions = 0
            if scope in ("emotions", "full") and emo is not None:
                emo.reset_emotions()
                self.living.emit_avatar_state(None, text=None, metadata={"mood": emo.mood})
            if scope in ("memory", "full") and mem is not None:
                cleared_memory = int(mem.clear())
                mem.clear_pending()
            if scope in ("memory", "context", "full") and ctx is not None:
                ctx.clear_context()
            if scope == "full":
                init_eng = getattr(self.agent, "initiative_engine", None)
                if init_eng is not None:
                    init_eng.history.clear()
                    init_eng.pending_proposals.clear()
                    init_eng.last_initiative_time = 0.0
                    init_eng.save()
            if scope in ("sessions", "full"):
                while True:
                    batch = self.session_manager.list_sessions(limit=500)
                    if not batch:
                        break
                    deleted_any = False
                    for s in batch:
                        if self.session_manager.soft_delete_session(s.id):
                            cleared_sessions += 1
                            deleted_any = True
                    if not deleted_any:
                        break
                if ctx is not None and hasattr(ctx, "set_session_summary"):
                    ctx.set_session_summary("")
                self.agent.current_session_id = ""
                self.agent.clear_history()
            elif self.agent.history:
                self.agent.history[0] = {"role": "system", "content": self.agent._build_full_prompt()}

            send_fn(
                make_response(
                    request_id,
                    {
                        "reset": True,
                        "scope": scope,
                        "cleared_memory": cleared_memory,
                        "cleared_sessions": cleared_sessions,
                    },
                )
            )
            return

        if method == "diagnostics.doctor":
            items = run_diagnostics(self.config, sessions_db_path=self.session_manager.db_path)
            send_fn(
                make_response(
                    request_id,
                    {
                        "items": [asdict(it) for it in items],
                        "markdown": format_diagnostics_markdown(items),
                    },
                )
            )
            return

        if method == "diagnostics.bugreport":
            bug_dir = get_user_config_dir() / "bugreports"
            bug_dir.mkdir(parents=True, exist_ok=True)
            out_file = bug_dir / f"capri-bugreport-{uuid.uuid4().hex[:8]}.md"
            res = generate_bug_report(
                self.config,
                output_path=out_file,
                sessions_db_path=self.session_manager.db_path,
            )
            send_fn(
                make_response(
                    request_id,
                    {
                        "report": res.markdown,
                        "report_path": str(res.report_path),
                        "log_lines_included": res.log_lines_included,
                    },
                )
            )
            return

        send_fn(make_error(request_id, "unknown_method", f"Unhandled method: {method}"))

    def _run_headless_command(self, raw_cmd: str, session_id: Optional[str]) -> str:
        parts = raw_cmd.strip().split()
        cmd = parts[0].lower() if parts else ""
        arg = parts[1].lower() if len(parts) > 1 else ""

        if session_id and session_id != self.agent.current_session_id:
            self.agent.resume_session(session_id)

        if cmd == "/doctor":
            items = run_diagnostics(self.config, sessions_db_path=self.session_manager.db_path)
            return format_diagnostics_markdown(items)
        if cmd == "/policy":
            if arg in VALID_POLICY_MODES:
                self.config.safety.tool_policy = arg
                self.agent.policy_engine.set_mode(arg)
                save_config(self.config, self._config_file_path())
            return f"Tool policy: {self.agent.policy_engine.mode}"
        if cmd == "/new":
            sess = self.agent.start_new_session()
            return f"Started session {sess.id}"
        if cmd == "/sessions":
            rows = self.session_manager.list_sessions(limit=20)
            return "\n".join(f"- {r.id}: {r.title}" for r in rows) or "(empty)"
        if cmd == "/mode" and arg in ("normal", "focus", "quiet", "playful"):
            self.config.companion.mode = arg
            save_config(self.config, self._config_file_path())
            return f"Companion mode: {arg}"
        return "Supported headless commands: /doctor, /policy [safe|ask|trusted], /mode [normal|focus|quiet|playful], /new, /sessions"

    async def _run_chat_turn(
        self,
        client_id: str,
        request_id: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        loop = asyncio.get_running_loop()
        final_text = ""
        cancelled = False

        async def _approval_handler(req: ApprovalRequest) -> bool:
            approval_id = str(uuid.uuid4())
            fut: asyncio.Future[bool] = loop.create_future()
            self._pending_approvals[approval_id] = (client_id, request_id, req.tool_name, fut)
            sent = send_fn(
                make_event(
                    request_id,
                    "approval.request",
                    {
                        "approval_id": approval_id,
                        "tool_name": req.tool_name,
                        "arguments": req.arguments,
                        "risk": req.risk,
                        "summary": req.summary,
                        "reason": req.reason,
                    },
                )
            )
            if not sent:
                self._pending_approvals.pop(approval_id, None)
                return False
            try:
                return bool(await asyncio.wait_for(fut, timeout=60.0))
            except (asyncio.TimeoutError, asyncio.CancelledError):
                return False
            finally:
                self._pending_approvals.pop(approval_id, None)

        turn_session_id = ""
        prev_turn_id: Optional[str] = None
        async with self._turn_lock:
            avatar_turn_active = False
            speaking_emitted = False
            emitted_text = ""
            try:
                target_sid = params.get("session_id")
                if target_sid and target_sid != self.agent.current_session_id:
                    sess = self.session_manager.get_session(target_sid)
                    if sess is None or getattr(sess, "is_deleted", False):
                        send_fn(make_error(request_id, "session_not_found", f"Session '{target_sid}' not found"))
                        return
                    self.agent.resume_session(target_sid)
                else:
                    cur_sid = getattr(self.agent, "current_session_id", "") or ""
                    cur_sess = self.session_manager.get_session(cur_sid) if cur_sid else None
                    if cur_sess is None or getattr(cur_sess, "is_deleted", False):
                        self.agent.start_new_session()

                turn_session_id = str(getattr(self.agent, "current_session_id", "") or "")
                prev_turn = self.session_manager.get_latest_turn(turn_session_id) if turn_session_id else None
                prev_turn_id = prev_turn.id if prev_turn is not None else None

                avatar_turn_active = True
                init_mood = str(getattr(getattr(self.agent, "emotions", None), "mood", "neutral") or "neutral")
                self.living.emit_avatar_state("thinking", text=None, metadata={"mood": init_mood})

                self.agent.set_tool_approval_handler(_approval_handler)

                raw_attachments = params.get("attachments") or []
                prompt_text = params["text"]
                speak_enabled = (
                    bool(getattr(getattr(self.config, "voice", None), "tts_enabled", False))
                    and os.environ.get("QT_QPA_PLATFORM") != "offscreen"
                )
                chat_kwargs: dict[str, Any] = {"speak": speak_enabled, "stream": True}
                try:
                    if "await_tts" in inspect.signature(self.agent.chat).parameters:
                        chat_kwargs["await_tts"] = False
                except (TypeError, ValueError):
                    pass
                if raw_attachments:
                    from ..core.attachments import (
                        MAX_ATTACHMENTS,
                        build_prompt_with_attachments,
                        classify_attachment,
                        format_user_display_with_attachments,
                    )

                    items = []
                    for entry in raw_attachments[:MAX_ATTACHMENTS]:
                        att_path = entry.get("path") if isinstance(entry, dict) else None
                        if not att_path:
                            continue
                        item = classify_attachment(att_path)
                        if item is not None:
                            items.append(item)
                    if items:
                        prompt_text = await build_prompt_with_attachments(
                            params["text"],
                            items,
                            config=self.config,
                        )
                        chat_kwargs["display_user_text"] = format_user_display_with_attachments(
                            params["text"],
                            items,
                        )

                async for ev in self.agent.chat(prompt_text, **chat_kwargs):
                    if ev.type == "delta":
                        if ev.data:
                            raw_delta = str(ev.data)
                            if emitted_text and raw_delta.startswith(emitted_text):
                                chunk = raw_delta[len(emitted_text):]
                                emitted_text = raw_delta
                            elif emitted_text and emitted_text.startswith(raw_delta):
                                chunk = ""
                                emitted_text = raw_delta
                            else:
                                chunk = raw_delta
                                emitted_text += raw_delta

                            if chunk:
                                if not speaking_emitted:
                                    speaking_emitted = True
                                    stream_mood = str(
                                        getattr(getattr(self.agent, "emotions", None), "mood", "neutral") or "neutral"
                                    )
                                    # When TTS is enabled, wait for real audio playback in tts.py to emit "speaking"
                                    # so the avatar mouth never flaps silently while tokens are still streaming.
                                    stream_state = "thinking" if speak_enabled else "speaking"
                                    self.living.emit_avatar_state(stream_state, text=None, metadata={"mood": stream_mood})
                                send_fn(make_event(request_id, "chat.delta", {"text": chunk}))
                    elif ev.type in ("tool_start", "tool_result"):
                        send_fn(
                            make_event(
                                request_id,
                                "chat.tool_call",
                                {"phase": ev.type, "data": ev.data, "metadata": ev.metadata or {}},
                            )
                        )
                    elif ev.type == "error":
                        send_fn(make_error(request_id, "agent_error", ev.data))
                        return
                    elif ev.type == "done":
                        final_text = ev.data or ""
            except asyncio.CancelledError:
                cancelled = True
                self.agent.abort()
            except Exception as exc:
                logger.exception("Error during chat.send (%s): %s", request_id, exc)
                send_fn(make_error(request_id, "chat_failed", str(exc)))
                return
            finally:
                self.agent.set_tool_approval_handler(None)
                self._deny_approvals_for_request(request_id)
                self._active_chats.pop(request_id, None)
                if avatar_turn_active:
                    still_speaking = bool(hasattr(self.agent, "is_speaking") and self.agent.is_speaking())
                    if not still_speaking:
                        final_mood = str(
                            getattr(getattr(self.agent, "emotions", None), "mood", "neutral") or "neutral"
                        )
                        self.living.emit_avatar_state("idle", text=None, metadata={"mood": final_mood})

        effective_sid = turn_session_id or str(getattr(self.agent, "current_session_id", "") or "")
        latest_turn = (
            self.session_manager.get_latest_turn(effective_sid)
            if effective_sid
            else None
        )
        new_turn = (
            latest_turn
            if (latest_turn is not None and latest_turn.id != prev_turn_id)
            else None
        )

        if cancelled or getattr(self.agent, "_abort_requested", False):
            cancel_event_data: dict[str, Any] = {"reason": "cancelled"}
            cancel_resp_payload: dict[str, Any] = {
                "session_id": effective_sid,
                "status": "cancelled",
                "text": final_text,
            }
            if new_turn is not None:
                cancel_event_data["turn_id"] = new_turn.id
                cancel_event_data["sequence"] = new_turn.sequence
                cancel_resp_payload["turn_id"] = new_turn.id
                cancel_resp_payload["sequence"] = new_turn.sequence
            send_fn(make_event(request_id, "chat.cancelled", cancel_event_data))
            send_fn(make_response(request_id, cancel_resp_payload))
            return

        done_payload: dict[str, Any] = {
            "session_id": effective_sid,
            "text": final_text,
        }
        resp_payload: dict[str, Any] = {
            "session_id": effective_sid,
            "status": "completed",
            "text": final_text,
        }
        if new_turn is not None:
            done_payload["turn_id"] = new_turn.id
            done_payload["sequence"] = new_turn.sequence
            resp_payload["turn_id"] = new_turn.id
            resp_payload["sequence"] = new_turn.sequence

        send_fn(make_event(request_id, "chat.done", done_payload))
        send_fn(make_response(request_id, resp_payload))

    def _resolve_approval(
        self,
        *,
        client_id: str,
        approval_id: str,
        approved: bool,
        remember: bool,
    ) -> bool:
        entry = self._pending_approvals.get(approval_id)
        if entry is None:
            return False
        owner_cid, _req_id, tool_name, fut = entry
        if owner_cid != client_id or fut.done():
            return False
        if approved and remember and hasattr(self.agent, "policy_engine"):
            self.agent.policy_engine.approve_for_session(tool_name, self.agent.current_session_id)
        fut.set_result(approved)
        return True

    def _deny_approvals_for_request(self, request_id: str) -> None:
        for aid, (_cid, req_id, _tool, fut) in list(self._pending_approvals.items()):
            if req_id == request_id and not fut.done():
                fut.set_result(False)
                self._pending_approvals.pop(aid, None)

    async def _cancel_chat_request(
        self,
        target_request_id: str,
        *,
        client_id: Optional[str] = None,
    ) -> bool:
        entry = self._active_chats.get(target_request_id)
        if entry is None:
            return False
        owner_cid, task, _send_fn = entry
        if client_id is not None and owner_cid != client_id:
            logger.warning(
                "Rejecting chat.cancel for %s from non-owner client %s (owner=%s)",
                target_request_id,
                client_id,
                owner_cid,
            )
            return False
        self.agent.abort()
        self._deny_approvals_for_request(target_request_id)
        if not task.done():
            task.cancel()
        try:
            await asyncio.wait_for(asyncio.shield(task), timeout=2.0)
        except (asyncio.CancelledError, asyncio.TimeoutError, Exception):
            pass
        return True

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

    async def _run_model_download(
        self,
        *,
        client_id: str,
        request_id: str,
        model_id: str,
        dest_dir: Path,
        spec: dict[str, Any],
        cancel_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        from ..voice import wake as wake_mod

        loop = asyncio.get_running_loop()
        last_ts = 0.0
        last_pct = -1

        def _emit_progress(dl_bytes: int, total_bytes: int) -> None:
            nonlocal last_ts, last_pct
            now = time.monotonic()
            total = max(int(total_bytes), 1)
            pct = min(100, int((int(dl_bytes) * 100) / total))
            if pct < 100 and last_pct >= 0 and (now - last_ts) < 0.2 and (pct - last_pct) < 5:
                return
            last_ts = now
            last_pct = pct
            payload = {
                "state": "downloading_model",
                "source": "model_download",
                "model_id": model_id,
                "downloaded_bytes": int(dl_bytes),
                "total_bytes": int(total_bytes),
                "percent": pct,
            }

            def _send() -> None:
                send_fn(make_event(request_id, "voice.state", payload))
                self.broadcast_event("voice.state", payload, exclude_client_id=client_id)

            try:
                loop.call_soon_threadsafe(_send)
            except RuntimeError:
                pass

        try:
            _emit_progress(0, int(spec.get("archive_bytes", wake_mod.VOSK_MODEL_ARCHIVE_BYTES)))
            ok, status = await asyncio.to_thread(
                wake_mod.download_vosk_model,
                target_dir=dest_dir,
                progress_cb=_emit_progress,
                cancel_event=cancel_ev,
                url=str(spec["url"]),
                expected_sha256=str(spec["sha256"]),
            )
            if ok:
                ready_payload = {
                    "state": "idle",
                    "source": "model_download",
                    "model_id": model_id,
                    "vosk_model_ready": True,
                }
                send_fn(make_event(request_id, "voice.state", ready_payload))
                self.broadcast_event("voice.state", ready_payload, exclude_client_id=client_id)
                send_fn(
                    make_response(
                        request_id,
                        {
                            "model_id": model_id,
                            "status": status,
                            "ready": True,
                            "path": str(dest_dir),
                        },
                    )
                )
            else:
                err_payload = {
                    "state": "error",
                    "source": "model_download",
                    "model_id": model_id,
                    "message": status,
                }
                send_fn(make_event(request_id, "voice.state", err_payload))
                self.broadcast_event("voice.state", err_payload, exclude_client_id=client_id)
                non_retryable = status in (
                    "checksum_mismatch",
                    "insecure_url",
                    "insecure_redirect",
                    "missing_checksum",
                    "archive_too_large",
                )
                send_fn(
                    make_error(
                        request_id,
                        "model_download_failed",
                        f"Vosk model download failed: {status}",
                        retryable=not non_retryable,
                    )
                )
        except asyncio.CancelledError:
            cancel_ev.set()
            send_fn(make_error(request_id, "model_download_failed", "Vosk model download failed: cancelled", retryable=True))
        except Exception as exc:
            logger.exception("Vosk model download failed (%s): %s", request_id, exc)
            err_payload = {
                "state": "error",
                "source": "model_download",
                "model_id": model_id,
                "message": str(exc),
            }
            send_fn(make_event(request_id, "voice.state", err_payload))
            send_fn(make_error(request_id, "model_download_failed", str(exc), retryable=True))
        finally:
            if self._active_model_download is not None and self._active_model_download[1] is cancel_ev:
                self._active_model_download = None

    async def _run_voice_capture(
        self,
        *,
        client_id: str,
        request_id: str,
        mode: str,
        stop_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        paused_wake_listener: Optional[Any] = None
        ptt_reason = f"ptt:{client_id}"
        try:
            wl = self._wake_listener
            if wl is not None and getattr(wl, "running", False):
                if hasattr(wl, "set_pause_reason"):
                    await asyncio.to_thread(wl.set_pause_reason, ptt_reason, True, True)
                else:
                    await asyncio.to_thread(wl.pause)
                paused_wake_listener = wl

            self.living.emit_avatar_state("listening", text=None)
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "listening", "mode": mode, "source": "ptt", "processing": "local"},
                )
            )
            from ..voice.stt import SpeechRecognizer

            stt = SpeechRecognizer(self.config.voice)
            audio = await asyncio.to_thread(
                stt.record_audio,
                max_duration=6.0,
                silence_timeout=1.3,
                stop_event=stop_ev,
            )

            if audio is None or len(audio) == 0:
                send_fn(
                    make_event(
                        request_id,
                        "voice.state",
                        {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                    )
                )
                send_fn(
                    make_response(
                        request_id,
                        {"text": "", "cancelled": bool(stop_ev.is_set()), "mode": mode},
                    )
                )
                return

            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {
                        "state": "transcribing",
                        "mode": mode,
                        "source": "ptt",
                        "processing": self._stt_processing_mode(),
                    },
                )
            )
            text = await stt.transcribe_audio_array(audio)
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                )
            )
            send_fn(
                make_response(
                    request_id,
                    {"text": (text or "").strip(), "cancelled": False, "mode": mode},
                )
            )
        except asyncio.CancelledError:
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                )
            )
            send_fn(make_response(request_id, {"text": "", "cancelled": True, "mode": mode}))
        except Exception as exc:
            logger.exception("Voice capture failed (%s): %s", request_id, exc)
            send_fn(make_event(request_id, "voice.state", {"state": "error", "source": "ptt", "message": str(exc)}))
            send_fn(make_error(request_id, "voice_capture_failed", str(exc), retryable=True))
        finally:
            target_wl = paused_wake_listener or self._wake_listener
            if target_wl is not None:
                try:
                    if hasattr(target_wl, "set_pause_reason"):
                        target_wl.set_pause_reason(ptt_reason, False, False)
                    elif paused_wake_listener is not None:
                        target_wl.resume()
                except Exception:
                    pass
            self.living.emit_avatar_state("idle", text=None)
            self._active_voice.pop(client_id, None)
