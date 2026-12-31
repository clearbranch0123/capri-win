import logging
import os
import urllib.parse
from pathlib import Path
from typing import Optional
import yaml
from pydantic import BaseModel, ConfigDict, Field
from dotenv import load_dotenv

logger = logging.getLogger(__name__)

ROOT_DIR = Path(__file__).resolve().parent.parent.parent


def get_user_config_dir() -> Path:
    """Resolve Capri user config directory (`%APPDATA%\\Capri` on Windows)."""
    override = (os.environ.get("CAPRI_CONFIG_DIR") or "").strip()
    if override:
        return Path(override).expanduser()
    appdata = (os.environ.get("APPDATA") or "").strip()
    if appdata:
        return Path(appdata) / "Capri"
    return Path.home() / "AppData" / "Roaming" / "Capri"


USER_CONFIG_DIR = get_user_config_dir()
USER_CONFIG_FILE = USER_CONFIG_DIR / "config.yaml"
USER_ENV_FILE = USER_CONFIG_DIR / ".env"

if USER_ENV_FILE.exists():
    load_dotenv(USER_ENV_FILE, override=False)
load_dotenv(ROOT_DIR / ".env", override=False)


PROVIDER_DEFAULTS = {
    "deepseek": {
        "base_url": "https://api.deepseek.com",
        "default_model": "deepseek-flash",
        "env_key": "DEEPSEEK_API_KEY",
    },
    "groq": {
        "base_url": "https://api.groq.com/openai/v1",
        "default_model": "openai/gpt-oss-120b",
        "env_key": "GROQ_API_KEY",
    },
    "sambanova": {
        "base_url": "https://api.sambanova.ai/v1",
        "default_model": "Meta-Llama-3.3-70B-Instruct",
        "env_key": "SAMBANOVA_API_KEY",
    },
    "gemini": {
        "base_url": "https://generativelanguage.googleapis.com/v1beta/openai/",
        "default_model": "gemini-2.5-flash",
        "env_key": "GEMINI_API_KEY",
    },
    "openrouter": {
        "base_url": "https://openrouter.ai/api/v1",
        "default_model": "deepseek/deepseek-chat",
        "env_key": "OPENROUTER_API_KEY",
    },
    "openai": {
        "base_url": "https://api.openai.com/v1",
        "default_model": "gpt-4o-mini",
        "env_key": "OPENAI_API_KEY",
    },
    "ollama": {
        "base_url": "http://localhost:11434/v1",
        "default_model": "llama3.2",
        "env_key": "OLLAMA_API_KEY",
    },
    "lmstudio": {
        "base_url": "http://localhost:1234/v1",
        "default_model": "local-model",
        "env_key": "LMSTUDIO_API_KEY",
    },
}


def is_local_llm_endpoint(provider: Optional[str], base_url: Optional[str] = None) -> bool:
    """Return True when the LLM provider or Base URL targets a local OpenAI-compatible server (no API key required)."""
    prov = (provider or "").strip().lower()
    if prov in ("ollama", "lmstudio", "local"):
        return True
    raw_url = (base_url or "").strip()
    if not raw_url:
        return False
    try:
        host = (urllib.parse.urlsplit(raw_url).hostname or "").lower()
    except ValueError:
        return False
    return host in ("localhost", "127.0.0.1", "::1")


def _is_cloud_only_model_id(model: str) -> bool:
    """Return True if `model` is a known cloud-provider API identifier unsuitable as a local Ollama/LM Studio default."""
    m = (model or "").strip()
    if not m or ":" in m:
        # Colon-tagged names like `deepseek-r1:8b` or `qwen2.5:14b` are valid local Ollama tags
        return False
    cloud_prefixes = (
        "openai/",
        "deepseek-",
        "deepseek/",
        "gemini-",
        "gpt-4",
        "gpt-3.5",
        "Meta-Llama-",
        "anthropic/",
        "MiniMax-",
    )
    return m.startswith(cloud_prefixes) or m in {"qwen/qwen3.8-27b", "gemma-4-31B-it"}


