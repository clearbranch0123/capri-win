"""
CAPRI-WIN // v0.6.0 Daily Companion & Onboarding RPC Handlers (Zero-Qt).

Exposes:
- `onboarding.probe`: auto-detects local Ollama & LM Studio servers + available models.
- `onboarding.verify`: verifies connectivity & API key against selected LLM provider (never echoes secrets).
- `capabilities.snapshot`: categorized capability map (Desktop / Productivity / Communication / Intelligence / Entertainment).
- `organizer.snapshot`: lists active reminders, notes/To-Do items, and background watchers.
- `organizer.mutate`: add/cancel reminder, add/toggle/delete note or To-Do, cancel watcher.
"""

from __future__ import annotations

import asyncio
import ipaddress
import logging
import re
import socket
import time
from dataclasses import asdict
from typing import Any, Callable, Optional
from urllib.parse import urlparse

import httpx

from ..core.config import PROVIDER_DEFAULTS, get_user_config_dir, is_local_llm_endpoint
from ..core.organizer import OrganizerStore, normalize_recurrence, parse_reminder_due_time
from .protocol import make_error, make_response

logger = logging.getLogger(__name__)

_LOOPBACK_HOSTS = frozenset({"127.0.0.1", "localhost", "::1"})
_ALLOWED_LOCAL_HTTP_PATHS = frozenset({"", "/v1", "/api/v1"})
_NUMERIC_OR_HEX_IPV4_RE = re.compile(r"^(?:0x[0-9a-f]+|\d+)(?:\.(?:0x[0-9a-f]+|\d+)){0,3}$", re.IGNORECASE)
_CGNAT_NET = ipaddress.ip_network("100.64.0.0/10")


def _is_public_ip(raw_ip: ipaddress.IPv4Address | ipaddress.IPv6Address) -> bool:
    ip: ipaddress.IPv4Address | ipaddress.IPv6Address = raw_ip
    if isinstance(ip, ipaddress.IPv6Address) and ip.ipv4_mapped is not None:
        ip = ip.ipv4_mapped
    if isinstance(ip, ipaddress.IPv4Address) and ip in _CGNAT_NET:
        return False
    return bool(
        ip.is_global
        and not (
            ip.is_private
            or ip.is_loopback
            or ip.is_link_local
            or ip.is_multicast
            or ip.is_reserved
            or ip.is_unspecified
        )
    )


def _canonical_endpoint(raw_url: str) -> str:
    url = (raw_url or "").strip()
    if not url:
        return ""
    try:
        parsed = urlparse(url)
        scheme = (parsed.scheme or "").lower()
        host = (parsed.hostname or "").strip().lower().rstrip(".")
        port = parsed.port
    except ValueError:
        return ""
    if scheme not in ("http", "https") or not host:
        return ""
    default_port = 443 if scheme == "https" else 80
    host_display = f"[{host}]" if ":" in host else host
    port_part = f":{port}" if (port is not None and port != default_port) else ""
    clean_path = (parsed.path or "").rstrip("/")
    return f"{scheme}://{host_display}{port_part}{clean_path}"


def _can_use_stored_api_key(
    *,
    provider: str,
    target_base_url: str,
    configured_provider: str,
    configured_base_url: str,
) -> bool:
    prov = (provider or "").strip().lower()
    cfg_prov = (configured_provider or "").strip().lower()
    if not prov or prov != cfg_prov:
        return False
    if is_local_llm_endpoint(prov, target_base_url):
        return False
    clean_target, err = _validate_verify_base_url(target_base_url)
    if err or not clean_target or not clean_target.lower().startswith("https://"):
        return False
    target_canon = _canonical_endpoint(clean_target)
    if not target_canon:
        return False

    allowed_canons: set[str] = set()
    preset_base = str((PROVIDER_DEFAULTS.get(prov) or {}).get("base_url") or "").strip()
    for candidate in (configured_base_url, preset_base):
        c_clean, c_err = _validate_verify_base_url(candidate)
        if not c_err and c_clean and c_clean.lower().startswith("https://"):
            canon = _canonical_endpoint(c_clean)
            if canon:
                allowed_canons.add(canon)
    return target_canon in allowed_canons


