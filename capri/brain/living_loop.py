"""
Headless Living Companion Controller (`capri.brain.living_loop`).

Coordinates background situational awareness (focused window, Windows SMTC music playback,
Game Mode, screen lock, active calls), physics/interaction quips, SMTC `perch_music` sync,
and scheduled InitiativeEngine triggers over `companion.proactive` Brain events.
Strictly ZERO Qt (`PySide6` / `shiboken6`) imports.
"""

from __future__ import annotations

import asyncio
import inspect
import logging
import os
import random
import time
from collections import deque
from dataclasses import dataclass
from typing import Any, Callable, Optional

from ..core.observer import is_call_active, is_screen_locked
from ..platform.windows import desktop_backend, detect_game_mode, query_smtc_playback
from ..ui.client import notify_avatar

logger = logging.getLogger(__name__)

_SELF_APP_PREFIXES = ("capri", "capri.desktop", "capri-avatar", "capri-brain", "capri-cyberdeck", "capri-win")

_PHYSICS_QUIPS_RU: dict[str, tuple[str, ...]] = {
    "wall_hit": (
        "Ой, стену проверили — крепкая. Предупреждай в следующий раз!",
        "Минус пиксель гордости об край монитора. Я тебе не мячик, вообще-то.",
        "Уф, искры посыпались! Может, обойдёмся без краш-тестов?",
        "Зафиксировала жёсткое столкновение с границей экрана. Доволен?",
    ),
    "throw": (
        "Полёты без страховки — весело, конечно, но предупреждать надо!",
        "Неплохой бросок. Только приземляться на рамку окна всё равно мне.",
        "Если запускаешь меня в стратосферу, хоть цель выбирай помягче.",
    ),
}

_PHYSICS_QUIPS_EN: dict[str, tuple[str, ...]] = {
    "wall_hit": (
        "Well, the monitor edge works. Next time give me a heads-up before the crash test.",
        "Ow — hologram sparks everywhere. Not a stress ball, by the way.",
        "Note to self: screen border is still solid. Nice throw, I guess.",
    ),
    "throw": (
        "Launching me across the desktop without a flight plan? Bold move.",
        "Decent throw. Still gotta stick the landing on a window myself though.",
        "If you're going to toss me around, at least aim for a wider window.",
    ),
}


@dataclass
class SituationalSnapshot:
    avatar_state: str = "idle"
    perched: bool = False
    last_interaction: str = ""
    last_interaction_ts: float = 0.0
    last_interaction_intensity: float = 0.0
    focused_app: str = ""
    focused_title: str = ""
    music_playing: bool = False
    music_title: str = ""
    game_mode_active: bool = False


async def _invoke_probe(fn: Callable[[], Any], *, use_thread: bool = False) -> Any:
    if inspect.iscoroutinefunction(fn):
        return await fn()
    if use_thread:
        res = await asyncio.to_thread(fn)
    else:
        res = fn()
    if inspect.isawaitable(res):
        return await res
    return res


