"""
Canonical v1 protocol codec & Draft 2020-12 contract validator for `capri-brain`
(`\\\\.\\pipe\\capri-brain-<user>`).

Pure Python, ZERO Qt (`PySide6` / `shiboken6`) imports.
"""

from __future__ import annotations

import getpass
import json
import math
import os
import re
from typing import Any, Optional

BRAIN_IPC_VERSION = 1
BRAIN_IPC_MAX_LINE_BYTES = 262_144
BRAIN_IPC_SDDL = "D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)"
UNSOLICITED_REQUEST_ID = "__event__"

VALID_BRAIN_METHODS: frozenset[str] = frozenset(
    {
        "ping",
        "shutdown",
        "chat.send",
        "chat.cancel",
        "approval.respond",
        "session.list",
        "session.create",
        "session.load",
        "session.delete",
        "session.rename",
        "session.delete_turn",
        "session.rewind",
        "config.get",
        "config.update",
        "secrets.set",
        "voice.start",
        "voice.stop",
        "voice.wake_toggle",
        "voice.model_download",
        "command.run",
        "companion.event",
        "companion.reset",
        "memory.snapshot",
        "memory.upsert",
        "memory.delete",
        "memory.pending_decide",
        "onboarding.probe",
        "onboarding.verify",
        "capabilities.snapshot",
        "organizer.snapshot",
        "organizer.mutate",
        "diagnostics.doctor",
        "diagnostics.bugreport",
        "profile.export",
        "profile.import",
    }
)

VALID_EVENT_TYPES: frozenset[str] = frozenset(
    {
        "pong",
        "chat.delta",
        "chat.tool_call",
        "approval.request",
        "chat.done",
        "chat.cancelled",
        "voice.state",
        "voice.level",
        "avatar.event",
        "companion.proactive",
        "system.status",
    }
)

_EMPTY_PARAM_METHODS = frozenset(
    {
        "ping",
        "shutdown",
        "config.get",
        "voice.stop",
        "memory.snapshot",
        "onboarding.probe",
        "capabilities.snapshot",
        "diagnostics.doctor",
        "diagnostics.bugreport",
    }
)
_ORGANIZER_MUTATE_ACTIONS = frozenset(
    {"add_reminder", "cancel_reminder", "add_note", "toggle_todo", "delete_note", "cancel_watcher"}
)
_RESET_SCOPES = frozenset({"emotions", "memory", "context", "sessions", "full"})
_CHAT_SOURCES = frozenset({"cyberdeck", "quick_ask", "voice", "cli"})
_ATTACHMENT_KINDS = frozenset({"image", "file"})
_VOICE_MODES = frozenset({"ptt", "continuous"})
_COMPANION_EVENT_TYPES = frozenset({"avatar_interaction", "avatar_state", "music_state"})
_COMPANION_INTERACTIONS = frozenset({"tap", "grab", "throw", "wall_hit", "land", "teleport", "peek_in", "peek_out"})
_COMPANION_AVATAR_STATES = frozenset({"idle", "grabbed", "falling", "landing", "wall_splat", "gliding", "teleporting", "peeking"})
_ALLOWED_REQUEST_KEYS = frozenset({"v", "request_id", "method", "params", "timeout_ms"})


def _safe_user_slug() -> str:
    try:
        raw = getpass.getuser() or os.environ.get("USERNAME") or "user"
    except Exception:
        raw = os.environ.get("USERNAME") or "user"
    slug = re.sub(r"[^A-Za-z0-9_.-]+", "_", raw).strip("_")
    return slug or "user"


def get_brain_pipe_name() -> str:
    """Return the Windows Named Pipe name for headless `capri-brain`."""
    override = os.environ.get("CAPRI_BRAIN_SOCKET", "").strip()
    if override:
        return override
    return f"capri-brain-{_safe_user_slug()}"


