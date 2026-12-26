"""Phase 0 guard: verify v0.2.0 user profiles remain 100% compatible, isolated, and rollback-safe."""

from __future__ import annotations

import json
import yaml
from pydantic import BaseModel, ConfigDict, Field

from capri.core import config as cfg_mod
from capri.core.sessions import SessionManager

_ENV_VARS_TO_ISOLATE = (
    "LLM_PROVIDER",
    "LLM_MODEL",
    "GROQ_MODEL",
    "DEEPSEEK_API_KEY",
    "GROQ_API_KEY",
    "GEMINI_API_KEY",
    "FISH_AUDIO_API_KEY",
    "ELEVENLABS_API_KEY",
)


def _full_v020_config_dict() -> dict:
    return {
        "llm": {"provider": "deepseek", "model": "deepseek-chat", "temperature": 0.65},
        "voice": {
            "tts_enabled": True,
            "tts_engine": "fish",
            "stt_mode": "local",
            "stt_language": "ru",
            "wake_word_enabled": True,
        },
        "vision": {"enabled": True, "provider": "gemini", "max_dimension": 1280},
        "companion": {"name": "Капри", "user_name": "Developer", "mode": "playful", "proactive_enabled": True},
        "ui": {
            "language": "ru",
            "avatar_enabled": True,
            "avatar_backend": "rust",
            "avatar_layer": "normal",
            "reduced_motion": False,
        },
        "safety": {"tool_policy": "ask", "allow_shell_read_only": True},
        "mcp": {
            "enabled": True,
            "servers": [
                {
                    "name": "filesystem-ro",
                    "command": "npx",
                    "args": ["-y", "@modelcontextprotocol/server-filesystem"],
                    "enabled": True,
                    "timeout": 15.0,
                }
            ],
        },
    }


def _seed_isolated_profile(tmp_path, monkeypatch, folder_name: str):
    cfg_dir = tmp_path / folder_name
    cfg_dir.mkdir(parents=True, exist_ok=True)
    for var in _ENV_VARS_TO_ISOLATE:
        monkeypatch.delenv(var, raising=False)
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(cfg_dir))
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_dir / "config.yaml")
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", cfg_dir / ".env")

    (cfg_dir / ".env").write_text(
        "DEEPSEEK_API_KEY=sk-test-v020-dummy-secret\n"
        "FISH_AUDIO_API_KEY=fish-test-v020-secret\n"
        "GEMINI_API_KEY=gemini-test-v020-secret\n",
        encoding="utf-8",
    )
    (cfg_dir / "config.yaml").write_text(
        yaml.safe_dump(_full_v020_config_dict(), allow_unicode=True),
        encoding="utf-8",
    )
    sidecar_data = {
        "theme": "crimson-graphite-mica",
        "job_object_supervision": True,
        "window_bounds": [120, 80, 1180, 760],
    }
    sidecar_path = cfg_dir / "desktop_v03.json"
    sidecar_path.write_text(json.dumps(sidecar_data, ensure_ascii=False, indent=2), encoding="utf-8")

    (cfg_dir / "memory.json").write_text('{"facts": ["User prefers concise Russian replies"]}', encoding="utf-8")
    (cfg_dir / "emotion.json").write_text('{"mood": "warm"}', encoding="utf-8")
    vosk_dir = cfg_dir / "models" / "vosk-model-small-ru-0.22"
    vosk_dir.mkdir(parents=True, exist_ok=True)
    (vosk_dir / "README").write_text("mock vosk model marker", encoding="utf-8")

    sm = SessionManager(db_path=cfg_dir / "sessions.db")
    sess = sm.create_session(title="v0.2.0 migration check")
    sm.add_turn(sess.id, "Привет, Капри!", "Привет, D! Все системы в норме.")
    assert sm.verify_integrity() is True
    return cfg_dir, sidecar_path, sidecar_data, vosk_dir, sess


def test_v020_profile_preserves_config_secrets_sessions_and_sidecar(tmp_path, monkeypatch):
    cfg_dir, sidecar_path, sidecar_data, vosk_dir, sess = _seed_isolated_profile(
        tmp_path, monkeypatch, "CapriProfile"
    )

    loaded = cfg_mod.load_config(cfg_dir / "config.yaml")
    assert loaded.llm.provider == "deepseek"
    assert loaded.llm.api_key == "sk-test-v020-dummy-secret"
    assert loaded.voice.fish_audio_api_key == "fish-test-v020-secret"
    assert loaded.vision.gemini_api_key == "gemini-test-v020-secret"
    assert loaded.companion.mode == "playful"
    assert loaded.ui.avatar_backend == "rust"
    assert loaded.safety.tool_policy == "ask"
    assert loaded.mcp.enabled is True and loaded.mcp.servers[0].name == "filesystem-ro"

    # Re-save config.yaml:
    # 1) All 7 sections preserved intact
    # 2) All 3 API secrets stripped from config.yaml and kept exclusively in .env
    # 3) No v0.3 WPF/host keys leak into config.yaml (they live strictly in desktop_v03.json)
    assert cfg_mod.save_config(loaded, cfg_dir / "config.yaml") is True
    raw_yaml = (cfg_dir / "config.yaml").read_text(encoding="utf-8")
    for secret in ("sk-test-v020-dummy-secret", "fish-test-v020-secret", "gemini-test-v020-secret"):
        assert secret not in raw_yaml
    saved_yaml = yaml.safe_load(raw_yaml)
    assert set(saved_yaml.keys()) == {"llm", "voice", "vision", "companion", "ui", "safety", "mcp"}
    assert "future_v03_host" not in saved_yaml
    assert "future_v03_wpf_theme" not in saved_yaml["ui"]
    assert json.loads(sidecar_path.read_text(encoding="utf-8")) == sidecar_data

    reloaded = cfg_mod.load_config(cfg_dir / "config.yaml")
    assert reloaded.llm.provider == "deepseek"
    assert reloaded.llm.api_key == "sk-test-v020-dummy-secret"
    assert reloaded.mcp.servers[0].name == "filesystem-ro"

    sm2 = SessionManager(db_path=cfg_dir / "sessions.db")
    turns = sm2.get_turns(sess.id)
    assert len(turns) == 1
    assert turns[0].user_text == "Привет, Капри!"
    assert turns[0].assistant_text == "Привет, D! Все системы в норме."
    assert (cfg_dir / "memory.json").is_file()
    assert (cfg_dir / "emotion.json").is_file()
    assert (vosk_dir / "README").is_file()


