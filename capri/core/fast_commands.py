"""
CAPRI-WIN // Zero-LLM Fast Commands Router.

Executes obvious, unambiguous desktop/media/window/avatar commands locally
in ~10ms without spending LLM tokens or requiring network/API access.
All matched commands still execute through `registry.execute(..., policy_engine=...)`
so security policies and user approvals are strictly enforced.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Any, Optional


@dataclass(frozen=True)
class FastCommandMatch:
    tool_name: str
    args: dict[str, Any]
    reply_ru: str
    reply_en: str
    prefer_tool_output: bool = False


_WAKE_PREFIX_RE = re.compile(
    r"^(?:(?:эй|хей|привет|пожалуйста|плиз|hey|hi|please)\s+)*"
    r"(?:(?:капри|capri)[\s,!.:;-]+)?"
    r"(?:(?:пожалуйста|плиз|please)\s+)?",
    re.IGNORECASE,
)

_TRAILING_PUNCT_RE = re.compile(r"[\s.!…]+$")

_MULTI_CLAUSE_RE = re.compile(
    r"(?:\s+(?:и|потом|затем|а\s+также|а\s+ещё|а\s+еще|чтобы|потому\s+что|and|then|also|because|while)\s+|[,;?\n])",
    re.IGNORECASE,
)

_ATTACHMENT_MARKER_RE = re.compile(
    r"(\[вложения|\[user\s+attached|\[attached|https?://|www\.|[a-z]:\\)",
    re.IGNORECASE,
)

_FILE_EXT_RE = re.compile(
    r"\.(?:txt|md|pdf|docx?|xlsx?|csv|json|yaml|yml|py|cs|rs|js|ts|png|jpe?g|webp|zip|rar|7z|mp3|mp4|wav)$",
    re.IGNORECASE,
)

# Exact-phrase tables (normalized lowercase)
_MEDIA_EXACT: dict[str, tuple[str, str, str]] = {
    # Pause
    "пауза": ("pause", "Поставила на паузу.", "Paused playback."),
    "паузу": ("pause", "Поставила на паузу.", "Paused playback."),
    "поставь на паузу": ("pause", "Поставила на паузу.", "Paused playback."),
    "на паузу": ("pause", "Поставила на паузу.", "Paused playback."),
    "стоп музыка": ("pause", "Остановила воспроизведение.", "Paused playback."),
    "останови музыку": ("pause", "Остановила воспроизведение.", "Paused playback."),
    "выключи музыку": ("pause", "Остановила воспроизведение.", "Paused playback."),
    "pause": ("pause", "Поставила на паузу.", "Paused playback."),
    "pause music": ("pause", "Поставила на паузу.", "Paused playback."),
    "stop music": ("pause", "Остановила воспроизведение.", "Paused playback."),
    # Play / Resume
    "играй": ("play", "Продолжила воспроизведение.", "Resumed playback."),
    "продолжи": ("play", "Продолжила воспроизведение.", "Resumed playback."),
    "продолжи музыку": ("play", "Продолжила воспроизведение.", "Resumed playback."),
    "включи музыку": ("play", "Включила воспроизведение.", "Resumed playback."),
    "сними с паузы": ("play", "Сняла с паузы.", "Resumed playback."),
    "play": ("play", "Включила воспроизведение.", "Resumed playback."),
    "resume": ("play", "Продолжила воспроизведение.", "Resumed playback."),
    "resume music": ("play", "Продолжила воспроизведение.", "Resumed playback."),
    "play music": ("play", "Включила воспроизведение.", "Resumed playback."),
    # Next
    "следующий трек": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "след трек": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "следующая песня": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "скип": ("next", "Скипнула трек.", "Skipped to the next track."),
    "скипни": ("next", "Скипнула трек.", "Skipped to the next track."),
    "скипни трек": ("next", "Скипнула трек.", "Skipped to the next track."),
    "next": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "next track": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "next song": ("next", "Переключила на следующий трек.", "Skipped to the next track."),
    "skip": ("next", "Скипнула трек.", "Skipped to the next track."),
    "skip track": ("next", "Скипнула трек.", "Skipped to the next track."),
    "skip song": ("next", "Скипнула трек.", "Skipped to the next track."),
    # Previous
    "предыдущий трек": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "пред трек": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "предыдущая песня": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "previous": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "previous track": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "previous song": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
    "prev": ("previous", "Вернула предыдущий трек.", "Went back to the previous track."),
}

_VOLUME_EXACT: dict[str, tuple[str, str, str]] = {
    "тише": ("-15%", "Сделала потише.", "Turned the volume down."),
    "потише": ("-15%", "Сделала потише.", "Turned the volume down."),
    "сделай тише": ("-15%", "Сделала потише.", "Turned the volume down."),
    "сделай потише": ("-15%", "Сделала потише.", "Turned the volume down."),
    "убавь звук": ("-15%", "Убавила звук.", "Turned the volume down."),
    "убавь громкость": ("-15%", "Убавила громкость.", "Turned the volume down."),
    "quieter": ("-15%", "Сделала потише.", "Turned the volume down."),
    "volume down": ("-15%", "Сделала потише.", "Turned the volume down."),
    "lower volume": ("-15%", "Сделала потише.", "Turned the volume down."),
    "громче": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "погромче": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "сделай громче": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "сделай погромче": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "прибавь звук": ("+15%", "Прибавила звук.", "Turned the volume up."),
    "прибавь громкость": ("+15%", "Прибавила громкость.", "Turned the volume up."),
    "louder": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "volume up": ("+15%", "Сделала погромче.", "Turned the volume up."),
    "выключи звук": ("mute", "Выключила звук.", "Muted system audio."),
    "убери звук": ("mute", "Выключила звук.", "Muted system audio."),
    "без звука": ("mute", "Выключила звук.", "Muted system audio."),
    "мут": ("mute", "Выключила звук.", "Muted system audio."),
    "замуть": ("mute", "Выключила звук.", "Muted system audio."),
    "mute": ("mute", "Выключила звук.", "Muted system audio."),
    "включи звук": ("unmute", "Вернула звук.", "Unmuted system audio."),
    "верни звук": ("unmute", "Вернула звук.", "Unmuted system audio."),
    "размуть": ("unmute", "Вернула звук.", "Unmuted system audio."),
    "анмут": ("unmute", "Вернула звук.", "Unmuted system audio."),
    "unmute": ("unmute", "Вернула звук.", "Unmuted system audio."),
}

_WINDOW_EXACT: dict[str, tuple[str, str, str]] = {
    "сверни окно": ("minimize", "Свернула активное окно.", "Minimized the active window."),
    "свернуть окно": ("minimize", "Свернула активное окно.", "Minimized the active window."),
    "minimize": ("minimize", "Свернула активное окно.", "Minimized the active window."),
    "minimise": ("minimize", "Свернула активное окно.", "Minimized the active window."),
    "minimize window": ("minimize", "Свернула активное окно.", "Minimized the active window."),
    "разверни окно": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "развернуть окно": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "окно на весь экран": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "maximize": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "maximise": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "maximize window": ("maximize", "Развернула активное окно.", "Maximized the active window."),
    "окно влево": ("snap-left", "Прилепила окно к левому краю.", "Snapped the window left."),
    "прилепи влево": ("snap-left", "Прилепила окно к левому краю.", "Snapped the window left."),
    "прилепи окно влево": ("snap-left", "Прилепила окно к левому краю.", "Snapped the window left."),
    "snap left": ("snap-left", "Прилепила окно к левому краю.", "Snapped the window left."),
    "окно вправо": ("snap-right", "Прилепила окно к правому краю.", "Snapped the window right."),
    "прилепи вправо": ("snap-right", "Прилепила окно к правому краю.", "Snapped the window right."),
    "прилепи окно вправо": ("snap-right", "Прилепила окно к правому краю.", "Snapped the window right."),
    "snap right": ("snap-right", "Прилепила окно к правому краю.", "Snapped the window right."),
    "покажи рабочий стол": ("show-desktop", "Показала рабочий стол.", "Showing the desktop."),
    "рабочий стол": ("show-desktop", "Показала рабочий стол.", "Showing the desktop."),
    "сверни всё": ("show-desktop", "Свернула все окна.", "Showing the desktop."),
    "сверни все": ("show-desktop", "Свернула все окна.", "Showing the desktop."),
    "show desktop": ("show-desktop", "Показала рабочий стол.", "Showing the desktop."),
}

_AVATAR_EXACT: dict[str, tuple[str, str, str]] = {
    "иди сюда": ("come", "Иду к тебе.", "Coming over."),
    "ко мне": ("come", "Иду к тебе.", "Coming over."),
    "подойди": ("come", "Подхожу.", "Coming over."),
    "подойди сюда": ("come", "Подхожу.", "Coming over."),
    "come here": ("come", "Иду к тебе.", "Coming over."),
    "на базу": ("home", "Возвращаюсь на базу.", "Heading back to base."),
    "домой": ("home", "Возвращаюсь на базу.", "Heading back to base."),
    "в угол": ("home", "Ухожу на базу.", "Heading back to base."),
    "go home": ("home", "Возвращаюсь на базу.", "Heading back to base."),
    "сядь на окно": ("teleport", "Прыгаю на окно.", "Hopping onto the window."),
    "на окно": ("teleport", "Прыгаю на окно.", "Hopping onto the window."),
    "прыгни на окно": ("teleport", "Прыгаю на окно.", "Hopping onto the window."),
    "sit on window": ("teleport", "Прыгаю на окно.", "Hopping onto the window."),
    "стой тут": ("stay", "Закрепилась на месте.", "Staying right here."),
    "стой на месте": ("stay", "Закрепилась на месте.", "Staying right here."),
    "замри": ("stay", "Закрепилась на месте.", "Staying right here."),
    "не двигайся": ("stay", "Закрепилась на месте.", "Staying right here."),
    "stay here": ("stay", "Закрепилась на месте.", "Staying right here."),
    "stay": ("stay", "Закрепилась на месте.", "Staying right here."),
    "выгляни": ("peek", "Переключила режим выглядывания.", "Toggled peek mode."),
    "peek": ("peek", "Переключила режим выглядывания.", "Toggled peek mode."),
}

_SET_VOLUME_RE = re.compile(
    r"^(?:(?:поставь|сделай|установи|set)\s+)?(?:громкость|звук|volume)\s+(?:на\s+|to\s+)?(\d{1,3})\s*%?$",
    re.IGNORECASE,
)

_SET_BRIGHTNESS_RE = re.compile(
    r"^(?:(?:поставь|сделай|установи|set)\s+)?(?:яркость|brightness)\s+(?:на\s+|to\s+)?(\d{1,3})\s*%?$",
    re.IGNORECASE,
)

_OPEN_APP_RE = re.compile(
    r"^(?:открой|запусти|open|launch)\s+(.+)$",
    re.IGNORECASE,
)

_CLOSE_APP_RE = re.compile(
    r"^(?:закрой|выключи|close|kill)\s+(.+)$",
    re.IGNORECASE,
)

_FOCUS_APP_RE = re.compile(
    r"^(?:переключись\s+на|перейди\s+в|покажи\s+окно|switch\s+to|focus)\s+(.+)$",
    re.IGNORECASE,
)

# Targets / tokens that should NOT be hijacked by open_app / close_app fast-path
_NON_APP_WORDS = {
    "окно", "окна", "window", "windows", "вкладку", "вкладки", "tab", "tabs",
    "файл", "файлы", "file", "files", "папку", "папки", "folder", "folders",
    "сайт", "site", "ссылку", "link", "чат", "chat", "глаза", "eyes",
    "рот", "дверь", "секрет", "тайну", "это", "этот", "эта", "эти", "его",
    "её", "ее", "их", "все", "всё", "all", "this", "that", "these", "my",
    "звук", "sound", "музыку", "music", "пк", "комп", "компьютер", "pc",
    "computer", "монитор", "экран", "screen", "через", "минут", "секунд",
}


def _is_valid_app_target(target: str) -> bool:
    t = target.strip().strip("\"'«»")
    if not t or len(t) > 32:
        return False
    words = t.split()
    if len(words) > 3:
        return False
    low = t.lower()
    if any(w.lower() in _NON_APP_WORDS for w in words):
        return False
    if _FILE_EXT_RE.search(low) or "/" in t or "\\" in t or "." in t:
        return False
    return True


def match_fast_command(user_message: str) -> Optional[FastCommandMatch]:
    """
    Match an unambiguous short desktop/media/window/avatar command for zero-LLM execution.
    Returns `None` for any normal conversation, question, multi-step request, or attachment turn.
    """
    if not isinstance(user_message, str):
        return None
    raw = user_message.strip()
    if not raw or len(raw) > 72:
        return None
    if _ATTACHMENT_MARKER_RE.search(raw):
        return None

    cleaned = _WAKE_PREFIX_RE.sub("", raw)
    cleaned = _TRAILING_PUNCT_RE.sub("", cleaned).strip()
    if not cleaned:
        return None
    if _MULTI_CLAUSE_RE.search(cleaned):
        return None
    norm = re.sub(r"\s+", " ", cleaned.lower())

    # 1. Exact media controls
    if norm in _MEDIA_EXACT:
        act, ru, en = _MEDIA_EXACT[norm]
        return FastCommandMatch("media_control", {"action": act}, ru, en)

    # 2. Exact volume controls
    if norm in _VOLUME_EXACT:
        lvl, ru, en = _VOLUME_EXACT[norm]
        return FastCommandMatch("set_volume", {"level": lvl}, ru, en, prefer_tool_output=True)

    if norm in ("громкость", "какая громкость", "уровень громкости", "volume"):
        return FastCommandMatch("get_volume", {}, "", "", prefer_tool_output=True)

    # 3. Exact numeric volume / brightness
    m_vol = _SET_VOLUME_RE.match(norm)
    if m_vol:
        pct = max(0, min(100, int(m_vol.group(1))))
        return FastCommandMatch(
            "set_volume",
            {"level": f"{pct}%"},
            f"Поставила громкость на {pct}%.",
            f"Set volume to {pct}%.",
            prefer_tool_output=True,
        )

    m_br = _SET_BRIGHTNESS_RE.match(norm)
    if m_br:
        pct = max(0, min(100, int(m_br.group(1))))
        return FastCommandMatch(
            "set_brightness",
            {"level": pct},
            f"Поставила яркость на {pct}%.",
            f"Set brightness to {pct}%.",
            prefer_tool_output=True,
        )

    # 4. Exact active window actions
    if norm in _WINDOW_EXACT:
        act, ru, en = _WINDOW_EXACT[norm]
        return FastCommandMatch("window_action", {"action": act}, ru, en)

    # 5. Exact avatar locomotion
    if norm in _AVATAR_EXACT:
        act, ru, en = _AVATAR_EXACT[norm]
        return FastCommandMatch("capri_locomotion", {"action": act}, ru, en)

    # 6. Open / close / focus app (strictly 1-3 words, non-file, non-URL)
    m_open = _OPEN_APP_RE.match(cleaned)
    if m_open:
        target = m_open.group(1).strip().strip("\"'«»")
        if _is_valid_app_target(target):
            return FastCommandMatch(
                "open_app",
                {"app_name": target},
                f"Открываю {target}.",
                f"Opening {target}.",
                prefer_tool_output=True,
            )

    m_close = _CLOSE_APP_RE.match(cleaned)
    if m_close:
        target = m_close.group(1).strip().strip("\"'«»")
        if _is_valid_app_target(target):
            return FastCommandMatch(
                "close_app",
                {"target": target},
                f"Закрываю {target}.",
                f"Closing {target}.",
                prefer_tool_output=True,
            )

    m_focus = _FOCUS_APP_RE.match(cleaned)
    if m_focus:
        target = m_focus.group(1).strip().strip("\"'«»")
        if _is_valid_app_target(target):
            return FastCommandMatch(
                "focus_window",
                {"target": target},
                f"Переключаюсь на {target}.",
                f"Switching to {target}.",
                prefer_tool_output=True,
            )

    return None
