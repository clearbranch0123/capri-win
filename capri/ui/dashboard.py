"""
CAPRI-WIN // Relic Construct Dashboard (v4.0 — Native Windows 11 Crimson Graphite HUD).
Unified architectural telemetry & control HUD sharing Design Tokens (`theme.py`) and
reusable components (`CapriSignalMark`, `SegmentedEngramBar`, `CrimsonEdgeCard`,
`RelicTelemetryTile`) directly with Cyberdeck.
"""

from __future__ import annotations

import os
import threading
from typing import Optional

from PySide6.QtCore import QPoint, QRectF, QSize, Qt, QTimer, Signal
from PySide6.QtGui import (
    QBrush,
    QColor,
    QCursor,
    QGuiApplication,
    QLinearGradient,
    QPainter,
    QPainterPath,
    QPen,
    QPixmap,
    QRadialGradient,
)
from PySide6.QtWidgets import (
    QFrame,
    QGridLayout,
    QHBoxLayout,
    QLabel,
    QPushButton,
    QVBoxLayout,
    QWidget,
)

from ..core.config import load_config, save_config
from ..core.emotions import EmotionEngine
from ..core.resources import get_assets_dir
from .i18n import format_active_tools, format_facts, mood_label, resolve_ui_lang, tr_ui
from .icons import get_app_icon, get_icon
from .theme import (
    COLORS,
    TYPE,
    apply_dark_palette,
    button_ghost_qss,
)
from .widgets import (
    CapriSignalMark,
    CrimsonEdgeCard,
    RelicTelemetryTile,
    SegmentedEngramBar,
)

ASSETS_DIR = get_assets_dir()

_MODE_SPEC = [
    ("normal", "Normal", COLORS.signal_cyan),
    ("focus", "Focus", COLORS.lilac),
    ("playful", "Playful", COLORS.crimson_hover),
    ("quiet", "Quiet", COLORS.text_muted),
]

_POLICY_ORDER = ("safe", "ask", "trusted")


