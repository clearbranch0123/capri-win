"""Session lifecycle and turn-history RPC handlers for CapriBrainService (Zero-Qt)."""

from __future__ import annotations

from dataclasses import asdict
from typing import Any, Callable, Optional

from .protocol import make_error, make_response


class SessionHandlersMixin:
    async def _handle_session_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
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
            return True

        if method == "session.create":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
            title = params.get("title")
            sess = self.agent.start_new_session(title=title)
            send_fn(make_response(request_id, {"session": asdict(sess)}))
            return True

        if method == "session.load":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
            sid = params["session_id"]
            sess = self.session_manager.get_session(sid)
            if sess is None or getattr(sess, "is_deleted", False):
                send_fn(make_error(request_id, "session_not_found", f"Session '{sid}' not found"))
                return True
            ok = self.agent.resume_session(sid)
            if not ok:
                send_fn(make_error(request_id, "session_not_found", f"Failed to load session '{sid}'"))
                return True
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
            return True

        if method == "session.delete":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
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
            return True

        if method == "session.rename":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
            sid = str(params.get("session_id") or "").strip()
            title_clean = " ".join(str(params.get("title") or "").split())[:80].strip()
            if not sid:
                send_fn(make_error(request_id, "session_not_found", "Session ID is required"))
                return True
            if not title_clean:
                send_fn(make_error(request_id, "invalid_title", "Session title cannot be empty"))
                return True
            renamed = bool(self.session_manager.rename_session(sid, title_clean))
            if not renamed:
                send_fn(make_error(request_id, "session_not_found", f"Session '{sid}' not found"))
                return True
            send_fn(
                make_response(
                    request_id,
                    {"renamed": True, "session_id": sid, "title": title_clean},
                )
            )
            return True

        if method == "session.delete_turn":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
            sid = params["session_id"]
            tid = params["turn_id"]
            res = self.session_manager.delete_turn_in_session(sid, tid)
            if res is None:
                send_fn(make_error(request_id, "turn_not_found", f"Turn '{tid}' not found in session '{sid}'"))
                return True
            if sid == self.agent.current_session_id:
                self.agent.resume_session(sid)
            sess = self.session_manager.get_session(sid)
            turns = self.session_manager.get_turns(sid)
            res["session"] = asdict(sess) if sess else None
            res["turns"] = [asdict(t) for t in turns]
            send_fn(make_response(request_id, res))
            return True

        if method == "session.rewind":
            if self.is_busy():
                send_fn(make_error(request_id, "chat_busy", "Cannot modify or switch sessions while a reply is streaming"))
                return True
            sid = params["session_id"]
            tid = params["turn_id"]
            inclusive = bool(params.get("inclusive", True))
            res = self.session_manager.rewind_session(sid, tid, inclusive=inclusive)
            if res is None:
                send_fn(make_error(request_id, "turn_not_found", f"Turn '{tid}' not found in session '{sid}'"))
                return True
            if sid == self.agent.current_session_id:
                self.agent.resume_session(sid)
            sess = self.session_manager.get_session(sid)
            turns = self.session_manager.get_turns(sid)
            res["session"] = asdict(sess) if sess else None
            res["turns"] = [asdict(t) for t in turns]
            send_fn(make_response(request_id, res))
            return True
        return False
