"""
CAPRI-WIN // Native Windows 11 Global Push-to-Talk Listener.
Uses Win32 `user32.GetAsyncKeyState` — works globally across all Windows 11 apps
with zero external dependencies and no administrator privileges required.
"""

from __future__ import annotations

import asyncio
import ctypes
import logging
import sys
import threading
import time
from typing import Callable, Optional

from ..ui.client import notify_avatar

logger = logging.getLogger(__name__)

DEFAULT_PTT_KEY = "KEY_RIGHTALT"

_WIN_VK_MAP: dict[str, int] = {
    "KEY_RIGHTALT": 0xA5,    # VK_RMENU
    "KEY_LEFTALT": 0xA4,     # VK_LMENU
    "KEY_RIGHTCTRL": 0xA3,   # VK_RCONTROL
    "KEY_LEFTCTRL": 0xA2,    # VK_LCONTROL
    "KEY_RIGHTSHIFT": 0xA1,  # VK_RSHIFT
    "KEY_LEFTSHIFT": 0xA0,   # VK_LSHIFT
    "KEY_CAPSLOCK": 0x14,    # VK_CAPITAL
    "KEY_SCROLLLOCK": 0x91,  # VK_SCROLL
    "KEY_PAUSE": 0x13,       # VK_PAUSE
    "KEY_INSERT": 0x2D,      # VK_INSERT
    "KEY_GRAVE": 0xC0,       # VK_OEM_3 (`)
    "KEY_SPACE": 0x20,       # VK_SPACE
    "KEY_F1": 0x70,
    "KEY_F2": 0x71,
    "KEY_F3": 0x72,
    "KEY_F4": 0x73,
    "KEY_F5": 0x74,
    "KEY_F6": 0x75,
    "KEY_F7": 0x76,
    "KEY_F8": 0x77,
    "KEY_F9": 0x78,
    "KEY_F10": 0x79,
    "KEY_F11": 0x7A,
    "KEY_F12": 0x7B,
}


class PushToTalkListener:
    """Глобальный слушатель Push-to-Talk для Windows 11 (зажал клавишу — говоришь, отпустил — ответ)."""

    def __init__(
        self,
        key_name: str = DEFAULT_PTT_KEY,
        on_speech_ready: Optional[Callable[[str], None]] = None,
        on_press: Optional[Callable[[], None]] = None,
        stt_instance=None,
        loop: Optional[asyncio.AbstractEventLoop] = None,
        wake_listener=None,
    ):
        self.key_name = self._normalize_key_name(key_name)
        self.vk_code: int = _WIN_VK_MAP.get(self.key_name, _WIN_VK_MAP[DEFAULT_PTT_KEY])
        self.on_speech_ready = on_speech_ready
        self.on_press = on_press
        self.stt = stt_instance
        self.loop = loop
        self.wake_listener = wake_listener

        self.running = False
        self.thread: Optional[threading.Thread] = None
        self.is_key_pressed = False

    def _normalize_key_name(self, name: str) -> str:
        s = (name or DEFAULT_PTT_KEY).upper().strip()
        if not s.startswith("KEY_"):
            s = f"KEY_{s}"
        aliases = {
            "KEY_RIGHT_ALT": "KEY_RIGHTALT",
            "KEY_ALTGR": "KEY_RIGHTALT",
            "KEY_RMENU": "KEY_RIGHTALT",
            "KEY_RIGHT_CTRL": "KEY_RIGHTCTRL",
            "KEY_RCONTROL": "KEY_RIGHTCTRL",
            "KEY_LEFT_ALT": "KEY_LEFTALT",
            "KEY_LMENU": "KEY_LEFTALT",
            "KEY_LEFT_CTRL": "KEY_LEFTCTRL",
            "KEY_LCONTROL": "KEY_LEFTCTRL",
        }
        return aliases.get(s, s)

    def start(self) -> bool:
        if sys.platform != "win32":
            return False
        if self.running and self.thread and self.thread.is_alive():
            return True
        self.running = True
        self.thread = threading.Thread(target=self._run_loop, daemon=True, name="CapriWinPTT")
        self.thread.start()
        return True

    def stop(self):
        self.running = False

    def _run_loop(self):
        user32 = ctypes.windll.user32
        user32.GetAsyncKeyState.argtypes = [ctypes.c_int]
        user32.GetAsyncKeyState.restype = ctypes.c_short
        while self.running:
            try:
                down = bool(user32.GetAsyncKeyState(self.vk_code) & 0x8000)
                if down and not self.is_key_pressed:
                    self.is_key_pressed = True
                    self._handle_press()
                elif not down and self.is_key_pressed:
                    self.is_key_pressed = False
                    self._handle_release()
            except Exception:
                pass
            time.sleep(0.025)

    def _handle_press(self):
        if self.wake_listener:
            try:
                self.wake_listener.pause()
            except Exception:
                pass
        if self.on_press:
            try:
                self.on_press()
            except Exception:
                pass
        if self.stt:
            try:
                self.stt.recorder.start()
            except Exception as exc:
                logger.warning("PTT mic start failed: %s", exc)
        notify_avatar("listening", "● Запись микрофона...")

    def _handle_release(self):
        if self.wake_listener:
            try:
                self.wake_listener.resume()
            except Exception:
                pass
        notify_avatar("thinking", "Распознаю...")
        if not self.stt:
            notify_avatar("idle")
            return

        audio = self.stt.recorder.stop()
        if len(audio) < int(self.stt.sample_rate * 0.35):
            notify_avatar("idle")
            return

        try:
            text = self.stt.transcribe_audio(audio)
            if text and self.on_speech_ready:
                if self.loop and self.loop.is_running():
                    self.loop.call_soon_threadsafe(self.on_speech_ready, text)
                else:
                    self.on_speech_ready(text)
            else:
                notify_avatar("idle")
        except Exception as exc:
            logger.warning("PTT transcribe error: %s", exc)
            notify_avatar("idle")