def format_brain_pipe_path(name: str) -> str:
    s = (name or "").strip()
    if s.startswith("\\\\.\\pipe\\"):
        return s
    clean = s.lstrip("\\/")
    return f"\\\\.\\pipe\\{clean}"


def _is_strict_int(val: Any) -> bool:
    return isinstance(val, int) and not isinstance(val, bool)


def _is_nonempty_str(val: Any, max_len: Optional[int] = None) -> bool:
    if not isinstance(val, str) or len(val) < 1:
        return False
    if max_len is not None and len(val) > max_len:
        return False
    return True


def _validate_method_params(method: str, params: dict[str, Any], has_params: bool) -> Optional[str]:
    """Validate `params` per method mirroring `brain_ipc.v1.schema.json`."""
    if method in _EMPTY_PARAM_METHODS:
        if has_params and params:
            return f"Method '{method}' does not accept parameters"
        return None

    if method == "chat.send":
        if not has_params:
            return "chat.send requires non-empty string 'params.text'"
        text_val = params.get("text")
        raw_atts = params.get("attachments")
        has_valid_atts = isinstance(raw_atts, list) and len(raw_atts) > 0
        if not _is_nonempty_str(text_val) and not (isinstance(text_val, str) and has_valid_atts):
            return "chat.send requires non-empty string 'params.text'"
        allowed = {"text", "session_id", "source", "attachments"}
        extra = set(params.keys()) - allowed
        if extra:
            return f"Unexpected params for chat.send: {sorted(extra)}"
        if "session_id" in params and not _is_nonempty_str(params["session_id"]):
            return "chat.send 'params.session_id' must be a non-empty string"
        if "source" in params and (not isinstance(params["source"], str) or params["source"] not in _CHAT_SOURCES):
            return "chat.send 'params.source' has invalid enum value"
        if "attachments" in params:
            atts = params["attachments"]
            if not isinstance(atts, list):
                return "chat.send 'params.attachments' must be an array"
            for att in atts:
                if not isinstance(att, dict) or not _is_nonempty_str(att.get("path")):
                    return "Each attachment must be an object with non-empty 'path'"
                if set(att.keys()) - {"path", "kind"}:
                    return "Unexpected field in attachment object"
                if "kind" in att and (not isinstance(att["kind"], str) or att["kind"] not in _ATTACHMENT_KINDS):
                    return "Invalid attachment 'kind'"
        return None

    if method == "chat.cancel":
        if not has_params or not _is_nonempty_str(params.get("target_request_id"), 128):
            return "chat.cancel requires non-empty 'params.target_request_id'"
        if set(params.keys()) != {"target_request_id"}:
            return "Unexpected params for chat.cancel"
        return None

    if method == "approval.respond":
        if not has_params:
            return "approval.respond requires params"
        extra = set(params.keys()) - {"approval_id", "approved", "remember_for_session"}
        if extra:
            return f"Unexpected params for approval.respond: {sorted(extra)}"
        if not _is_nonempty_str(params.get("approval_id")):
            return "approval.respond requires non-empty 'params.approval_id'"
        if not isinstance(params.get("approved"), bool):
            return "approval.respond requires boolean 'params.approved'"
        if "remember_for_session" in params and not isinstance(params["remember_for_session"], bool):
            return "approval.respond 'params.remember_for_session' must be boolean"
        return None

    if method == "session.list":
        if has_params:
            extra = set(params.keys()) - {"limit", "query"}
            if extra:
                return f"Unexpected params for session.list: {sorted(extra)}"
            if "limit" in params and (not _is_strict_int(params["limit"]) or not (1 <= params["limit"] <= 500)):
                return "session.list 'params.limit' must be integer 1..500"
            if "query" in params and not isinstance(params["query"], str):
                return "session.list 'params.query' must be string"
        return None

    if method == "session.create":
        if has_params:
            extra = set(params.keys()) - {"title"}
            if extra:
                return f"Unexpected params for session.create: {sorted(extra)}"
            if "title" in params and not isinstance(params["title"], str):
                return "session.create 'params.title' must be string"
        return None

    if method in ("session.load", "session.delete"):
        if not has_params or set(params.keys()) != {"session_id"} or not _is_nonempty_str(params.get("session_id")):
            return f"{method} requires exact param 'session_id' (non-empty string)"
        return None

    if method == "session.rename":
        if (
            not has_params
            or set(params.keys()) != {"session_id", "title"}
            or not _is_nonempty_str(params.get("session_id"))
            or not _is_nonempty_str(params.get("title"))
            or not params["title"].strip()
        ):
            return "session.rename requires exact non-empty strings 'session_id' and 'title'"
        if len(params["title"]) > 200:
            return "session.rename 'title' exceeds 200 characters"
        return None

    if method == "session.delete_turn":
        if (
            not has_params
            or set(params.keys()) != {"session_id", "turn_id"}
            or not _is_nonempty_str(params.get("session_id"))
            or not _is_nonempty_str(params.get("turn_id"))
        ):
            return "session.delete_turn requires exact non-empty strings 'session_id' and 'turn_id'"
        return None

    if method == "session.rewind":
        if not has_params:
            return "session.rewind requires params"
        extra = set(params.keys()) - {"session_id", "turn_id", "inclusive"}
        if extra:
            return f"Unexpected params for session.rewind: {sorted(extra)}"
        if not _is_nonempty_str(params.get("session_id")) or not _is_nonempty_str(params.get("turn_id")):
            return "session.rewind requires non-empty strings 'session_id' and 'turn_id'"
        if "inclusive" in params and not isinstance(params["inclusive"], bool):
            return "session.rewind 'params.inclusive' must be boolean"
        return None

    if method == "config.update":
        if not has_params or set(params.keys()) != {"patch"} or not isinstance(params.get("patch"), dict):
            return "config.update requires exact object 'params.patch'"
        return None

    if method == "secrets.set":
        if (
            not has_params
            or set(params.keys()) != {"key", "value"}
            or not _is_nonempty_str(params.get("key"))
            or not isinstance(params.get("value"), str)
        ):
            return "secrets.set requires string 'params.key' (non-empty) and 'params.value'"
        return None

    if method == "voice.start":
        if has_params:
            extra = set(params.keys()) - {"mode"}
            if extra:
                return f"Unexpected params for voice.start: {sorted(extra)}"
            if "mode" in params and (not isinstance(params["mode"], str) or params["mode"] not in _VOICE_MODES):
                return "voice.start 'params.mode' must be 'ptt' or 'continuous'"
        return None

    if method == "voice.wake_toggle":
        if not has_params or set(params.keys()) != {"enabled"} or not isinstance(params.get("enabled"), bool):
            return "voice.wake_toggle requires boolean 'params.enabled'"
        return None

    if method == "voice.model_download":
        if has_params:
            extra = set(params.keys()) - {"model_id"}
            if extra:
                return f"Unexpected params for voice.model_download: {sorted(extra)}"
            if "model_id" in params and not _is_nonempty_str(params["model_id"]):
                return "voice.model_download 'params.model_id' must be non-empty string"
        return None

    if method == "command.run":
        if not has_params:
            return "command.run requires params"
        extra = set(params.keys()) - {"command", "session_id"}
        if extra:
            return f"Unexpected params for command.run: {sorted(extra)}"
        if not _is_nonempty_str(params.get("command")):
            return "command.run requires non-empty string 'params.command'"
        if "session_id" in params and not _is_nonempty_str(params["session_id"]):
            return "command.run 'params.session_id' must be non-empty string"
        return None

    if method == "profile.export":
        if has_params:
            extra = set(params.keys()) - {"output_path", "include_secrets"}
            if extra:
                return f"Unexpected params for profile.export: {sorted(extra)}"
            if "output_path" in params and not isinstance(params["output_path"], str):
                return "profile.export 'params.output_path' must be string"
            if "include_secrets" in params and not isinstance(params["include_secrets"], bool):
                return "profile.export 'params.include_secrets' must be boolean"
        return None

    if method == "profile.import":
        if not has_params:
            return "profile.import requires params"
        extra = set(params.keys()) - {"archive_path", "restore_secrets"}
        if extra:
            return f"Unexpected params for profile.import: {sorted(extra)}"
        if not _is_nonempty_str(params.get("archive_path")):
            return "profile.import requires non-empty string 'params.archive_path'"
        if "restore_secrets" in params and not isinstance(params["restore_secrets"], bool):
            return "profile.import 'params.restore_secrets' must be boolean"
        return None

    if method == "companion.event":
        if not has_params:
            return "companion.event requires params"
        allowed = {
            "event_type",
            "interaction",
            "intensity",
            "avatar_state",
            "perched",
            "music_playing",
            "music_title",
        }
        extra = set(params.keys()) - allowed
        if extra:
            return f"Unexpected params for companion.event: {sorted(extra)}"
        ev_type = params.get("event_type")
        if not isinstance(ev_type, str) or ev_type not in _COMPANION_EVENT_TYPES:
            return "companion.event 'params.event_type' has invalid enum value"
        if "interaction" in params and (
            not isinstance(params["interaction"], str) or params["interaction"] not in _COMPANION_INTERACTIONS
        ):
            return "companion.event 'params.interaction' has invalid enum value"
        if "intensity" in params:
            inten = params["intensity"]
            if isinstance(inten, bool) or not isinstance(inten, (int, float)) or not math.isfinite(inten) or inten < 0.0:
                return "companion.event 'params.intensity' must be a non-negative finite number"
        if "avatar_state" in params and (
            not isinstance(params["avatar_state"], str) or params["avatar_state"] not in _COMPANION_AVATAR_STATES
        ):
            return "companion.event 'params.avatar_state' has invalid enum value"
        if "perched" in params and not isinstance(params["perched"], bool):
            return "companion.event 'params.perched' must be boolean"
        if "music_playing" in params and not isinstance(params["music_playing"], bool):
            return "companion.event 'params.music_playing' must be boolean"
        if "music_title" in params and (not isinstance(params["music_title"], str) or len(params["music_title"]) > 200):
            return "companion.event 'params.music_title' must be string up to 200 chars"
        return None

    if method == "companion.reset":
        if not has_params or set(params.keys()) != {"scope"}:
            return "companion.reset requires only 'params.scope'"
        scope = params.get("scope")
        if not isinstance(scope, str) or scope not in _RESET_SCOPES:
            return "companion.reset 'params.scope' must be one of emotions|memory|context|sessions|full"
        return None

    if method == "memory.upsert":
        if not has_params:
            return "memory.upsert requires params"
        extra = set(params.keys()) - {"fact", "key", "category", "importance"}
        if extra:
            return f"Unexpected params for memory.upsert: {sorted(extra)}"
        if not _is_nonempty_str(params.get("fact"), max_len=600) or not params["fact"].strip():
            return "memory.upsert requires non-blank string 'params.fact' (<= 600 chars)"
        if "key" in params and (not _is_nonempty_str(params["key"], max_len=64) or not params["key"].strip()):
            return "memory.upsert 'params.key' must be non-blank string (<= 64 chars)"
        if "category" in params and (not _is_nonempty_str(params["category"], max_len=32) or not params["category"].strip()):
            return "memory.upsert 'params.category' must be non-blank string (<= 32 chars)"
        if "importance" in params and (not _is_strict_int(params["importance"]) or not (1 <= params["importance"] <= 5)):
            return "memory.upsert 'params.importance' must be integer in [1, 5]"
        return None

    if method == "memory.delete":
        if not has_params or set(params.keys()) != {"key"} or not _is_nonempty_str(params.get("key"), max_len=64):
            return "memory.delete requires non-empty string 'params.key'"
        return None

    if method == "memory.pending_decide":
        if not has_params or set(params.keys()) != {"candidate_id", "approve"}:
            return "memory.pending_decide requires 'params.candidate_id' and boolean 'params.approve'"
        if not _is_nonempty_str(params.get("candidate_id"), max_len=128) or not isinstance(params.get("approve"), bool):
            return "memory.pending_decide has invalid candidate_id or approve"
        return None

    if method == "onboarding.verify":
        if not has_params:
            return "onboarding.verify requires params"
        extra = set(params.keys()) - {"provider", "base_url", "model", "api_key"}
        if extra:
            return f"Unexpected params for onboarding.verify: {sorted(extra)}"
        if not _is_nonempty_str(params.get("provider"), max_len=40):
            return "onboarding.verify requires non-empty string 'params.provider'"
        if "base_url" in params and (not isinstance(params["base_url"], str) or len(params["base_url"]) > 300):
            return "onboarding.verify 'params.base_url' must be string <= 300 chars"
        if "model" in params and (not isinstance(params["model"], str) or len(params["model"]) > 120):
            return "onboarding.verify 'params.model' must be string <= 120 chars"
        if "api_key" in params and (not isinstance(params["api_key"], str) or len(params["api_key"]) > 512):
            return "onboarding.verify 'params.api_key' must be string <= 512 chars"
        return None

    if method == "organizer.snapshot":
        if has_params:
            extra = set(params.keys()) - {"include_done"}
            if extra:
                return f"Unexpected params for organizer.snapshot: {sorted(extra)}"
            if "include_done" in params and not isinstance(params["include_done"], bool):
                return "organizer.snapshot 'params.include_done' must be boolean"
        return None

    if method == "organizer.mutate":
        if not has_params:
            return "organizer.mutate requires params"
        allowed = {"action", "id", "title", "body", "when", "recurrence", "kind", "done"}
        extra = set(params.keys()) - allowed
        if extra:
            return f"Unexpected params for organizer.mutate: {sorted(extra)}"
        act = params.get("action")
        if not isinstance(act, str) or act not in _ORGANIZER_MUTATE_ACTIONS:
            return "organizer.mutate 'params.action' has invalid enum value"
        if "id" in params and (not isinstance(params["id"], str) or len(params["id"]) > 128):
            return "organizer.mutate 'params.id' must be string <= 128 chars"
        if "title" in params and (not isinstance(params["title"], str) or len(params["title"]) > 240):
            return "organizer.mutate 'params.title' must be string <= 240 chars"
        if "body" in params and (not isinstance(params["body"], str) or len(params["body"]) > 4000):
            return "organizer.mutate 'params.body' must be string <= 4000 chars"
        if "when" in params and (not isinstance(params["when"], str) or len(params["when"]) > 80):
            return "organizer.mutate 'params.when' must be string <= 80 chars"
        if "recurrence" in params and (not isinstance(params["recurrence"], str) or len(params["recurrence"]) > 40):
            return "organizer.mutate 'params.recurrence' must be string <= 40 chars"
        if "kind" in params and (not isinstance(params["kind"], str) or params["kind"] not in ("note", "todo")):
            return "organizer.mutate 'params.kind' must be 'note' or 'todo'"
        if "done" in params and not isinstance(params["done"], bool):
            return "organizer.mutate 'params.done' must be boolean"
        return None

    return f"Unsupported method '{method}'"