def _is_model_incompatible_with_provider(provider: str, model: str) -> bool:
    """Return True when `model` clearly belongs to a different LLM provider and should fall back."""
    m = (model or "").strip()
    if not m:
        return True
    p = (provider or "").strip().lower()
    if p == "ollama":
        return _is_cloud_only_model_id(m) or m == "local-model"
    if p == "lmstudio":
        return _is_cloud_only_model_id(m)
    if p == "deepseek":
        return (
            m.startswith(("openai/", "gemini", "Meta-", "gpt-", "anthropic/", "qwen/"))
            or m in ("llama3.2", "local-model")
            or ":" in m
        )
    if p == "sambanova":
        return (
            m.startswith(("openai/", "deepseek", "gemini", "gpt-4", "gpt-3.5", "anthropic/", "qwen/"))
            or m in ("llama3.2", "local-model")
            or ":" in m
        )
    if p == "groq":
        return (
            m.startswith(("gemini", "deepseek-chat", "deepseek-reasoner", "deepseek-flash", "deepseek-v4", "Meta-", "gpt-4", "gpt-3.5", "anthropic/"))
            or m in ("llama3.2", "local-model")
            or ":" in m
        )
    if p == "gemini":
        clean_gem = m.removeprefix("models/").lower()
        return not clean_gem.startswith(("gemini", "gemma"))
    if p == "openai":
        return (
            m.startswith(("openai/", "deepseek", "gemini", "Meta-", "anthropic/", "qwen/"))
            or m in ("llama3.2", "local-model")
            or ":" in m
        )
    if p == "openrouter":
        return m in ("llama3.2", "local-model") or ("/" not in m and ":" in m)
    return False


def provider_env_key_name(provider: Optional[str]) -> str:
    """Return the canonical `.env` variable name for a provider's API key."""
    prov = (provider or "groq").strip().lower()
    return PROVIDER_DEFAULTS.get(prov, {}).get("env_key", f"{prov.upper()}_API_KEY")


class _ForwardCompatModel(BaseModel):
    """Preserve unknown forward/future config fields on round-trip load/save."""

    model_config = ConfigDict(extra="allow")


class LLMConfig(_ForwardCompatModel):
    provider: str = "groq"
    base_url: Optional[str] = "https://api.groq.com/openai/v1"
    model: str = "openai/gpt-oss-120b"
    api_key: str = ""
    temperature: float = 0.75
    frequency_penalty: float = 0.6
    presence_penalty: float = 0.5
    max_tokens: int = 2048


class VoiceConfig(_ForwardCompatModel):
    tts_enabled: bool = True
    tts_engine: str = "fish"  # "fish", "elevenlabs", "gemini", "silero", "edge"
    xtts_speaker_wav: str = "assets/capri_voice_clean.wav"
    fish_audio_api_key: str = ""
    fish_audio_voice_id: str = ""
    elevenlabs_api_key: str = ""
    elevenlabs_voice_id: str = ""
    gemini_api_key: str = ""
    gemini_voice: str = "Puck"
    tts_voice: str = "ru-RU-SvetlanaNeural"
    tts_rate: str = "+5%"
    tts_pitch: str = "+0Hz"
    stt_mode: str = "groq"  # "groq" (сверхбыстрый Whisper Turbo) или "local" (offline)
    stt_model_size: str = "base"
    stt_device: str = "cpu"
    stt_compute_type: str = "int8"
    stt_language: str = "ru"
    ptt_enabled: bool = True
    ptt_key: str = "KEY_RIGHTALT"
    wake_word_enabled: bool = True
    wake_words: list[str] = ["капри", "эй капри", "привет капри"]
    hands_free_barge_in: bool = True
    barge_in_rms_threshold: float = 0.032
    input_device: str = ""


class CompanionConfig(_ForwardCompatModel):
    name: str = "Капри"
    user_name: str = "User"
    style: str = "edgerunner"
    mode: str = "normal"  # "normal", "focus", "quiet", "playful"
    proactive_enabled: bool = True
    care_checkins_enabled: bool = True


