"""
CAPRI-WIN // Spatial Window Surface Map for Windows 11.

Builds deterministic logical-pixel landing surfaces ("shelves") from real Windows 11
windows (`EnumWindows` + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`):
- Always includes the monitor taskbar floor (`SurfaceKind.FLOOR`).
- Adds top ledges of visible, non-minimized, non-fullscreen Windows 11 windows that have
  sufficient width and vertical headroom so Capri can sit, perch, walk, and fall naturally
  when the underlying window is minimized, moved, or closed.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Optional

from ..platform.windows import MonitorWorkArea


class SurfaceKind:
    FLOOR = "floor"
    FLOATING_TOP = "floating_top"
    WINDOW_TOP = "window_top"


@dataclass(frozen=True)
class LandingSurface:
    """A horizontal logical-pixel ledge Capri can stand or perch on."""

    surface_id: str
    kind: str
    x_min: float
    x_max: float
    y: float
    window_id: Any = None
    app_id: str = ""
    preferred_pose: str = "normal"  # "normal" (floor) | "perch" (window shelf)
    priority: int = 0

    @property
    def width(self) -> float:
        return max(0.0, self.x_max - self.x_min)

    def contains_foot_x(self, foot_x: float, margin: float = 0.0) -> bool:
        lo = self.x_min - margin
        hi = self.x_max + margin
        if lo > hi:
            mid = (self.x_min + self.x_max) * 0.5
            return abs(foot_x - mid) <= 24.0
        return lo <= foot_x <= hi

    def clamp_avatar_x(self, x: float, avatar_w: float) -> float:
        half = avatar_w * 0.5
        lo = self.x_min - half + 28.0
        hi = self.x_max - half - 28.0
        if lo > hi:
            return (self.x_min + self.x_max) * 0.5 - half
        return max(lo, min(hi, x))


def _extract_rect(win: dict[str, Any]) -> Optional[tuple[float, float, float, float]]:
    """Extract `(x, y, w, h)` in logical pixels from a normalized Windows window dict."""
    layout = win.get("layout") if isinstance(win.get("layout"), dict) else {}
    pos = layout.get("tile_pos_in_workspace_view")
    size = layout.get("window_size") or layout.get("tile_size")
    if not (isinstance(pos, (list, tuple)) and len(pos) >= 2):
        return None
    if not (isinstance(size, (list, tuple)) and len(size) >= 2):
        return None
    try:
        x, y = float(pos[0]), float(pos[1])
        w, h = float(size[0]), float(size[1])
    except (TypeError, ValueError):
        return None
    if w <= 0.0 or h <= 0.0:
        return None
    return x, y, w, h


def _subtract_interval(
    segments: list[tuple[float, float]],
    cut_l: float,
    cut_r: float,
) -> list[tuple[float, float]]:
    """Subtract horizontal interval `[cut_l, cut_r]` from a list of visible ledge segments."""
    if cut_r <= cut_l or not segments:
        return segments
    out: list[tuple[float, float]] = []
    for sl, sr in segments:
        if cut_r <= sl or cut_l >= sr:
            out.append((sl, sr))
        else:
            if cut_l > sl:
                out.append((sl, cut_l))
            if cut_r < sr:
                out.append((cut_r, sr))
    return out


def build_surface_map(
    windows: list[dict[str, Any]],
    monitor: MonitorWorkArea,
    *,
    compositor_kind: str = "windows",
    active_workspace_id: Any = None,
    avatar_pid: Optional[int] = None,
    min_shelf_width: float = 180.0,
    min_headroom: float = 150.0,
    stage_origin_offset: tuple[float, float] = (0.0, 0.0),
) -> list[LandingSurface]:
    """
    Build the ordered list of landing surfaces for `monitor` in logical screen pixels.
    - Always includes the monitor work-area floor (`SurfaceKind.FLOOR`).
    - Iterates windows in front-to-back Z-order and subtracts foreground occluders from
      lower windows' top ledges so Capri NEVER perches on covered/invisible edges in mid-air.
    """
    ox, oy = float(stage_origin_offset[0]), float(stage_origin_offset[1])
    floor = LandingSurface(
        surface_id=f"floor:{monitor.name}",
        kind=SurfaceKind.FLOOR,
        x_min=monitor.work_left,
        x_max=monitor.work_right,
        y=monitor.work_bottom,
        window_id=None,
        app_id="",
        preferred_pose="normal",
        priority=0,
    )
    surfaces: list[LandingSurface] = [floor]

    if not windows:
        return surfaces

    min_valid_y = monitor.work_top + float(min_headroom)
    max_valid_y = monitor.work_bottom - 90.0

    # Front-to-back foreground window rectangles `(left, top, right, bottom)` for Z-order occlusion
    occluders: list[tuple[float, float, float, float]] = []

    for w in windows:
        if not isinstance(w, dict):
            continue
        if w.get("app_id") == "capri-avatar":
            continue
        if avatar_pid is not None and w.get("pid") == avatar_pid:
            continue

        rect = _extract_rect(w)
        if rect is None:
            continue
        wx, wy, ww, wh = rect
        rx0 = wx - ox
        ry0 = wy - oy
        rx1 = rx0 + ww
        ry1 = ry0 + wh

        # Even fullscreen / too-high foreground windows still occlude windows behind them!
        if w.get("is_fullscreen"):
            occluders.append((rx0, ry0, rx1, ry1))
            continue

        x0 = max(monitor.work_left, rx0)
        x1 = min(monitor.work_right, rx1)
        sy = ry0

        if (x1 - x0) >= min_shelf_width and (min_valid_y <= sy <= max_valid_y):
            visible_segments: list[tuple[float, float]] = [(x0, x1)]
            for ox0, oy0, ox1, oy1 in occluders:
                # Foreground window covers this ledge if its vertical span overlaps the ledge band
                if oy0 <= sy + 12.0 and oy1 >= sy - 20.0:
                    visible_segments = _subtract_interval(visible_segments, ox0, ox1)
                    if not visible_segments:
                        break

            # Focused / topmost windows get slightly higher priority
            prio = 3 if w.get("is_focused") else 2
            for seg_idx, (seg_l, seg_r) in enumerate(visible_segments):
                if (seg_r - seg_l) < min_shelf_width:
                    continue
                suffix = "" if seg_idx == 0 else f":{seg_idx}"
                surfaces.append(
                    LandingSurface(
                        surface_id=f"win:{w.get('id')}:top{suffix}",
                        kind=SurfaceKind.FLOATING_TOP,
                        x_min=seg_l,
                        x_max=seg_r,
                        y=sy,
                        window_id=w.get("id"),
                        app_id=str(w.get("app_id") or ""),
                        preferred_pose="perch",
                        priority=prio,
                    )
                )

        occluders.append((rx0, ry0, rx1, ry1))

    surfaces.sort(key=lambda s: (-s.priority, s.y))
    return surfaces


def find_surface_by_window_id(
    surfaces: list[LandingSurface],
    window_id: Any,
    *,
    foot_x: Optional[float] = None,
) -> Optional[LandingSurface]:
    """Find the visible shelf segment for `window_id` (preferring the segment under `foot_x`)."""
    if window_id is None:
        return None
    matches = [s for s in surfaces if s.window_id == window_id]
    if not matches:
        return None
    if foot_x is not None:
        for s in matches:
            if s.contains_foot_x(foot_x, margin=-18.0):
                return s
    return max(matches, key=lambda s: s.width)
