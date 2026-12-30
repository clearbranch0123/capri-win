"""Tests for v0.8.1 editable Care Check-Ins (check_ins.md)."""

from __future__ import annotations

from pathlib import Path

from capri.core.care_checkins import CareCheckInEngine, parse_checkins_markdown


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
    p.write_text(
        "# Custom\n\n## Water\n\n## Eyes\n\n## Stretch\n\n## Late Night\n- Go sleep!\n",
        encoding="utf-8",
    )
    sections = parse_checkins_markdown(p.read_text(encoding="utf-8"))
    assert sections["water"] == []
    assert sections["late night"] == ["Go sleep!"]

    t0 = 1_700_000_000.0
    eng = CareCheckInEngine(checkins_path=p, language="en", started_at=t0)
    # Daytime: all daytime categories silenced -> None
    assert eng.poll(now=t0 + 20000, local_hour=15) is None
    # Late night (02:00): fires custom phrase
    res = eng.poll(now=t0 + 20000, local_hour=2)
    assert res == ("late night", "Go sleep!")
