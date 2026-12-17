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
        # Pending ASK approvals keyed by `approval_id`: (client_id, request_id, tool_name, Future)
        self._pending_approvals: dict[str, tuple[str, str, str, asyncio.Future[bool]]] = {}
        # Connected pipe client senders keyed by `client_id` for unsolicited broadcast events
        self._client_senders: dict[str, Callable[[dict[str, Any]], bool]] = {}
        self._turn_lock = asyncio.Lock()
        self.living = LivingCompanionController(self)
        if hasattr(self.agent, "set_situational_context_provider"):
            self.agent.set_situational_context_provider(self.living.get_situational_summary)
        if hasattr(self.agent, "set_tts_state_callback"):
            self.agent.set_tts_state_callback(
                lambda active: self.broadcast_event(
                    "voice.state",
                    {"state": "speaking" if active else "idle", "source": "tts", "speaking": bool(active)},
                )
            )

    def is_busy(self) -> bool:
        return self._turn_lock.locked() or bool(self._active_chats)

    def broadcast_event(self, event_type: str, data: dict[str, Any]) -> int:
        frame = make_event(UNSOLICITED_REQUEST_ID, event_type, data)
        delivered = 0
        for cid, sender in list(self._client_senders.items()):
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
            if hasattr(self.agent, "stop_speaking"):
                self.agent.stop_speaking()
            send_fn(make_response(request_id, {"shutting_down": True}))
            if self._on_shutdown is not None:
                self._on_shutdown()
            return

        if method == "chat.send":
            if self._turn_lock.locked() or self._active_chats:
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
            title = params.get("title")
            sess = self.agent.start_new_session(title=title)
            send_fn(make_response(request_id, {"session": asdict(sess)}))
            return

        if method == "session.load":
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

        if method == "config.get":
            send_fn(
                make_response(
                    request_id,
                    {
                        "config": scrub_config_secrets(self.config.model_dump()),
                        "providers": list(PROVIDER_DEFAULTS.keys()),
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
            if mode != "ptt":
                send_fn(
                    make_error(
                        request_id,
                        "not_implemented",
                        "Continuous voice listening is not implemented yet; use mode='ptt'",
                        retryable=False,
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
            send_fn(make_response(request_id, {"wake_word_enabled": enabled}))
            return

        if method == "voice.model_download":
            send_fn(
                make_error(
                    request_id,
                    "not_implemented",
                    "Headless Brain Vosk model downloader is not implemented yet in Phase 1",
                    retryable=False,
                )
            )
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
                                    self.living.emit_avatar_state("speaking", text=None, metadata={"mood": stream_mood})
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

        if cancelled or getattr(self.agent, "_abort_requested", False):
            send_fn(make_event(request_id, "chat.cancelled", {"reason": "cancelled"}))
            send_fn(
                make_response(
                    request_id,
                    {
                        "session_id": self.agent.current_session_id,
                        "status": "cancelled",
                        "text": final_text,
                    },
                )
            )
            return

        send_fn(
            make_event(
                request_id,
                "chat.done",
                {"session_id": self.agent.current_session_id, "text": final_text},
            )
        )
        send_fn(
            make_response(
                request_id,
                {
                    "session_id": self.agent.current_session_id,
                    "status": "completed",
                    "text": final_text,
                },
            )
        )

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

    async def _run_voice_capture(
        self,
        *,
        client_id: str,
        request_id: str,
        mode: str,
        stop_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        try:
            self.living.emit_avatar_state("listening", text=None)
            send_fn(make_event(request_id, "voice.state", {"state": "listening", "mode": mode}))
            from ..voice.stt import SpeechRecognizer

            stt = SpeechRecognizer(self.config.voice)
            audio = await asyncio.to_thread(
                stt.record_audio,
                max_duration=6.0,
                silence_timeout=1.3,
                stop_event=stop_ev,
            )

            if audio is None or len(audio) == 0:
                send_fn(make_event(request_id, "voice.state", {"state": "idle", "mode": mode}))
                send_fn(
                    make_response(
                        request_id,
                        {"text": "", "cancelled": bool(stop_ev.is_set()), "mode": mode},
                    )
                )
                return

            send_fn(make_event(request_id, "voice.state", {"state": "transcribing", "mode": mode}))
            text = await stt.transcribe_audio_array(audio)
            send_fn(make_event(request_id, "voice.state", {"state": "idle", "mode": mode}))
            send_fn(
                make_response(
                    request_id,
                    {"text": (text or "").strip(), "cancelled": False, "mode": mode},
                )
            )
        except asyncio.CancelledError:
            send_fn(make_event(request_id, "voice.state", {"state": "idle", "mode": mode}))
            send_fn(make_response(request_id, {"text": "", "cancelled": True, "mode": mode}))
        except Exception as exc:
            logger.exception("Voice capture failed (%s): %s", request_id, exc)
            send_fn(make_event(request_id, "voice.state", {"state": "error", "message": str(exc)}))
            send_fn(make_error(request_id, "voice_capture_failed", str(exc), retryable=True))
        finally:
            self.living.emit_avatar_state("idle", text=None)
            self._active_voice.pop(client_id, None)
