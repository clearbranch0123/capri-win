"""
CAPRI-WIN // Editable Care Check-Ins (`%APPDATA%\\Capri\\check_ins.md`).

Gentle, non-spammy wellbeing reminders (water, 20-20-20 eyes, stretch, late night)
whose lines live in a plain Markdown file the user can freely customize or clear
to silence any category. Respects Quiet/Focus modes, Game Mode, and proactive_enabled.
"""

from __future__ import annotations

import random
import time
from pathlib import Path
from typing import Optional

from .config import get_user_config_dir

DEFAULT_CHECKINS_RU = """# Чек-ины заботы Капри

Редактируй строки со знаком `-` под любым заголовком, чтобы менять реплики Капри.
Удали все строки под заголовком, чтобы полностью отключить этот тип напоминаний.
Файл хранится локально на твоём ПК.

## Water
- Сделай пару глотков воды. Я пока присмотрю за рабочим столом.
- Водный пит-стоп — мозг на сухую работает хуже.

## Eyes
- Отведи взгляд от монитора на 20 секунд вдаль. Глаза скажут спасибо.
- Мини-пауза для глаз — посмотри куда-нибудь подальше экрана.

## Stretch
- Разомни спину и плечи — сидишь уже прилично.
- Потянись на полминутки, я никуда не убегу.

## Late Night
- Уже глубокая ночь. Может, пора закругляться и спать?
"""

DEFAULT_CHECKINS_EN = """# Capri Care Check-Ins

Edit the `-` bullet lines under any heading to customize what Capri says.
Remove all bullets under a heading to silence that check-in category.
This file stays strictly local on your PC.

## Water
- Take a quick sip of water. I'll guard your desktop.
- Hydration check — don't run that brain on empty.

## Eyes
- Give your eyes 20 seconds looking at something far away.
- Quick 20-second eye break — I'll still be right here when you look back.

## Stretch
- Unfold your shoulders and stretch for a moment.
- Quick stretch break — your back will thank you later.

## Late Night
- It's getting really late. Might be time to call it a night.
"""

_CATEGORY_INTERVALS_SEC: dict[str, float] = {
    "water": 60 * 60.0,
    "eyes": 35 * 60.0,
    "stretch": 90 * 60.0,
    "late night": 4 * 3600.0,
}

_GLOBAL_MIN_GAP_SEC = 20 * 60.0


def parse_checkins_markdown(text: str) -> dict[str, list[str]]:
    sections: dict[str, list[str]] = {}
    current: Optional[str] = None
    for raw in text.splitlines():
        line = raw.strip()
        if line.startswith("## "):
            current = line[3:].strip().lower()
            sections.setdefault(current, [])
        elif current is not None and line.startswith("- "):
            phrase = line[2:].strip()
            if phrase:
                sections[current].append(phrase)
    return sections


class CareCheckInEngine:
    """Lightweight state machine for editable care check-ins."""

    def __init__(self, checkins_path: Optional[Path] = None, language: str = "ru", started_at: Optional[float] = None):
        self.path = checkins_path or (get_user_config_dir() / "check_ins.md")
        self.language = (language or "ru").strip().lower()
        now = started_at if started_at is not None else time.time()
        self._last_global_at: float = now
        self._last_by_cat: dict[str, float] = {k: now for k in _CATEGORY_INTERVALS_SEC}
        # Allow Late Night to trigger after ~1h if the user launches Capri after 01:00 AM
        self._last_by_cat["late night"] = now - (3 * 3600.0)
        self._cached_mtime: float = -1.0
        self._sections: dict[str, list[str]] = {}

    def ensure_default_file(self) -> None:
        is_en = (self.language or "ru").strip().lower().startswith("en")
        target = DEFAULT_CHECKINS_EN if is_en else DEFAULT_CHECKINS_RU
        other = DEFAULT_CHECKINS_RU if is_en else DEFAULT_CHECKINS_EN
        if self.path.exists():
            try:
                existing = self.path.read_text(encoding="utf-8-sig")
                if existing.strip() == other.strip():
                    self.path.write_text(target, encoding="utf-8")
                    self._cached_mtime = -1.0
            except OSError:
                pass
            return
        try:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            self.path.write_text(target, encoding="utf-8")
            self._cached_mtime = -1.0
        except OSError:
            pass

    def reload_if_changed(self) -> dict[str, list[str]]:
        self.ensure_default_file()
        try:
            st = self.path.stat()
            if st.st_mtime != self._cached_mtime:
                self._sections = parse_checkins_markdown(self.path.read_text(encoding="utf-8-sig"))
                self._cached_mtime = st.st_mtime
        except OSError:
            pass
        return self._sections

    def poll(
        self,
        *,
        now: Optional[float] = None,
        local_hour: Optional[int] = None,
        companion_mode: str = "normal",
        proactive_enabled: bool = True,
        game_mode_active: bool = False,
    ) -> Optional[tuple[str, str]]:
        """Return `(category, phrase)` if a care check-in is due, else `None`."""
        if not proactive_enabled or game_mode_active:
            return None
        mode = (companion_mode or "normal").strip().lower()
        if mode in ("quiet", "focus"):
            return None

        ts = now if now is not None else time.time()
        if (ts - self._last_global_at) < _GLOBAL_MIN_GAP_SEC:
            return None

        sections = self.reload_if_changed()
        hour = local_hour if local_hour is not None else time.localtime(ts).tm_hour

        # Priority order: Late Night (01:00..04:59) -> Stretch -> Water -> Eyes
        candidates: list[str] = []
        if 1 <= hour <= 4:
            candidates.append("late night")
        candidates.extend(["stretch", "water", "eyes"])

        for cat in candidates:
            phrases = sections.get(cat)
            if not phrases:
                continue
            interval = _CATEGORY_INTERVALS_SEC.get(cat, 3600.0)
            last_t = self._last_by_cat.get(cat, 0.0)
            if (ts - last_t) >= interval:
                self._last_by_cat[cat] = ts
                self._last_global_at = ts
                return cat, random.choice(phrases)

        return None
