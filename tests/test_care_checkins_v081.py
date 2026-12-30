"""Tests for v0.8.1 editable Care Check-Ins (check_ins.md) & backup integration."""

from __future__ import annotations

import asyncio
from pathlib import Path
from types import SimpleNamespace

from capri.brain.living_loop import LivingCompanionController
from capri.core.backup import export_profile_backup, restore_profile_backup
from capri.core.care_checkins import CareCheckInEngine, DEFAULT_CHECKINS_EN, DEFAULT_CHECKINS_RU, parse_checkins_markdown


def test_care_checkins_creates_default_file_and_respects_modes(tmp_path: Path):
    p = tmp_path / "check_ins.md"
    t0 = 1_700_000_000.0
    eng = CareCheckInEngine(checkins_path=p, language="ru", started_at=t0)

    # Not due immediately at t0
    assert eng.poll(now=t0 + 60, local_hour=14) is None

    # Suppressed in quiet, focus, game_mode, or proactive_enabled=False
    assert eng.poll(now=t0 + 7200, local_hour=14, companion_mode="quiet") is None
    assert eng.poll(now=t0 + 7200, local_hour=14, companion_mode="focus") is None
    assert eng.poll(now=t0 + 7200, local_hour=14, game_mode_active=True) is None
    assert eng.poll(now=t0 + 7200, local_hour=14, proactive_enabled=False) is None

    # Fires after 65 minutes in normal mode (creates check_ins.md)
    res = eng.poll(now=t0 + 3900, local_hour=14, companion_mode="normal")
    assert p.exists()
    assert res is not None
    cat, text = res
    assert cat in ("water", "eyes")
    assert len(text) > 5

    # Global anti-spam cooldown prevents another check-in within 20 minutes
    assert eng.poll(now=t0 + 4000, local_hour=14, companion_mode="normal") is None


def test_care_checkins_user_can_silence_category_and_trigger_late_night(tmp_path: Path):
    p = tmp_path / "check_ins.md"
    # Also test UTF-8 BOM tolerance (Notepad)
    p.write_text(
        "\ufeff# Custom\n\n## Water\n\n## Eyes\n\n## Stretch\n\n## Late Night\n- Go sleep!\n",
        encoding="utf-8",
    )
    sections = parse_checkins_markdown(p.read_text(encoding="utf-8-sig"))
    assert sections["water"] == []
    assert sections["late night"] == ["Go sleep!"]

    t0 = 1_700_000_000.0
    eng = CareCheckInEngine(checkins_path=p, language="en", started_at=t0)
    # Daytime: all daytime categories silenced -> None
    assert eng.poll(now=t0 + 4000, local_hour=15) is None
    # Late night (02:00): fires after ~1h even on fresh start
    res = eng.poll(now=t0 + 3700, local_hour=2)
    assert res == ("late night", "Go sleep!")


def test_care_checkins_language_switch_preserves_custom_edits(tmp_path: Path):
    p = tmp_path / "check_ins.md"
    eng = CareCheckInEngine(checkins_path=p, language="ru", started_at=1000.0)
    eng.ensure_default_file()
    assert p.read_text(encoding="utf-8").strip() == DEFAULT_CHECKINS_RU.strip()

    # Switching language updates unmodified default file
    eng.language = "en"
    eng.ensure_default_file()
    assert p.read_text(encoding="utf-8").strip() == DEFAULT_CHECKINS_EN.strip()

    # Custom user edits are NEVER overwritten on language switch
    custom = "# Mine\n\n## Water\n- Drink!\n"
    p.write_text(custom, encoding="utf-8")
    eng.language = "ru"
    eng.ensure_default_file()
    assert p.read_text(encoding="utf-8") == custom


def test_living_loop_tick_once_triggers_care_checkin_and_gates_lock_call_game(tmp_path: Path):
    events: list[tuple[str, dict]] = []
    avatar_calls: list[dict] = []

    service = SimpleNamespace(
        config=SimpleNamespace(
            ui=SimpleNamespace(language="en", auto_avatar_poses=False),
            companion=SimpleNamespace(mode="normal", proactive_enabled=True, user_name="Tester"),
        ),
        agent=None,
        is_busy=lambda: False,
        _active_chat_lock=None,
        broadcast_event=lambda name, data: events.append((name, data)),
        send_avatar_state=lambda state, text=None, metadata=None: avatar_calls.append(
            {"state": state, "text": text, "metadata": metadata}
        ),
    )

    locked = False
    in_call = False
    game_active = False
    ctrl = LivingCompanionController(
        service,
        focused_window_probe=lambda: ("", ""),
        game_mode_probe=lambda: game_active,
        smtc_probe=lambda: (False, ""),
        screen_locked_probe=lambda: locked,
        call_active_probe=lambda: in_call,
        avatar_notifier=lambda state, text=None, metadata=None: avatar_calls.append(
            {"state": state, "text": text, "metadata": metadata}
        ),
    )
    t0 = 1_700_000_000.0
    p = tmp_path / "check_ins.md"
    ctrl._care_engine = CareCheckInEngine(checkins_path=p, language="en", started_at=t0)

    # 1. Blocked while screen is locked
    locked = True
    asyncio.run(ctrl.tick_once(now=t0 + 4000))
    assert not any(d.get("kind") == "care_checkin" for _, d in events)

    # 2. Blocked while in a call
    locked = False
    in_call = True
    asyncio.run(ctrl.tick_once(now=t0 + 4100))
    assert not any(d.get("kind") == "care_checkin" for _, d in events)

    # 3. Blocked during game mode
    in_call = False
    game_active = True
    asyncio.run(ctrl.tick_once(now=t0 + 4200))
    assert not any(d.get("kind") == "care_checkin" for _, d in events)

    # 3b. Blocked when companion.care_checkins_enabled is False
    game_active = False
    service.config.companion.care_checkins_enabled = False
    asyncio.run(ctrl.tick_once(now=t0 + 4250))
    assert not any(d.get("kind") == "care_checkin" for _, d in events)

    # 4. Fires cleanly when unblocked, emitting warm mood + proactive event
    service.config.companion.care_checkins_enabled = True
    asyncio.run(ctrl.tick_once(now=t0 + 4300))
    care_events = [d for name, d in events if name == "companion.proactive" and d.get("kind") == "care_checkin"]
    assert len(care_events) == 1
    assert care_events[0]["mood"] == "warm"
    assert any((c.get("metadata") or {}).get("mood") == "warm" for c in avatar_calls)


def test_backup_includes_and_restores_check_ins_md(tmp_path: Path):
    src = tmp_path / "src_profile"
    dst = tmp_path / "dst_profile"
    src.mkdir()
    dst.mkdir()
    custom_md = "# Custom Care\n\n## Water\n- Hydrate!\n"
    (src / "check_ins.md").write_text(custom_md, encoding="utf-8")

    archive = tmp_path / "test_care.zip"
    res = export_profile_backup(output_path=archive, profile_dir=src)
    assert "check_ins.md" in res.included_files

    restored = restore_profile_backup(archive_path=archive, profile_dir=dst, create_pre_restore_snapshot=False)
    assert "check_ins.md" in restored.restored_files
    assert (dst / "check_ins.md").read_text(encoding="utf-8") == custom_md