class VisionConfig(_ForwardCompatModel):
    enabled: bool = True
    provider: str = "gemini"  # "gemini" or "ocr"
    gemini_api_key: str = ""
    model: str = "gemini-2.5-flash"
    max_dimension: int = 1280
    jpeg_quality: int = 80


class UIConfig(_ForwardCompatModel):
    language: str = "ru"  # "ru" or "en"
    avatar_enabled: bool = True
    avatar_backend: str = "rust"  # native Rust Win32 2D avatar
    avatar_mode: str = "2d"  # native 2D avatar
    avatar_layer: str = "topmost"  # "topmost" | "normal" | "desktop"
    avatar_size: int = 240
    avatar_skin: str = "default"
    hotkey_quick_ask: str = "Ctrl+Alt+Space"
    hotkey_cyberdeck: str = "Ctrl+Alt+C"
    hotkey_look_region: str = "Ctrl+Alt+S"
    reduced_motion: bool = False
    minimize_to_tray: bool = True
    autostart_windows: bool = False
    auto_avatar_poses: bool = True
    game_mode_enabled: bool = True
    avatar_reactions_enabled: bool = True
    avatar_physics_enabled: bool = True
    avatar_autonomous_life: bool = True
    quick_ask_width: Optional[int] = None
    quick_ask_compact_height: Optional[int] = None
    quick_ask_expanded_height: Optional[int] = None


class SafetyConfig(_ForwardCompatModel):
    tool_policy: str = "ask"  # "safe" | "ask" | "trusted"
    allow_shell_read_only: bool = True


class MCPServerConfig(_ForwardCompatModel):
    name: str
    command: str
    args: list[str] = Field(default_factory=list)
    env: dict[str, str] = Field(default_factory=dict)
    enabled: bool = True
    timeout: float = 20.0


class MCPConfig(_ForwardCompatModel):
    enabled: bool = False
    servers: list[MCPServerConfig] = Field(default_factory=list)


class AppConfig(_ForwardCompatModel):
    llm: LLMConfig = Field(default_factory=LLMConfig)
    voice: VoiceConfig = Field(default_factory=VoiceConfig)
    vision: VisionConfig = Field(default_factory=VisionConfig)
    companion: CompanionConfig = Field(default_factory=CompanionConfig)
    ui: UIConfig = Field(default_factory=UIConfig)
    safety: SafetyConfig = Field(default_factory=SafetyConfig)
    mcp: MCPConfig = Field(default_factory=MCPConfig)


def _resolve_default_config_path() -> Path:
    local_cfg = ROOT_DIR / "config.yaml"
    if local_cfg.exists():
        return local_cfg
    if USER_CONFIG_FILE.exists():
        return USER_CONFIG_FILE
    example_cfg = ROOT_DIR / "config.example.yaml"
    if example_cfg.exists():
        return example_cfg
    return USER_CONFIG_FILE


def _resolve_writable_config_path() -> Path:
    local_cfg = ROOT_DIR / "config.yaml"
    if local_cfg.exists():
        return local_cfg
    return USER_CONFIG_FILE


def _resolve_writable_env_path() -> Path:
    """
    Store user API keys locally on disk:
    - If a project-local `.env` already exists (dev checkout), keep updating it.
    - Otherwise default to `%APPDATA%\\Capri\\.env` so upgrades/reinstalls preserve keys
      and app directories never accidentally contain secrets.
    """
    local_env = ROOT_DIR / ".env"
    if local_env.exists():
        return local_env
    USER_CONFIG_DIR.mkdir(parents=True, exist_ok=True)
    return USER_ENV_FILE


