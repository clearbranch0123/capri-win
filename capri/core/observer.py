from __future__ import annotations

import asyncio
import logging
import random
import time
from typing import TYPE_CHECKING, Optional

from ..platform.windows import desktop_backend, detect_game_mode, is_screen_locked as _win_is_screen_locked
from ..ui.client import notify_avatar

if TYPE_CHECKING:
    from .agent import CapriAgent
    from .emotions import EmotionEngine

logger = logging.getLogger(__name__)


async def is_screen_locked() -> bool:
    """Проверяет, заблокирован ли экран Windows 11 (LockApp / secure desktop)."""
    try:
        return await asyncio.to_thread(_win_is_screen_locked)
    except Exception:
        return False


async def is_call_active() -> bool:
    """Проверяет, идёт ли сейчас активный звонок (по заголовкам окон Discord/Zoom/Teams/Telegram)."""
    try:
        windows = await desktop_backend.async_list_windows()
        call_markers = ("call", "звонок", "meeting", "созвон", "voice connected", "zoom meeting")
        call_apps = ("discord", "telegram", "zoom", "teams", "ms-teams", "skype")
        for w in windows:
            app = str(w.get("app_id") or "").lower()
            title = str(w.get("title") or "").lower()
            if any(a in app for a in call_apps) and any(m in title for m in call_markers):
                return True
        return False
    except Exception:
        return False


class DesktopObserver:
    """
    Фоновый наблюдатель за рабочим столом Windows 11 с режимами NORMAL, FOCUS, QUIET, OFF.
    Автоматически глушится при заблокированном экране, звонках и в Game Mode.
    """

    def __init__(self, agent: CapriAgent, emotions: EmotionEngine, mode: str = "normal"):
        self.agent = agent
        self.emotions = emotions
        self.mode = mode.lower().strip()  # 'normal', 'focus', 'quiet', 'off'
        self.task: Optional[asyncio.Task] = None
        self.last_comment_time: float = 0.0
        self.last_seen_app: str = ""
        self.last_seen_title: str = ""
        self.game_mode_enabled: bool = True
        self.game_mode_active: bool = False

        self.cooldown_normal: float = 380.0
        self.cooldown_quiet: float = 180.0

    def set_mode(self, mode: str) -> str:
        mode_clean = mode.lower().strip()
        if mode_clean in ("normal", "default"):
            self.mode = "normal"
            self.start()
            return "Режим Observer: NORMAL (сбалансированные редкие комментарии)."
        elif mode_clean in ("focus", "work", "coding"):
            self.mode = "focus"
            return "Режим Observer: FOCUS (полная тишина, никаких комментариев во время работы)."
        elif mode_clean in ("quiet", "silent"):
            self.mode = "quiet"
            self.start()
            return "Режим Observer: QUIET (только визуальные реакции на аватаре, без голоса)."
        elif mode_clean in ("off", "stop", "disabled"):
            self.mode = "off"
            self.stop()
            return "Режим Observer: OFF (наблюдатель полностью выключен)."
        return f"Неизвестный режим '{mode}'. Доступны: normal, focus, quiet, off."

    def start(self):
        if self.mode == "off":
            return
        if self.task is None or self.task.done():
            self.task = asyncio.create_task(self._poll_windows_loop())

    def stop(self):
        if self.task:
            self.task.cancel()
            self.task = None

    async def _poll_windows_loop(self):
        while self.mode != "off":
            try:
                fw = await asyncio.to_thread(desktop_backend.get_focused_window)
                if fw:
                    await self._handle_focused_window(
                        str(fw.get("app_id") or ""),
                        str(fw.get("title") or ""),
                        is_fullscreen=bool(fw.get("is_fullscreen", False)),
                    )
            except asyncio.CancelledError:
                break
            except Exception as e:
                logger.debug(f"Windows observer loop error: {e}")
            await asyncio.sleep(1.8)

    async def _handle_focused_window(self, app_id: str, title: str, is_fullscreen: bool = False):
        if self.mode == "focus":
            return

        if not app_id or app_id.lower() in ("capri-avatar", "capri-cyberdeck", "capri-win"):
            return

        if self.game_mode_enabled:
            gm = await asyncio.to_thread(detect_game_mode)
            self.game_mode_active = gm.active
            if gm.active:
                return
        else:
            self.game_mode_active = False

        if app_id == self.last_seen_app and title == self.last_seen_title:
            return

        self.last_seen_app = app_id
        self.last_seen_title = title

        if await is_screen_locked():
            return
        if await is_call_active():
            return

        now = time.time()
        cd = self.cooldown_quiet if self.mode == "quiet" else self.cooldown_normal
        if now - self.last_comment_time < cd:
            return

        chance = 0.25 if self.mode == "normal" else 0.40
        if random.random() > chance:
            return

        interesting_apps = (
            "firefox", "chrome", "msedge", "spotify", "blender", "steam", "telegram",
            "discord", "code", "explorer", "obs", "vlc", "mpv", "windowsterminal",
        )
        if not any(app in app_id.lower() or app in title.lower() for app in interesting_apps):
            return

        self.last_comment_time = now
        await self._trigger_reaction(app_id, title)

    async def _trigger_reaction(self, app_id: str, title: str):
        """Реакция на смену окна в зависимости от режима QUIET или NORMAL."""
        notify_avatar("playful", f"👀 {app_id}")

        if self.mode == "quiet":
            return

        try:
            user_name = getattr(self.agent.config.companion, "user_name", "User") or "User"
            prompt = (
                f"Пользователь {user_name} только что открыл окно '{app_id}' (заголовок: '{title}'). "
                f"Твоё текущее настроение: {self.emotions.mood}, доверие: {self.emotions.trust}/100. "
                "Сделай одну очень короткую (1 предложение), меткую и живую реплику/подкол/наблюдение. "
                "Без дежурных фраз и без шаблонных вопросов."
            )

            messages = [
                {"role": "system", "content": self.agent.system_prompt + self.emotions.get_prompt_context(user_name=user_name)},
                {"role": "user", "content": prompt},
            ]

            client = self.agent._get_client()
            resp = await client.chat.completions.create(
                model=self.agent.config.llm.model,
                messages=messages,
                temperature=0.8,
                max_tokens=160,
            )

            from .agent import parse_and_strip_appraisal
            raw_content = resp.choices[0].message.content or ""
            _, clean_comment = parse_and_strip_appraisal(raw_content)
            comment = clean_comment.strip().strip('"«»')
            if not comment:
                return

            print(f"\n[Капри (Заметила)] > {comment}\n{user_name} > ", end="", flush=True)

            if self.agent.config.voice.tts_enabled:
                await self.agent.tts.speak(comment)
            else:
                notify_avatar("idle")

        except Exception as e:
            logger.debug(f"Error in ambient reaction: {e}")
