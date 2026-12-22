"""CAPRI-WIN // Zero-Qt IPC client and lightweight UI localization helpers."""

from __future__ import annotations

from .client import (
    notify_avatar,
    notify_avatar_audio_level,
    notify_avatar_locomotion,
    send_avatar_control,
    set_avatar_mode,
)
from .i18n import is_english_ui, resolve_ui_lang, tr_ui

__all__ = [
    "is_english_ui",
    "notify_avatar",
    "notify_avatar_audio_level",
    "notify_avatar_locomotion",
    "resolve_ui_lang",
    "send_avatar_control",
    "set_avatar_mode",
    "tr_ui",
]