def validate_brain_request(
    raw_line: bytes,
) -> tuple[Optional[dict[str, Any]], Optional[tuple[str, str, str]]]:
    """
    Validate a single NDJSON line against the Brain v1 Request schema.

    Returns `(request_dict, None)` on success, or `(None, (request_id_or_sentinel, error_code, message))`.
    """
    if not isinstance(raw_line, (bytes, bytearray)) or len(raw_line) == 0:
        return None, ("__invalid__", "empty_frame", "Empty request line")
    if len(raw_line) > BRAIN_IPC_MAX_LINE_BYTES:
        return None, ("__invalid__", "oversized_line", f"Line exceeds {BRAIN_IPC_MAX_LINE_BYTES} byte limit")

    try:
        text = bytes(raw_line).decode("utf-8").strip()
    except UnicodeDecodeError:
        return None, ("__invalid__", "invalid_utf8", "Request line must be valid UTF-8")
    if not text:
        return None, ("__invalid__", "empty_frame", "Blank request line")

    try:
        obj = json.loads(text)
    except Exception as exc:
        return None, ("__invalid__", "invalid_json", f"Invalid JSON: {exc}")

    if not isinstance(obj, dict):
        return None, ("__invalid__", "invalid_type", "Request payload must be a JSON object")

    raw_req_id = obj.get("request_id")
    err_req_id = raw_req_id if _is_nonempty_str(raw_req_id, 128) else "__invalid__"

    if obj.get("v") != BRAIN_IPC_VERSION or isinstance(obj.get("v"), bool):
        return None, (err_req_id, "unsupported_version", "Field 'v' must equal 1")

    if err_req_id == "__invalid__":
        return None, ("__invalid__", "invalid_request_id", "Field 'request_id' must be a 1..128 char string")

    extra_top = set(obj.keys()) - _ALLOWED_REQUEST_KEYS
    if extra_top:
        return None, (err_req_id, "unexpected_fields", f"Unexpected top-level keys: {sorted(extra_top)}")

    method = obj.get("method")
    if not isinstance(method, str) or method not in VALID_BRAIN_METHODS:
        return None, (err_req_id, "unknown_method", f"Unknown or missing method: {method!r}")

    if "timeout_ms" in obj:
        t_ms = obj["timeout_ms"]
        if not _is_strict_int(t_ms) or not (50 <= t_ms <= 300_000):
            return None, (err_req_id, "invalid_timeout", "Field 'timeout_ms' must be integer 50..300000")

    has_params = "params" in obj
    if has_params:
        params = obj["params"]
        if not isinstance(params, dict):
            return None, (err_req_id, "invalid_params", "Field 'params' must be an object")
    else:
        params = {}

    param_err = _validate_method_params(method, params, has_params)
    if param_err is not None:
        return None, (err_req_id, "invalid_params", param_err)

    normalized = dict(obj)
    normalized["params"] = params
    return normalized, None