def _validate_verify_base_url(raw_url: str) -> tuple[Optional[str], Optional[str]]:
    url = (raw_url or "").strip().rstrip("/")
    if not url:
        return None, "Base URL is required"
    try:
        parsed = urlparse(url)
        port = parsed.port
    except ValueError:
        return None, "Invalid Base URL format or port"

    scheme = (parsed.scheme or "").lower()
    raw_host = (parsed.hostname or "").strip().lower()
    host = raw_host.rstrip(".")
    if not host:
        return None, "Invalid Base URL host"
    if parsed.username or parsed.password:
        return None, "Credentials in Base URL are forbidden"
    if parsed.query or parsed.fragment:
        return None, "Query parameters and fragments are not allowed in Base URL"

    clean_path = (parsed.path or "").rstrip("/")

    if scheme == "http":
        if host not in _LOOPBACK_HOSTS:
            return None, "Plain HTTP is only allowed for local loopback servers (127.0.0.1 / localhost)"
        if port is None or not (1024 <= port <= 65535):
            return None, "Local HTTP Base URL must specify an explicit user port (1024-65535)"
        if clean_path not in _ALLOWED_LOCAL_HTTP_PATHS:
            return None, "Local HTTP Base URL path must be empty or /v1"
        host_fmt = f"[{host}]" if ":" in host else host
        return f"http://{host_fmt}:{port}{clean_path}", None

    if scheme == "https":
        if (
            host in ("localhost", "metadata.google.internal")
            or host.endswith((".local", ".internal", ".localhost"))
        ):
            return None, "Internal or local hostnames are forbidden for HTTPS verification"

        # Block integer / hex / octal IPv4 obfuscation (e.g. 0x7f000001, 2130706433, 0177.0.0.1)
        if _NUMERIC_OR_HEX_IPV4_RE.match(host):
            parts = host.split(".")
            if len(parts) != 4 or any(
                not p.isdigit() or (len(p) > 1 and p.startswith("0")) for p in parts
            ):
                return None, "Non-standard numeric IP encoding is forbidden"

        ip_candidate = host.split("%")[0]
        try:
            ip_obj = ipaddress.ip_address(ip_candidate)
        except ValueError:
            ip_obj = None

        if ip_obj is not None:
            if "%" in host or not _is_public_ip(ip_obj):
                return None, "Non-public IP addresses are forbidden for HTTPS verification"

        host_fmt = f"[{host}]" if ":" in host else host
        port_part = f":{port}" if port is not None else ""
        return f"https://{host_fmt}{port_part}{clean_path}", None

    return None, "Only https:// (or local http://127.0.0.1:<port>/v1) URLs are allowed"


def _resolve_host_ips_sync(host: str, port: int) -> list[str]:
    infos = socket.getaddrinfo(host, port, 0, socket.SOCK_STREAM)
    addrs: list[str] = []
    for info in infos:
        sockaddr = info[4]
        if sockaddr and isinstance(sockaddr[0], str):
            addrs.append(sockaddr[0])
    return addrs


async def _check_resolved_host_is_public(clean_url: str) -> tuple[bool, str, str]:
    parsed = urlparse(clean_url)
    if (parsed.scheme or "").lower() != "https":
        return True, "ok", ""
    host = (parsed.hostname or "").strip().lower().rstrip(".")
    port = parsed.port or 443

    # Direct IP literals were already validated by _validate_verify_base_url
    try:
        ip_lit = ipaddress.ip_address(host)
        if not _is_public_ip(ip_lit):
            return False, "invalid_url", "Non-public IP addresses are forbidden for HTTPS verification"
        return True, "ok", ""
    except ValueError:
        pass

    try:
        resolved = await asyncio.to_thread(_resolve_host_ips_sync, host, port)
    except socket.gaierror:
        return False, "dns_error", "Could not resolve server hostname."
    except Exception:
        return False, "dns_error", "Hostname resolution failed."

    if not resolved:
        return False, "dns_error", "Could not resolve server hostname."

    for raw_addr in resolved:
        addr_no_zone = raw_addr.split("%")[0]
        try:
            ip_obj = ipaddress.ip_address(addr_no_zone)
        except ValueError:
            return False, "invalid_url", "Resolved invalid IP address for target host."
        if "%" in raw_addr or not _is_public_ip(ip_obj):
            return False, "invalid_url", "Target hostname resolves to a non-public IP address."

    return True, "ok", ""


