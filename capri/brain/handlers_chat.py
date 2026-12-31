"""Chat turn, tool approval, and cancellation RPC handlers for CapriBrainService (Zero-Qt)."""

from __future__ import annotations

import asyncio
import inspect
import logging
import os
import time
import uuid
from typing import Any, Callable, Optional

from ..core.policy import ApprovalRequest
from .protocol import make_error, make_event, make_response

logger = logging.getLogger(__name__)


class ChatHandlersMixin:
    async def _handle_chat_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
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
                return True
            if getattr(self.agent, "initiative_engine", None) is not None:
                self.agent.initiative_engine.record_user_activity()
            task = asyncio.create_task(
                self._run_chat_turn(client_id, request_id, params, send_fn),
                name=f"brain-chat-{request_id[:8]}",
            )
            self._active_chats[request_id] = (client_id, task, send_fn)
            return True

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
            return True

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
            return True
        return False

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
                    skipped_names: list[str] = []
                    for entry in raw_attachments[:MAX_ATTACHMENTS]:
                        att_path = entry.get("path") if isinstance(entry, dict) else None
                        if not att_path:
                            continue
                        item = classify_attachment(att_path)
                        if item is not None:
                            items.append(item)
                        else:
                            skipped_names.append(os.path.basename(str(att_path)) or "file")
                    if items:
                        if hasattr(self.agent, "policy_engine") and self.agent.policy_engine:
                            self.agent.policy_engine.mark_untrusted_context()
                        prompt_text = await build_prompt_with_attachments(
                            params["text"],
                            items,
                            config=self.config,
                        )
                        chat_kwargs["display_user_text"] = format_user_display_with_attachments(
                            params["text"],
                            items,
                        )
                    if skipped_names:
                        skip_note = "\n".join(
                            f"[Прикреплённый файл не поддерживается или недоступен: {n}]"
                            for n in skipped_names
                        )
                        prompt_text = f"{prompt_text}\n\n{skip_note}".strip()
                        if "display_user_text" not in chat_kwargs:
                            base_disp = (params["text"] or "").strip()
                            tags = " · ".join(f"[FILE: {n}]" for n in skipped_names)
                            chat_kwargs["display_user_text"] = f"{base_disp}\n\n{tags}".strip() if base_disp else tags
                if not prompt_text.strip():
                    prompt_text = "[Пустое вложение без читаемого содержимого]"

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