def scrub_config_secrets(data: dict) -> dict:
    """Strip all secret API keys from serialized config data before writing YAML."""
    cleaned = dict(data)
    if isinstance(cleaned.get("llm"), dict):
        cleaned["llm"] = dict(cleaned["llm"])
        cleaned["llm"]["api_key"] = ""
    if isinstance(cleaned.get("vision"), dict):
        cleaned["vision"] = dict(cleaned["vision"])
        cleaned["vision"]["gemini_api_key"] = ""
    if isinstance(cleaned.get("voice"), dict):
        cleaned["voice"] = dict(cleaned["voice"])
        cleaned["voice"]["fish_audio_api_key"] = ""
        cleaned["voice"]["elevenlabs_api_key"] = ""
        cleaned["voice"]["gemini_api_key"] = ""
        if "groq_api_key" in cleaned["voice"]:
            cleaned["voice"]["groq_api_key"] = ""
    if isinstance(cleaned.get("mcp"), dict) and isinstance(cleaned["mcp"].get("servers"), list):
        mcp_copy = dict(cleaned["mcp"])
        scrubbed_servers = []
        for srv in mcp_copy["servers"]:
            if isinstance(srv, dict):
                srv_copy = dict(srv)
                if isinstance(srv_copy.get("env"), dict):
                    srv_copy["env"] = {
                        str(k): (str(v) if (str(v).startswith("${") and str(v).endswith("}")) else "")
                        for k, v in srv_copy["env"].items()
                    }
                scrubbed_servers.append(srv_copy)
            else:
                scrubbed_servers.append(srv)
        mcp_copy["servers"] = scrubbed_servers
        cleaned["mcp"] = mcp_copy
    return cleaned


def load_config(config_path: Optional[Path] = None) -> AppConfig:
    if USER_ENV_FILE.exists():
        load_dotenv(USER_ENV_FILE, override=False)
    load_dotenv(ROOT_DIR / ".env", override=False)
    if config_path is None:
        config_path = _resolve_default_config_path()

    data = {}
    if config_path.exists():
        with open(config_path, "r", encoding="utf-8") as f:
            data = yaml.safe_load(f) or {}

    config = AppConfig(**data)

    # API Keys from env
    groq_key = os.getenv("GROQ_API_KEY")
    deepseek_key = os.getenv("DEEPSEEK_API_KEY")
    sambanova_key = os.getenv("SAMBANOVA_API_KEY")
    gemini_key = os.getenv("GEMINI_API_KEY")
    openai_key = os.getenv("OPENAI_API_KEY")
    openrouter_key = os.getenv("OPENROUTER_API_KEY")
    capri_key = os.getenv("CAPRI_API_KEY")

    fish_key = os.getenv("FISH_AUDIO_API_KEY")
    fish_voice = os.getenv("FISH_AUDIO_VOICE_ID")
    eleven_key = os.getenv("ELEVENLABS_API_KEY")
    eleven_voice = os.getenv("ELEVENLABS_VOICE_ID")

    if fish_key:
        config.voice.fish_audio_api_key = fish_key.strip()
    if fish_voice:
        config.voice.fish_audio_voice_id = fish_voice.strip()
    if eleven_key:
        config.voice.elevenlabs_api_key = eleven_key.strip()
    if eleven_voice:
        config.voice.elevenlabs_voice_id = eleven_voice.strip()
    if gemini_key:
        config.voice.gemini_api_key = gemini_key.strip()
        config.vision.gemini_api_key = gemini_key.strip()

    # Smart fallback for TTS engine based on configured keys
    if config.voice.fish_audio_api_key and "tts_engine" not in data.get("voice", {}):
        config.voice.tts_engine = "fish"
    elif config.voice.elevenlabs_api_key and "tts_engine" not in data.get("voice", {}):
        config.voice.tts_engine = "elevenlabs"

    # LLM Auto-detection / Provider setup
    # config.yaml is the primary source of truth when explicitly configured;
    # LLM_PROVIDER / LLM_MODEL in .env act only as fallback defaults so UI saves always stick.
    yaml_llm = data.get("llm") if isinstance(data.get("llm"), dict) else {}
    yaml_provider = str(yaml_llm.get("provider") or "").strip().lower()
    yaml_model = str(yaml_llm.get("model") or "").strip()
    env_provider = (os.getenv("LLM_PROVIDER") or "").strip().lower()
    env_model = (os.getenv("LLM_MODEL") or os.getenv("GROQ_MODEL") or "").strip()

    provider = yaml_provider or env_provider or (config.llm.provider or "").strip().lower()
    if not provider:
        if deepseek_key:
            provider = "deepseek"
        elif sambanova_key and not groq_key and not gemini_key:
            provider = "sambanova"
        elif groq_key:
            provider = "groq"
        elif gemini_key:
            provider = "gemini"
        elif openrouter_key:
            provider = "openrouter"
        else:
            provider = "groq"
    config.llm.provider = provider

    known_default_urls = {p["base_url"] for p in PROVIDER_DEFAULTS.values()}
    if provider in PROVIDER_DEFAULTS:
        if not config.llm.base_url or config.llm.base_url in known_default_urls:
            config.llm.base_url = PROVIDER_DEFAULTS[provider]["base_url"]

    key_map = {
        "deepseek": deepseek_key,
        "sambanova": sambanova_key,
        "groq": groq_key,
        "gemini": gemini_key,
        "openrouter": openrouter_key,
        "openai": openai_key,
        "ollama": os.getenv("OLLAMA_API_KEY"),
        "lmstudio": os.getenv("LMSTUDIO_API_KEY"),
    }
    prov_key = key_map.get(provider)
    if prov_key:
        config.llm.api_key = prov_key.strip()
    elif capri_key and not config.llm.api_key and not is_local_llm_endpoint(provider, config.llm.base_url):
        config.llm.api_key = capri_key.strip()

    default_model = PROVIDER_DEFAULTS.get(provider, {}).get("default_model", "deepseek-flash")

    if yaml_model and not _is_model_incompatible_with_provider(provider, yaml_model):
        config.llm.model = yaml_model
    elif env_model and not _is_model_incompatible_with_provider(provider, env_model):
        config.llm.model = env_model
    else:
        config.llm.model = default_model

    return config


