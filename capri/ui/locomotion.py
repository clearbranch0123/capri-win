"""
CAPRI-WIN // Spatial Presence & Desktop Locomotion Module (Windows 11 Native).

Manages Capri's physical presence across Windows 11 monitors and windows:
- DesktopObserver: lightweight Win32 foreground/fullscreen watcher (`EnumWindows` + `DwmGetWindowAttribute`).
- LocomotionController: COME, STAY, FOLLOW, HOME, GLITCH TELEPORT, and smooth 60 FPS GLIDE
  via direct Qt window positioning (`move(x, y)` — zero IPC overhead on Windows 11).
"""

from __future__ import annotations

import math
import os
import random
import threading
import time
from pathlib import Path
from typing import Optional

from PySide6.QtCore import QObject, QTimer, Signal

from ..core.resources import get_assets_dir
from ..platform.windows import desktop_backend, detect_game_mode, play_wav_async

ASSETS_DIR = get_assets_dir()
GLITCH_SOUND_PATH = ASSETS_DIR / "ui_glitch.wav"
DEFAULT_HOME_COORDS = (1590.0, 615.0)
GLITCH_DISTANCE_THRESHOLD = 500.0


def play_sound(sound_path: Path):
    """Play a short WAV sound asynchronously via Windows `winsound`."""
    play_wav_async(sound_path)


class LocomotionMode:
    STAY = "stay"
    FOLLOW = "follow"


class DesktopObserver(QObject):
    """Lightweight Windows 11 desktop observer (foreground window, fullscreen, monitors)."""

    workspace_changed = Signal(int, int)
    focus_changed = Signal(dict)
    fullscreen_changed = Signal(bool)

    def __init__(self, parent: Optional[QObject] = None):
        super().__init__(parent)
        self._running = False
        self._thread: Optional[threading.Thread] = None
        self.active_workspace_id: int = 1
        self.active_workspace_idx: int = 1
        self.is_fullscreen: bool = False
        self._last_fg_hwnd: int = 0

    def start(self):
        if self._thread and self._thread.is_alive():
            return
        if not desktop_backend.is_available:
            return
        self._running = True
        self._thread = threading.Thread(target=self._poll_loop, daemon=True, name="WinDesktopObserver")
        self._thread.start()

    def stop(self):
        self._running = False

    def _poll_loop(self):
        while self._running:
            try:
                fw = desktop_backend.get_focused_window()
                if fw:
                    hwnd = int(fw.get("id") or 0)
                    if hwnd and hwnd != self._last_fg_hwnd:
                        self._last_fg_hwnd = hwnd
                        try:
                            self.focus_changed.emit(fw)
                        except RuntimeError:
                            self._running = False
                            return
                    gm = detect_game_mode()
                    is_fs = bool(gm.is_fullscreen)
                    if is_fs != self.is_fullscreen:
                        self.is_fullscreen = is_fs
                        try:
                            self.fullscreen_changed.emit(is_fs)
                        except RuntimeError:
                            self._running = False
                            return
            except Exception:
                pass
            time.sleep(0.45)

    def get_windows(self) -> list[dict]:
        return desktop_backend.get_windows(exclude_pid=os.getpid())

    def get_workspaces(self) -> list[dict]:
        return desktop_backend.get_workspaces()

    def get_focused_window(self) -> Optional[dict]:
        return desktop_backend.get_focused_window()

    def get_avatar_window(self, avatar_pid: Optional[int] = None) -> Optional[dict]:
        return None

    def get_active_workspace(self) -> Optional[dict]:
        return {"id": 1, "idx": 1, "is_active": True, "is_focused": True}

    def get_monitors(self):
        return desktop_backend.get_monitors()

    def get_screen_size(self) -> tuple[int, int]:
        return desktop_backend.get_screen_size()


