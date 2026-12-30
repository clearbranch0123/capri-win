"""
CAPRI-WIN // Offline Neural Piper TTS Engine & Verified On-Demand Downloader.

Runs 100% locally on Windows 11 CPU with zero cloud API keys and zero installer bloat:
downloads the official `rhasspy/piper` Windows binary and ONNX voice models on demand into
`%APPDATA%\\Capri\\models\\piper\\` over strictly allowlisted HTTPS hosts.
"""

from __future__ import annotations

import hashlib
import logging
import os
import re
import shutil
import subprocess
import tempfile
import threading
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path
from typing import Any, Callable, Optional

from ..core.config import get_user_config_dir

logger = logging.getLogger(__name__)

PIPER_BINARY_URL = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip"
PIPER_BINARY_SHA256 = "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea"
PIPER_BINARY_EST_BYTES = 22_477_236

SUPPORTED_PIPER_MODELS: dict[str, dict[str, Any]] = {
    "piper-ru": {
        "lang": "ru",
        "voice_name": "ru_RU-irina-medium",
        "onnx_url": "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/ru/ru_RU/irina/medium/ru_RU-irina-medium.onnx?download=true",
        "onnx_sha256": "8ff38212d23da300bbe3705c645e6e5b9475f0bfde01558eb17813e22acaaaaa",
        "json_url": "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/ru/ru_RU/irina/medium/ru_RU-irina-medium.onnx.json?download=true",
        "json_sha256": "c2ec28bb38e2b59e93b959b3e40348c1afebbd272f30fed5d41205d08e98a9d7",
        "est_bytes": 63_206_059,
    },
    "piper-en": {
        "lang": "en",
        "voice_name": "en_US-lessac-medium",
        "onnx_url": "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/lessac/medium/en_US-lessac-medium.onnx?download=true",
        "onnx_sha256": "5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f",
        "json_url": "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/lessac/medium/en_US-lessac-medium.onnx.json?download=true",
        "json_sha256": "efe19c417bed055f2d69908248c6ba650fa135bc868b0e6abb3da181dab690a0",
        "est_bytes": 63_206_179,
    },
}

_ALLOWED_DOWNLOAD_HOSTS: frozenset[str] = frozenset({
    "github.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "huggingface.co",
    "cdn-lfs.huggingface.co",
    "cdn-lfs-us-1.huggingface.co",
    "cdn-lfs-eu-1.huggingface.co",
    "cas-bridge.xethub.hf.co",
})

_MAX_DOWNLOAD_BYTES = 160 * 1024 * 1024
_CYRILLIC_RE = re.compile(r"[а-яА-ЯёЁ]")


def get_piper_dir(models_root: Optional[Path] = None) -> Path:
    root = models_root if models_root is not None else (get_user_config_dir() / "models")
    return Path(root) / "piper"


def get_piper_exe(models_root: Optional[Path] = None) -> Path:
    return get_piper_dir(models_root) / "piper.exe"


def _voice_files(model_id: str, models_root: Optional[Path] = None) -> tuple[Path, Path]:
    spec = SUPPORTED_PIPER_MODELS[model_id]
    pdir = get_piper_dir(models_root)
    name = spec["voice_name"]
    return pdir / f"{name}.onnx", pdir / f"{name}.onnx.json"


def is_piper_voice_ready(model_id: str, models_root: Optional[Path] = None) -> bool:
    if model_id not in SUPPORTED_PIPER_MODELS:
        return False
    exe = get_piper_exe(models_root)
    onnx, cfg = _voice_files(model_id, models_root)
    return exe.is_file() and onnx.is_file() and onnx.stat().st_size > 100_000 and cfg.is_file()


def get_piper_status(models_root: Optional[Path] = None) -> dict[str, bool]:
    ru = is_piper_voice_ready("piper-ru", models_root)
    en = is_piper_voice_ready("piper-en", models_root)
    return {
        "piper_ready": ru or en,
        "piper_ru_ready": ru,
        "piper_en_ready": en,
    }