def update_env_value(key: str, value: str, env_path: Optional[Path] = None) -> bool:
    """Безопасно сохраняет или обновляет переменную окружения в файле .env и в os.environ."""
    if any(c in str(key) for c in ("\r", "\n", "\x00", "=")) or any(c in str(value) for c in ("\r", "\n", "\x00")):
        logger.error("Rejected unsafe characters (newline/NUL) in .env key/value (%s)", key)
        return False
    if env_path is None:
        env_path = _resolve_writable_env_path()
    try:
        env_path.parent.mkdir(parents=True, exist_ok=True)
        lines = []
        found = False
        if env_path.exists():
            with open(env_path, "r", encoding="utf-8") as f:
                for line in f:
                    stripped = line.strip()
                    if stripped.startswith(f"{key}=") or stripped == key:
                        lines.append(f"{key}={value}\n")
                        found = True
                    else:
                        lines.append(line)
        if not found:
            lines.append(f"{key}={value}\n")
        with open(env_path, "w", encoding="utf-8") as f:
            f.writelines(lines)
        os.environ[key] = value
        return True
    except Exception as e:
        logger.error(f"Не удалось обновить .env ({key}): {e}")
        return False


def delete_env_value(key: str, env_path: Optional[Path] = None) -> bool:
    """Безопасно удаляет переменную окружения из файла .env и из os.environ."""
    os.environ.pop(key, None)
    if env_path is None:
        env_path = _resolve_writable_env_path()
    try:
        if not env_path.exists():
            return True
        kept = []
        with open(env_path, "r", encoding="utf-8") as f:
            for line in f:
                stripped = line.strip()
                if stripped.startswith(f"{key}=") or stripped == key:
                    continue
                kept.append(line)
        with open(env_path, "w", encoding="utf-8") as f:
            f.writelines(kept)
        return True
    except Exception as e:
        logger.error(f"Не удалось удалить ключ из .env ({key}): {e}")
        return False


def save_config(config: AppConfig, config_path: Optional[Path] = None) -> bool:
    if config_path is None:
        config_path = _resolve_writable_config_path()
    try:
        # Не сохраняем сырые API-ключи в config.yaml (все секреты хранятся в .env / env)
        data = scrub_config_secrets(config.model_dump())
        config_path.parent.mkdir(parents=True, exist_ok=True)
        with open(config_path, "w", encoding="utf-8") as f:
            yaml.safe_dump(data, f, allow_unicode=True, default_flow_style=False)
        return True
    except Exception as e:
        logger.error(f"Failed to save config to {config_path}: {e}")
        return False
