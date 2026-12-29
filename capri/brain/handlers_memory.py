"""Long-term memory, emotion snapshot, and companion reset RPC handlers (Zero-Qt)."""

from __future__ import annotations

import logging
import uuid
from typing import Any, Callable

from .protocol import make_error, make_response

logger = logging.getLogger(__name__)


class MemoryHandlersMixin:
    async def _handle_memory_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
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
            return True

        if method == "memory.upsert":
            from ..core.memory import memory_payload_contains_secret

            mem = getattr(self.agent, "memory_store", None)
            if mem is None:
                send_fn(make_error(request_id, "internal_error", "MemoryStore is not initialized"))
                return True
            fact = params["fact"].strip()
            cat = str(params.get("category") or "general").strip().lower()
            imp = int(params.get("importance") or 3)
            raw_key = str(params.get("key") or "").strip()
            if not raw_key:
                raw_key = f"user_{uuid.uuid4().hex[:10]}"
            if memory_payload_contains_secret(key=raw_key, fact=fact):
                send_fn(make_error(request_id, "invalid_params", "Refusing to store secret/credential text in memory"))
                return True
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
            return True

        if method == "memory.delete":
            mem = getattr(self.agent, "memory_store", None)
            key = params["key"]
            deleted = bool(mem.delete(key)) if mem is not None else False
            if deleted and self.agent.history:
                self.agent.history[0] = {"role": "system", "content": self.agent._build_full_prompt()}
            send_fn(make_response(request_id, {"deleted": deleted, "key": key}))
            return True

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
            return True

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
                # Purge persisted chat media previews (%APPDATA%\Capri\media) alongside deleted chat history
                try:
                    from ..core.config import get_user_config_dir

                    media_dir = get_user_config_dir() / "media"
                    if media_dir.exists() and media_dir.is_dir() and not media_dir.is_symlink():
                        for entry in media_dir.iterdir():
                            try:
                                if entry.is_file() or entry.is_symlink():
                                    entry.unlink(missing_ok=True)
                            except OSError:
                                pass
                except Exception as exc:
                    logger.debug("Failed to purge chat media cache on reset: %s", exc)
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
            return True

        if method == "profile.export":
            from pathlib import Path
            from ..core.backup import export_profile_backup

            raw_out = str(params.get("output_path") or "").strip()
            include_secrets = bool(params.get("include_secrets", False))
            out_path = Path(raw_out) if raw_out else None
            try:
                res = export_profile_backup(
                    output_path=out_path,
                    profile_dir=self._cfg_dir,
                    include_secrets=include_secrets,
                )
            except Exception as exc:
                send_fn(make_error(request_id, "backup_error", f"Failed to export profile backup: {exc}"))
                return True
            send_fn(
                make_response(
                    request_id,
                    {
                        "archive_path": str(res.archive_path),
                        "included_files": list(res.included_files),
                        "includes_secrets": bool(res.includes_secrets),
                        "schema_version": int(res.schema_version),
                    },
                )
            )
            return True

        if method == "profile.import":
            import os
            from pathlib import Path
            from ..core.backup import filter_safe_env_bytes, restore_profile_backup
            from ..core.config import load_config

            if hasattr(self, "is_busy") and self.is_busy():
                send_fn(
                    make_error(
                        request_id,
                        "busy",
                        "Cannot restore profile while a chat turn is running",
                        retryable=True,
                    )
                )
                return True

            archive_path = Path(str(params["archive_path"]).strip())
            restore_secrets = bool(params.get("restore_secrets", False))
            try:
                res = restore_profile_backup(
                    archive_path=archive_path,
                    profile_dir=self._cfg_dir,
                    create_pre_restore_snapshot=True,
                    restore_secrets=restore_secrets,
                )
            except ValueError as exc:
                send_fn(make_error(request_id, "invalid_backup", str(exc)))
                return True
            except Exception as exc:
                send_fn(make_error(request_id, "restore_error", f"Failed to restore profile backup: {exc}"))
                return True

            # Hot-reload in-memory state from restored files so UI reflects them immediately
            try:
                if res.restored_secrets and (self._cfg_dir / ".env").exists():
                    _, safe_env = filter_safe_env_bytes((self._cfg_dir / ".env").read_bytes())
                    for k, v in safe_env.items():
                        os.environ[k] = v
                self.config = load_config(self._cfg_dir / "config.yaml")
                if hasattr(self.agent, "reload_config"):
                    self.agent.reload_config(self.config)
                mem = getattr(self.agent, "memory_store", None)
                if mem is not None and hasattr(mem, "load"):
                    mem.load()
                emo = getattr(self.agent, "emotions", None)
                if emo is not None and hasattr(emo, "load"):
                    emo.load()
                ctx = getattr(self.agent, "context_store", None)
                if ctx is not None and hasattr(ctx, "load"):
                    ctx.load()
                init_eng = getattr(self.agent, "initiative_engine", None)
                if init_eng is not None and hasattr(init_eng, "load"):
                    init_eng.load()
                # Reset cached OrganizerStore instances so restored organizer.db is opened fresh
                if hasattr(self, "_rpc_organizer_store"):
                    self._rpc_organizer_store = None
                if hasattr(self, "living") and hasattr(self.living, "_organizer_store"):
                    self.living._organizer_store = None
                active_sess = self.session_manager.get_or_create_active_session()
                self.agent.resume_session(active_sess.id)
            except Exception as exc:
                logger.warning("Partial hot-reload warning after profile.import: %s", exc)

            send_fn(
                make_response(
                    request_id,
                    {
                        "restored_files": list(res.restored_files),
                        "pre_restore_snapshot": str(res.pre_restore_snapshot) if res.pre_restore_snapshot else "",
                        "restored_secrets": bool(res.restored_secrets),
                        "schema_version": int(res.schema_version),
                    },
                )
            )
            return True
        return False
