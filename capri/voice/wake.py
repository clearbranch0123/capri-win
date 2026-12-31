from __future__ import annotations

import asyncio
import collections
import hashlib
import io
import json
import logging
import os
import re
import shutil
import socket
import subprocess
import tempfile
import threading
import time
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path
from typing import Any, Callable, Optional, List

import numpy as np
try:
    import sounddevice as sd
except Exception as _sd_exc:  # PortAudio/PulseAudio may be unavailable on headless Linux
    sd = None  # type: ignore[assignment]
    _SOUNDDEVICE_IMPORT_ERROR: Optional[Exception] = _sd_exc
else:
    _SOUNDDEVICE_IMPORT_ERROR = None

_VOSK_UNSET = object()
vosk = _VOSK_UNSET  # Lazy-loaded on first WakeWordListener.start(); tests may patch `wake.vosk`
_VOSK_IMPORT_ERROR: Optional[Exception] = None


def _get_vosk_module():
    global vosk, _VOSK_IMPORT_ERROR
    if vosk is _VOSK_UNSET:
        try:
            import vosk as _vosk_mod
            vosk = _vosk_mod
            _VOSK_IMPORT_ERROR = None
        except Exception as _vosk_exc:
            vosk = None  # type: ignore[assignment]
            _VOSK_IMPORT_ERROR = _vosk_exc
    return vosk

from ..ui.client import notify_avatar

logger = logging.getLogger(__name__)

from ..core.config import USER_CONFIG_DIR, get_user_config_dir
from ..core.resources import get_asset_path, get_bundle_root

ROOT_DIR = Path(__file__).resolve().parent.parent.parent

VOSK_MODEL_NAME = "vosk-model-small-ru-0.22"
VOSK_MODEL_URL = "https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip"
VOSK_MODEL_SHA256 = "961d5ff98a17f4aa6de69864d0aa71fa5bac682301d2b5d17a3f24c5c99a46d4"
VOSK_MODEL_ARCHIVE_BYTES = 46_236_750

_ORIG_URLOPEN = urllib.request.urlopen


class _InsecureRedirectError(ValueError):
    """Raised when an HTTPS download attempts to redirect over plain HTTP."""


class _HttpsOnlyRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if urllib.parse.urlparse(newurl).scheme.lower() != "https":
            raise _InsecureRedirectError(f"Insecure redirect blocked: {newurl}")
        return super().redirect_request(req, fp, code, msg, headers, newurl)

SUPPORTED_VOSK_MODELS: dict[str, dict[str, Any]] = {
    VOSK_MODEL_NAME: {
        "url": VOSK_MODEL_URL,
        "sha256": VOSK_MODEL_SHA256,
        "archive_bytes": VOSK_MODEL_ARCHIVE_BYTES,
    }
}


def get_vosk_model_dir() -> Path:
    """Resolve existing Vosk model directory (bundle/repo/user profile) or default download path."""
    user_dir = get_user_config_dir()
    for base in (user_dir / "models", get_bundle_root() / "models", ROOT_DIR / "models"):
        cand = base / VOSK_MODEL_NAME
        if cand.exists() and (cand / "am").exists():
            return cand
    return user_dir / "models" / VOSK_MODEL_NAME


def _resolve_default_vosk_dir() -> Path:
    return get_vosk_model_dir()


DEFAULT_MODEL_DIR = _resolve_default_vosk_dir()

CHIRP_SOUND = get_asset_path("wake_chirp.wav")


def is_vosk_model_ready(target_dir: Optional[Path] = None) -> bool:
    """Return True if the offline Vosk Wake-Word model directory is present and looks intact."""
    d = Path(target_dir) if target_dir is not None else get_vosk_model_dir()
    return d.exists() and (d / "am").exists() and (d / "conf").exists()