def make_response(request_id: str, result: Optional[dict[str, Any]] = None) -> dict[str, Any]:
    return {
        "v": BRAIN_IPC_VERSION,
        "request_id": str(request_id or "__invalid__")[:128],
        "kind": "response",
        "ok": True,
        "result": dict(result) if isinstance(result, dict) else {},
    }


def make_error(
    request_id: str,
    code: str,
    message: str,
    *,
    retryable: bool = False,
) -> dict[str, Any]:
    return {
        "v": BRAIN_IPC_VERSION,
        "request_id": str(request_id or "__invalid__")[:128],
        "kind": "error",
        "ok": False,
        "error": {
            "code": str(code or "internal_error"),
            "message": str(message or ""),
            "retryable": bool(retryable),
        },
    }


def make_event(
    request_id: str,
    event_type: str,
    data: Optional[dict[str, Any]] = None,
) -> dict[str, Any]:
    if event_type not in VALID_EVENT_TYPES:
        raise ValueError(f"Invalid Brain IPC event_type: {event_type!r}")
    return {
        "v": BRAIN_IPC_VERSION,
        "request_id": str(request_id or UNSOLICITED_REQUEST_ID)[:128],
        "kind": "event",
        "event_type": event_type,
        "data": dict(data) if isinstance(data, dict) else {},
    }


def encode_frame(frame: dict[str, Any]) -> bytes:
    raw = (json.dumps(frame, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
    if len(raw) > BRAIN_IPC_MAX_LINE_BYTES:
        raise ValueError(f"Encoded Brain IPC frame exceeds {BRAIN_IPC_MAX_LINE_BYTES} bytes ({len(raw)})")
    return raw
