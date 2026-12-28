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
from ..platform.windows import capture_fullscreen_to_file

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

    last_vision_error = ""
    if vision_provider != "ocr" and gemini_key:
        primary_model = (getattr(cfg.vision, "model", "gemini-2.5-flash") or "gemini-2.5-flash").strip()
        candidate_models: list[str] = []
        for m in (primary_model, "gemini-2.5-flash", "gemini-2.5-flash-lite", "gemini-2.0-flash"):
            if m and m not in candidate_models:
                candidate_models.append(m)

        ui_lang = str(getattr(getattr(cfg, "ui", None), "language", "ru") or "ru").strip().lower()
        is_en = ui_lang.startswith("en")
        if is_en:
            q_text = query.strip() if query.strip() else "Describe clearly and concisely what is shown: code, errors, UI, text, or image content."
            system_instruction = (
                "You are the optical sensor (vision) of the autonomous Windows 11 desktop AI companion Capri. "
                f"User {user_name} showed you an image. "
                f"Focus or question: '{q_text}'. "
                "Analysis rules:\n"
                "1. If code or terminal logs are visible — identify the exact error, stack trace, or root cause.\n"
                "2. If a browser, app, or artwork is shown — concisely summarize the key content.\n"
                "3. Reply directly and informatively in English without filler preambles."
            )
            tag_header = "[Capri Optical Sensor / Vision AI]:"
        else:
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
            tag_header = "[Оптический сенсор Capri / Vision AI]:"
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
        headers = {"x-goog-api-key": gemini_key}

        import time
        import httpx
        from ..core.doctor import redact_sensitive_text

        deadline = time.monotonic() + 45.0
        async with httpx.AsyncClient(timeout=httpx.Timeout(25.0, connect=8.0)) as client:
            for model_name in candidate_models:
                remaining = deadline - time.monotonic()
                if remaining <= 2.0:
                    break
                url = f"https://generativelanguage.googleapis.com/v1beta/models/{model_name}:generateContent"
                try:
                    resp = await client.post(
                        url,
                        headers=headers,
                        json=payload,
                        timeout=httpx.Timeout(min(25.0, remaining), connect=min(8.0, remaining)),
                    )
                    if resp.status_code == 200:
                        data = resp.json()
                        candidates = data.get("candidates") or []
                        if candidates:
                            parts = (candidates[0].get("content") or {}).get("parts") or []
                            # Ignore Gemini 2.5/3.x internal thinking parts if visible text parts are present
                            visible_texts = [
                                str(p.get("text", "")).strip()
                                for p in parts
                                if isinstance(p, dict) and not p.get("thought") and str(p.get("text", "")).strip()
                            ]
                            if not visible_texts:
                                visible_texts = [
                                    str(p.get("text", "")).strip()
                                    for p in parts
                                    if isinstance(p, dict) and str(p.get("text", "")).strip()
                                ]
                            visual_analysis = "\n".join(visible_texts).strip()
                            if visual_analysis:
                                return f"{tag_header}\n{visual_analysis}"
                        last_vision_error = f"{model_name}: пустой ответ API"
                    else:
                        snippet = redact_sensitive_text(resp.text[:160], extra_secrets=(gemini_key,))
                        last_vision_error = f"{model_name}: HTTP {resp.status_code}"
                        logger.warning(f"Gemini Vision API ({model_name}) status {resp.status_code}: {snippet}")
                        # Do not burn retries on invalid request or invalid/forbidden API key (400/401/403).
                        # On 429 (per-model RPM/RPD quota), allow falling through to the next model in the chain.
                        if resp.status_code in (400, 401, 403):
                            break
                except Exception as e:
                    err_clean = redact_sensitive_text(str(e), extra_secrets=(gemini_key,))
                    last_vision_error = f"{model_name}: {type(e).__name__}"
                    logger.warning(f"Gemini Vision call ({model_name}) failed: {err_clean}")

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

    if last_vision_error:
        return f"Оптический сенсор не смог распознать изображение ({last_vision_error}). Проверь GEMINI_API_KEY или сеть."
    return "Оптический сенсор не смог распознать изображение (проверь GEMINI_API_KEY или наличие tesseract)."


def capture_screen_region_sync(
    timeout: float = 60.0,
    cancel_event=None,
    parent=None,
) -> tuple[Optional[str], str]:
    """
    Capture the fullscreen desktop cleanly in headless Python Brain mode via Pillow ImageGrab.
    Interactive region snipping is performed by the .NET 10 WPF Desktop Host (`RegionCaptureWindow`)
    before sending the captured image as an attachment.
    Returns `(file_path, status)` where status is `'ok' | 'cancelled' | 'error'`.
    """
    if cancel_event is not None and cancel_event.is_set():
        return None, "cancelled"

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