def _safe_extract_zip(zf: zipfile.ZipFile, dest_dir: Path) -> None:
    """Extract a ZIP archive into dest_dir while blocking Zip Slip path traversal."""
    dest_root = dest_dir.resolve()
    for member in zf.infolist():
        if member.filename.startswith(("/", "\\")):
            raise ValueError(f"Unsafe absolute archive path: {member.filename}")
        target_path = (dest_root / member.filename).resolve()
        try:
            target_path.relative_to(dest_root)
        except ValueError as exc:
            raise ValueError(f"Unsafe archive traversal path: {member.filename}") from exc
    zf.extractall(dest_root)


def download_vosk_model(
    target_dir: Optional[Path] = None,
    progress_cb: Optional[Callable[[int, int], None]] = None,
    cancel_event: Optional[threading.Event] = None,
    url: str = VOSK_MODEL_URL,
    expected_sha256: Optional[str] = VOSK_MODEL_SHA256,
    timeout: float = 30.0,
) -> tuple[bool, str]:
    """
    Safely download and verify the offline Vosk Wake-Word model:
    - Streams into a temporary `.zip.part` file with progress and cancellation support.
    - Verifies SHA-256 checksum before extraction.
    - Extracts into an isolated staging directory (Zip Slip protected) and atomically activates.
    Returns `(ok, status_code_or_message)`.
    """
    dest_dir = Path(target_dir) if target_dir is not None else (get_user_config_dir() / "models" / VOSK_MODEL_NAME)
    if is_vosk_model_ready(dest_dir):
        if progress_cb is not None:
            progress_cb(VOSK_MODEL_ARCHIVE_BYTES, VOSK_MODEL_ARCHIVE_BYTES)
        return True, "ready"

    if urllib.parse.urlparse(url).scheme.lower() != "https":
        logger.error(f"Refusing insecure non-HTTPS Vosk model URL: {url}")
        return False, "insecure_url"

    if not expected_sha256 or not str(expected_sha256).strip():
        logger.error("Refusing Vosk model download without an expected SHA-256 checksum")
        return False, "missing_checksum"

    dest_dir.parent.mkdir(parents=True, exist_ok=True)
    part_path = dest_dir.parent / f".{dest_dir.name}.zip.part.{os.getpid()}.{threading.get_ident()}"
    staging_dir = Path(tempfile.mkdtemp(prefix=f".{dest_dir.name}.stage.", dir=str(dest_dir.parent)))

    try:
        if cancel_event is not None and cancel_event.is_set():
            return False, "cancelled"

        req = urllib.request.Request(url, headers={"User-Agent": "Capri-Win/0.1"})
        hasher = hashlib.sha256()
        downloaded = 0
        total_bytes = VOSK_MODEL_ARCHIVE_BYTES
        chunk_timeout = min(max(0.2, float(timeout)), 1.0)
        overall_timeout = max(float(timeout), chunk_timeout)
        active_resp_box: list = [None]
        resp_lock = threading.Lock()
        download_done = threading.Event()

        # If a cancel_event is provided, watch it and force-close the active response/socket
        # so a stalled read() wakes up immediately instead of blocking for 30s.
        if cancel_event is not None:
            def _cancel_watcher():
                while not download_done.is_set():
                    if cancel_event.wait(timeout=0.05):
                        with resp_lock:
                            r = active_resp_box[0]
                        if r is not None:
                            try:
                                r.close()
                            except Exception:
                                pass
                        return

            threading.Thread(target=_cancel_watcher, daemon=True, name="CapriVoskCancelWatch").start()

        logger.info("Downloading offline Vosk Small RU model (~44 MB)...")
        max_archive_bytes = int(VOSK_MODEL_ARCHIVE_BYTES * 1.25)
        try:
            open_cm = (
                urllib.request.build_opener(_HttpsOnlyRedirectHandler()).open(req, timeout=chunk_timeout)
                if urllib.request.urlopen is _ORIG_URLOPEN
                else urllib.request.urlopen(req, timeout=chunk_timeout)
            )
            with open_cm as resp:
                with resp_lock:
                    active_resp_box[0] = resp
                if hasattr(resp, "geturl"):
                    final_url = resp.geturl()
                    if isinstance(final_url, str) and final_url and urllib.parse.urlparse(final_url).scheme.lower() != "https":
                        logger.error(f"Refusing insecure redirect for Vosk model download: {final_url}")
                        return False, "insecure_redirect"
                if cancel_event is not None and cancel_event.is_set():
                    return False, "cancelled"
                cl = resp.headers.get("Content-Length") if hasattr(resp, "headers") and resp.headers else None
                if cl and cl.isdigit():
                    total_bytes = int(cl)
                    if total_bytes > max_archive_bytes:
                        return False, "archive_too_large"
                last_progress_ts = time.monotonic()
                with open(part_path, "wb") as out_f:
                    while True:
                        if cancel_event is not None and cancel_event.is_set():
                            return False, "cancelled"
                        try:
                            chunk = resp.read(65536)
                        except (socket.timeout, TimeoutError):
                            if cancel_event is not None and cancel_event.is_set():
                                return False, "cancelled"
                            if (time.monotonic() - last_progress_ts) >= overall_timeout:
                                raise
                            continue
                        except Exception:
                            if cancel_event is not None and cancel_event.is_set():
                                return False, "cancelled"
                            raise
                        if not chunk:
                            break
                        last_progress_ts = time.monotonic()
                        downloaded += len(chunk)
                        if downloaded > max_archive_bytes:
                            logger.error(f"Vosk archive exceeded size limit ({downloaded} > {max_archive_bytes})")
                            return False, "archive_too_large"
                        out_f.write(chunk)
                        hasher.update(chunk)
                        if progress_cb is not None:
                            try:
                                progress_cb(downloaded, max(total_bytes, downloaded))
                            except Exception:
                                pass
        finally:
            download_done.set()
            with resp_lock:
                active_resp_box[0] = None

        if cancel_event is not None and cancel_event.is_set():
            return False, "cancelled"

        actual_sha = hasher.hexdigest().lower()
        if expected_sha256 and actual_sha != expected_sha256.strip().lower():
            logger.error(f"Vosk model SHA-256 mismatch: expected {expected_sha256}, got {actual_sha}")
            return False, "checksum_mismatch"

        with zipfile.ZipFile(part_path, "r") as zf:
            _safe_extract_zip(zf, staging_dir)

        extracted_dir = staging_dir / VOSK_MODEL_NAME
        if not is_vosk_model_ready(extracted_dir):
            # Fallback if archive root matches dest_dir.name
            alt_dir = staging_dir / dest_dir.name
            if is_vosk_model_ready(alt_dir):
                extracted_dir = alt_dir
            else:
                return False, "invalid_archive"

        if dest_dir.exists():
            shutil.rmtree(dest_dir, ignore_errors=True)
        shutil.move(str(extracted_dir), str(dest_dir))
        if not is_vosk_model_ready(dest_dir):
            return False, "activation_failed"
        return True, "downloaded"
    except _InsecureRedirectError as e:
        logger.error(f"Refusing insecure redirect for Vosk model download: {e}")
        return False, "insecure_redirect"
    except Exception as e:
        logger.warning(f"Failed to download offline Vosk model: {e}")
        return False, str(e)
    finally:
        try:
            if part_path.exists():
                part_path.unlink()
        except Exception:
            pass
        try:
            if staging_dir.exists():
                shutil.rmtree(staging_dir, ignore_errors=True)
        except Exception:
            pass