class LocomotionController(QObject):
    """State machine for Capri's desktop locomotion on Windows 11."""

    locomotion_started = Signal(str, float, float)
    locomotion_finished = Signal(str, float, float)
    caption_requested = Signal(str)
    glitch_requested = Signal()
    opacity_requested = Signal(float)

    def __init__(self, avatar_widget=None, start_observer: Optional[bool] = None):
        super().__init__(avatar_widget)
        self.avatar_widget = avatar_widget
        self.mode: str = LocomotionMode.STAY
        self.home_coords: tuple[float, float] = DEFAULT_HOME_COORDS
        self.anchor_coords: tuple[float, float] = DEFAULT_HOME_COORDS
        self.avatar_size: tuple[int, int] = (300, 420)

        self.observer = DesktopObserver(self)
        self.observer.fullscreen_changed.connect(self._on_fullscreen_changed_event)
        should_start = (
            start_observer
            if start_observer is not None
            else (os.environ.get("QT_QPA_PLATFORM") != "offscreen")
        )
        if should_start:
            self.observer.start()
        self.destroyed.connect(lambda *_: self.observer.stop())

        self.is_moving: bool = False
        self.glide_timer = QTimer(self)
        self.glide_timer.timeout.connect(self._on_glide_tick)
        self.glide_data: dict = {}
        self._teleport_generation: int = 0

        self.come_quotes = [
            "Чего хотел?",
            "Уже здесь, шеф. Чо стряслось?",
            "Телепортация завершена. Внимаю.",
            "Приползла. Выкладывай, шеф.",
            "Я рядом. Не теряй меня из виду.",
            "Кибер-конструкт прибыл по координатам.",
            "Звал? Я здесь.",
        ]

    def get_current_coords(self) -> tuple[float, float]:
        if self.avatar_widget is not None:
            if hasattr(self.avatar_widget, "physics"):
                return float(self.avatar_widget.physics.x), float(self.avatar_widget.physics.y)
            pos = self.avatar_widget.pos()
            return float(pos.x()), float(pos.y())
        return self.anchor_coords

    def _move_avatar_direct(self, x: float, y: float) -> None:
        if self.avatar_widget is not None:
            if hasattr(self.avatar_widget, "set_desktop_position"):
                self.avatar_widget.set_desktop_position(x, y)
            else:
                self.avatar_widget.move(int(round(x)), int(round(y)))

    def come(self) -> tuple[bool, str]:
        fw = self.observer.get_focused_window()
        mons = self.observer.get_monitors()
        mon = next((m for m in mons if m.is_focused), mons[0])
        av_w, av_h = self.avatar_size
        target_x, target_y = self.home_coords

        if fw and fw.get("app_id") != "capri-avatar":
            layout = fw.get("layout", {})
            pos = layout.get("tile_pos_in_workspace_view")
            size = layout.get("window_size") or layout.get("tile_size")
            if pos and size and len(pos) >= 2 and len(size) >= 2:
                wx, wy = float(pos[0]), float(pos[1])
                ww, _wh = float(size[0]), float(size[1])
                mon = desktop_backend.get_monitor_for_point(wx + ww * 0.5, wy + 20.0)
                target_x = wx + ww + 12.0
                if target_x + av_w > mon.work_right - 16.0:
                    target_x = wx - av_w - 12.0
                if target_x < mon.work_left + 16.0:
                    target_x = mon.work_right - av_w - 24.0
                target_y = min(max(mon.work_top + 20.0, wy + 16.0), mon.work_bottom - av_h)
            else:
                target_x = mon.work_right - av_w - 28.0
                target_y = mon.work_bottom - av_h
        else:
            target_x = mon.work_right - av_w - 28.0
            target_y = mon.work_bottom - av_h

        target_x = max(mon.work_left, min(target_x, mon.work_right - av_w))
        target_y = max(mon.work_top, min(target_y, mon.work_bottom - av_h))

        cur_x, cur_y = self.get_current_coords()
        dist = math.hypot(target_x - cur_x, target_y - cur_y)

        self.caption_requested.emit(random.choice(self.come_quotes))
        if dist > GLITCH_DISTANCE_THRESHOLD:
            self.teleport(target_x, target_y)
            return True, f"Glitch teleport ({target_x:.0f}, {target_y:.0f})"
        self.glide(target_x, target_y)
        return True, f"Crawl glide ({target_x:.0f}, {target_y:.0f})"

    def stay(self) -> tuple[bool, str]:
        self.mode = LocomotionMode.STAY
        self.anchor_coords = self.get_current_coords()
        if self.avatar_widget is not None and hasattr(self.avatar_widget, "physics"):
            self.avatar_widget.physics.sync_external_position(*self.anchor_coords)
            self.avatar_widget.physics.set_pinned(True)
        self.caption_requested.emit("Остаюсь тут. Свистнешь, если понадоблюсь.")
        return True, "Stay mode active"

    def follow(self, enabled: bool = True) -> tuple[bool, str]:
        self.mode = LocomotionMode.FOLLOW if enabled else LocomotionMode.STAY
        msg = "Режим следования активирован. Иду за тобой." if enabled else "Следование отключено. Зафиксирована."
        self.caption_requested.emit(msg)
        return True, f"Follow mode: {self.mode}"

    def home(self) -> tuple[bool, str]:
        mons = self.observer.get_monitors()
        mon = next((m for m in mons if m.is_focused), mons[0])
        av_w, av_h = self.avatar_size
        target_x = max(mon.work_left, min(self.home_coords[0], mon.work_right - av_w))
        target_y = max(mon.work_top, min(self.home_coords[1], mon.work_bottom - av_h))

        cur_x, cur_y = self.get_current_coords()
        dist = math.hypot(target_x - cur_x, target_y - cur_y)
        self.caption_requested.emit("Возвращаюсь на базу.")
        if dist > GLITCH_DISTANCE_THRESHOLD:
            self.teleport(target_x, target_y)
        else:
            self.glide(target_x, target_y)
        return True, "Returning home"

    def teleport(
        self,
        target_x: float,
        target_y: float,
        target_ws_idx: Optional[int] = None,
        *,
        play_sfx: bool = True,
    ):
        _ = target_ws_idx
        if self.is_moving:
            self.glide_timer.stop()
        self._teleport_generation += 1
        gen = self._teleport_generation

        self.is_moving = True
        self.locomotion_started.emit("teleport", target_x, target_y)
        if play_sfx:
            play_sound(GLITCH_SOUND_PATH)
        self.glitch_requested.emit()
        self.opacity_requested.emit(0.2)
        QTimer.singleShot(140, lambda: self._execute_teleport_jump(gen, target_x, target_y))

    def _execute_teleport_jump(self, gen: int, target_x: float, target_y: float):
        if gen != self._teleport_generation:
            return
        self._move_avatar_direct(target_x, target_y)
        QTimer.singleShot(140, lambda: self._finish_teleport(gen, target_x, target_y))

    def _finish_teleport(self, gen: int, target_x: float, target_y: float):
        if gen != self._teleport_generation:
            return
        target_opacity = 0.18 if getattr(self.observer, "is_fullscreen", False) else 1.0
        self.opacity_requested.emit(target_opacity)
        self.glitch_requested.emit()
        self.is_moving = False
        self.anchor_coords = (target_x, target_y)
        if self.avatar_widget is not None and hasattr(self.avatar_widget, "physics"):
            self.avatar_widget.physics.sync_external_position(target_x, target_y)
        self.locomotion_finished.emit("teleport", target_x, target_y)

    def glide(self, target_x: float, target_y: float, duration_ms: int = 320, steps: int = 18):
        if self.is_moving:
            self.glide_timer.stop()
        self._teleport_generation += 1
        cur_x, cur_y = self.get_current_coords()
        if round(cur_x) == round(target_x) and round(cur_y) == round(target_y):
            return
        self.is_moving = True
        self.locomotion_started.emit("glide", target_x, target_y)
        interval = max(14, duration_ms // steps)
        self.glide_data = {
            "x0": cur_x,
            "y0": cur_y,
            "x1": target_x,
            "y1": target_y,
            "current_step": 1,
            "total_steps": steps,
        }
        self.glide_timer.start(interval)

    def _on_glide_tick(self):
        data = self.glide_data
        step = data["current_step"]
        total = data["total_steps"]
        t = step / total
        ease = 0.5 * (1.0 - math.cos(math.pi * t))
        cur_x = data["x0"] + (data["x1"] - data["x0"]) * ease
        cur_y = data["y0"] + (data["y1"] - data["y0"]) * ease
        self._move_avatar_direct(cur_x, cur_y)

        data["current_step"] += 1
        if step >= total:
            self.glide_timer.stop()
            self.is_moving = False
            self.anchor_coords = (data["x1"], data["y1"])
            if self.avatar_widget is not None and hasattr(self.avatar_widget, "physics"):
                self.avatar_widget.physics.sync_external_position(data["x1"], data["y1"])
            self.locomotion_finished.emit("glide", data["x1"], data["y1"])

    def _on_fullscreen_changed_event(self, is_fs: bool):
        self.opacity_requested.emit(0.18 if is_fs else 1.0)

    def on_manual_drag_end(self, new_x: float, new_y: float):
        self.anchor_coords = (new_x, new_y)

    def handle_command(self, payload: dict) -> tuple[bool, str]:
        action = str(payload.get("action", "") or "").lower().strip()
        if action in ("come", "ко мне"):
            return self.come()
        if action in ("stay", "стой"):
            return self.stay()
        if action in ("follow", "следуй"):
            return self.follow(enabled=bool(payload.get("enabled", True)))
        if action in ("home", "на базу"):
            return self.home()
        if action == "glide":
            tx = float(payload.get("x", self.home_coords[0]))
            ty = float(payload.get("y", self.home_coords[1]))
            self.glide(tx, ty)
            return True, f"Gliding to ({tx}, {ty})"
        if action == "teleport":
            tx = float(payload.get("x", self.home_coords[0]))
            ty = float(payload.get("y", self.home_coords[1]))
            self.teleport(tx, ty)
            return True, f"Teleporting to ({tx}, {ty})"
        return False, f"Unknown action: {action}"
