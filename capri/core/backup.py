"""
Versioned Full Profile Backup & Restore (.capri-backup.zip) for Closed Beta.

Design guarantees:
- Safe SQLite online backup (`sqlite3.Connection.backup`) so WAL transactions are consistent.
- Never includes `.env` or secret API keys (config.yaml is always scrubbed via `scrub_config_secrets`).
- Manifest v1 (`manifest.json`) records schema_version, capri_version, timestamp, and SHA-256 digests.
- Restore validates manifest, blocks zip-slip path traversal, verifies SHA-256 digests, checks
  SQLite `PRAGMA integrity_check`, and saves a pre-restore safety snapshot before overwriting.
"""

from __future__ import annotations

import contextlib
import hashlib
import json
import shutil
import sqlite3
import tempfile
import time
import zipfile
from dataclasses import dataclass
from pathlib import Path
from typing import Optional

import yaml

from .. import __version__
from .config import USER_CONFIG_DIR, scrub_config_secrets

BACKUP_SCHEMA_VERSION = 1
MAX_ARCHIVE_ENTRY_BYTES = 256 * 1024 * 1024
MAX_ARCHIVE_TOTAL_BYTES = 512 * 1024 * 1024
MAX_MANIFEST_BYTES = 1 * 1024 * 1024

ALLOWED_RESTORE_ENV_KEYS: frozenset[str] = frozenset(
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


def _read_zip_entry_bounded(zf: zipfile.ZipFile, info: zipfile.ZipInfo, max_bytes: int) -> bytes:
    """Read a ZIP member incrementally enforcing an actual decompressed byte cap (zip-bomb safe)."""
    chunks: list[bytes] = []
    total = 0
    with zf.open(info, "r") as fp:
        while True:
            buf = fp.read(65536)
            if not buf:
                break
            total += len(buf)
            if total > max_bytes:
                raise ValueError(f"Файл '{info.filename}' превышает допустимый размер резервной копии.")
            chunks.append(buf)
    return b"".join(chunks)


def filter_safe_env_bytes(raw_bytes: bytes) -> tuple[bytes, dict[str, str]]:
    """Keep only allowlisted API secret keys from a restored .env file (blocks PATH/PROXY/etc. injection)."""
    text = raw_bytes.decode("utf-8", errors="replace")
    kept_lines: list[str] = []
    kept_map: dict[str, str] = {}
    for raw_line in text.splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, val = line.split("=", 1)
        k_clean = key.strip()
        if k_clean in ALLOWED_RESTORE_ENV_KEYS:
            v_clean = val.strip().strip('"').strip("'")
            kept_map[k_clean] = v_clean
            kept_lines.append(f"{k_clean}={val.strip()}")
    out_text = ("\n".join(kept_lines) + "\n") if kept_lines else ""
    return out_text.encode("utf-8"), kept_map

PROFILE_SQLITE_FILES: tuple[str, ...] = (
    "sessions.db",
    "organizer.db",
)
PROFILE_JSON_FILES: tuple[str, ...] = (
    "memory.json",
    "emotion.json",
    "context.json",
    "initiative.json",
    "desktop_v03.json",
)
PROFILE_TEXT_FILES: tuple[str, ...] = (
    "check_ins.md",
)
ALLOWED_ARCHIVE_FILES: frozenset[str] = frozenset(
    {"manifest.json", "config.yaml", ".env", "organizer.json", *PROFILE_SQLITE_FILES, *PROFILE_JSON_FILES, *PROFILE_TEXT_FILES}
)


@dataclass
class BackupResult:
    archive_path: Path
    included_files: list[str]
    schema_version: int = BACKUP_SCHEMA_VERSION
    includes_secrets: bool = False


@dataclass
class RestoreResult:
    restored_files: list[str]
    pre_restore_snapshot: Optional[Path]
    schema_version: int
    restored_secrets: bool = False


def _sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _sqlite_safe_snapshot(src_db: Path, dst_db: Path) -> None:
    """Create a consistent SQLite snapshot using the built-in online backup API."""
    with contextlib.closing(sqlite3.connect(str(src_db), timeout=5.0)) as src_con:
        with contextlib.closing(sqlite3.connect(str(dst_db), timeout=5.0)) as dst_con:
            src_con.backup(dst_con)


def _verify_sqlite_integrity(db_path: Path) -> bool:
    try:
        with contextlib.closing(sqlite3.connect(str(db_path), timeout=5.0)) as con:
            row = con.execute("PRAGMA integrity_check;").fetchone()
            return bool(row and str(row[0]).lower() == "ok")
    except Exception:
        return False


def export_profile_backup(
    output_path: Optional[Path] = None,
    profile_dir: Optional[Path] = None,
    config_file: Optional[Path] = None,
    include_secrets: bool = False,
) -> BackupResult:
    """Export a versioned Capri profile archive (.capri-backup.zip).

    By default (`include_secrets=False`), `.env` is NEVER included and `config.yaml` is scrubbed.
    Only when `include_secrets=True` is `.env` explicitly opted into the archive.
    """
    src_dir = profile_dir or USER_CONFIG_DIR
    src_dir.mkdir(parents=True, exist_ok=True)

    if output_path is None:
        backups_dir = src_dir / "backups"
        backups_dir.mkdir(parents=True, exist_ok=True)
        stamp = time.strftime("%Y%m%d_%H%M%S", time.localtime())
        output_path = backups_dir / f"capri_profile_v{__version__}_{stamp}.capri-backup.zip"

    output_path = Path(output_path)
    raw_out_str = str(output_path).strip()
    if raw_out_str.startswith("\\\\") or output_path.suffix.lower() != ".zip":
        raise ValueError("Путь резервной копии должен быть безопасным локальным файлом с расширением .zip.")
    if output_path.exists() and output_path.is_symlink():
        raise ValueError("Отказ записи резервной копии поверх символической ссылки.")
    output_path.parent.mkdir(parents=True, exist_ok=True)

    files_checksums: dict[str, str] = {}
    included: list[str] = []

    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)
        staged: dict[str, Path] = {}

        # 1. SQLite databases (sessions.db + organizer.db — online consistent backup)
        for db_name in PROFILE_SQLITE_FILES:
            db_src = src_dir / db_name
            if db_src.exists() and db_src.is_file():
                snap_db = tmp_dir / db_name
                _sqlite_safe_snapshot(db_src, snap_db)
                staged[db_name] = snap_db

        # 2. JSON state files & editable text files (memory, emotion, context, initiative, check_ins.md)
        for fname in (*PROFILE_JSON_FILES, *PROFILE_TEXT_FILES):
            fpath = src_dir / fname
            if fpath.exists() and fpath.is_file():
                staged[fname] = fpath

        # 3. Scrubbed config.yaml (NEVER raw secrets, NEVER .env)
        cfg_src = config_file if config_file is not None else (src_dir / "config.yaml")
        if cfg_src.exists() and cfg_src.is_file():
            raw_cfg = yaml.safe_load(cfg_src.read_text(encoding="utf-8")) or {}
            clean_cfg = scrub_config_secrets(raw_cfg if isinstance(raw_cfg, dict) else {})
            staged_cfg = tmp_dir / "config.yaml"
            staged_cfg.write_text(
                yaml.safe_dump(clean_cfg, allow_unicode=True, default_flow_style=False),
                encoding="utf-8",
            )
            staged["config.yaml"] = staged_cfg

        # 3b. Opt-in .env secrets (strictly disabled by default)
        included_env = False
        if include_secrets:
            env_src = src_dir / ".env"
            if env_src.exists() and env_src.is_file():
                staged[".env"] = env_src
                included_env = True

        # 4. Write zip with manifest.json & SHA-256 digests
        with zipfile.ZipFile(output_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
            for arcname, file_path in sorted(staged.items()):
                data = file_path.read_bytes()
                files_checksums[arcname] = _sha256_bytes(data)
                zf.writestr(arcname, data)
                included.append(arcname)

            manifest = {
                "schema_version": BACKUP_SCHEMA_VERSION,
                "capri_version": __version__,
                "created_at": time.time(),
                "includes_secrets": included_env,
                "files": files_checksums,
            }
            zf.writestr("manifest.json", json.dumps(manifest, ensure_ascii=False, indent=2).encode("utf-8"))

    return BackupResult(
        archive_path=output_path,
        included_files=included,
        schema_version=BACKUP_SCHEMA_VERSION,
        includes_secrets=included_env,
    )


def restore_profile_backup(
    archive_path: Path,
    profile_dir: Optional[Path] = None,
    create_pre_restore_snapshot: bool = True,
    restore_secrets: bool = False,
) -> RestoreResult:
    """
    Validate and restore a versioned Capri profile backup archive.
    Raises ValueError on corrupted, tampered, unsafe, or incompatible archives.
    """
    archive_path = Path(archive_path)
    if str(archive_path).strip().startswith("\\\\"):
        raise ValueError("Сетевые UNC-пути запрещены для восстановления резервной копии.")
    if archive_path.is_symlink():
        raise ValueError("Отказ чтения резервной копии через символическую ссылку.")
    if not archive_path.exists():
        raise ValueError(f"Архив резервной копии не найден: {archive_path}")

    target_dir = profile_dir or USER_CONFIG_DIR
    target_dir.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)

        try:
            zf = zipfile.ZipFile(archive_path, "r")
        except zipfile.BadZipFile as e:
            raise ValueError(f"Повреждённый ZIP-архив: {e}") from e

        with zf:
            infos = zf.infolist()
            if len(infos) > 32:
                raise ValueError("Архив содержит слишком много файлов.")
            info_by_name: dict[str, zipfile.ZipInfo] = {}
            # Path traversal / duplicate / zip-bomb / unexpected entry protection
            for info in infos:
                name = info.filename
                if name in info_by_name:
                    raise ValueError(f"Дублирующаяся запись в архиве: {name}")
                if name.startswith("/") or ".." in Path(name).parts or "\\" in name:
                    raise ValueError(f"Небезопасный путь в архиве: {name}")
                if name not in ALLOWED_ARCHIVE_FILES:
                    raise ValueError(f"Недопустимый файл в архиве профиля: {name}")
                if info.file_size > MAX_ARCHIVE_ENTRY_BYTES:
                    raise ValueError(f"Файл '{name}' превышает допустимый размер резервной копии.")
                info_by_name[name] = info

            if "manifest.json" not in info_by_name:
                raise ValueError("Архив не содержит manifest.json.")

            try:
                manifest_bytes = _read_zip_entry_bounded(zf, info_by_name["manifest.json"], MAX_MANIFEST_BYTES)
                manifest = json.loads(manifest_bytes.decode("utf-8"))
            except ValueError:
                raise
            except Exception as e:
                raise ValueError(f"Некорректный manifest.json: {e}") from e

            schema_v = int(manifest.get("schema_version", 0))
            if schema_v != BACKUP_SCHEMA_VERSION:
                raise ValueError(
                    f"Неподдерживаемая версия схемы резервной копии: {schema_v} (ожидалась {BACKUP_SCHEMA_VERSION})."
                )

            expected_files = manifest.get("files")
            if not isinstance(expected_files, dict):
                raise ValueError("manifest.json не содержит карту контрольных сумм 'files'.")

            # Extract & verify SHA-256 + content validity before touching target_dir
            extracted: dict[str, Path] = {}
            restored_secrets = False
            total_extracted_bytes = 0
            for fname, expected_hash in expected_files.items():
                if fname not in ALLOWED_ARCHIVE_FILES or fname == "manifest.json":
                    raise ValueError(f"Недопустимая запись в manifest.json: {fname}")
                if fname not in info_by_name:
                    raise ValueError(f"Файл '{fname}' указан в manifest.json, но отсутствует в архиве.")
                raw_bytes = _read_zip_entry_bounded(zf, info_by_name[fname], MAX_ARCHIVE_ENTRY_BYTES)
                total_extracted_bytes += len(raw_bytes)
                if total_extracted_bytes > MAX_ARCHIVE_TOTAL_BYTES:
                    raise ValueError("Суммарный размер файлов архива превышает допустимый лимит.")
                actual_hash = _sha256_bytes(raw_bytes)
                if actual_hash != expected_hash:
                    raise ValueError(f"Нарушена контрольная сумма SHA-256 для '{fname}'.")
                if fname == ".env" and not restore_secrets:
                    # Skip secrets unless user explicitly opted into restoring .env
                    continue

                staged_file = tmp_dir / fname
                if fname == "config.yaml":
                    # Always scrub on restore too — never allow secrets back into YAML
                    parsed = yaml.safe_load(raw_bytes.decode("utf-8")) or {}
                    clean = scrub_config_secrets(parsed if isinstance(parsed, dict) else {})
                    staged_file.write_text(
                        yaml.safe_dump(clean, allow_unicode=True, default_flow_style=False),
                        encoding="utf-8",
                    )
                elif fname == ".env":
                    safe_env_bytes, _ = filter_safe_env_bytes(raw_bytes)
                    staged_file.write_bytes(safe_env_bytes)
                    restored_secrets = True
                else:
                    staged_file.write_bytes(raw_bytes)

                if fname in PROFILE_SQLITE_FILES and not _verify_sqlite_integrity(staged_file):
                    raise ValueError(f"Файл {fname} в архиве не прошёл SQLite PRAGMA integrity_check.")
                if fname.endswith(".json"):
                    try:
                        json.loads(staged_file.read_text(encoding="utf-8"))
                    except Exception as e:
                        raise ValueError(f"Повреждённый JSON '{fname}' в архиве: {e}") from e
                if fname in PROFILE_TEXT_FILES:
                    try:
                        staged_file.read_text(encoding="utf-8")
                    except UnicodeDecodeError as e:
                        raise ValueError(f"Повреждённый текстовый файл '{fname}' в архиве: {e}") from e

                extracted[fname] = staged_file

        # Create safety snapshot of current profile before overwriting
        pre_snap: Optional[Path] = None
        if create_pre_restore_snapshot and any((target_dir / f).exists() for f in (*PROFILE_SQLITE_FILES, *PROFILE_JSON_FILES, *PROFILE_TEXT_FILES)):
            pre_dir = target_dir / "backups"
            pre_dir.mkdir(parents=True, exist_ok=True)
            pre_path = pre_dir / f"pre_restore_{int(time.time())}.capri-backup.zip"
            pre_snap = export_profile_backup(output_path=pre_path, profile_dir=target_dir).archive_path

        # Atomic-style replacement into target_dir (use SQLite online backup API for DBs to avoid WinError 32 on WAL locks)
        restored: list[str] = []
        for fname, staged_file in extracted.items():
            dst = target_dir / fname
            if dst.is_symlink():
                raise ValueError(f"Отказ перезаписи символической ссылки в профиле: {fname}")
            if fname in PROFILE_SQLITE_FILES:
                if dst.exists():
                    _sqlite_safe_snapshot(staged_file, dst)
                else:
                    shutil.copy2(staged_file, dst)
            else:
                shutil.copy2(staged_file, dst)
            restored.append(fname)

    return RestoreResult(
        restored_files=restored,
        pre_restore_snapshot=pre_snap,
        schema_version=schema_v,
        restored_secrets=restored_secrets,
    )
