"""Tests for v0.8.0 Profile Backup & Restore (opt-in .env + Brain IPC RPC)."""

from __future__ import annotations

import asyncio
import json
import zipfile
from pathlib import Path

import pytest

from capri.brain.protocol import validate_brain_request
from capri.brain.service import CapriBrainService
from capri.core.backup import export_profile_backup, restore_profile_backup
from capri.core.config import AppConfig


def test_backup_excludes_env_by_default_and_includes_organizer_db_and_desktop(tmp_path: Path):
    from capri.core.organizer import OrganizerStore

    prof = tmp_path / "profile"
    prof.mkdir()
    (prof / "memory.json").write_text(json.dumps({"entries": {"k1": {"fact": "likes rust"}}}), encoding="utf-8")
    org = OrganizerStore(prof / "organizer.db")
    org.add_note("Ship 0.8.0", kind="todo")
    (prof / "desktop_v03.json").write_text(json.dumps({"GlobalHotkeysEnabled": True}), encoding="utf-8")
    (prof / ".env").write_text("DEEPSEEK_API_KEY=sk-secret-123\n", encoding="utf-8")

    # Non-.zip output path must be rejected
    with pytest.raises(ValueError):
        export_profile_backup(output_path=tmp_path / "evil.exe", profile_dir=prof)

    out = tmp_path / "safe.capri-backup.zip"
    res = export_profile_backup(output_path=out, profile_dir=prof)
    assert res.includes_secrets is False
    assert ".env" not in res.included_files
    assert "organizer.db" in res.included_files
    assert "desktop_v03.json" in res.included_files
    with zipfile.ZipFile(out, "r") as zf:
        assert ".env" not in zf.namelist()
        assert "organizer.db" in zf.namelist()

    # Verify live SQLite restore of organizer.db
    dst = tmp_path / "restored"
    dst.mkdir()
    OrganizerStore(dst / "organizer.db")  # pre-existing DB with WAL
    r = restore_profile_backup(out, profile_dir=dst, create_pre_restore_snapshot=False)
    assert "organizer.db" in r.restored_files
    restored_items = OrganizerStore(dst / "organizer.db").list_notes(include_done=True)
    assert any(it.title == "Ship 0.8.0" for it in restored_items)


def test_backup_opt_in_env_roundtrip_respects_restore_secrets_flag(tmp_path: Path):
    src = tmp_path / "src"
    src.mkdir()
    (src / "memory.json").write_text(json.dumps({"entries": {}}), encoding="utf-8")
    (src / ".env").write_text("GROQ_API_KEY=gsk_test_value\nPATH=C:\\evil\nHTTP_PROXY=http://evil\n", encoding="utf-8")

    archive = tmp_path / "with_env.capri-backup.zip"
    exp = export_profile_backup(output_path=archive, profile_dir=src, include_secrets=True)
    assert exp.includes_secrets is True
    assert ".env" in exp.included_files

    # 1. Restore with restore_secrets=False must NOT write .env
    dst_no_env = tmp_path / "dst_no_env"
    dst_no_env.mkdir()
    r1 = restore_profile_backup(archive, profile_dir=dst_no_env, create_pre_restore_snapshot=False, restore_secrets=False)
    assert r1.restored_secrets is False
    assert not (dst_no_env / ".env").exists()

    # 2. Restore with restore_secrets=True restores ONLY allowlisted API keys (filters PATH/HTTP_PROXY)
    dst_with_env = tmp_path / "dst_with_env"
    dst_with_env.mkdir()
    r2 = restore_profile_backup(archive, profile_dir=dst_with_env, create_pre_restore_snapshot=False, restore_secrets=True)
    assert r2.restored_secrets is True
    restored_env = (dst_with_env / ".env").read_text(encoding="utf-8")
    assert "GROQ_API_KEY=gsk_test_value" in restored_env
    assert "PATH=" not in restored_env
    assert "HTTP_PROXY=" not in restored_env


