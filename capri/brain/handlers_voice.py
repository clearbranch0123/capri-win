"""PTT, continuous Wake-Word, and Vosk model download RPC handlers (Zero-Qt)."""

from __future__ import annotations

import asyncio
import logging
import threading
import time
from pathlib import Path
from typing import Any, Callable, Optional

from ..core.config import save_config
from .protocol import make_error, make_event, make_response

logger = logging.getLogger(__name__)


class VoiceHandlersMixin:
    async def _stop_wake_listener(self, *, broadcast_idle: bool = True) -> bool:
        pending_cancel = self._wake_start_cancel
        if pending_cancel is not None:
            pending_cancel.set()
        async with self._wake_lock:
            listener = self._wake_listener
            self._wake_listener = None
            self._wake_owner_client_id = None
            if listener is not None:
                try:
                    await asyncio.to_thread(listener.stop)
                except Exception as exc:
                    logger.warning("Failed to stop WakeWordListener cleanly: %s", exc)
        if broadcast_idle:
            self.broadcast_event(
                "voice.state",
                {"state": "idle", "mode": "continuous", "source": "wake", "processing": "idle"},
            )
        return listener is not None or pending_cancel is not None


    async def _handle_voice_rpc(
        self,
        client_id: str,
        request_id: str,
        method: str,
        params: dict[str, Any],
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> bool:
        if method == "voice.start":
            mode = str(params.get("mode", "ptt"))
            if mode == "continuous":
                from ..voice import wake as wake_mod
                from ..voice.stt import SpeechRecognizer

                if self._active_voice:
                    send_fn(
                        make_error(
                            request_id,
                            "voice_busy",
                            "Push-to-Talk voice capture is currently active",
                            retryable=True,
                        )
                    )
                    return True

                if not getattr(getattr(self.config, "voice", None), "wake_word_enabled", True):
                    send_fn(
                        make_error(
                            request_id,
                            "wake_disabled",
                            "Wake-Word is disabled in settings",
                            retryable=False,
                        )
                    )
                    return True

                if self._wake_starting:
                    send_fn(
                        make_error(
                            request_id,
                            "voice_already_running",
                            "Continuous voice listener is already starting",
                            retryable=True,
                        )
                    )
                    return True

                async with self._wake_lock:
                    if self._wake_listener is not None and getattr(self._wake_listener, "running", False):
                        send_fn(
                            make_response(
                                request_id,
                                {
                                    "mode": "continuous",
                                    "active": True,
                                    "already_running": True,
                                    "processing": "local",
                                    "stt_processing": self._stt_processing_mode(),
                                },
                            )
                        )
                        return True

                    if not getattr(getattr(self.config, "voice", None), "wake_word_enabled", True):
                        send_fn(
                            make_error(
                                request_id,
                                "wake_disabled",
                                "Wake-Word is disabled in settings",
                                retryable=False,
                            )
                        )
                        return True

                    model_dir = (self._cfg_dir / "models" / wake_mod.VOSK_MODEL_NAME).resolve()
                    if not wake_mod.is_vosk_model_ready(model_dir):
                        send_fn(
                            make_error(
                                request_id,
                                "vosk_model_missing",
                                "Offline Vosk wake-word model is not installed. Download it first via voice.model_download.",
                                retryable=False,
                            )
                        )
                        return True

                    loop = asyncio.get_running_loop()
                    stt = SpeechRecognizer(self.config.voice)
                    start_cancel = threading.Event()
                    self._wake_starting = True
                    self._wake_start_cancel = start_cancel
                    self._wake_owner_client_id = client_id
                    listener_ref: list[Any] = [None]

                    def _emit_listening() -> None:
                        active_l = listener_ref[0]
                        if active_l is None:
                            return
                        if not (
                            self._wake_listener is active_l
                            or (self._wake_starting and not start_cancel.is_set())
                        ) or not getattr(active_l, "running", False):
                            return
                        self.living.emit_avatar_state("listening", text=None)
                        self.broadcast_event(
                            "voice.state",
                            {"state": "listening", "mode": "continuous", "source": "wake", "processing": "local"},
                        )

                    def _emit_transcribing() -> None:
                        active_l = listener_ref[0]
                        if active_l is None:
                            return
                        if not (
                            self._wake_listener is active_l
                            or (self._wake_starting and not start_cancel.is_set())
                        ) or not getattr(active_l, "running", False):
                            return
                        self.broadcast_event(
                            "voice.state",
                            {
                                "state": "transcribing",
                                "mode": "continuous",
                                "source": "wake",
                                "processing": self._stt_processing_mode(),
                            },
                        )

                    async def _on_wake_text(text: str) -> None:
                        active_l = listener_ref[0]
                        if active_l is None or self._wake_listener is not active_l or not getattr(active_l, "running", False):
                            return
                        cleaned = (text or "").strip()
                        if cleaned:
                            self.broadcast_event(
                                "voice.state",
                                {
                                    "state": "wake_ready",
                                    "mode": "continuous",
                                    "source": "wake",
                                    "processing": self._stt_processing_mode(),
                                    "text": cleaned,
                                },
                            )
                        if self._wake_listener is active_l and getattr(active_l, "running", False):
                            self.broadcast_event(
                                "voice.state",
                                {"state": "standby", "mode": "continuous", "source": "wake", "processing": "local"},
                            )

                    def _safe_schedule(fn: Callable[[], None]) -> None:
                        try:
                            loop.call_soon_threadsafe(fn)
                        except RuntimeError:
                            pass

                    listener = wake_mod.WakeWordListener(
                        stt_instance=stt,
                        on_text_ready=_on_wake_text,
                        on_wake=lambda: _safe_schedule(_emit_listening),
                        on_transcribing=lambda: _safe_schedule(_emit_transcribing),
                        model_path=model_dir,
                        loop=loop,
                        wake_words=list(getattr(self.config.voice, "wake_words", []) or []),
                    )
                    listener_ref[0] = listener
                    try:
                        started = await asyncio.to_thread(
                            listener.start, auto_download=False, cancel_event=start_cancel
                        )
                        if start_cancel.is_set() or client_id not in self._client_senders:
                            if started:
                                try:
                                    await asyncio.to_thread(listener.stop)
                                except Exception:
                                    pass
                            send_fn(
                                make_error(
                                    request_id,
                                    "cancelled",
                                    "Continuous voice start was cancelled",
                                    retryable=True,
                                )
                            )
                            return True

                        if not started:
                            send_fn(
                                make_error(
                                    request_id,
                                    "wake_start_failed",
                                    "Failed to start offline wake-word listener (check vosk installation and audio input device).",
                                    retryable=True,
                                )
                            )
                            return True

                        self._wake_listener = listener
                        self._wake_owner_client_id = client_id
                        if self._active_voice and hasattr(listener, "set_pause_reason"):
                            for ptt_cid in list(self._active_voice.keys()):
                                listener.set_pause_reason(f"ptt:{ptt_cid}", True, False)
                    finally:
                        self._wake_starting = False
                        if self._wake_listener is None and self._wake_owner_client_id == client_id:
                            self._wake_owner_client_id = None
                        if self._wake_start_cancel is start_cancel:
                            self._wake_start_cancel = None

                self.broadcast_event(
                    "voice.state",
                    {"state": "standby", "mode": "continuous", "source": "wake", "processing": "local"},
                )
                send_fn(
                    make_response(
                        request_id,
                        {
                            "mode": "continuous",
                            "active": True,
                            "processing": "local",
                            "stt_processing": self._stt_processing_mode(),
                        },
                    )
                )
                return True

            if self._wake_starting:
                send_fn(
                    make_error(
                        request_id,
                        "voice_busy",
                        "Continuous voice listener is currently starting",
                        retryable=True,
                    )
                )
                return True

            if client_id in self._active_voice:
                send_fn(
                    make_error(
                        request_id,
                        "voice_busy",
                        "Voice capture is already active for this client",
                        retryable=True,
                    )
                )
                return True
            stop_ev = threading.Event()
            task = asyncio.create_task(
                self._run_voice_capture(
                    client_id=client_id,
                    request_id=request_id,
                    mode=mode,
                    stop_ev=stop_ev,
                    send_fn=send_fn,
                ),
                name=f"capri-voice-{request_id[:8]}",
            )
            self._active_voice[client_id] = (stop_ev, task)
            return True

        if method == "voice.stop":
            active = self._active_voice.get(client_id)
            if active is not None:
                stop_ev, _vtask = active
                stop_ev.set()
            if (self._wake_listener is not None or self._wake_starting) and self._wake_owner_client_id in (None, client_id):
                await self._stop_wake_listener(broadcast_idle=True)
            if hasattr(self.agent, "stop_speaking"):
                self.agent.stop_speaking(notify_idle=True)
            elif getattr(self.agent, "tts", None) is not None:
                self.agent.tts.stop_sync()
            send_fn(make_response(request_id, {"stopped": True}))
            return True

        if method == "voice.wake_toggle":
            enabled = bool(params["enabled"])
            self.config.voice.wake_word_enabled = enabled
            save_config(self.config, self._config_file_path())
            if not enabled and (self._wake_listener is not None or self._wake_starting):
                await self._stop_wake_listener(broadcast_idle=True)
            send_fn(make_response(request_id, {"wake_word_enabled": enabled}))
            return True

        if method == "voice.model_download":
            from ..voice import piper_tts as piper_mod
            from ..voice import wake as wake_mod

            model_id = str(params.get("model_id") or wake_mod.VOSK_MODEL_NAME).strip()
            if model_id in piper_mod.SUPPORTED_PIPER_MODELS:
                if self._active_model_download is not None and not self._active_model_download[2].done():
                    send_fn(
                        make_error(
                            request_id,
                            "download_in_progress",
                            "Model download is already running",
                            retryable=True,
                        )
                    )
                    return True
                cancel_ev = threading.Event()
                task = asyncio.create_task(
                    self._run_piper_download(
                        client_id=client_id,
                        request_id=request_id,
                        model_id=model_id,
                        models_root=(self._cfg_dir / "models").resolve(),
                        cancel_ev=cancel_ev,
                        send_fn=send_fn,
                    ),
                    name=f"capri-piper-dl-{request_id[:8]}",
                )
                self._active_model_download = (client_id, cancel_ev, task)
                return True

            spec = wake_mod.SUPPORTED_VOSK_MODELS.get(model_id)
            if spec is None:
                send_fn(
                    make_error(
                        request_id,
                        "unknown_model",
                        f"Unsupported voice model '{model_id}'",
                        retryable=False,
                    )
                )
                return True

            if self._active_model_download is not None and not self._active_model_download[2].done():
                send_fn(
                    make_error(
                        request_id,
                        "download_in_progress",
                        "Model download is already running",
                        retryable=True,
                    )
                )
                return True

            cfg_root = self._cfg_dir.resolve()
            dest_dir = (cfg_root / "models" / model_id).resolve()
            try:
                dest_dir.relative_to(cfg_root)
            except ValueError:
                send_fn(make_error(request_id, "invalid_params", "Invalid model destination path", retryable=False))
                return True

            cancel_ev = threading.Event()
            task = asyncio.create_task(
                self._run_model_download(
                    client_id=client_id,
                    request_id=request_id,
                    model_id=model_id,
                    dest_dir=dest_dir,
                    spec=spec,
                    cancel_ev=cancel_ev,
                    send_fn=send_fn,
                ),
                name=f"capri-vosk-dl-{request_id[:8]}",
            )
            self._active_model_download = (client_id, cancel_ev, task)
            return True
        return False

    async def _run_model_download(
        self,
        *,
        client_id: str,
        request_id: str,
        model_id: str,
        dest_dir: Path,
        spec: dict[str, Any],
        cancel_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        from ..voice import wake as wake_mod

        loop = asyncio.get_running_loop()
        last_ts = 0.0
        last_pct = -1

        def _emit_progress(dl_bytes: int, total_bytes: int) -> None:
            nonlocal last_ts, last_pct
            now = time.monotonic()
            total = max(int(total_bytes), 1)
            pct = min(100, int((int(dl_bytes) * 100) / total))
            if pct < 100 and last_pct >= 0 and (now - last_ts) < 0.2 and (pct - last_pct) < 5:
                return
            last_ts = now
            last_pct = pct
            payload = {
                "state": "downloading_model",
                "source": "model_download",
                "model_id": model_id,
                "downloaded_bytes": int(dl_bytes),
                "total_bytes": int(total_bytes),
                "percent": pct,
            }

            def _send() -> None:
                send_fn(make_event(request_id, "voice.state", payload))
                self.broadcast_event("voice.state", payload, exclude_client_id=client_id)

            try:
                loop.call_soon_threadsafe(_send)
            except RuntimeError:
                pass

        try:
            _emit_progress(0, int(spec.get("archive_bytes", wake_mod.VOSK_MODEL_ARCHIVE_BYTES)))
            ok, status = await asyncio.to_thread(
                wake_mod.download_vosk_model,
                target_dir=dest_dir,
                progress_cb=_emit_progress,
                cancel_event=cancel_ev,
                url=str(spec["url"]),
                expected_sha256=str(spec["sha256"]),
            )
            if ok:
                ready_payload = {
                    "state": "idle",
                    "source": "model_download",
                    "model_id": model_id,
                    "vosk_model_ready": True,
                }
                send_fn(make_event(request_id, "voice.state", ready_payload))
                self.broadcast_event("voice.state", ready_payload, exclude_client_id=client_id)
                send_fn(
                    make_response(
                        request_id,
                        {
                            "model_id": model_id,
                            "status": status,
                            "ready": True,
                            "path": str(dest_dir),
                        },
                    )
                )
            else:
                err_payload = {
                    "state": "error",
                    "source": "model_download",
                    "model_id": model_id,
                    "message": status,
                }
                send_fn(make_event(request_id, "voice.state", err_payload))
                self.broadcast_event("voice.state", err_payload, exclude_client_id=client_id)
                non_retryable = status in (
                    "checksum_mismatch",
                    "insecure_url",
                    "insecure_redirect",
                    "missing_checksum",
                    "archive_too_large",
                )
                send_fn(
                    make_error(
                        request_id,
                        "model_download_failed",
                        f"Vosk model download failed: {status}",
                        retryable=not non_retryable,
                    )
                )
        except asyncio.CancelledError:
            cancel_ev.set()
            send_fn(make_error(request_id, "model_download_failed", "Vosk model download failed: cancelled", retryable=True))
        except Exception as exc:
            logger.exception("Vosk model download failed (%s): %s", request_id, exc)
            err_payload = {
                "state": "error",
                "source": "model_download",
                "model_id": model_id,
                "message": str(exc),
            }
            send_fn(make_event(request_id, "voice.state", err_payload))
            send_fn(make_error(request_id, "model_download_failed", str(exc), retryable=True))
        finally:
            if self._active_model_download is not None and self._active_model_download[1] is cancel_ev:
                self._active_model_download = None

    async def _run_piper_download(
        self,
        *,
        client_id: str,
        request_id: str,
        model_id: str,
        models_root: Path,
        cancel_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        from ..voice import piper_tts as piper_mod

        loop = asyncio.get_running_loop()
        last_ts = 0.0
        last_pct = -1

        def _emit_progress(dl_bytes: int, total_bytes: int) -> None:
            nonlocal last_ts, last_pct
            now = time.monotonic()
            total = max(int(total_bytes), 1)
            pct = min(100, int((int(dl_bytes) * 100) / total))
            if pct < 100 and last_pct >= 0 and (now - last_ts) < 0.2 and (pct - last_pct) < 5:
                return
            last_ts = now
            last_pct = pct
            payload = {
                "state": "downloading_model",
                "source": "model_download",
                "model_id": model_id,
                "downloaded_bytes": int(dl_bytes),
                "total_bytes": int(total_bytes),
                "percent": pct,
            }

            def _send() -> None:
                send_fn(make_event(request_id, "voice.state", payload))
                self.broadcast_event("voice.state", payload, exclude_client_id=client_id)

            try:
                loop.call_soon_threadsafe(_send)
            except RuntimeError:
                pass

        try:
            ok, status = await asyncio.to_thread(
                piper_mod.download_piper_pack,
                model_id,
                models_root=models_root,
                progress_cb=_emit_progress,
                cancel_event=cancel_ev,
            )
            if ok:
                piper_st = piper_mod.get_piper_status(models_root)
                ready_payload = {
                    "state": "idle",
                    "source": "model_download",
                    "model_id": model_id,
                    **piper_st,
                }
                send_fn(make_event(request_id, "voice.state", ready_payload))
                self.broadcast_event("voice.state", ready_payload, exclude_client_id=client_id)
                send_fn(
                    make_response(
                        request_id,
                        {
                            "model_id": model_id,
                            "status": status,
                            "ready": True,
                            "path": str(piper_mod.get_piper_dir(models_root)),
                        },
                    )
                )
            else:
                err_payload = {
                    "state": "error",
                    "source": "model_download",
                    "model_id": model_id,
                    "message": status,
                }
                send_fn(make_event(request_id, "voice.state", err_payload))
                self.broadcast_event("voice.state", err_payload, exclude_client_id=client_id)
                send_fn(
                    make_error(
                        request_id,
                        "model_download_failed",
                        f"Piper voice download failed: {status}",
                        retryable=status not in ("insecure_url", "insecure_redirect", "archive_too_large"),
                    )
                )
        except asyncio.CancelledError:
            cancel_ev.set()
            send_fn(make_error(request_id, "model_download_failed", "Piper download cancelled", retryable=True))
        except Exception as exc:
            logger.exception("Piper voice download failed (%s): %s", request_id, exc)
            err_payload = {
                "state": "error",
                "source": "model_download",
                "model_id": model_id,
                "message": str(exc),
            }
            send_fn(make_event(request_id, "voice.state", err_payload))
            self.broadcast_event("voice.state", err_payload, exclude_client_id=client_id)
            send_fn(make_error(request_id, "model_download_failed", str(exc), retryable=True))
        finally:
            if self._active_model_download is not None and self._active_model_download[1] is cancel_ev:
                self._active_model_download = None

    async def _run_voice_capture(
        self,
        *,
        client_id: str,
        request_id: str,
        mode: str,
        stop_ev: threading.Event,
        send_fn: Callable[[dict[str, Any]], bool],
    ) -> None:
        paused_wake_listener: Optional[Any] = None
        ptt_reason = f"ptt:{client_id}"
        try:
            wl = self._wake_listener
            if wl is not None and getattr(wl, "running", False):
                if hasattr(wl, "set_pause_reason"):
                    await asyncio.to_thread(wl.set_pause_reason, ptt_reason, True, True)
                else:
                    await asyncio.to_thread(wl.pause)
                paused_wake_listener = wl

            self.living.emit_avatar_state("listening", text=None)
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "listening", "mode": mode, "source": "ptt", "processing": "local"},
                )
            )
            from ..voice.stt import SpeechRecognizer

            stt = SpeechRecognizer(self.config.voice)
            audio = await asyncio.to_thread(
                stt.record_audio,
                max_duration=6.0,
                silence_timeout=1.3,
                stop_event=stop_ev,
            )

            if audio is None or len(audio) == 0:
                send_fn(
                    make_event(
                        request_id,
                        "voice.state",
                        {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                    )
                )
                send_fn(
                    make_response(
                        request_id,
                        {"text": "", "cancelled": bool(stop_ev.is_set()), "mode": mode},
                    )
                )
                return

            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {
                        "state": "transcribing",
                        "mode": mode,
                        "source": "ptt",
                        "processing": self._stt_processing_mode(),
                    },
                )
            )
            text = await stt.transcribe_audio_array(audio)
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                )
            )
            send_fn(
                make_response(
                    request_id,
                    {"text": (text or "").strip(), "cancelled": False, "mode": mode},
                )
            )
        except asyncio.CancelledError:
            send_fn(
                make_event(
                    request_id,
                    "voice.state",
                    {"state": "idle", "mode": mode, "source": "ptt", "processing": "idle"},
                )
            )
            send_fn(make_response(request_id, {"text": "", "cancelled": True, "mode": mode}))
        except Exception as exc:
            logger.exception("Voice capture failed (%s): %s", request_id, exc)
            send_fn(make_event(request_id, "voice.state", {"state": "error", "source": "ptt", "message": str(exc)}))
            send_fn(make_error(request_id, "voice_capture_failed", str(exc), retryable=True))
        finally:
            target_wl = paused_wake_listener or self._wake_listener
            if target_wl is not None:
                try:
                    if hasattr(target_wl, "set_pause_reason"):
                        target_wl.set_pause_reason(ptt_reason, False, False)
                    elif paused_wake_listener is not None:
                        target_wl.resume()
                except Exception:
                    pass
            self.living.emit_avatar_state("idle", text=None)
            self._active_voice.pop(client_id, None)
