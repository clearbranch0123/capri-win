from __future__ import annotations

import asyncio
import base64
import io
import logging
import os
import shutil
import tempfile
from pathlib import Path
from typing import Optional

from .registry import tool
from ..core.config import load_config
from ..platform.windows import capture_fullscreen_to_file, capture_screen_region_qt

logger = logging.getLogger(__name__)


async def analyze_image_file(
    image_path: str | Path,
    query: str = "",
    config=None,
) -> str:
    """
    Analyze any local image file (screenshot, pasted clipboard image, dropped file)
    using Pillow JPEG compression + Gemini Vision API with Tesseract OCR fallback.
    """
    img_path = Path(image_path)
    if not img_path.exists() or img_path.stat().st_size == 0:
        return "Не удалось прочитать изображение."

    from ..core.attachments import MAX_IMAGE_PIXELS, validate_image_limits
    ok_limits, limit_reason = validate_image_limits(img_path)
    if not ok_limits:
        return f"Изображение отклонено лимитами безопасности: {limit_reason}"

    cfg = config or load_config()
    if not getattr(cfg.vision, "enabled", True):
        return "Просмотр экрана (Vision AI) отключён в настройках Capri."
    vision_provider = (getattr(cfg.vision, "provider", "gemini") or "gemini").strip().lower()
    gemini_key = (
        getattr(cfg.vision, "gemini_api_key", "")
        or os.getenv("GEMINI_API_KEY", "")
        or getattr(cfg.voice, "gemini_api_key", "")
    ).strip()
    user_name = getattr(getattr(cfg, "companion", None), "user_name", "User") or "User"

    try:
        from PIL import Image

        prev_limit = Image.MAX_IMAGE_PIXELS
        Image.MAX_IMAGE_PIXELS = MAX_IMAGE_PIXELS
        try:
            with Image.open(img_path) as im:
                max_dim = getattr(cfg.vision, "max_dimension", 1280)
                im.thumbnail((max_dim, max_dim), Image.Resampling.LANCZOS)
                buf = io.BytesIO()
                im.convert("RGB").save(buf, format="JPEG", quality=getattr(cfg.vision, "jpeg_quality", 80))
                img_b64 = base64.b64encode(buf.getvalue()).decode("utf-8")
        finally:
            Image.MAX_IMAGE_PIXELS = prev_limit
    except Exception as e:
        logger.error(f"Image compression error: {e}")
        return f"Не удалось безопасно обработать изображение: {e}"

    if vision_provider != "ocr" and gemini_key:
        model_name = getattr(cfg.vision, "model", "gemini-3.1-flash-lite") or "gemini-3.1-flash-lite"
        url = f"https://generativelanguage.googleapis.com/v1beta/models/{model_name}:generateContent?key={gemini_key}"

        q_text = query.strip() if query.strip() else "Опиши подробно и лаконично, что изображено: код, ошибки, интерфейс, текст или картинка."
        system_instruction = (
            "Ты — оптический сенсор (зрение) автономного цифрового компаньона Capri на Windows 11. "
            f"Пользователь {user_name} показал тебе изображение. "
            f"Вопрос или фокус внимания: '{q_text}'. "
            "Инструкции к анализу:\n"
            "1. Если виден код или логи терминала — укажи точную ошибку, стек-трейс или причину сбоя.\n"
            "2. Если открыт браузер, приложение или картинка — лаконично опиши ключевую суть.\n"
            "3. Отвечай прямо, информативно, на русском языке, без лишней воды и предисловий."
        )
        payload = {
            "contents": [
                {
                    "parts": [
                        {"text": system_instruction},
                        {"inline_data": {"mime_type": "image/jpeg", "data": img_b64}},
                    ]
                }
            ]
        }
        try:
            import httpx

            async with httpx.AsyncClient(timeout=12.0) as client:
                resp = await client.post(url, json=payload)
                if resp.status_code == 200:
                    data = resp.json()
                    candidates = data.get("candidates", [])
                    if candidates:
                        parts = candidates[0].get("content", {}).get("parts", [])
                        if parts:
                            visual_analysis = parts[0].get("text", "").strip()
                            if visual_analysis:
                                return f"[Оптический сенсор Capri / Vision AI]:\n{visual_analysis}"
                else:
                    from ..core.doctor import redact_sensitive_text
                    logger.warning(f"Gemini Vision API status {resp.status_code}: {redact_sensitive_text(resp.text[:200])}")
        except Exception as e:
            from ..core.doctor import redact_sensitive_text
            logger.warning(f"Gemini Vision call failed: {redact_sensitive_text(str(e), extra_secrets=(gemini_key,))}")

    if shutil.which("tesseract"):
        import subprocess

        tess_proc = await asyncio.create_subprocess_exec(
            "tesseract",
            str(img_path),
            "stdout",
            "-l",
            "rus+eng",
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.DEVNULL,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        stdout, _ = await tess_proc.communicate()
        ocr_text = stdout.decode("utf-8", errors="replace").strip()
        if ocr_text:
            if len(ocr_text) > 3000:
                ocr_text = ocr_text[:3000] + "\n... [текст с изображения обрезан]"
            return f"[Зрение Capri (резервный OCR-режим)]: На изображении обнаружен текст:\n---\n{ocr_text}\n---"

    return "Оптический сенсор не смог распознать изображение (проверь GEMINI_API_KEY или наличие tesseract)."


def capture_screen_region_sync(
    timeout: float = 60.0,
    cancel_event=None,
    parent=None,
) -> tuple[Optional[str], str]:
    """
    Capture a selected screen region using native PySide6 Qt overlay on Windows 11.
    Falls back to fullscreen capture if called without an active Qt GUI thread.
    Returns `(file_path, status)` where status is `'ok' | 'cancelled' | 'error'`.
    """
    if cancel_event is not None and cancel_event.is_set():
        return None, "cancelled"

    try:
        import threading
        from PySide6.QtCore import QThread, QTimer
        from PySide6.QtWidgets import QApplication

        app = QApplication.instance()
        if app is not None and os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            if QThread.currentThread() == app.thread():
                return capture_screen_region_qt(parent=parent)
            # Marshal region selector safely onto the main Qt GUI thread when called from an async worker
            done = threading.Event()
            box: dict[str, tuple[Optional[str], str]] = {}

            def _run_on_gui():
                try:
                    box["res"] = capture_screen_region_qt(parent=parent)
                except Exception:
                    box["res"] = (None, "error")
                finally:
                    done.set()

            QTimer.singleShot(0, app, _run_on_gui)
            if done.wait(timeout=max(5.0, float(timeout))):
                return box.get("res", (None, "error"))
            return None, "cancelled"
    except Exception:
        pass

    # Headless / worker thread fallback: capture full screen cleanly
    with tempfile.NamedTemporaryFile(prefix="capri_screen_", suffix=".png", delete=False) as tmp:
        tmp_img = tmp.name
    if capture_fullscreen_to_file(tmp_img):
        return tmp_img, "ok"
    try:
        os.remove(tmp_img)
    except OSError:
        pass
    return None, "error"


@tool(description="Оптическое зрение (Vision AI). Сделать снимок экрана Windows 11 и проанализировать происходящее: код, ошибки, веб-страницы, окна. query: вопрос к экрану, mode: 'fullscreen'|'select'.")
async def look_at_screen(query: str = "", mode: str = "fullscreen") -> str:
    config = load_config()
    tmp_img: Optional[str] = None

    try:
        if mode == "select":
            tmp_img, status = await asyncio.to_thread(capture_screen_region_sync)
            if status == "cancelled" or not tmp_img:
                return "Выделение области на экране отменено пользователем."
        else:
            with tempfile.NamedTemporaryFile(prefix="capri_look_", suffix=".png", delete=False) as tmp:
                tmp_img = tmp.name
            ok = await asyncio.to_thread(capture_fullscreen_to_file, tmp_img)
            if not ok:
                return "Не удалось захватить изображение экрана."

        if not os.path.exists(tmp_img) or os.path.getsize(tmp_img) == 0:
            return "Не удалось захватить изображение экрана."

        return await analyze_image_file(tmp_img, query=query, config=config)
    except Exception as e:
        return f"Ошибка при взгляде на экран: {e}"
    finally:
        if tmp_img and os.path.exists(tmp_img):
            try:
                os.remove(tmp_img)
            except Exception:
                pass


@tool(description="Прочитать текст с экрана Windows 11 через Vision AI / OCR. mode: 'fullscreen'|'select'.")
async def read_screen(mode: str = "fullscreen") -> str:
    return await look_at_screen(query="Прочитай весь видимый текст на экране", mode=mode)