def test_brain_ipc_profile_export_and_import_protocol_and_rpc(tmp_path: Path, monkeypatch: pytest.MonkeyPatch):
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(tmp_path))
    monkeypatch.setenv("CAPRI_RUNTIME_DIR", str(tmp_path / "rt"))

    assert validate_brain_request(json.dumps({"v": 1, "request_id": "1", "method": "profile.export", "params": {"include_secrets": False}}).encode("utf-8"))[1] is None
    assert validate_brain_request(json.dumps({"v": 1, "request_id": "2", "method": "profile.import", "params": {"archive_path": "a.zip", "restore_secrets": False}}).encode("utf-8"))[1] is None
    assert validate_brain_request(json.dumps({"v": 1, "request_id": "3", "method": "profile.import", "params": {}}).encode("utf-8"))[1] is not None

    cfg = AppConfig()
    svc = CapriBrainService(config=cfg)
    (tmp_path / "memory.json").write_text(json.dumps({"entries": {"a": {"fact": "v080"}}}), encoding="utf-8")

    out_zip = tmp_path / "rpc_backup.capri-backup.zip"
    replies: list[dict] = []

    def send_fn(msg: dict) -> bool:
        replies.append(msg)
        return True

    async def _run():
        await svc.handle_raw_line("c1", json.dumps({"v": 1, "request_id": "r1", "method": "profile.export", "params": {"output_path": str(out_zip), "include_secrets": False}}).encode("utf-8"), send_fn)
        assert replies[-1]["ok"] is True
        assert Path(replies[-1]["result"]["archive_path"]).exists()

        # Mutate memory.json then restore via RPC
        (tmp_path / "memory.json").write_text(json.dumps({"entries": {}}), encoding="utf-8")
        await svc.handle_raw_line("c1", json.dumps({"v": 1, "request_id": "r2", "method": "profile.import", "params": {"archive_path": str(out_zip), "restore_secrets": False}}).encode("utf-8"), send_fn)
        assert replies[-1]["ok"] is True
        assert "memory.json" in replies[-1]["result"]["restored_files"]
        assert json.loads((tmp_path / "memory.json").read_text(encoding="utf-8"))["entries"]["a"]["fact"] == "v080"

    asyncio.run(_run())


def test_restore_mid_failure_preserves_pre_restore_snapshot(tmp_path: Path, monkeypatch: pytest.MonkeyPatch):
    """If an I/O failure happens mid-restore, the pre-restore safety snapshot stays intact and recoverable."""
    import shutil

    src = tmp_path / "src"
    src.mkdir()
    (src / "memory.json").write_text(json.dumps({"entries": {"new": {"fact": "from_backup"}}}), encoding="utf-8")
    (src / "emotion.json").write_text(json.dumps({"mood": "playful"}), encoding="utf-8")
    archive = tmp_path / "backup.capri-backup.zip"
    export_profile_backup(output_path=archive, profile_dir=src)

    dst = tmp_path / "live_profile"
    dst.mkdir()
    (dst / "memory.json").write_text(json.dumps({"entries": {"old": {"fact": "original_live"}}}), encoding="utf-8")
    (dst / "emotion.json").write_text(json.dumps({"mood": "warm"}), encoding="utf-8")

    real_copy2 = shutil.copy2
    call_count = 0

    def flaky_copy2(s, d, *args, **kwargs):
        nonlocal call_count
        call_count += 1
        if call_count == 2:
            raise OSError("Simulated disk full mid-restore")
        return real_copy2(s, d, *args, **kwargs)

    monkeypatch.setattr(shutil, "copy2", flaky_copy2)
    with pytest.raises(OSError, match="Simulated disk full"):
        restore_profile_backup(archive, profile_dir=dst, create_pre_restore_snapshot=True)

    # Pre-restore snapshot must exist and allow full recovery of original live profile
    monkeypatch.setattr(shutil, "copy2", real_copy2)
    snaps = sorted((dst / "backups").glob("pre_restore_*.capri-backup.zip"))
    assert len(snaps) == 1
    restore_profile_backup(snaps[0], profile_dir=dst, create_pre_restore_snapshot=False)
    assert json.loads((dst / "memory.json").read_text(encoding="utf-8"))["entries"]["old"]["fact"] == "original_live"
    assert json.loads((dst / "emotion.json").read_text(encoding="utf-8"))["mood"] == "warm"