class CapriRelicDashboard(QWidget):
    """
    Native Windows 11 Crimson Graphite Relic Construct HUD:
    1. Top Command Bar (Crimson Prism Mark + live status pill + Quick Ask / Cyberdeck / Close)
    2. Hero Engram Core (dynamic mood quote + sync bar) + Framed Relic Biochip Card
    3. 2x2 Companion Telemetry Grid (Trust, Mood/Irritation, Memory Bank, Tools)
    4. Live Windows 11 Telemetry Strip (CPU%, RAM GB, SMTC Track, Game Mode status)
    5. Bottom Interactive Command Bar (4-Segment Mode Switcher + Game Mode + Policy + Runtime Badge)
    """

    _win_telemetry_ready = Signal(object)  # dict[str, Any]

    def __init__(self, parent=None):
        super().__init__(parent)
        self.emotions = EmotionEngine()
        self.config = load_config()
        self.drag_position: Optional[QPoint] = None
        self._mode_buttons: dict[str, QPushButton] = {}
        self._game_mode_override: Optional[bool] = None
        self._game_mode_active: bool = False
        self._win_poll_inflight: bool = False
        self._last_win_telemetry: dict[str, str] = {
            "cpu": "CPU —",
            "ram": "RAM —",
            "media": "SMTC: —",
            "gm_reason": "",
        }

        self._win_telemetry_ready.connect(self._apply_win_telemetry)
        self._init_window()
        self._init_ui()
        self._init_timer()

    def _init_window(self):
        self.setWindowTitle("Capri // Relic Construct")
        self.setObjectName("capri-dashboard")
        self.setWindowIcon(get_app_icon())
        self.setFixedSize(760, 508)
        self.setWindowFlags(
            Qt.WindowType.FramelessWindowHint
            | Qt.WindowType.WindowStaysOnTopHint
            | Qt.WindowType.Tool
        )
        self.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground, True)

    def show_centered(self) -> None:
        """Center cleanly on the active Windows 11 monitor work area before raising."""
        try:
            screen = QGuiApplication.screenAt(QCursor.pos()) or QGuiApplication.primaryScreen()
            if screen is not None:
                avail = screen.availableGeometry()
                x = avail.left() + max(12, (avail.width() - self.width()) // 2)
                y = avail.top() + max(12, (avail.height() - self.height()) // 2)
                self.move(x, y)
        except Exception:
            pass
        self.show()
        self.raise_()
        self.activateWindow()
        self._poll_windows_telemetry_async()

    def showEvent(self, event):
        super().showEvent(event)
        self._poll_windows_telemetry_async()

    def _init_ui(self):
        main_layout = QVBoxLayout(self)
        main_layout.setContentsMargins(20, 16, 20, 18)
        main_layout.setSpacing(12)

        # ── 1. TOP COMMAND BAR ───────────────────────────────────────
        top_bar = QHBoxLayout()
        top_bar.setSpacing(10)

        self.brand_mark = CapriSignalMark(
            size=24,
            avatar_enabled=bool(getattr(self.config.ui, "avatar_enabled", True)),
            parent=self,
        )
        top_bar.addWidget(self.brand_mark)

        lbl_title = QLabel("CAPRI // RELIC CONSTRUCT")
        lbl_title.setStyleSheet(
            f"color: {COLORS.text_primary}; font-family: {TYPE.display}; font-size: 13px; font-weight: 700; letter-spacing: 0.8px;"
        )
        top_bar.addWidget(lbl_title)

        self.lbl_stage_pill = QLabel("● SYNCED")
        self.lbl_stage_pill.setStyleSheet(
            f"color: {COLORS.signal_cyan}; background: {COLORS.signal_cyan_soft}; "
            f"border: 1px solid {COLORS.signal_cyan_border}; border-radius: 10px; "
            f"padding: 2px 10px; font-family: {TYPE.mono}; font-size: 10px; font-weight: 600;"
        )
        top_bar.addWidget(self.lbl_stage_pill)
        top_bar.addStretch()

        self.btn_quick_ask = QPushButton(tr_ui("Quick Ask", "Quick Ask", self.config))
        self.btn_quick_ask.setIcon(get_icon("zap", COLORS.crimson, 13))
        self.btn_quick_ask.setIconSize(QSize(13, 13))
        self.btn_quick_ask.setFixedHeight(28)
        self.btn_quick_ask.setFocusPolicy(Qt.FocusPolicy.NoFocus)
        self.btn_quick_ask.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
        self.btn_quick_ask.setStyleSheet(
            f"QPushButton {{ background: {COLORS.surface_alt}; color: {COLORS.text_secondary}; "
            f"border: 1px solid {COLORS.border_hairline}; border-radius: 8px; padding: 0px 10px; "
            f"font-family: {TYPE.sans}; font-size: 11px; font-weight: 600; }}"
            f"QPushButton:hover {{ background: {COLORS.crimson_soft}; color: {COLORS.text_primary}; border-color: {COLORS.crimson_border}; }}"
        )
        self.btn_quick_ask.clicked.connect(self._open_quick_ask)
        top_bar.addWidget(self.btn_quick_ask)

        self.btn_open_deck = QPushButton("Cyberdeck")
        self.btn_open_deck.setIcon(get_icon("terminal", COLORS.signal_cyan, 13))
        self.btn_open_deck.setIconSize(QSize(13, 13))
        self.btn_open_deck.setFixedHeight(28)
        self.btn_open_deck.setFocusPolicy(Qt.FocusPolicy.NoFocus)
        self.btn_open_deck.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
        self.btn_open_deck.setStyleSheet(
            f"QPushButton {{ background: {COLORS.surface_alt}; color: {COLORS.text_secondary}; "
            f"border: 1px solid {COLORS.border_hairline}; border-radius: 8px; padding: 0px 10px; "
            f"font-family: {TYPE.sans}; font-size: 11px; font-weight: 600; }}"
            f"QPushButton:hover {{ background: {COLORS.surface_raised}; color: {COLORS.signal_cyan}; border-color: {COLORS.signal_cyan_border}; }}"
        )
        self.btn_open_deck.clicked.connect(self._open_cyberdeck)
        top_bar.addWidget(self.btn_open_deck)

        btn_close = QPushButton()
        btn_close.setIcon(get_icon("close", COLORS.text_muted, 15))
        btn_close.setIconSize(QSize(15, 15))
        btn_close.setFixedSize(30, 30)
        btn_close.setFocusPolicy(Qt.FocusPolicy.NoFocus)
        btn_close.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
        btn_close.setToolTip(tr_ui("Скрыть Relic Construct (Esc)", "Hide Relic Construct (Esc)", self.config))
        btn_close.setStyleSheet(
            button_ghost_qss(
                text_color=COLORS.text_muted,
                hover_text=COLORS.crimson_hover,
                hover_bg=COLORS.crimson_soft,
                padding="0px",
                radius=8,
            )
        )
        btn_close.clicked.connect(self.hide)
        top_bar.addWidget(btn_close)
        main_layout.addLayout(top_bar)

        sep = QFrame()
        sep.setFixedHeight(1)
        sep.setStyleSheet(f"background: {COLORS.border_hairline}; border: none;")
        main_layout.addWidget(sep)

        # ── 2. HERO ROW: ENGRAM CORE (LEFT) + BIOCHIP SHOWCASE (RIGHT) ─
        hero_row = QHBoxLayout()
        hero_row.setSpacing(14)

        hero_card = CrimsonEdgeCard(parent=self, radius=12, bg_color=COLORS.surface_alt, accent_color=COLORS.crimson)
        hc_lay = QVBoxLayout(hero_card)
        hc_lay.setContentsMargins(16, 13, 15, 13)
        hc_lay.setSpacing(8)

        sync_top = QHBoxLayout()
        sync_top.setSpacing(8)
        lbl_sync_tag = QLabel(tr_ui("СИНХРОНИЗАЦИЯ ЭНГРАММЫ", "ENGRAM SYNCHRONIZATION", self.config))
        lbl_sync_tag.setStyleSheet(
            f"color: {COLORS.text_muted}; font-family: {TYPE.mono}; font-size: 10px; font-weight: 700; letter-spacing: 0.7px;"
        )
        sync_top.addWidget(lbl_sync_tag)
        sync_top.addStretch()

        self.lbl_sync_val = QLabel("100%")
        self.lbl_sync_val.setStyleSheet(
            f"color: {COLORS.signal_cyan}; font-family: {TYPE.display}; font-size: 22px; font-weight: 700;"
        )
        sync_top.addWidget(self.lbl_sync_val)
        hc_lay.addLayout(sync_top)

        self.bar_sync = SegmentedEngramBar(segments=5, parent=hero_card)
        self.bar_sync.setFixedHeight(8)
        hc_lay.addWidget(self.bar_sync)

        user_name = getattr(getattr(self.config, "companion", None), "user_name", "User") or "User"
        self.lbl_quote = QLabel(
            tr_ui(
                f"«На связи, {user_name}. Энграмма синхронизирована и развёрнута в Windows 11.»",
                f"“Online, {user_name}. Engram synchronized and deployed on Windows 11.”",
                self.config,
            )
        )
        self.lbl_quote.setWordWrap(True)
        self.lbl_quote.setStyleSheet(
            f"color: {COLORS.text_secondary}; font-family: {TYPE.sans}; font-size: 12.5px;"
        )
        hc_lay.addWidget(self.lbl_quote)

        self.lbl_stage_line = QLabel(tr_ui("Синхронизированная энграмма", "Bonded Engram", self.config))
        self.lbl_stage_line.setStyleSheet(
            f"color: {COLORS.signal_cyan}; font-family: {TYPE.mono}; font-size: 10.5px; font-weight: 600;"
        )
        hc_lay.addWidget(self.lbl_stage_line)
        hero_row.addWidget(hero_card, stretch=62)

        # Framed Relic Biochip Showcase Card (wide enough so labels never clip)
        chip_card = CrimsonEdgeCard(
            parent=self,
            radius=12,
            bg_color=COLORS.surface,
            accent_color=COLORS.crimson,
            top_accent=True,
        )
        chip_card.setFixedWidth(252)
        cc_lay = QVBoxLayout(chip_card)
        cc_lay.setContentsMargins(12, 12, 12, 10)
        cc_lay.setSpacing(6)
        cc_lay.setAlignment(Qt.AlignmentFlag.AlignCenter)

        self.lbl_chip_img = QLabel()
        self.lbl_chip_img.setAlignment(Qt.AlignmentFlag.AlignCenter)
        chip_path = ASSETS_DIR / "chip-source.png"
        if not chip_path.exists():
            chip_path = ASSETS_DIR / "chip.png"
        if chip_path.exists():
            pix = QPixmap(str(chip_path)).scaled(
                216, 108, Qt.AspectRatioMode.KeepAspectRatio, Qt.TransformationMode.SmoothTransformation
            )
            self.lbl_chip_img.setPixmap(pix)
        cc_lay.addWidget(self.lbl_chip_img)

        lbl_chip_name = QLabel("RELIC 2.0 // CAPRICORN")
        lbl_chip_name.setAlignment(Qt.AlignmentFlag.AlignCenter)
        lbl_chip_name.setStyleSheet(
            f"color: {COLORS.text_primary}; font-family: {TYPE.mono}; font-size: 10px; font-weight: 700;"
        )
        cc_lay.addWidget(lbl_chip_name)

        self.lbl_chip_status = QLabel("WIN11 NATIVE · LOADED")
        self.lbl_chip_status.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.lbl_chip_status.setStyleSheet(
            f"color: {COLORS.signal_cyan}; font-family: {TYPE.mono}; font-size: 9.5px; font-weight: 600;"
        )
        cc_lay.addWidget(self.lbl_chip_status)
        hero_row.addWidget(chip_card, stretch=38)

        main_layout.addLayout(hero_row)

        # ── 3. 2x2 LIVE COMPANION TELEMETRY TILE GRID ────────────────
        tiles_grid = QGridLayout()
        tiles_grid.setContentsMargins(0, 0, 0, 0)
        tiles_grid.setHorizontalSpacing(10)
        tiles_grid.setVerticalSpacing(10)

        self.tile_trust = RelicTelemetryTile(
            "heart",
            tr_ui(f"Доверие к {user_name}", f"Trust in {user_name}", self.config),
            "+25 / 100",
            COLORS.mint,
            self,
        )
        self.tile_mood = RelicTelemetryTile(
            "activity",
            tr_ui("Настроение и шум", "Mood & Noise", self.config),
            tr_ui("Спокойное · 0%", "Calm · 0%", self.config),
            COLORS.crimson_hover,
            self,
        )
        self.tile_memory = RelicTelemetryTile(
            "memory",
            tr_ui("Банк памяти", "Memory Bank", self.config),
            format_facts(0, config=self.config),
            COLORS.signal_cyan,
            self,
        )
        self.tile_tools = RelicTelemetryTile(
            "terminal",
            tr_ui("Инструменты", "Tools", self.config),
            format_active_tools(0, config=self.config),
            COLORS.amber,
            self,
        )

        # Compatibility attributes for callers/tests
        self.lbl_trust = self.tile_trust.lbl_value
        self.lbl_mood = self.tile_mood.lbl_value
        self.lbl_irrit = self.tile_mood.lbl_title
        self.lbl_memory_count = self.tile_memory.lbl_value
        self.lbl_tools_count = self.tile_tools.lbl_value

        tiles_grid.addWidget(self.tile_trust, 0, 0)
        tiles_grid.addWidget(self.tile_mood, 0, 1)
        tiles_grid.addWidget(self.tile_memory, 1, 0)
        tiles_grid.addWidget(self.tile_tools, 1, 1)
        main_layout.addLayout(tiles_grid)

        # ── 4. LIVE WINDOWS 11 TELEMETRY STRIP (CPU / RAM / SMTC) ────
        win_strip = QFrame(self)
        win_strip.setObjectName("relicWinStrip")
        win_strip.setFixedHeight(46)
        win_strip.setStyleSheet(f"""
            QFrame#relicWinStrip {{
                background: {COLORS.surface_alt};
                border: 1px solid {COLORS.border_hairline};
                border-radius: 10px;
            }}
        """)
        ws_lay = QHBoxLayout(win_strip)
        ws_lay.setContentsMargins(14, 9, 14, 9)
        ws_lay.setSpacing(14)

        self.lbl_win_cpu = QLabel("CPU —")
        self.lbl_win_cpu.setStyleSheet(
            f"color: {COLORS.signal_cyan}; font-family: {TYPE.mono}; font-size: 11px; font-weight: 600;"
        )
        ws_lay.addWidget(self.lbl_win_cpu)

        self.lbl_win_ram = QLabel("RAM —")
        self.lbl_win_ram.setStyleSheet(
            f"color: {COLORS.text_primary}; font-family: {TYPE.mono}; font-size: 11px; font-weight: 600;"
        )
        ws_lay.addWidget(self.lbl_win_ram)

        self.lbl_win_media = QLabel("SMTC: —")
        self.lbl_win_media.setStyleSheet(
            f"color: {COLORS.text_secondary}; font-family: {TYPE.sans}; font-size: 11.5px;"
        )
        ws_lay.addWidget(self.lbl_win_media, stretch=1)

        self.btn_game_mode = QPushButton("GM: Авто")
        self.btn_game_mode.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
        self.btn_game_mode.setFocusPolicy(Qt.FocusPolicy.NoFocus)
        self.btn_game_mode.setFixedHeight(26)
        self.btn_game_mode.setToolTip(tr_ui("Переключить Game Mode (Авто / Вкл / Выкл)", "Cycle Game Mode (Auto / On / Off)", self.config))
        self.btn_game_mode.clicked.connect(self._cycle_game_mode)
        ws_lay.addWidget(self.btn_game_mode)

        main_layout.addWidget(win_strip)

        # ── 5. BOTTOM COMMAND STRIP: MODE SWITCHER + POLICY + RUNTIME ─
        footer_row = QHBoxLayout()
        footer_row.setSpacing(10)

        mode_frame = QFrame(self)
        mode_frame.setObjectName("relicModeBar")
        mode_frame.setStyleSheet(f"""
            QFrame#relicModeBar {{
                background: {COLORS.surface_alt};
                border: 1px solid {COLORS.border_hairline};
                border-radius: 9px;
            }}
        """)
        mf_lay = QHBoxLayout(mode_frame)
        mf_lay.setContentsMargins(5, 4, 5, 4)
        mf_lay.setSpacing(4)

        for mode_id, mode_lbl, _accent in _MODE_SPEC:
            btn = QPushButton(mode_lbl)
            btn.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
            btn.setFocusPolicy(Qt.FocusPolicy.NoFocus)
            btn.setMinimumWidth(82)
            btn.setFixedHeight(28)
            btn.clicked.connect(lambda _checked=False, m=mode_id: self._select_mode(m))
            mf_lay.addWidget(btn)
            self._mode_buttons[mode_id] = btn

        self.btn_mode = self._mode_buttons["normal"]
        footer_row.addWidget(mode_frame, stretch=0)

        self.btn_policy = QPushButton("TRUSTED")
        self.btn_policy.setCursor(QCursor(Qt.CursorShape.PointingHandCursor))
        self.btn_policy.setFocusPolicy(Qt.FocusPolicy.NoFocus)
        self.btn_policy.setFixedHeight(36)
        self.btn_policy.setToolTip(tr_ui("Переключить политику безопасности (SAFE / ASK / TRUSTED)", "Cycle tool security policy (SAFE / ASK / TRUSTED)", self.config))
        self.btn_policy.clicked.connect(self._cycle_policy)
        footer_row.addWidget(self.btn_policy, stretch=0)

        self.lbl_runtime_badge = QLabel()
        self.lbl_runtime_badge.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.lbl_runtime_badge.setFixedHeight(36)
        self.lbl_runtime_badge.setStyleSheet(f"""
            QLabel {{
                background: {COLORS.surface_alt};
                color: {COLORS.text_secondary};
                border: 1px solid {COLORS.border_hairline};
                border-radius: 9px;
                padding: 0px 12px;
                font-family: {TYPE.mono};
                font-size: 10.5px;
                font-weight: 600;
            }}
        """)
        footer_row.addWidget(self.lbl_runtime_badge, stretch=1)

        main_layout.addLayout(footer_row)
        apply_dark_palette(self)
        self._refresh_mode_buttons()
        self._refresh_game_mode_button()
        self.refresh_stats()

    def _init_timer(self):
        self.update_timer = QTimer(self)
        self.update_timer.timeout.connect(self.refresh_stats)
        self.update_timer.start(2500)

    def _refresh_mode_buttons(self):
        cur = (self.config.companion.mode or "normal").lower()
        for mode_id, mode_lbl, accent in _MODE_SPEC:
            btn = self._mode_buttons[mode_id]
            active = mode_id == cur
            if active:
                btn.setText(f"● {mode_lbl}")
                btn.setStyleSheet(f"""
                    QPushButton {{
                        background: {COLORS.surface_raised};
                        color: {accent};
                        border: 1px solid {COLORS.border_interactive};
                        border-radius: 6px;
                        padding: 0px 10px;
                        font-family: {TYPE.mono};
                        font-size: 10.5px;
                        font-weight: 700;
                    }}
                """)
            else:
                btn.setText(mode_lbl)
                btn.setStyleSheet(f"""
                    QPushButton {{
                        background: transparent;
                        color: {COLORS.text_muted};
                        border: 1px solid transparent;
                        border-radius: 6px;
                        padding: 0px 10px;
                        font-family: {TYPE.mono};
                        font-size: 10.5px;
                        font-weight: 500;
                    }}
                    QPushButton:hover {{
                        background: {COLORS.surface};
                        color: {COLORS.text_primary};
                    }}
                """)

    def _refresh_game_mode_button(self):
        lang = resolve_ui_lang(self.config)
        if self._game_mode_override is True:
            txt = tr_ui("GM: Вкл", "GM: On", lang=lang)
            col, bg, bd = COLORS.amber, "rgba(245, 181, 86, 0.16)", "rgba(245, 181, 86, 0.5)"
        elif self._game_mode_override is False:
            txt = tr_ui("GM: Выкл", "GM: Off", lang=lang)
            col, bg, bd = COLORS.text_muted, COLORS.surface, COLORS.border_hairline
        elif self._game_mode_active:
            txt = tr_ui("GM: Активен", "GM: Active", lang=lang)
            col, bg, bd = COLORS.amber, "rgba(245, 181, 86, 0.16)", "rgba(245, 181, 86, 0.5)"
        else:
            txt = tr_ui("GM: Авто", "GM: Auto", lang=lang)
            col, bg, bd = COLORS.signal_cyan, COLORS.signal_cyan_soft, COLORS.signal_cyan_border
        self.btn_game_mode.setText(txt)
        self.btn_game_mode.setStyleSheet(
            f"QPushButton {{ background: {bg}; color: {col}; border: 1px solid {bd}; "
            f"border-radius: 7px; padding: 0px 10px; font-family: {TYPE.mono}; font-size: 10px; font-weight: 700; }}"
            f"QPushButton:hover {{ border-color: {COLORS.border_interactive}; }}"
        )

    def _refresh_policy_button(self, policy_lbl: str):
        p = policy_lbl.lower()
        if p == "trusted":
            col, bg, bd = COLORS.mint, "rgba(69, 212, 168, 0.14)", "rgba(69, 212, 168, 0.45)"
        elif p == "safe":
            col, bg, bd = COLORS.signal_cyan, COLORS.signal_cyan_soft, COLORS.signal_cyan_border
        else:
            col, bg, bd = COLORS.amber, "rgba(245, 181, 86, 0.14)", "rgba(245, 181, 86, 0.45)"
        self.btn_policy.setText(f"POLICY: {policy_lbl}")
        self.btn_policy.setStyleSheet(
            f"QPushButton {{ background: {bg}; color: {col}; border: 1px solid {bd}; "
            f"border-radius: 9px; padding: 0px 11px; font-family: {TYPE.mono}; font-size: 10px; font-weight: 700; }}"
            f"QPushButton:hover {{ border-color: {COLORS.border_interactive}; }}"
        )

    def _select_mode(self, mode_id: str):
        self.config.companion.mode = mode_id
        self._refresh_mode_buttons()
        try:
            if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
                save_config(self.config)
                from .client import send_avatar_control, send_cyberdeck_command

                send_avatar_control({"type": "config_sync", "companion_mode": mode_id})
                send_cyberdeck_command("set_mode", extra={"mode": mode_id})
        except Exception:
            pass
        self.refresh_stats()

    def _cycle_mode(self):
        modes = [m[0] for m in _MODE_SPEC]
        cur = (self.config.companion.mode or "normal").lower()
        idx = (modes.index(cur) + 1) % len(modes) if cur in modes else 0
        self._select_mode(modes[idx])

    def _cycle_game_mode(self):
        if self._game_mode_override is None:
            self._game_mode_override = True
            self._game_mode_active = True
        elif self._game_mode_override is True:
            self._game_mode_override = False
            self._game_mode_active = False
        else:
            self._game_mode_override = None
            self._game_mode_active = False
        self._refresh_game_mode_button()
        if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            try:
                from .client import send_avatar_control, send_cyberdeck_command

                send_cyberdeck_command(
                    "set_game_mode",
                    extra={"override": self._game_mode_override, "active": bool(self._game_mode_active)},
                )
                send_avatar_control(
                    {
                        "type": "power_saver",
                        "active": bool(self._game_mode_active),
                        "override": self._game_mode_override,
                        "reason": "relic_hud",
                    }
                )
            except Exception:
                pass
        self.refresh_stats()

    def _cycle_policy(self):
        cur = (getattr(getattr(self.config, "safety", None), "tool_policy", "ask") or "ask").lower()
        idx = (_POLICY_ORDER.index(cur) + 1) % len(_POLICY_ORDER) if cur in _POLICY_ORDER else 1
        new_pol = _POLICY_ORDER[idx]
        self.config.safety.tool_policy = new_pol
        if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            try:
                save_config(self.config)
                from .client import send_cyberdeck_command

                send_cyberdeck_command("set_policy", extra={"policy": new_pol})
            except Exception:
                pass
        self.refresh_stats()

    def _open_quick_ask(self):
        if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            try:
                from .client import send_cyberdeck_command

                send_cyberdeck_command("ask")
            except Exception:
                pass

    def _open_cyberdeck(self):
        if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            try:
                from .client import send_cyberdeck_command

                send_cyberdeck_command("show")
            except Exception:
                pass

    def _poll_windows_telemetry_async(self):
        if self._win_poll_inflight or os.environ.get("QT_QPA_PLATFORM") == "offscreen":
            return
        self._win_poll_inflight = True
        override = self._game_mode_override

        def _worker():
            snap: dict[str, object] = {}
            try:
                from ..platform.windows import (
                    detect_game_mode,
                    get_cpu_usage_percent,
                    get_memory_status,
                    query_smtc_playback,
                )

                cpu = get_cpu_usage_percent(sample_interval=0.05)
                mem = get_memory_status()
                media = query_smtc_playback()
                gm = detect_game_mode(manual_override=override)

                snap["cpu"] = f"CPU {cpu:.0f}%" if cpu is not None else "CPU —"
                if mem is not None:
                    used_gb, total_gb, pct = mem
                    snap["ram"] = f"RAM {used_gb:.1f}/{total_gb:.0f} GB ({pct}%)"
                else:
                    snap["ram"] = "RAM —"
                if media.is_playing and (media.title or media.artist):
                    label = f"{media.artist} — {media.title}" if (media.artist and media.title) else (media.title or media.artist)
                    if len(label) > 36:
                        label = label[:35] + "…"
                    snap["media"] = f"♪ {label}"
                else:
                    snap["media"] = "SMTC: тишина"
                snap["gm_active"] = bool(gm.active)
                snap["gm_app"] = str(gm.app_id or "")
            except Exception:
                pass
            finally:
                self._win_poll_inflight = False
            if snap:
                self._win_telemetry_ready.emit(snap)

        threading.Thread(target=_worker, daemon=True).start()

    def _apply_win_telemetry(self, snap: dict):
        self.lbl_win_cpu.setText(str(snap.get("cpu", "CPU —")))
        self.lbl_win_ram.setText(str(snap.get("ram", "RAM —")))
        self.lbl_win_media.setText(str(snap.get("media", "SMTC: —")))
        if self._game_mode_override is None:
            self._game_mode_active = bool(snap.get("gm_active", False))
        self._refresh_game_mode_button()
        self._update_status_pill()

    def _update_status_pill(self):
        cur_mode = (self.config.companion.mode or "normal").lower()
        if self._game_mode_active:
            txt, col, bg, bd = "● GAME MODE", COLORS.amber, "rgba(245, 181, 86, 0.15)", "rgba(245, 181, 86, 0.45)"
        elif cur_mode == "focus":
            txt, col, bg, bd = "● FOCUS", COLORS.lilac, "rgba(181, 155, 255, 0.15)", "rgba(181, 155, 255, 0.42)"
        elif cur_mode == "playful":
            txt, col, bg, bd = "● PLAYFUL", COLORS.crimson_hover, COLORS.crimson_soft, COLORS.crimson_border
        elif cur_mode == "quiet":
            txt, col, bg, bd = "● QUIET", COLORS.text_muted, COLORS.surface_alt, COLORS.border_hairline
        else:
            txt, col, bg, bd = "● SYNCED", COLORS.signal_cyan, COLORS.signal_cyan_soft, COLORS.signal_cyan_border
        self.lbl_stage_pill.setText(txt)
        self.lbl_stage_pill.setStyleSheet(
            f"color: {col}; background: {bg}; border: 1px solid {bd}; "
            f"border-radius: 10px; padding: 2px 10px; font-family: {TYPE.mono}; font-size: 10px; font-weight: 600;"
        )

    def _build_dynamic_quote(self, user_name: str, mode: str, mood: str, lang: str) -> str:
        if self._game_mode_active:
            return tr_ui(
                f"«Игровой режим активен, {user_name}. Аватар скрыт, фон на паузе — не мешаю катке.»",
                f"“Game Mode active, {user_name}. Avatar hidden and background paused — enjoy your game.”",
                lang=lang,
            )
        if mode == "focus":
            return tr_ui(
                f"«Режим FOCUS, {user_name}. Держу тишину и слежу только за тем, что ты попросишь.»",
                f"“FOCUS mode, {user_name}. Keeping quiet and staying out of your way.”",
                lang=lang,
            )
        if mode == "quiet":
            return tr_ui(
                f"«Тихий режим, {user_name}. Работаю мягко, без лишнего шума и всплывашек.»",
                f"“Quiet mode, {user_name}. Running softly with minimal interruptions.”",
                lang=lang,
            )
        if mood in ("playful", "warm"):
            return tr_ui(
                f"«На связи, {user_name}. Конструкт в тонусе — кидай задачу или просто поболтаем.»",
                f"“Online, {user_name}. Construct is sharp — drop a task or let’s chat.”",
                lang=lang,
            )
        return tr_ui(
            f"«На связи, {user_name}. Энграмма синхронизирована и развёрнута в Windows 11.»",
            f"“Online, {user_name}. Engram synchronized and deployed on Windows 11.”",
            lang=lang,
        )

    def refresh_stats(self):
        if os.environ.get("QT_QPA_PLATFORM") != "offscreen":
            try:
                self.config = load_config()
                self._refresh_mode_buttons()
            except Exception:
                pass
        self.emotions.load()
        trust = self.emotions.trust
        irrit = self.emotions.irritation
        mood = self.emotions.mood
        lang = resolve_ui_lang(self.config)
        user_name = getattr(getattr(self.config, "companion", None), "user_name", "User") or "User"
        cur_mode = (self.config.companion.mode or "normal").lower()

        mood_txt = mood_label(mood, detailed=False, lang=lang)
        sync_pct = max(10, min(100, int(((trust + 100) / 200.0) * 100)))
        self.lbl_sync_val.setText(f"{sync_pct}%")
        self.bar_sync.setValue(sync_pct)

        raw_stage = self.emotions.get_relationship_stage_label(lang)
        clean_stage = raw_stage.rstrip(" ⚙️⚡❄️🤍").strip()
        self.lbl_stage_line.setText(clean_stage or raw_stage)
        self.lbl_quote.setText(self._build_dynamic_quote(user_name, cur_mode, mood, lang))

        self.tile_trust.set_value(f"{trust:+d} / 100", COLORS.mint)
        mood_col = COLORS.amber if irrit > 25 else COLORS.text_primary
        self.tile_mood.set_value(f"{mood_txt} · {irrit}%", mood_col)

        try:
            from ..core.memory import MemoryStore
            mem_cnt = len(MemoryStore().get_all())
        except Exception:
            mem_cnt = 0
        try:
            from ..tools.registry import registry
            tools_cnt = len(registry.get_schemas())
        except Exception:
            tools_cnt = 0
        self.tile_memory.set_value(format_facts(mem_cnt, lang=lang), COLORS.signal_cyan)
        self.tile_tools.set_value(format_active_tools(tools_cnt, lang=lang), COLORS.amber)

        prov = (self.config.llm.provider or "GROQ").upper()
        policy_lbl = (getattr(getattr(self.config, "safety", None), "tool_policy", "ask") or "ask").upper()
        self._refresh_policy_button(policy_lbl)
        self.lbl_runtime_badge.setText(f"{prov} · WIN11 · {policy_lbl}")
        self._update_status_pill()
        if self.isVisible():
            self._poll_windows_telemetry_async()

    def keyPressEvent(self, event):
        if event.key() == Qt.Key.Key_Escape:
            self.hide()
            event.accept()
            return
        super().keyPressEvent(event)

    def mousePressEvent(self, event):
        if event.button() == Qt.MouseButton.LeftButton:
            self.drag_position = event.globalPosition().toPoint() - self.frameGeometry().topLeft()
            event.accept()

    def mouseMoveEvent(self, event):
        if event.buttons() == Qt.MouseButton.LeftButton and self.drag_position is not None:
            self.move(event.globalPosition().toPoint() - self.drag_position)
            event.accept()

    def mouseReleaseEvent(self, event):
        self.drag_position = None
        super().mouseReleaseEvent(event)

    def paintEvent(self, event):
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)

        w = float(self.width())
        h = float(self.height())
        path = QPainterPath()
        path.addRoundedRect(QRectF(0.5, 0.5, w - 1.0, h - 1.0), 14.0, 14.0)

        painter.save()
        painter.setClipPath(path)
        painter.fillPath(path, QBrush(QColor(COLORS.nav)))

        glow = QRadialGradient(w * 0.14, 0.0, w * 0.58)
        glow.setColorAt(0.0, QColor(225, 45, 83, 30))
        glow.setColorAt(1.0, QColor(225, 45, 83, 0))
        painter.fillRect(QRectF(0.0, 0.0, w, h), QBrush(glow))

        painter.setPen(Qt.PenStyle.NoPen)
        for gx in range(int(w) - 180, int(w) - 12, 12):
            for gy in range(14, 110, 12):
                dist = ((w - gx) ** 2 + gy ** 2) ** 0.5
                alpha = max(0, int(24 * (1.0 - dist / 210.0)))
                if alpha > 2:
                    painter.setBrush(QColor(225, 45, 83, alpha))
                    painter.drawEllipse(QPoint(gx, gy), 1, 1)

        top_grad = QLinearGradient(0.0, 0.0, w, 0.0)
        top_grad.setColorAt(0.0, QColor(225, 45, 83, 0))
        top_grad.setColorAt(0.22, QColor(225, 45, 83, 200))
        top_grad.setColorAt(0.78, QColor(78, 216, 232, 110))
        top_grad.setColorAt(1.0, QColor(78, 216, 232, 0))
        painter.setPen(QPen(QBrush(top_grad), 1.6))
        painter.drawLine(QPoint(14, 1), QPoint(int(w) - 14, 1))
        painter.restore()

        painter.setPen(QPen(QColor(COLORS.border_subtle), 1.0))
        painter.drawPath(path)