class LivingCompanionController:
    """Headless orchestrator for Capri's autonomous desktop presence."""

    def __init__(
        self,
        service: Any,
        *,
        physics_cooldown_secs: float = 18.0,
        poll_interval_secs: float = 4.0,
        initiative_interval_secs: float = 30.0,
        focused_window_probe: Optional[Callable[[], Any]] = None,
        game_mode_probe: Optional[Callable[[], Any]] = None,
        smtc_probe: Optional[Callable[[], Any]] = None,
        screen_locked_probe: Optional[Callable[[], Any]] = None,
        call_active_probe: Optional[Callable[[], Any]] = None,
        avatar_notifier: Optional[Callable[..., Any]] = None,
    ) -> None:
        self._service = service
        self.snapshot = SituationalSnapshot()
        self.physics_cooldown_secs = max(1.0, float(physics_cooldown_secs))
        self.poll_interval_secs = max(0.5, float(poll_interval_secs))
        self.initiative_interval_secs = max(1.0, float(initiative_interval_secs))

        self._focused_window_probe = focused_window_probe
        self._game_mode_probe = game_mode_probe
        self._smtc_probe = smtc_probe
        self._screen_locked_probe = screen_locked_probe
        self._call_active_probe = call_active_probe
        self._avatar_notifier = avatar_notifier

        self._last_physics_reaction_ts: float = 0.0
        self._last_initiative_eval_ts: float = 0.0
        self._music_pose_engaged: bool = False
        self._task: Optional[asyncio.Task[Any]] = None
        self._notify_queue: deque[tuple[Optional[str], Optional[str], dict[str, Any]]] = deque(maxlen=32)
        self._notify_task: Optional[asyncio.Task[Any]] = None

    def emit_avatar_state(
        self,
        state: Optional[str],
        text: Optional[str] = "",
        metadata: Optional[dict[str, Any]] = None,
    ) -> None:
        meta = dict(metadata or {})
        if self._avatar_notifier is not None:
            try:
                self._avatar_notifier(state, text, metadata=meta)
            except Exception as exc:
                logger.debug("Custom avatar notifier failed: %s", exc)
            return

        try:
            loop = asyncio.get_running_loop()
            if not loop.is_closed():
                self._notify_queue.append((state, text, meta))
                if self._notify_task is None or self._notify_task.done():
                    self._notify_task = loop.create_task(
                        self._drain_avatar_notifications(),
                        name="capri-living-avatar-notify",
                    )
                return
        except RuntimeError:
            pass
        try:
            notify_avatar(state, text, metadata=meta)
        except Exception as exc:
            logger.debug("notify_avatar failed: %s", exc)

    def _emit_avatar_state(
        self,
        state: Optional[str],
        text: Optional[str] = "",
        metadata: Optional[dict[str, Any]] = None,
    ) -> None:
        self.emit_avatar_state(state, text=text, metadata=metadata)

    async def _drain_avatar_notifications(self) -> None:
        try:
            while self._notify_queue:
                st, txt, meta = self._notify_queue.popleft()
                try:
                    await asyncio.to_thread(notify_avatar, st, txt, meta)
                except asyncio.CancelledError:
                    raise
                except Exception as exc:
                    logger.debug("notify_avatar failed: %s", exc)
        finally:
            if not self._notify_queue and self._notify_task is asyncio.current_task():
                self._notify_task = None

    def _is_proactive_allowed(self) -> bool:
        cfg = self._service.config
        companion = getattr(cfg, "companion", None)
        if companion is None:
            return False
        if not bool(getattr(companion, "proactive_enabled", True)):
            return False
        mode = str(getattr(companion, "mode", "normal") or "normal").lower().strip()
        if mode in ("focus", "quiet"):
            return False
        if self.snapshot.game_mode_active:
            return False
        if self._service.is_busy():
            return False
        return True

    def sync_music_pose(self, is_playing: bool) -> None:
        cfg = self._service.config
        ui_cfg = getattr(cfg, "ui", None)
        companion_cfg = getattr(cfg, "companion", None)
        auto_poses = bool(getattr(ui_cfg, "auto_avatar_poses", True)) if ui_cfg is not None else True
        mode = str(getattr(companion_cfg, "mode", "normal") or "normal").lower().strip() if companion_cfg else "normal"

        should_engage = (
            is_playing
            and auto_poses
            and mode not in ("focus", "quiet")
            and not self.snapshot.game_mode_active
            and self.snapshot.perched
            and self.snapshot.avatar_state in ("idle", "landing")
        )
        if should_engage:
            if not self._music_pose_engaged:
                self._emit_avatar_state(None, text=None, metadata={"pose": "perch_music", "pose_auto": True})
                self._music_pose_engaged = True
            return

        if self._music_pose_engaged:
            self._emit_avatar_state(None, text=None, metadata={"pose": "normal", "pose_auto": True})
            self._music_pose_engaged = False

    def handle_companion_event(
        self,
        params: dict[str, Any],
        *,
        now: Optional[float] = None,
    ) -> Optional[dict[str, Any]]:
        ts = time.time() if now is None else float(now)
        ev_type = str(params.get("event_type") or "").strip()

        if "avatar_state" in params and params["avatar_state"] is not None:
            self.snapshot.avatar_state = str(params["avatar_state"])
        if "perched" in params and params["perched"] is not None:
            self.snapshot.perched = bool(params["perched"])
        if "music_playing" in params and params["music_playing"] is not None:
            self.snapshot.music_playing = bool(params["music_playing"])
        if "music_title" in params and params["music_title"] is not None:
            self.snapshot.music_title = str(params["music_title"])

        if ev_type == "avatar_state":
            self.sync_music_pose(self.snapshot.music_playing)
            return None

        if ev_type == "music_state":
            self.sync_music_pose(self.snapshot.music_playing)
            return None

        if ev_type != "avatar_interaction":
            return None

        interaction = str(params.get("interaction") or "").strip()
        intensity = float(params.get("intensity") if params.get("intensity") is not None else 1.0)
        self.snapshot.last_interaction = interaction
        self.snapshot.last_interaction_ts = ts
        self.snapshot.last_interaction_intensity = intensity

        if interaction not in ("wall_hit", "throw"):
            return None

        min_intensity = 0.35 if interaction == "wall_hit" else 0.45
        if intensity < min_intensity:
            return None

        if not self._is_proactive_allowed():
            return None

        if self._last_physics_reaction_ts > 0.0 and (ts - self._last_physics_reaction_ts) < self.physics_cooldown_secs:
            return None

        self._last_physics_reaction_ts = ts
        ui_cfg = getattr(self._service.config, "ui", None)
        lang = str(getattr(ui_cfg, "language", "ru") or "ru").lower().strip()
        bank = _PHYSICS_QUIPS_EN if lang == "en" else _PHYSICS_QUIPS_RU
        options = bank.get(interaction, bank["wall_hit"])
        text = random.choice(options)
        mood = "sarcastic" if interaction == "wall_hit" else "playful"

        self._emit_avatar_state(None, text=None, metadata={"mood": mood})
        payload = {
            "kind": "physics_reaction",
            "interaction": interaction,
            "text": text,
            "mood": mood,
            "auto_hide_ms": 6500,
        }
        self._service.broadcast_event("companion.proactive", payload)
        return payload

    def get_situational_summary(self, *, now: Optional[float] = None) -> str:
        ts = time.time() if now is None else float(now)
        snap = self.snapshot
        loc_parts = [f"состояние={snap.avatar_state}"]
        if snap.perched:
            loc_parts.append("сидишь на верхней рамке окна")
        elif snap.avatar_state == "peeking":
            loc_parts.append("выглядываешь с края экрана")

        lines = [f"- Тело: {', '.join(loc_parts)}."]
        if snap.focused_app:
            title_part = f" («{snap.focused_title[:60]}»)" if snap.focused_title else ""
            lines.append(f"- Активное окно: {snap.focused_app}{title_part}.")
        if snap.music_playing and snap.music_title:
            lines.append(f"- Сейчас играет: {snap.music_title[:80]}.")
        if snap.last_interaction and snap.last_interaction_ts > 0 and (ts - snap.last_interaction_ts) <= 60.0:
            lines.append(f"- Недавнее физ. событие: {snap.last_interaction}.")
        return "\n".join(lines)

    async def tick_once(self, *, now: Optional[float] = None) -> Optional[dict[str, Any]]:
        ts = time.time() if now is None else float(now)

        # 1. Game mode probe
        try:
            gm_fn = self._game_mode_probe or detect_game_mode
            gm = await _invoke_probe(gm_fn, use_thread=self._game_mode_probe is None)
            self.snapshot.game_mode_active = bool(getattr(gm, "active", gm))
        except Exception as exc:
            logger.debug("Game mode probe failed: %s", exc)

        # 2. Focused window probe
        try:
            fw_fn = self._focused_window_probe or desktop_backend.get_focused_window
            fw = await _invoke_probe(fw_fn, use_thread=self._focused_window_probe is None)
            if isinstance(fw, dict):
                app_id = str(fw.get("app_id") or "").strip()
                title = str(fw.get("title") or "").strip()
                low = app_id.lower()
                if app_id and not any(low == p or low.startswith(p) for p in _SELF_APP_PREFIXES):
                    self.snapshot.focused_app = app_id
                    self.snapshot.focused_title = title
        except Exception as exc:
            logger.debug("Focused window probe failed: %s", exc)

        # 3. SMTC music playback probe
        try:
            smtc_fn = self._smtc_probe or query_smtc_playback
            pb = await _invoke_probe(smtc_fn, use_thread=self._smtc_probe is None)
            playing = bool(getattr(pb, "is_playing", False))
            label = getattr(pb, "track_label", "")
            if not label:
                title = str(getattr(pb, "title", "") or "").strip()
                artist = str(getattr(pb, "artist", "") or "").strip()
                label = f"{artist} — {title}" if (artist and title) else (title or artist)
            self.snapshot.music_playing = playing
            self.snapshot.music_title = str(label or "")
            self.sync_music_pose(playing)
        except Exception as exc:
            logger.debug("SMTC probe failed: %s", exc)

        # 3b. Due persistent reminders & background event watchers (offloaded to worker thread so event loop never blocks)
        try:
            from ..core.config import get_user_config_dir
            from ..core.organizer import OrganizerStore

            expected_db = get_user_config_dir() / "organizer.db"
            cached_store = getattr(self, "_organizer_store", None)
            if cached_store is None or cached_store.db_path != expected_db:
                cached_store = await asyncio.to_thread(OrganizerStore, expected_db)
                self._organizer_store = cached_store

            due_items = await asyncio.to_thread(cached_store.pop_due_reminders, now=ts)
            ui_lang = str(getattr(getattr(self._service.config, "ui", None), "language", "ru") or "ru").strip().lower()
            is_en_ui = ui_lang.startswith("en")
            tts_allowed = (
                bool(getattr(getattr(self._service.config, "voice", None), "tts_enabled", False))
                and os.environ.get("QT_QPA_PLATFORM") != "offscreen"
                and str(getattr(getattr(self._service.config, "companion", None), "mode", "normal") or "normal").strip().lower() != "quiet"
            )
            for rem in due_items:
                msg_text = f"⏰ Reminder: {rem.title}" if is_en_ui else f"⏰ Напоминание: {rem.title}"
                self._service.broadcast_event(
                    "companion.proactive",
                    {
                        "kind": "reminder",
                        "reminder_id": rem.id,
                        "text": msg_text,
                        "mood": "playful",
                        "auto_hide_ms": 14000,
                    },
                )
                if tts_allowed:
                    agent_obj = getattr(self._service, "agent", None)
                    tts_obj = getattr(agent_obj, "tts", None)
                    prev_rem_task = getattr(self, "_rem_tts_task", None)
                    rem_busy = prev_rem_task is not None and not prev_rem_task.done()
                    if tts_obj is not None and not rem_busy and not (agent_obj is not None and agent_obj.is_speaking()):
                        spoken = f"Reminder: {rem.title}" if is_en_ui else f"Напоминание: {rem.title}"

                        rem_gen = 0
                        if agent_obj is not None:
                            agent_obj._tts_gen = getattr(agent_obj, "_tts_gen", 0) + 1
                            rem_gen = agent_obj._tts_gen

                        async def _speak_rem(
                            phrase: str = spoken,
                            engine: Any = tts_obj,
                            ag: Any = agent_obj,
                            my_gen: int = rem_gen,
                        ) -> None:
                            if ag is not None:
                                ag._tts_active = True
                                if hasattr(ag, "_emit_tts_state"):
                                    ag._emit_tts_state(True)
                            try:
                                await asyncio.wait_for(engine.speak(phrase), timeout=25.0)
                            except Exception:
                                pass
                            finally:
                                if ag is not None and my_gen == getattr(ag, "_tts_gen", my_gen):
                                    ag._tts_active = False
                                    if hasattr(ag, "_emit_tts_state"):
                                        ag._emit_tts_state(False)
                                    try:
                                        from ..ui.client import notify_avatar
                                        mood_now = str(getattr(getattr(ag, "emotions", None), "mood", "neutral") or "neutral")
                                        await asyncio.to_thread(notify_avatar, "idle", None, {"mood": mood_now})
                                    except Exception:
                                        pass

                        rem_task = asyncio.create_task(_speak_rem())
                        self._rem_tts_task = rem_task
                        if agent_obj is not None:
                            agent_obj._bg_tts_task = rem_task
        except Exception as exc:
            logger.debug("Organizer reminder poll failed: %s", exc)

        try:
            from ..tools.win_controls import event_watchers

            if event_watchers.list_all():
                triggered_watchers = await asyncio.to_thread(event_watchers.poll_triggered)
                for watcher, summary in triggered_watchers:
                    self._service.broadcast_event(
                        "companion.proactive",
                        {
                            "kind": "watcher",
                            "watcher_id": watcher.id,
                            "text": f"🔔 {summary}",
                            "mood": "playful",
                            "auto_hide_ms": 11000,
                        },
                    )
        except Exception as exc:
            logger.debug("Event watcher poll failed: %s", exc)

        # Shared screen-lock / active-call probe for proactive check-ins & initiative
        proactive_blocked_by_env: Optional[bool] = None

        async def _is_blocked_by_lock_or_call() -> bool:
            nonlocal proactive_blocked_by_env
            if proactive_blocked_by_env is not None:
                return proactive_blocked_by_env
            try:
                lock_fn = self._screen_locked_probe or is_screen_locked
                if bool(await _invoke_probe(lock_fn, use_thread=False)):
                    proactive_blocked_by_env = True
                    return True
                call_fn = self._call_active_probe or is_call_active
                if bool(await _invoke_probe(call_fn, use_thread=False)):
                    proactive_blocked_by_env = True
                    return True
            except Exception as exc:
                logger.debug("Screen lock / call probe failed: %s", exc)
            proactive_blocked_by_env = False
            return False

        # 3c. Editable Care Check-Ins (water / eyes / stretch / late night via %APPDATA%\Capri\check_ins.md)
        try:
            if self._is_proactive_allowed() and not await _is_blocked_by_lock_or_call():
                from ..core.care_checkins import CareCheckInEngine

                cfg_now = getattr(self._service, "config", None)
                ui_lang_ci = str(getattr(getattr(cfg_now, "ui", None), "language", "ru") or "ru").strip().lower()
                comp_mode_ci = str(getattr(getattr(cfg_now, "companion", None), "mode", "normal") or "normal").strip().lower()
                proactive_ci = bool(getattr(getattr(cfg_now, "companion", None), "proactive_enabled", True))
                care_enabled_ci = bool(getattr(getattr(cfg_now, "companion", None), "care_checkins_enabled", True))
                care_eng = getattr(self, "_care_engine", None)
                if care_eng is None:
                    care_eng = CareCheckInEngine(language=ui_lang_ci, started_at=ts)
                    self._care_engine = care_eng
                else:
                    care_eng.language = ui_lang_ci
                care_due = care_eng.poll(
                    now=ts,
                    companion_mode=comp_mode_ci,
                    proactive_enabled=(proactive_ci and care_enabled_ci),
                    game_mode_active=bool(self.snapshot.game_mode_active),
                )
                if care_due is not None:
                    care_cat, care_phrase = care_due
                    self._emit_avatar_state(None, text=None, metadata={"mood": "warm"})
                    self._service.broadcast_event(
                        "companion.proactive",
                        {
                            "kind": "care_checkin",
                            "category": care_cat,
                            "text": care_phrase,
                            "mood": "warm",
                            "auto_hide_ms": 11000,
                        },
                    )
        except Exception as exc:
            logger.debug("Care check-in poll failed: %s", exc)

        # 4. Periodic InitiativeEngine check
        if self._last_initiative_eval_ts > 0.0 and (ts - self._last_initiative_eval_ts) < self.initiative_interval_secs:
            return None

        if not self._is_proactive_allowed():
            return None

        if await _is_blocked_by_lock_or_call():
            return None

        self._last_initiative_eval_ts = ts
        agent = getattr(self._service, "agent", None)
        init_engine = getattr(agent, "initiative_engine", None)
        if init_engine is None:
            return None

        companion = getattr(self._service.config, "companion", None)
        mode = str(getattr(companion, "mode", "normal") or "normal") if companion else "normal"
        user_name = str(getattr(companion, "user_name", "") or "").strip() or "User"

        rec = init_engine.evaluate(
            companion_mode=mode,
            context_store=getattr(agent, "context_store", None),
            emotions=getattr(agent, "emotions", None),
            now=ts,
            game_mode_active=self.snapshot.game_mode_active,
            user_name=user_name,
        )
        if rec is None or not str(getattr(rec, "content", "") or "").strip():
            return None

        emotions = getattr(agent, "emotions", None)
        mood = str(getattr(emotions, "mood", "neutral") or "neutral")
        payload = {
            "kind": "initiative",
            "initiative_kind": str(getattr(rec, "kind", "idle_checkin")),
            "text": str(rec.content).strip(),
            "mood": mood,
            "auto_hide_ms": 9500,
        }
        self._emit_avatar_state("speaking", metadata={"mood": mood})
        self._service.broadcast_event("companion.proactive", payload)
        self._emit_avatar_state("idle", text=None, metadata={"mood": mood})
        return payload

    def start(self) -> None:
        if self._task is None or self._task.done():
            self._task = asyncio.create_task(self._run_loop(), name="capri-living-loop")

    async def stop(self) -> None:
        task = self._task
        self._task = None
        if task is not None and not task.done():
            task.cancel()
            try:
                await task
            except asyncio.CancelledError:
                pass
        self._notify_queue.clear()
        notify_task = self._notify_task
        self._notify_task = None
        if notify_task is not None and not notify_task.done():
            notify_task.cancel()
            try:
                await notify_task
            except asyncio.CancelledError:
                pass
        rem_task = getattr(self, "_rem_tts_task", None)
        self._rem_tts_task = None
        if rem_task is not None and not rem_task.done():
            rem_task.cancel()
            try:
                await rem_task
            except asyncio.CancelledError:
                pass

    async def _run_loop(self) -> None:
        while True:
            try:
                await self.tick_once()
            except asyncio.CancelledError:
                break
            except Exception as exc:
                logger.debug("Living loop tick error: %s", exc)
            try:
                await asyncio.sleep(self.poll_interval_secs)
            except asyncio.CancelledError:
                break