def resolve_piper_voice_for_text(text: str, models_root: Optional[Path] = None) -> Optional[Path]:
    prefer_ru = bool(_CYRILLIC_RE.search(text or ""))
    order = ("piper-ru", "piper-en") if prefer_ru else ("piper-en", "piper-ru")
    for mid in order:
        if is_piper_voice_ready(mid, models_root):
            onnx, _ = _voice_files(mid, models_root)
            return onnx
    return None


def _is_trusted_https_url(url: str) -> bool:
    try:
        parsed = urllib.parse.urlparse(url)
    except Exception:
        return False
    if parsed.scheme.lower() != "https":
        return False
    host = (parsed.hostname or "").lower()
    if host in _ALLOWED_DOWNLOAD_HOSTS:
        return True
    return host.endswith(".githubusercontent.com") or host.endswith(".huggingface.co") or host.endswith(".hf.co")


class _SafeRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        resolved = urllib.parse.urljoin(req.full_url, newurl)
        if not _is_trusted_https_url(resolved):
            raise ValueError(f"insecure_redirect:{resolved}")
        return super().redirect_request(req, fp, code, msg, headers, resolved)


def _download_file_verified(
    url: str,
    dest: Path,
    *,
    expected_sha256: Optional[str] = None,
    cancel_event: Optional[threading.Event] = None,
    on_chunk: Optional[Callable[[int], None]] = None,
) -> tuple[bool, str]:
    if not _is_trusted_https_url(url):
        return False, "insecure_url"
    opener = urllib.request.build_opener(_SafeRedirectHandler())
    req = urllib.request.Request(url, headers={"User-Agent": "Capri-Win/0.9.1"})
    tmp = dest.with_suffix(dest.suffix + ".part")
    written = 0
    digest = hashlib.sha256()
    try:
        with opener.open(req, timeout=30) as resp:
            final_url = resp.geturl()
            if not _is_trusted_https_url(final_url):
                return False, "insecure_redirect"
            with open(tmp, "wb") as out:
                while True:
                    if cancel_event is not None and cancel_event.is_set():
                        return False, "cancelled"
                    buf = resp.read(65536)
                    if not buf:
                        break
                    written += len(buf)
                    if written > _MAX_DOWNLOAD_BYTES:
                        return False, "archive_too_large"
                    digest.update(buf)
                    out.write(buf)
                    if on_chunk is not None:
                        on_chunk(len(buf))
        if expected_sha256:
            actual = digest.hexdigest().lower()
            if actual != expected_sha256.strip().lower():
                logger.error("Piper SHA-256 mismatch for %s: expected=%s actual=%s", url, expected_sha256, actual)
                return False, "sha256_mismatch"
        tmp.replace(dest)
        return True, "ok"
    except ValueError as ve:
        return False, str(ve).split(":", 1)[0]
    except Exception as exc:
        logger.warning("Piper download error for %s: %s", url, exc)
        return False, str(exc)
    finally:
        if tmp.exists():
            try:
                tmp.unlink()
            except OSError:
                pass


def safe_extract_piper_zip(zip_path: Path, dest_dir: Path) -> bool:
    """Safely extract `piper/` contents from `piper_windows_amd64.zip` via staging dir (blocks traversal, symlinks & zip-bombs)."""
    dest_root = dest_dir.resolve()
    dest_root.mkdir(parents=True, exist_ok=True)
    total_read = 0
    with tempfile.TemporaryDirectory(dir=str(dest_root.parent)) as stage_tmp:
        stage_root = Path(stage_tmp).resolve()
        with zipfile.ZipFile(zip_path, "r") as zf:
            for info in zf.infolist():
                if info.is_dir():
                    continue
                # Reject POSIX symlinks stored in ZIP external attributes
                if ((info.external_attr >> 16) & 0o170000) == 0o120000:
                    raise ValueError(f"Symlink entry forbidden in zip: {info.filename}")
                raw_name = info.filename.replace("\\", "/").lstrip("/")
                if ".." in Path(raw_name).parts:
                    raise ValueError(f"Unsafe zip entry path: {info.filename}")
                rel = raw_name[6:] if raw_name.startswith("piper/") else raw_name
                if not rel or ".." in Path(rel).parts:
                    continue
                target = (stage_root / rel).resolve()
                target.relative_to(stage_root)
                target.parent.mkdir(parents=True, exist_ok=True)
                with zf.open(info, "r") as src, open(target, "wb") as dst:
                    while True:
                        chunk = src.read(65536)
                        if not chunk:
                            break
                        total_read += len(chunk)
                        if total_read > _MAX_DOWNLOAD_BYTES:
                            raise ValueError("archive_too_large")
                        dst.write(chunk)
        if not (stage_root / "piper.exe").is_file():
            return False
        # Promote staged files atomically after complete extraction
        for item in stage_root.rglob("*"):
            if item.is_dir():
                continue
            rel_p = item.relative_to(stage_root)
            out_p = dest_root / rel_p
            out_p.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(str(item), str(out_p))
    return (dest_root / "piper.exe").is_file()