def ensure_vosk_model(
    target_dir: Optional[Path] = None,
    progress_cb: Optional[Callable[[int, int], None]] = None,
    cancel_event: Optional[threading.Event] = None,
) -> bool:
    """Проверяет наличие оффлайн-модели Vosk и безопасно загружает её при отсутствии."""
    ok, _ = download_vosk_model(
        target_dir=target_dir,
        progress_cb=progress_cb,
        cancel_event=cancel_event,
    )
    return ok


def play_wake_sound():
    """Воспроизведение короткого футуристичного сигнала активации (Windows winsound)."""
    if os.environ.get("QT_QPA_PLATFORM") == "offscreen" or os.environ.get("PYTEST_CURRENT_TEST"):
        return
    try:
        from ..platform.windows import play_wav_async
        if CHIRP_SOUND.exists() and play_wav_async(CHIRP_SOUND):
            return
    except Exception:
        pass
    try:
        import sys
        sys.stdout.write("\a")
        sys.stdout.flush()
    except Exception:
        pass


class WakeWordListener:
    """
    Фоновый непрерывный слушатель ключевого слова («Капри» / «Эй, Капри»).
    Работает на легковесном оффлайн-движке Vosk (Kaldi ASR) с грамматическим фильтром.
    Потребляет минимум CPU (<1.5%) и ОЗУ (~30MB).
    """

    def __init__(
        self,
        stt_instance=None,
        on_text_ready: Optional[Callable[[str], None]] = None,
        on_wake: Optional[Callable[[], None]] = None,
        on_transcribing: Optional[Callable[[], None]] = None,
        model_path: Optional[str | Path] = None,
        sample_rate: int = 16000,
        loop: Optional[asyncio.AbstractEventLoop] = None,
        wake_words: Optional[List[str]] = None,
    ):
        self.stt = stt_instance
        self.on_text_ready = on_text_ready
        self.on_wake = on_wake
        self.on_transcribing = on_transcribing
        self.sample_rate = sample_rate
        self.loop = loop
        self.wake_words = wake_words or ["капри", "эй капри", "привет капри"]

        # Динамический regex с учетом пользовательских ключевых фраз по границам слов
        sorted_phrases = sorted((w.strip().lower() for w in self.wake_words if w.strip()), key=len, reverse=True)
        escaped_words = [re.escape(w) for w in sorted_phrases]
        pattern_str = r"\b(" + "|".join(escaped_words) + r")\b" if escaped_words else r"\bкапри\b"
        self.wake_pattern = re.compile(pattern_str, re.IGNORECASE)

        self.model_path = Path(model_path) if model_path else get_vosk_model_dir()
        self.model = None
        self.recognizer = None

        self.min_speech_rms: float = 0.008
        self.partial_min_rms: float = 0.012

        self.running = False
        self.thread: Optional[threading.Thread] = None
        self._pause_lock = threading.Lock()
        self._pause_reasons: set[str] = set()
        self._transcribe_future: Optional[Any] = None
        self._lifecycle_lock = threading.RLock()
        self._start_generation: int = 0
        self._stream_closed_event = threading.Event()
        self._stream_closed_event.set()
        self._cancel_wake_event = threading.Event()
        self.is_recording_command = False

    @property
    def _paused(self) -> bool:
        with self._pause_lock:
            return bool(self._pause_reasons)

    @_paused.setter
    def _paused(self, value: bool) -> None:
        self.set_pause_reason("manual", bool(value), wait_closed=False)

    def set_pause_reason(self, reason: str, active: bool, wait_closed: bool = False) -> None:
        """Track independent pause reasons ('tts', 'ptt', 'stopped', 'manual') under a lock."""
        with self._pause_lock:
            if active:
                self._pause_reasons.add(reason)
            else:
                self._pause_reasons.discard(reason)
        if active and wait_closed:
            self._stream_closed_event.wait(timeout=0.5)

    def cancel_active_recording(self):
        """Немедленно отменяет активную запись команды после срабатывания wake-word."""
        self._cancel_wake_event.set()

    def is_available(self, auto_download: bool = False) -> bool:
        """Проверяет доступность пакета и оффлайн-модели Vosk (без скрытого скачивания по умолчанию)."""
        if _get_vosk_module() is None:
            return False
        if is_vosk_model_ready(self.model_path):
            return True
        if auto_download:
            return ensure_vosk_model(self.model_path)
        return False

    def pause(self, reason: str = "manual"):
        """Временная пауза (когда активен PTT, /listen или говорит Капри) с ожиданием закрытия потока микрофона."""
        self.set_pause_reason(reason, True, wait_closed=True)

    def resume(self, reason: str = "manual"):
        """Возобновление фонового прослушивания для указанной причины паузы."""
        self.set_pause_reason(reason, False, wait_closed=False)

    def start(self, auto_download: bool = False, cancel_event: Optional[threading.Event] = None) -> bool:
        with self._lifecycle_lock:
            if cancel_event is not None and cancel_event.is_set():
                return False
            if self.running:
                return True
            self._start_generation += 1
            my_gen = self._start_generation
            self._cancel_wake_event.clear()

        def _is_cancelled() -> bool:
            with self._lifecycle_lock:
                gen_stale = my_gen != self._start_generation
            return gen_stale or (cancel_event is not None and cancel_event.is_set())

        vosk_mod = _get_vosk_module()
        if vosk_mod is None:
            logger.warning(f"Wake-Word отключён: пакет `vosk` не установлен ({_VOSK_IMPORT_ERROR})")
            return False
        if _is_cancelled():
            return False
        if not self.is_available(auto_download=auto_download):
            logger.info(
                f"Wake-Word ожидает загрузку модели Vosk ({self.model_path}). "
                "Откройте Настройки → Голос → Скачать модель Wake-Word (~44 МБ)."
            )
            return False
        if _is_cancelled():
            return False

        vosk_mod.SetLogLevel(-1)
        try:
            loaded_model = vosk_mod.Model(str(self.model_path))
            if _is_cancelled():
                loaded_model = None
                return False
            grammar_words = []
            for phrase in self.wake_words:
                cleaned = phrase.strip().lower()
                if cleaned:
                    grammar_words.append(cleaned)
                    grammar_words.extend(cleaned.split())
            grammar_words.extend([
                "капри", "эй капри", "привет капри", "слушай капри",
                "каприз", "эй", "привет", "слушай", "да", "нет",
                "что", "это", "как", "так", "раз", "два", "три", "стоп",
                "[unk]"
            ])
            grammar_list = list(dict.fromkeys(grammar_words))
            grammar_json = json.dumps(grammar_list, ensure_ascii=False)
            loaded_recognizer = vosk_mod.KaldiRecognizer(loaded_model, self.sample_rate, grammar_json)
        except Exception as e:
            logger.error(f"Failed to load Vosk model: {e}")
            return False

        with self._lifecycle_lock:
            if my_gen != self._start_generation or (cancel_event is not None and cancel_event.is_set()):
                loaded_recognizer = None
                loaded_model = None
                self.model = None
                self.recognizer = None
                self.running = False
                return False
            self.model = loaded_model
            self.recognizer = loaded_recognizer
            self.running = True
            with self._pause_lock:
                self._pause_reasons.clear()
            self.thread = threading.Thread(
                target=self._listen_loop,
                args=(my_gen,),
                daemon=True,
                name="CapriWakeWord",
            )
            self.thread.start()
            return True

    def stop(self):
        with self._lifecycle_lock:
            self._start_generation += 1
            self.running = False
            self.set_pause_reason("stopped", True, wait_closed=False)
            self._cancel_wake_event.set()
            worker = self.thread
            self.thread = None
            fut = self._transcribe_future
            self._transcribe_future = None
        if fut is not None and not fut.done():
            try:
                fut.cancel()
            except Exception:
                pass
        if worker and worker.is_alive() and worker is not threading.current_thread():
            worker.join(timeout=1.5)
        self._stream_closed_event.set()

    def _listen_loop(self, expected_gen: Optional[int] = None):
        """Главный цикл захвата микрофона с VAD-фильтрацией и подтверждением ключевого слова."""
        if sd is None:
            logger.warning(f"Wake-Word отключён: PortAudio/sounddevice недоступен ({_SOUNDDEVICE_IMPORT_ERROR})")
            self.running = False
            self._stream_closed_event.set()
            return
        block_size = 2000  # 125 мс чанки при 16 кГц для стабильной синхронизации
        # Кольцевой буфер последних 6 чанков (~750 мс), чтобы сохранять слитную речь после «Капри»
        pre_buffer = collections.deque(maxlen=6)
        consecutive_partials = 0
        silence_frames = 0

        def _still_active() -> bool:
            if not self.running:
                return False
            if expected_gen is not None:
                with self._lifecycle_lock:
                    return expected_gen == self._start_generation
            return True

        while _still_active():
            if self._paused:
                time.sleep(0.08)
                continue
            if not _still_active():
                break

            self._stream_closed_event.clear()
            try:
                with sd.RawInputStream(
                    samplerate=self.sample_rate,
                    blocksize=block_size,
                    dtype="int16",
                    channels=1,
                ) as stream:
                    while _still_active() and not self._paused:
                        data, _ = stream.read(block_size)
                        if not data:
                            continue

                        # Vosk CFFI в Python 3.12 требует явный bytes, а не buffer
                        bytes_data = bytes(data)

                        # Конвертируем чанк в float32 для буфера сохранения
                        chunk_int16 = np.frombuffer(bytes_data, dtype=np.int16)
                        chunk_float = chunk_int16.astype(np.float32) / 32768.0
                        pre_buffer.append(chunk_float)

                        # Вычисляем среднеквадратичную амплитуду энергии (RMS)
                        rms = float(np.sqrt(np.mean(chunk_float ** 2)))

                        # VAD-гейт: если громкость ниже порога речи (тишина, выключенный микрофон, тихий фон)
                        if rms < self.min_speech_rms:
                            silence_frames += 1
                            consecutive_partials = 0
                            if silence_frames >= 8:  # ~1 сек непрерывной тишины
                                self.recognizer.Reset()
                            continue

                        silence_frames = 0
                        wake_detected = False

                        # Проверка ключевого слова
                        if self.recognizer.AcceptWaveform(bytes_data):
                            res = json.loads(self.recognizer.Result())
                            text = res.get("text", "")
                            if self.wake_pattern.search(text):
                                wake_detected = True
                            consecutive_partials = 0
                        else:
                            partial = json.loads(self.recognizer.PartialResult())
                            p_text = partial.get("partial", "")
                            # Для промежуточных результатов требуем достаточной энергии речи и подтверждения в 2 смежных чанках (~250 мс)
                            if self.wake_pattern.search(p_text) and rms >= self.partial_min_rms:
                                consecutive_partials += 1
                                if consecutive_partials >= 2:
                                    wake_detected = True
                                    consecutive_partials = 0
                            else:
                                consecutive_partials = 0

                        if wake_detected:
                            # Проверяем, что в буфере действительно присутствовала речевая энергия
                            max_pre_rms = max((float(np.sqrt(np.mean(f ** 2))) for f in pre_buffer), default=0.0)
                            if max_pre_rms < self.min_speech_rms:
                                self.recognizer.Reset()
                                continue

                            # Передаем пре-буфер, чтобы не срезать начало команды
                            initial_frames = list(pre_buffer)
                            pre_buffer.clear()
                            consecutive_partials = 0
                            self._handle_wake_event(stream, block_size, initial_frames)

            except Exception as e:
                logger.debug(f"Audio stream glitch: {e}")
                time.sleep(0.2)
            finally:
                self._stream_closed_event.set()

    def _handle_wake_event(self, stream: sd.RawInputStream, block_size: int, initial_frames: list[np.ndarray]):
        """Обработка срабатывания ключевого слова и запись фразы пользователя без смены размера блока."""
        if self.recognizer:
            self.recognizer.Reset()
        self._cancel_wake_event.clear()
        self.is_recording_command = True

        try:
            # 1. Сигнал активации и реакция
            play_wake_sound()
            notify_avatar("listening", "● Слушаю тебя...")

            if self.on_wake:
                try:
                    self.on_wake()
                except Exception:
                    pass

            # 2. Фаза записи команды (VAD по паузе речи) с ИДЕНТИЧНЫМ block_size
            recorded_chunks = list(initial_frames)
            speech_started = False
            silence_chunks = 0
            chunk_duration = block_size / float(self.sample_rate)  # 125 мс
            # Порог речи VAD для конденсаторного микрофона (выше комнатного шума ~0.003, но ловит нормальную речь)
            silence_threshold = 0.008
            silence_timeout_chunks = int(1.2 / chunk_duration)  # ~1.2 сек тишины для финализации
            max_chunks = int(12.0 / chunk_duration)  # максимум 12 сек на команду
            start_wait_chunks = int(2.5 / chunk_duration)  # 2.5 сек ожидания продолжения фразы

            chunks_read = 0
            while chunks_read < max_chunks and self.running and not self._paused:
                if self._cancel_wake_event.is_set():
                    notify_avatar("idle")
                    return

                raw_data, _ = stream.read(block_size)
                if not raw_data:
                    break
                chunks_read += 1

                raw_bytes = bytes(raw_data)
                chunk_int16 = np.frombuffer(raw_bytes, dtype=np.int16)
                chunk_float = chunk_int16.astype(np.float32) / 32768.0
                recorded_chunks.append(chunk_float)

                rms = float(np.sqrt(np.mean(chunk_float ** 2)))
                if rms > silence_threshold:
                    speech_started = True
                    silence_chunks = 0
                elif speech_started:
                    silence_chunks += 1
                    if silence_chunks >= silence_timeout_chunks:
                        break
                else:
                    if chunks_read >= start_wait_chunks:
                        break

            if self._paused or self._cancel_wake_event.is_set():
                notify_avatar("idle")
                return

            # Если после активации речи пользователя не последовало
            if not speech_started:
                notify_avatar("idle")
                # Не шлём фантомный вызов «Капри» в чат LLM, если пользователь ничего не сказал
                return

            audio = np.concatenate(recorded_chunks, axis=0)

            # Если запись слишком короткая (< 0.4 сек)
            if len(audio) < int(self.sample_rate * 0.4):
                notify_avatar("idle")
                return

            notify_avatar("thinking", "Распознаю...")
            if self.on_transcribing:
                try:
                    self.on_transcribing()
                except Exception:
                    pass

            # 3. Отправка в Groq Whisper (STT)
            if not self.stt or not self.on_text_ready or self._cancel_wake_event.is_set():
                notify_avatar("idle")
                return

            if self.loop:
                try:
                    self._transcribe_future = asyncio.run_coroutine_threadsafe(
                        self._transcribe_and_dispatch(audio), self.loop
                    )
                except RuntimeError:
                    logger.debug("Wake event loop closed before STT dispatch")
                    notify_avatar("idle")
            else:
                try:
                    loop = asyncio.new_event_loop()
                    asyncio.set_event_loop(loop)
                    try:
                        text = loop.run_until_complete(self.stt.transcribe_audio_array(audio))
                    finally:
                        loop.close()

                    text = text.strip() if text else ""
                    if text and text not in (".", "!", "?", "...", "—") and not self._cancel_wake_event.is_set():
                        self.on_text_ready(text)
                    else:
                        notify_avatar("idle")
                except Exception as e:
                    logger.error(f"Wake STT dispatch error (standalone thread): {e}")
        finally:
            self.is_recording_command = False
            notify_avatar("idle")

    async def _transcribe_and_dispatch(self, audio: np.ndarray):
        """Асинхронная транскрипция аудио и отправка в агент."""
        try:
            text = await self.stt.transcribe_audio_array(audio)
            text = text.strip() if text else ""
            if text and text not in (".", "!", "?", "...", "—"):
                if self.on_text_ready:
                    if asyncio.iscoroutinefunction(self.on_text_ready):
                        await self.on_text_ready(text)
                    else:
                        self.on_text_ready(text)
            else:
                notify_avatar("idle")
        except Exception as e:
            logger.error(f"Wake STT dispatch error: {e}")
        finally:
            notify_avatar("idle")