async def _probe_ollama() -> dict[str, Any]:
    base_v1 = "http://127.0.0.1:11434/v1"
    try:
        async with httpx.AsyncClient(timeout=1.2, trust_env=False) as client:
            resp = await client.get("http://127.0.0.1:11434/api/tags")
            if resp.status_code == 200:
                data = resp.json()
                models = [
                    str(m.get("name") or "").strip()
                    for m in (data.get("models") or [])
                    if isinstance(m, dict) and str(m.get("name") or "").strip()
                ]
                return {"available": True, "base_url": base_v1, "models": models[:30]}
    except Exception:
        pass
    return {"available": False, "base_url": base_v1, "models": []}


async def _probe_lmstudio() -> dict[str, Any]:
    base_v1 = "http://127.0.0.1:1234/v1"
    try:
        async with httpx.AsyncClient(timeout=1.2, trust_env=False) as client:
            resp = await client.get("http://127.0.0.1:1234/v1/models")
            if resp.status_code == 200:
                data = resp.json()
                models = [
                    str(m.get("id") or "").strip()
                    for m in (data.get("data") or [])
                    if isinstance(m, dict) and str(m.get("id") or "").strip()
                ]
                return {"available": True, "base_url": base_v1, "models": models[:30]}
    except Exception:
        pass
    return {"available": False, "base_url": base_v1, "models": []}


async def _verify_provider_connection(
    *,
    provider: str,
    base_url: str,
    model: str,
    api_key: str,
) -> dict[str, Any]:
    clean_url, url_err = _validate_verify_base_url(base_url)
    if url_err or not clean_url:
        return {
            "ok": False,
            "code": "invalid_url",
            "provider": provider,
            "model": model.strip(),
            "latency_ms": 0,
            "message": url_err or "Invalid Base URL",
        }

    t0 = time.perf_counter()
    dns_ok, dns_code, dns_msg = await _check_resolved_host_is_public(clean_url)
    if not dns_ok:
        return {
            "ok": False,
            "code": dns_code,
            "provider": provider,
            "model": model.strip(),
            "latency_ms": int((time.perf_counter() - t0) * 1000),
            "message": dns_msg,
        }

    headers: dict[str, str] = {"Accept": "application/json"}
    clean_key = (api_key or "").strip()
    if clean_key:
        headers["Authorization"] = f"Bearer {clean_key}"

    clean_model = model.strip()
    is_https = clean_url.lower().startswith("https://")
    try:
        async with httpx.AsyncClient(timeout=8.0, follow_redirects=False, trust_env=is_https) as client:
            # 1. Fast check via GET /models
            resp = await client.get(f"{clean_url}/models", headers=headers)
            latency = int((time.perf_counter() - t0) * 1000)
            if resp.status_code == 200:
                return {
                    "ok": True,
                    "code": "connected",
                    "provider": provider,
                    "model": clean_model,
                    "latency_ms": latency,
                    "message": f"Connected to {provider} ({latency} ms).",
                }
            if resp.status_code in (401, 403):
                return {
                    "ok": False,
                    "code": "auth_failed",
                    "http_status": resp.status_code,
                    "provider": provider,
                    "model": clean_model,
                    "latency_ms": latency,
                    "message": f"Authentication failed (HTTP {resp.status_code}). Check your API key.",
                }
            # 2. Some OpenAI-compatible endpoints reject GET /models (404/405); try minimal chat completion
            if resp.status_code in (404, 405) and clean_model:
                body = {
                    "model": clean_model,
                    "messages": [{"role": "user", "content": "ping"}],
                    "max_tokens": 1,
                }
                c_resp = await client.post(f"{clean_url}/chat/completions", headers=headers, json=body)
                latency = int((time.perf_counter() - t0) * 1000)
                if c_resp.status_code == 200:
                    return {
                        "ok": True,
                        "code": "verified_chat",
                        "provider": provider,
                        "model": clean_model,
                        "latency_ms": latency,
                        "message": f"Verified {provider} / {clean_model} ({latency} ms).",
                    }
                if c_resp.status_code in (401, 403):
                    return {
                        "ok": False,
                        "code": "auth_failed",
                        "http_status": c_resp.status_code,
                        "provider": provider,
                        "model": clean_model,
                        "latency_ms": latency,
                        "message": f"Authentication failed (HTTP {c_resp.status_code}). Check your API key.",
                    }
                return {
                    "ok": False,
                    "code": "http_error",
                    "http_status": c_resp.status_code,
                    "provider": provider,
                    "model": clean_model,
                    "latency_ms": latency,
                    "message": f"Provider returned HTTP {c_resp.status_code}.",
                }
            return {
                "ok": False,
                "code": "http_error",
                "http_status": resp.status_code,
                "provider": provider,
                "model": clean_model,
                "latency_ms": latency,
                "message": f"Provider returned HTTP {resp.status_code}.",
            }
    except httpx.TimeoutException:
        return {
            "ok": False,
            "code": "timeout",
            "provider": provider,
            "model": clean_model,
            "latency_ms": int((time.perf_counter() - t0) * 1000),
            "message": "Connection timed out.",
        }
    except httpx.ConnectError:
        return {
            "ok": False,
            "code": "connect_error",
            "provider": provider,
            "model": clean_model,
            "latency_ms": int((time.perf_counter() - t0) * 1000),
            "message": "Could not connect to server.",
        }
    except Exception:
        return {
            "ok": False,
            "code": "failed",
            "provider": provider,
            "model": clean_model,
            "latency_ms": int((time.perf_counter() - t0) * 1000),
            "message": "Verification failed.",
        }