def download_piper_pack(
    model_id: str,
    *,
    models_root: Optional[Path] = None,
    progress_cb: Optional[Callable[[int, int], None]] = None,
    cancel_event: Optional[threading.Event] = None,
) -> tuple[bool, str]:
    """Download Piper Windows runtime (if absent) + selected ONNX voice model."""
    spec = SUPPORTED_PIPER_MODELS.get(model_id)
    if spec is None:
        return False, "unknown_model"

    pdir = get_piper_dir(models_root)
    pdir.mkdir(parents=True, exist_ok=True)
    need_bin = not get_piper_exe(models_root).is_file()
    est_total = int(spec["est_bytes"]) + (PIPER_BINARY_EST_BYTES if need_bin else 0)
    downloaded = 0

    def _on_chunk(n: int) -> None:
        nonlocal downloaded
        downloaded += n
        if progress_cb is not None:
            progress_cb(min(downloaded, est_total), est_total)

    if progress_cb is not None:
        progress_cb(0, est_total)

    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)
        if need_bin:
            zip_file = tmp_dir / "piper_windows_amd64.zip"
            ok, st = _download_file_verified(
                PIPER_BINARY_URL,
                zip_file,
                expected_sha256=PIPER_BINARY_SHA256,
                cancel_event=cancel_event,
                on_chunk=_on_chunk,
            )
            if not ok:
                return False, st
            try:
                if not safe_extract_piper_zip(zip_file, pdir):
                    return False, "missing_piper_exe"
            except Exception as exc:
                return False, str(exc)

        onnx_dst, json_dst = _voice_files(model_id, models_root)
        ok_j, st_j = _download_file_verified(
            spec["json_url"],
            json_dst,
            expected_sha256=spec.get("json_sha256"),
            cancel_event=cancel_event,
            on_chunk=_on_chunk,
        )
        if not ok_j:
            return False, st_j

        ok_m, st_m = _download_file_verified(
            spec["onnx_url"],
            onnx_dst,
            expected_sha256=spec.get("onnx_sha256"),
            cancel_event=cancel_event,
            on_chunk=_on_chunk,
        )
        if not ok_m:
            return False, st_m

    if progress_cb is not None:
        progress_cb(est_total, est_total)
    return is_piper_voice_ready(model_id, models_root), "ok"


def synthesize_piper_wav(
    text: str,
    out_wav: Path,
    *,
    models_root: Optional[Path] = None,
    timeout_sec: float = 25.0,
) -> bool:
    """Synthesize `text` into a 16-bit PCM WAV file using local `piper.exe` (100% offline)."""
    if not text or not text.strip():
        return False
    exe = get_piper_exe(models_root)
    model_path = resolve_piper_voice_for_text(text, models_root)
    if not exe.is_file() or model_path is None:
        return False

    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    try:
        proc = subprocess.run(
            [str(exe), "--model", str(model_path), "--output_file", str(out_wav)],
            input=text.strip().encode("utf-8"),
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
            cwd=str(exe.parent),
            creationflags=creationflags,
            timeout=timeout_sec,
            check=False,
        )
        return proc.returncode == 0 and out_wav.is_file() and out_wav.stat().st_size > 44
    except Exception as exc:
        logger.debug("Piper synthesis failed: %s", exc)
        return False