def test_v03_to_shipped_v020_rollback_preserves_sidecar_and_profile(tmp_path, monkeypatch):
    """
    Simulate rolling back to the already-shipped v0.2.0-beta binary (which ignores unknown keys
    across all 7 config.yaml sections): because v0.3 host settings live in `desktop_v03.json`
    sidecar instead of `config.yaml`, saving settings in shipped v0.2.0-beta preserves all
    7 config.yaml sections, desktop_v03.json, secrets, SQLite sessions, memory, and Vosk models.
    """
    cfg_dir, sidecar_path, sidecar_data, vosk_dir, sess = _seed_isolated_profile(
        tmp_path, monkeypatch, "CapriRollback"
    )

    class _ShippedV020AppConfig(BaseModel):
        model_config = ConfigDict(extra="ignore")
        llm: dict = Field(default_factory=dict)
        voice: dict = Field(default_factory=dict)
        vision: dict = Field(default_factory=dict)
        companion: dict = Field(default_factory=dict)
        ui: dict = Field(default_factory=dict)
        safety: dict = Field(default_factory=dict)
        mcp: dict = Field(default_factory=dict)

    loaded_v020 = _ShippedV020AppConfig(
        **yaml.safe_load((cfg_dir / "config.yaml").read_text(encoding="utf-8"))
    )
    loaded_v020.ui["language"] = "en"
    loaded_v020.voice["tts_engine"] = "edge"
    (cfg_dir / "config.yaml").write_text(
        yaml.safe_dump(cfg_mod.scrub_config_secrets(loaded_v020.model_dump()), allow_unicode=True),
        encoding="utf-8",
    )

    # Sidecar desktop_v03.json + all 7 shared config sections + secrets + SQLite + models survive 100%
    assert json.loads(sidecar_path.read_text(encoding="utf-8")) == sidecar_data
    re_upgraded = cfg_mod.load_config(cfg_dir / "config.yaml")
    assert re_upgraded.ui.language == "en"
    assert re_upgraded.ui.avatar_backend == "rust"
    assert re_upgraded.voice.tts_engine == "edge"
    assert re_upgraded.voice.stt_mode == "local"
    assert re_upgraded.vision.provider == "gemini"
    assert re_upgraded.companion.mode == "playful"
    assert re_upgraded.safety.tool_policy == "ask"
    assert re_upgraded.mcp.enabled is True and re_upgraded.mcp.servers[0].name == "filesystem-ro"
    assert re_upgraded.llm.provider == "deepseek"
    assert re_upgraded.llm.api_key == "sk-test-v020-dummy-secret"
    assert re_upgraded.voice.fish_audio_api_key == "fish-test-v020-secret"
    assert re_upgraded.vision.gemini_api_key == "gemini-test-v020-secret"

    sm2 = SessionManager(db_path=cfg_dir / "sessions.db")
    assert sm2.get_turns(sess.id)[0].user_text == "Привет, Капри!"
    assert (cfg_dir / "memory.json").is_file()
    assert (cfg_dir / "emotion.json").is_file()
    assert (vosk_dir / "README").is_file()


def test_yaml_provider_and_model_take_precedence_over_legacy_env_vars(tmp_path, monkeypatch):
    """Switching provider/model in config.yaml must stick even if legacy LLM_PROVIDER/LLM_MODEL exist in .env."""
    cfg_dir = tmp_path / "CapriLegacyEnv"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_dir / "config.yaml")
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", cfg_dir / ".env")
    monkeypatch.setenv("LLM_PROVIDER", "deepseek")
    monkeypatch.setenv("LLM_MODEL", "deepseek-flash")
    monkeypatch.setenv("DEEPSEEK_API_KEY", "sk-ds-test-key")
    monkeypatch.setenv("GROQ_API_KEY", "gsk-groq-test-key")

    cfg = cfg_mod.AppConfig()
    cfg.llm.provider = "groq"
    cfg.llm.base_url = "https://api.groq.com/openai/v1"
    cfg.llm.model = "qwen/qwen3.8-27b"
    assert cfg_mod.save_config(cfg, cfg_dir / "config.yaml")

    loaded = cfg_mod.load_config(cfg_dir / "config.yaml")
    assert loaded.llm.provider == "groq"
    assert loaded.llm.model == "qwen/qwen3.8-27b"
    assert loaded.llm.base_url == "https://api.groq.com/openai/v1"
    assert loaded.llm.api_key == "gsk-groq-test-key"
