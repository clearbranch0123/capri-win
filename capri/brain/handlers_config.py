"""Configuration, secrets, diagnostics, and headless command RPC handlers (Zero-Qt)."""

from __future__ import annotations

import asyncio
import copy
import logging
import os
import uuid
from dataclasses import asdict
from typing import Any, Callable, Optional

from .. import __version__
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
from ..core.policy import VALID_POLICY_MODES
from .protocol import make_error, make_response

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


def _redact_mcp_env_for_ipc(cfg_dump: dict[str, Any]) -> dict[str, Any]:
    """Mask non-placeholder literal values in `mcp.servers[*].env` before sending config over IPC."""
    out = copy.deepcopy(cfg_dump)
    mcp = out.get("mcp")
    if isinstance(mcp, dict) and isinstance(mcp.get("servers"), list):
        for srv in mcp["servers"]:
            if isinstance(srv, dict) and isinstance(srv.get("env"), dict):
                redacted_env: dict[str, str] = {}
                for k, v in srv["env"].items():
                    sv = str(v or "")
                    redacted_env[str(k)] = sv if (sv.startswith("${") and sv.endswith("}")) else "***"
                srv["env"] = redacted_env
    return out


class ConfigHandlersMixin:
    def _build_secrets_hints(self) -> dict[str, str]:
        """Return safe masked tail hints (`••••xxxx`) for configured API keys — never full secrets."""
        hints: dict[str, str] = {}
        for k in sorted(_ALLOWED_SECRET_KEYS):
            if k.endswith("_VOICE_ID"):
                continue
            val = (os.environ.get(k, "") or "").strip()
            if not val:
                hints[k] = ""
            elif len(val) >= 10:
                hints[k] = f"••••{val[-4:]}"
            else:
                hints[k] = "••••"
        return hints

    def _build_secrets_configured(self) -> dict[str, Any]:
        provider_env_map = {
            "deepseek": "DEEPSEEK_API_KEY",
            "groq": "GROQ_API_KEY",
            "sambanova": "SAMBANOVA_API_KEY",
            "gemini": "GEMINI_API_KEY",
            "openrouter": "OPENROUTER_API_KEY",
            "openai": "OPENAI_API_KEY",
            "ollama": "OLLAMA_API_KEY",
            "lmstudio": "LMSTUDIO_API_KEY",
            "local": "OLLAMA_API_KEY",
            "custom": "CAPRI_API_KEY",
        }
        llm_providers = {
            prov: bool((os.environ.get(env_k, "") or "").strip())
            for prov, env_k in provider_env_map.items()
        }
        return {
            "llm": bool((getattr(self.config.llm, "api_key", "") or "").strip()),
            "llm_providers": llm_providers,
            "groq": bool((getattr(self.config.voice, "groq_api_key", "") or os.environ.get("GROQ_API_KEY", "")).strip()),
            "fish": bool((getattr(self.config.voice, "fish_audio_api_key", "") or os.environ.get("FISH_AUDIO_API_KEY", "")).strip()),
            "elevenlabs": bool((getattr(self.config.voice, "elevenlabs_api_key", "") or os.environ.get("ELEVENLABS_API_KEY", "")).strip()),
            "gemini": bool(
                (
                    getattr(self.config.vision, "gemini_api_key", "")
                    or getattr(self.config.voice, "gemini_api_key", "")
                    or os.environ.get("GEMINI_API_KEY", "")
                ).strip()
            ),
        }

    async def _handle_config_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
        if method == "config.get":
            from ..voice import piper_tts as piper_mod
            from ..voice import wake as wake_mod

            model_dir = self._cfg_dir / "models" / wake_mod.VOSK_MODEL_NAME
            piper_st = piper_mod.get_piper_status(self._cfg_dir / "models")
            mcp_mgr = getattr(self.agent, "mcp_manager", None)
            mcp_status: dict[str, str] = {}
            if mcp_mgr is not None:
                for sname in getattr(mcp_mgr, "clients", {}):
                    mcp_status[sname] = "connected"
                for sname, serr in getattr(mcp_mgr, "errors", {}).items():
                    mcp_status[sname] = f"error: {serr}"
            send_fn(
                make_response(
                    request_id,
                    {
                        "config": _redact_mcp_env_for_ipc(scrub_config_secrets(self.config.model_dump())),
                        "providers": list(PROVIDER_DEFAULTS.keys()),
                        "vosk_model_ready": bool(wake_mod.is_vosk_model_ready(model_dir)),
                        **piper_st,
                        "mcp_status": mcp_status,
                        "continuous_voice_active": bool(
                            self._wake_listener is not None and getattr(self._wake_listener, "running", False)
                        ),
                        "secrets_configured": self._build_secrets_configured(),
                        "secrets_hints": self._build_secrets_hints(),
                    },
                )
            )
            return True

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
                return True

            prev_provider = (self.config.llm.provider or "").strip().lower()
            cur_dump = scrub_config_secrets(self.config.model_dump())
            # Preserve existing MCP server `env` and `timeout` when UI edits servers without those fields
            patch_copy = copy.deepcopy(patch)
            if isinstance(patch_copy.get("mcp"), dict) and isinstance(patch_copy["mcp"].get("servers"), list):
                existing_by_name = {
                    (getattr(s, "name", "") or "").strip().lower(): s.model_dump()
                    for s in (getattr(self.config.mcp, "servers", None) or [])
                }
                for srv in patch_copy["mcp"]["servers"]:
                    if not isinstance(srv, dict):
                        continue
                    key = str(srv.get("name") or "").strip().lower()
                    prev_srv = existing_by_name.get(key)
                    if prev_srv:
                        if "env" not in srv and "env" in prev_srv:
                            srv["env"] = copy.deepcopy(prev_srv["env"])
                        if "timeout" not in srv and "timeout" in prev_srv:
                            srv["timeout"] = prev_srv["timeout"]
            merged = scrub_config_secrets(_deep_merge_dict(cur_dump, patch_copy))
            try:
                new_cfg = AppConfig(**merged)
            except Exception as exc:
                send_fn(make_error(request_id, "invalid_config", f"Config validation error: {exc}"))
                return True

            # Normalize provider defaults when switching providers or leaving url/model blank
            new_provider = (new_cfg.llm.provider or "").strip().lower()
            new_cfg.llm.provider = new_provider
            known_default_urls = {p["base_url"] for p in PROVIDER_DEFAULTS.values()}
            if new_provider in PROVIDER_DEFAULTS:
                if not (new_cfg.llm.base_url or "").strip() or (
                    new_provider != prev_provider and (new_cfg.llm.base_url or "").strip() in known_default_urls
                ):
                    new_cfg.llm.base_url = PROVIDER_DEFAULTS[new_provider]["base_url"]
                if not (new_cfg.llm.model or "").strip():
                    new_cfg.llm.model = PROVIDER_DEFAULTS[new_provider]["default_model"]

            cfg_path = self._config_file_path()
            if not save_config(new_cfg, cfg_path):
                send_fn(make_error(request_id, "save_failed", "Failed to persist config.yaml"))
                return True

            # Clean legacy non-secret LLM_PROVIDER / LLM_MODEL overrides from .env when llm is updated
            if "llm" in patch and isinstance(patch.get("llm"), dict):
                env_path = self._env_file_path()
                if "provider" in patch["llm"]:
                    delete_env_value("LLM_PROVIDER", env_path)
                if "model" in patch["llm"]:
                    delete_env_value("LLM_MODEL", env_path)
                    delete_env_value("GROQ_MODEL", env_path)

            # Reload from disk + .env so the new provider gets its own API key (not the old provider's key)
            reloaded = load_config(cfg_path)
            if not reloaded.llm.api_key and new_provider == prev_provider and self.config.llm.api_key:
                reloaded.llm.api_key = self.config.llm.api_key
            if not reloaded.vision.gemini_api_key and self.config.vision.gemini_api_key:
                reloaded.vision.gemini_api_key = self.config.vision.gemini_api_key
            if not reloaded.voice.gemini_api_key and self.config.voice.gemini_api_key:
                reloaded.voice.gemini_api_key = self.config.voice.gemini_api_key
            if not reloaded.voice.fish_audio_api_key and self.config.voice.fish_audio_api_key:
                reloaded.voice.fish_audio_api_key = self.config.voice.fish_audio_api_key
            if not reloaded.voice.elevenlabs_api_key and self.config.voice.elevenlabs_api_key:
                reloaded.voice.elevenlabs_api_key = self.config.voice.elevenlabs_api_key

            self.config = reloaded
            self.agent.reload_config(reloaded)
            mcp_status_after: dict[str, str] = {}
            if "mcp" in patch:
                mcp_mgr = getattr(self.agent, "mcp_manager", None)
                if mcp_mgr is not None:
                    try:
                        await asyncio.wait_for(mcp_mgr.connect_from_config(reloaded.mcp), timeout=10.0)
                        for sname in getattr(mcp_mgr, "clients", {}):
                            mcp_status_after[sname] = "connected"
                        for sname, serr in getattr(mcp_mgr, "errors", {}).items():
                            mcp_status_after[sname] = f"error: {serr}"
                    except asyncio.TimeoutError:
                        logger.warning("MCP reload timed out after 10s (continuing in background)")
                    except Exception as exc:
                        logger.warning("MCP reload failed: %s", exc)
            if not getattr(reloaded.voice, "wake_word_enabled", True) and (
                self._wake_listener is not None or self._wake_starting
            ):
                await self._stop_wake_listener(broadcast_idle=True)
            send_fn(make_response(request_id, {"config": _redact_mcp_env_for_ipc(scrub_config_secrets(self.config.model_dump())), "mcp_status": mcp_status_after}))
            return True

        if method == "secrets.set":
            key = params["key"].strip()
            value = params["value"].strip()
            if key not in _ALLOWED_SECRET_KEYS:
                send_fn(make_error(request_id, "invalid_secret_key", f"Unsupported secret key: {key}"))
                return True
            if any(c in value for c in ("\r", "\n", "\x00")):
                send_fn(make_error(request_id, "invalid_secret_value", "Secret value must not contain newline or NUL characters"))
                return True

            env_path = self._env_file_path()
            ok = update_env_value(key, value, env_path) if value else delete_env_value(key, env_path)
            if not ok:
                send_fn(make_error(request_id, "secret_write_failed", f"Failed to update {key} in .env"))
                return True

            reloaded = load_config(self._config_file_path())
            self.config = reloaded
            self.agent.reload_config(reloaded)
            send_fn(
                make_response(
                    request_id,
                    {
                        "key": key,
                        "configured": bool(value),
                        "secrets_configured": self._build_secrets_configured(),
                        "secrets_hints": self._build_secrets_hints(),
                    },
                )
            )
            return True

        if method == "command.run":
            out = self._run_headless_command(params["command"], params.get("session_id"))
            send_fn(make_response(request_id, {"command": params["command"], "output": out}))
            return True

        if method == "companion.event":
            emitted = self.living.handle_companion_event(params)
            send_fn(make_response(request_id, {"accepted": True, "proactive_emitted": emitted is not None}))
            return True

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
            return True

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
            return True
        return False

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
