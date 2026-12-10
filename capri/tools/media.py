from __future__ import annotations

from .registry import tool
from ..platform.windows import control_smtc


@tool(description="Управление медиаплеерами Windows 11 через SMTC (Spotify, браузер, Яндекс Музыка, VLC). action: 'play', 'pause', 'stop', 'play-pause', 'next', 'previous', 'status'. player: опционально.")
async def media_control(action: str, player: str = "", **kwargs) -> str:
    _ok, msg = await control_smtc(action, player=player)
    return msg