class DailyCompanionHandlersMixin:
    def _get_organizer_store_sync(self) -> OrganizerStore:
        expected = get_user_config_dir() / "organizer.db"
        store = getattr(self, "_rpc_organizer_store", None)
        if store is None or store.db_path != expected:
            store = OrganizerStore(expected)
            self._rpc_organizer_store = store
        return store

    def _build_capabilities_snapshot_sync(self) -> dict[str, Any]:
        from ..voice import wake as wake_mod

        cfg = self.config
        llm_prov = str(getattr(cfg.llm, "provider", "deepseek") or "deepseek").strip().lower()
        llm_base = str(getattr(cfg.llm, "base_url", "") or "").strip()
        llm_local = is_local_llm_endpoint(llm_prov, llm_base)
        llm_ready = llm_local or bool(getattr(cfg.llm, "api_key", ""))
        policy_mode = str(getattr(cfg.safety, "tool_policy", "ask") or "ask").strip().lower()

        tts_enabled = bool(getattr(cfg.voice, "tts_enabled", False))
        tts_engine = str(getattr(cfg.voice, "tts_engine", "edge") or "edge").strip().lower()
        tts_needs_key = (
            (tts_engine == "fish" and not bool(getattr(cfg.voice, "fish_audio_api_key", "")))
            or (tts_engine == "elevenlabs" and not bool(getattr(cfg.voice, "elevenlabs_api_key", "")))
        )
        tts_status = "disabled" if not tts_enabled else ("needs_setup" if tts_needs_key else "ready")

        wake_enabled = bool(getattr(cfg.voice, "wake_word_enabled", False))
        vosk_dir = get_user_config_dir() / "models" / wake_mod.VOSK_MODEL_NAME
        vosk_ready = bool(wake_mod.is_vosk_model_ready(vosk_dir))
        wake_status = "disabled" if not wake_enabled else ("ready" if vosk_ready else "needs_setup")

        vision_enabled = bool(getattr(cfg.vision, "enabled", False))
        vision_prov = str(getattr(cfg.vision, "provider", "gemini") or "gemini").strip().lower()
        vision_ready = bool(getattr(cfg.vision, "gemini_api_key", "")) if vision_prov == "gemini" else llm_ready
        vision_status = "disabled" if not vision_enabled else ("ready" if vision_ready else "needs_setup")

        store = self._get_organizer_store_sync()
        rem_count = len(store.list_reminders(include_disabled=False))
        todo_count = len(store.list_notes(kind="todo", include_done=False))

        from ..tools.win_controls import event_watchers

        watcher_count = len(event_watchers.list_all())
        desktop_status = "disabled" if policy_mode == "safe" else "ready"
        game_mode_status = "ready" if bool(getattr(cfg.ui, "game_mode_enabled", True)) else "disabled"
        agent_obj = getattr(self, "agent", None)
        emotions_obj = getattr(agent_obj, "emotions", None) if agent_obj is not None else None
        mood_str = str(getattr(emotions_obj, "mood", "playful") or "playful")

        categories = [
            {
                "id": "desktop",
                "items": [
                    {"id": "window_app_control", "status": desktop_status, "detail": f"policy={policy_mode}", "meta": {"policy": policy_mode}},
                    {"id": "files_recycle_zip", "status": desktop_status, "detail": "Recycle Bin & ZIP", "meta": {"policy": policy_mode}},
                    {"id": "audio_brightness_power", "status": desktop_status, "detail": "Core Audio / WMI", "meta": {"policy": policy_mode}},
                    {"id": "clipboard", "status": desktop_status, "detail": "Win32 CF_UNICODETEXT", "meta": {"policy": policy_mode}},
                ],
            },
            {
                "id": "productivity",
                "items": [
                    {"id": "reminders_alarms", "status": "ready", "detail": f"{rem_count} active", "meta": {"count": rem_count}},
                    {"id": "notes_todo", "status": "ready", "detail": f"{todo_count} open", "meta": {"count": todo_count}},
                    {"id": "doc_readers", "status": "ready", "detail": ".pdf / .docx / .xlsx", "meta": {}},
                    {"id": "event_watchers", "status": "ready", "detail": f"{watcher_count} active", "meta": {"count": watcher_count}},
                ],
            },
            {
                "id": "communication",
                "items": [
                    {"id": "tts_voice", "status": tts_status, "detail": tts_engine, "meta": {"engine": tts_engine}},
                    {"id": "wake_word", "status": wake_status, "detail": "Vosk offline", "meta": {"vosk_ready": vosk_ready}},
                    {"id": "speech_island", "status": "ready", "detail": "Quick Ask & HUD", "meta": {}},
                ],
            },
            {
                "id": "intelligence",
                "items": [
                    {"id": "llm_core", "status": "ready" if llm_ready else "needs_setup", "detail": f"{llm_prov} / {cfg.llm.model}", "meta": {"provider": llm_prov, "model": str(cfg.llm.model or "")}},
                    {"id": "vision_screen", "status": vision_status, "detail": vision_prov, "meta": {"provider": vision_prov}},
                    {"id": "memory_emotions", "status": "ready", "detail": f"mood={mood_str}", "meta": {"mood": mood_str}},
                    {"id": "web_search", "status": "ready", "detail": "DuckDuckGo & isolated browser", "meta": {}},
                ],
            },
            {
                "id": "entertainment",
                "items": [
                    {"id": "smtc_media", "status": "ready", "detail": "SMTC & Music Vibe", "meta": {}},
                    {"id": "avatar_2d", "status": "ready", "detail": "Rust Win32 60 FPS", "meta": {}},
                    {"id": "game_mode", "status": game_mode_status, "detail": "Auto Power Saver", "meta": {}},
                ],
            },
        ]
        return {"categories": categories, "policy_mode": policy_mode}

    async def _handle_v06_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
        if method == "onboarding.probe":
            ollama_res, lm_res = await asyncio.gather(_probe_ollama(), _probe_lmstudio())
            llm_prov = str(getattr(self.config.llm, "provider", "deepseek") or "deepseek").strip().lower()
            llm_base = str(getattr(self.config.llm, "base_url", "") or "").strip()
            has_key = is_local_llm_endpoint(llm_prov, llm_base) or bool(getattr(self.config.llm, "api_key", ""))
            send_fn(
                make_response(
                    request_id,
                    {
                        "ollama": ollama_res,
                        "lmstudio": lm_res,
                        "has_api_key": has_key,
                        "current_provider": llm_prov,
                        "current_model": str(getattr(self.config.llm, "model", "") or ""),
                        "providers": list(PROVIDER_DEFAULTS.keys()),
                    },
                )
            )
            return True

        if method == "onboarding.verify":
            prov = str(params.get("provider") or "deepseek").strip().lower()
            defaults = PROVIDER_DEFAULTS.get(prov) or {}
            default_base = str(defaults.get("base_url") or "")
            default_model = str(defaults.get("default_model") or "")
            base_url = str(params.get("base_url") or default_base).strip()
            model = str(params.get("model") or default_model).strip()
            api_key = str(params.get("api_key") or "").strip()
            if not api_key and _can_use_stored_api_key(
                provider=prov,
                target_base_url=base_url,
                configured_provider=str(getattr(self.config.llm, "provider", "") or ""),
                configured_base_url=str(getattr(self.config.llm, "base_url", "") or ""),
            ):
                api_key = str(getattr(self.config.llm, "api_key", "") or "")
            res = await _verify_provider_connection(
                provider=prov,
                base_url=base_url,
                model=model,
                api_key=api_key,
            )
            send_fn(make_response(request_id, res))
            return True

        if method == "capabilities.snapshot":
            snap = await asyncio.to_thread(self._build_capabilities_snapshot_sync)
            send_fn(make_response(request_id, snap))
            return True

        if method == "organizer.snapshot":
            include_done = bool(params.get("include_done", False))

            def _load_org() -> dict[str, Any]:
                store = self._get_organizer_store_sync()
                from ..tools.win_controls import event_watchers

                rems = [asdict(r) for r in store.list_reminders(include_disabled=False)]
                notes = [asdict(n) for n in store.list_notes(include_done=include_done, limit=50)]
                watchers = [
                    {"id": w.id, "kind": w.kind, "target": w.target, "label": w.label}
                    for w in event_watchers.list_all()
                ]
                return {"reminders": rems, "notes": notes, "watchers": watchers}

            snap = await asyncio.to_thread(_load_org)
            send_fn(make_response(request_id, snap))
            return True

        if method == "organizer.mutate":
            action = str(params.get("action") or "").strip().lower()

            def _do_mutate() -> tuple[bool, dict[str, Any] | str]:
                store = self._get_organizer_store_sync()
                if action == "add_reminder":
                    title = str(params.get("title") or "").strip()
                    when = str(params.get("when") or "").strip()
                    rec = normalize_recurrence(str(params.get("recurrence") or "none"))
                    due_ts = parse_reminder_due_time(when)
                    if not title or due_ts is None:
                        return False, "Invalid reminder title or time expression"
                    now_ts = time.time()
                    if due_ts <= now_ts:
                        return False, "Reminder time must be in the future"
                    item = store.add_reminder(title, due_ts, recurrence=rec)
                    return True, {"reminder": asdict(item)}

                if action == "cancel_reminder":
                    rid = str(params.get("id") or "").strip()
                    if not rid:
                        return False, "Reminder id is required"
                    cnt = store.cancel_reminder_by_id(rid)
                    return True, {"cancelled": cnt}

                if action == "add_note":
                    title = str(params.get("title") or "").strip()
                    body = str(params.get("body") or "").strip()
                    kind = str(params.get("kind") or "todo").strip().lower()
                    if kind not in ("todo", "note"):
                        kind = "todo"
                    if not title:
                        return False, "Note title cannot be empty"
                    item = store.add_note(title, body=body, kind=kind)
                    return True, {"note": asdict(item)}

                if action == "toggle_todo":
                    nid = str(params.get("id") or "").strip()
                    if not nid:
                        return False, "Note id is required"
                    raw_done = params.get("done")
                    explicit_done = raw_done if isinstance(raw_done, bool) else None
                    new_state = store.toggle_todo_by_id(nid, done=explicit_done)
                    return True, {"updated": new_state is not None, "done": new_state}

                if action == "delete_note":
                    nid = str(params.get("id") or "").strip()
                    if not nid:
                        return False, "Note id is required"
                    ok = store.delete_note(nid)
                    return True, {"deleted": ok}

                if action == "cancel_watcher":
                    from ..tools.win_controls import event_watchers

                    wid = str(params.get("id") or "").strip()
                    if not wid:
                        return False, "Watcher id is required"
                    cnt = event_watchers.cancel_by_id(wid)
                    return True, {"cancelled": cnt}

                return False, f"Unsupported organizer action: {action}"

            ok, payload = await asyncio.to_thread(_do_mutate)
            if not ok:
                send_fn(make_error(request_id, "invalid_params", str(payload)))
                return True
            send_fn(make_response(request_id, payload if isinstance(payload, dict) else {}))
            return True

        return False
