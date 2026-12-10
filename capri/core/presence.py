"""
CAPRI-WIN // Desktop Presence Engine (Windows 11 Native).
Zero-Qt, pure & unit-testable detection layer for:
- Windows SMTC media playback (Spotify, browsers, Yandex Music, VLC, mpv, etc.)
- Native Windows Game Mode / Power Saver (`SHQueryUserNotificationState` + fullscreen + active games)
- Deterministic automatic avatar pose state machine (`perch_music`, `perch`, `sleep`, `normal`)
"""

from __future__ import annotations

from typing import Optional

from ..platform.windows import (
    GameModeState,
    MediaPlaybackState,
    _NON_GAME_APPS,
    desktop_backend,
    detect_game_mode,
    is_windows_game_window,
    query_smtc_playback,
)

# Compatibility alias for existing callers/tests
is_game_window = is_windows_game_window
query_mpris_playback = query_smtc_playback


def evaluate_game_mode(
    focused_window: Optional[dict],
    manual_override: Optional[bool] = None,
    screen_size: Optional[tuple[int, int]] = None,
) -> GameModeState:
    """
    Determine whether Game Mode / Power Saver should be active from a focused window snapshot.
    - `manual_override=True`  -> forced ON
    - `manual_override=False` -> forced OFF
    - `manual_override=None`  -> automatic based on fullscreen or Windows game executable
    """
    if manual_override is True:
        return GameModeState(active=True, reason="manual_override")
    if manual_override is False:
        return GameModeState(active=False, reason="manual_off")

    if not focused_window or not isinstance(focused_window, dict):
        return GameModeState(active=False)

    app_id = str(focused_window.get("app_id") or "").strip()
    title = str(focused_window.get("title") or "").strip()
    exe_path = str(focused_window.get("exe_path") or "").strip()
    is_fs = bool(focused_window.get("is_fullscreen", False))
    if not is_fs and screen_size:
        layout = focused_window.get("layout")
        if isinstance(layout, dict):
            dims = layout.get("window_size") or layout.get("tile_size")
            if isinstance(dims, (list, tuple)) and len(dims) >= 2:
                try:
                    if float(dims[0]) >= float(screen_size[0]) and float(dims[1]) >= float(screen_size[1]):
                        is_fs = True
                except (TypeError, ValueError):
                    pass

    low_app = app_id.lower().removesuffix(".exe")
    if low_app in ("capri-avatar", "capri-cyberdeck", "capri-dashboard", "capri-win"):
        return GameModeState(active=False, app_id=app_id, title=title, is_fullscreen=is_fs)

    game_hit = is_windows_game_window(app_id, title, exe_path=exe_path)
    if game_hit:
        return GameModeState(
            active=True,
            reason="fullscreen_game" if is_fs else "windowed_game",
            app_id=app_id,
            title=title,
            is_fullscreen=is_fs,
        )
    if is_fs and low_app not in _NON_GAME_APPS:
        return GameModeState(
            active=True,
            reason="fullscreen_app",
            app_id=app_id,
            title=title,
            is_fullscreen=True,
        )
    return GameModeState(active=False, app_id=app_id, title=title, is_fullscreen=is_fs)


def resolve_avatar_auto_pose(
    *,
    avatar_state: str = "idle",
    media_playing: bool = False,
    game_mode_active: bool = False,
    manual_pose_override: Optional[str] = None,
    idle_seconds: float = 0.0,
    idle_sleep_threshold: float = 180.0,
    auto_poses_enabled: bool = True,
) -> tuple[str, str]:
    """
    Deterministic pose selector for Capri's 2D desktop avatar.
    Returns `(pose, reason)`.
    """
    if manual_pose_override and manual_pose_override not in ("auto", "normal", "wake"):
        return manual_pose_override, "manual_override"

    if game_mode_active:
        return "sleep", "power_saver"

    if str(avatar_state or "idle").lower() != "idle":
        return "normal", "active_interaction"

    if not auto_poses_enabled:
        return "normal", "auto_disabled"

    if media_playing:
        return "perch_music", "smtc_playing"

    if idle_seconds >= max(30.0, float(idle_sleep_threshold)):
        return "sleep", "idle_timeout"

    return "normal", "default"


__all__ = [
    "GameModeState",
    "MediaPlaybackState",
    "desktop_backend",
    "detect_game_mode",
    "evaluate_game_mode",
    "is_game_window",
    "is_windows_game_window",
    "query_mpris_playback",
    "query_smtc_playback",
    "resolve_avatar_auto_pose",
]
