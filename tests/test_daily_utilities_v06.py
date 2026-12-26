"""
Unit tests for Capri v0.6.0 Stage 1 daily utilities:
- Persistent SQLite reminders/alarms & Notes/To-Do (`OrganizerStore` + tools + LivingCompanionController poll)
- Document readers (`.docx`, `.xlsx`, `.pdf`)
- Safe file tools (`move_file`, `create_zip_archive`, `trash_file` policy & Win32 call mock)
- Clipboard tools (mocked Win32 helpers)
- Windows quick controls & background event watchers (`EventWatcherRegistry`, `schedule_pc_power`, `.lnk` ranking)
- `ToolPolicyEngine` gating for all new tools
"""

from __future__ import annotations

import json
import zipfile
from pathlib import Path

import pytest

from capri.brain.service import CapriBrainService
from capri.core.config import AppConfig
from capri.core.doc_reader import extract_document_text
from capri.core.organizer import OrganizerStore, parse_reminder_due_time
from capri.core.policy import ToolPolicyEngine
from capri.core.sessions import SessionManager
from capri.tools.win_controls import EventWatcherRegistry


def test_parse_reminder_due_time_variants():
    base = 1_766_600_000.0  # fixed timestamp
    assert parse_reminder_due_time("15m", now=base) == pytest.approx(base + 900.0)
    assert parse_reminder_due_time("1h30m", now=base) == pytest.approx(base + 5400.0)
    assert parse_reminder_due_time("через 20 минут", now=base) == pytest.approx(base + 1200.0)
    assert parse_reminder_due_time("12", now=base) == pytest.approx(base + 720.0)
    assert parse_reminder_due_time("300s", now=base) == pytest.approx(base + 300.0)
    iso = parse_reminder_due_time("2026-12-26 09:30", now=base)
    assert iso is not None and iso > base
    clock = parse_reminder_due_time("23:59", now=base)
    assert clock is not None and clock > base
    assert parse_reminder_due_time("непонятное время", now=base) is None


def test_organizer_store_reminders_and_notes_persist_across_restarts(tmp_path: Path):
    db = tmp_path / "organizer.db"
    store1 = OrganizerStore(db_path=db)

    r_once = store1.add_reminder("Выпить воды", due_at=1000.0, recurrence="none", now=900.0)
    r_daily = store1.add_reminder("Стендап", due_at=1000.0, recurrence="daily", now=900.0)
    n1 = store1.add_note("Купить кофе", kind="todo", body="Зёрна эфиопия", now=900.0)
    n2 = store1.add_note("Идея для v0.6.0", kind="note", tags="capri,ui", now=901.0)

    # Simulate restart by opening a fresh OrganizerStore on the same SQLite DB
    store2 = OrganizerStore(db_path=db)
    assert len(store2.list_reminders()) == 2
    assert len(store2.list_notes()) == 2

    # Pop due reminders at t=1005 -> one-shot disables itself, daily advances by +86400s
    fired = store2.pop_due_reminders(now=1005.0)
    assert [r.id for r in fired] == [r_once.id, r_daily.id]

    remaining = store2.list_reminders()
    assert len(remaining) == 1
    assert remaining[0].id == r_daily.id
    assert remaining[0].due_at == pytest.approx(1000.0 + 86400.0)
    assert remaining[0].fired_count == 1

    # Cancel remaining reminder & complete/delete notes
    assert store2.cancel_reminder(r_daily.id) == 1
    assert store2.list_reminders() == []

    assert store2.set_todo_done(n1.id, done=True) is True
    active_todos = store2.list_notes(kind="todo", include_done=False)
    assert active_todos == []
    assert store2.delete_note(n2.id) is True
    assert len(store2.list_notes(include_done=True)) == 1


@pytest.mark.asyncio
async def test_living_loop_fires_due_reminder_and_watcher_proactively(tmp_path: Path, monkeypatch):
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(tmp_path / "cfg"))
    monkeypatch.setenv("CAPRI_RUNTIME_DIR", str(tmp_path / "run"))

    store = OrganizerStore()
    store.add_reminder("Позвонить маме", due_at=100.0, now=50.0)

    cfg = AppConfig()
    sm = SessionManager(db_path=tmp_path / "cfg" / "sessions.db")
    svc = CapriBrainService(config=cfg, session_manager=sm)
    svc.living._game_mode_probe = lambda: False
    svc.living._focused_window_probe = lambda: {}
    svc.living._smtc_probe = lambda: None

    frames: list[dict] = []
    svc._client_senders["ui"] = lambda frame: (frames.append(frame), True)[1]

    await svc.living.tick_once(now=150.0)
    rem_events = [
        f for f in frames
        if f.get("event_type") == "companion.proactive" and f.get("data", {}).get("kind") == "reminder"
    ]
    assert len(rem_events) == 1
    assert "Позвонить маме" in rem_events[0]["data"]["text"]


def test_document_readers_docx_xlsx_and_pdf(tmp_path: Path):
    # 1. Synthetic minimal .docx
    docx_path = tmp_path / "sample.docx"
    doc_xml = (
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
        "<w:body>"
        "<w:p><w:r><w:t>Привет из Word!</w:t></w:r></w:p>"
        "<w:tbl><w:tr>"
        "<w:tc><w:p><w:r><w:t>ColA</w:t></w:r></w:p></w:tc>"
        "<w:tc><w:p><w:r><w:t>ColB</w:t></w:r></w:p></w:tc>"
        "</w:tr></w:tbl>"
        "</w:body></w:document>"
    )
    with zipfile.ZipFile(docx_path, "w") as zf:
        zf.writestr("word/document.xml", doc_xml)
    docx_text = extract_document_text(docx_path)
    assert "Привет из Word!" in docx_text
    assert "ColA | ColB" in docx_text

    # 2. Synthetic minimal .xlsx
    xlsx_path = tmp_path / "budget.xlsx"
    ss_xml = (
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
        "<si><t>Item</t></si><si><t>Coffee</t></si>"
        "</sst>"
    )
    sheet_xml = (
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
        "<sheetData>"
        '<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1"><v>100</v></c></row>'
        '<row r="2"><c r="A2" t="s"><v>1</v></c><c r="B2"><v>250</v></c></row>'
        "</sheetData></worksheet>"
    )
    with zipfile.ZipFile(xlsx_path, "w") as zf:
        zf.writestr("xl/sharedStrings.xml", ss_xml)
        zf.writestr("xl/worksheets/sheet1.xml", sheet_xml)
    xlsx_text = extract_document_text(xlsx_path)
    assert "Item | 100" in xlsx_text
    assert "Coffee | 250" in xlsx_text

    # 3. Synthetic minimal PDF
    pdf_path = tmp_path / "note.pdf"
    pdf_bytes = (
        b"%PDF-1.4\n"
        b"1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n"
        b"2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n"
        b"3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 300 144] /Contents 4 0 R "
        b"/Resources << /Font << /F1 5 0 R >> >> >> endobj\n"
        b"4 0 obj << /Length 44 >> stream\n"
        b"BT /F1 12 Tf 10 100 Td (Hello Capri PDF) Tj ET\n"
        b"endstream endobj\n"
        b"5 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj\n"
        b"xref\n0 6\n0000000000 65535 f \n"
        b"trailer << /Size 6 /Root 1 0 R >>\nstartxref\n320\n%%EOF\n"
    )
    pdf_path.write_bytes(pdf_bytes)
    pdf_text = extract_document_text(pdf_path)
    assert "Hello Capri PDF" in pdf_text


@pytest.mark.asyncio
async def test_move_file_zip_archive_and_trash_file(tmp_path: Path, monkeypatch):
    from capri.tools.fs import create_zip_archive, move_file, trash_file

    src = tmp_path / "alpha.txt"
    src.write_text("hello capri", encoding="utf-8")
    folder = tmp_path / "sorted"
    folder.mkdir()

    res_mv = await move_file(str(src), str(folder))
    moved = folder / "alpha.txt"
    assert "Успешно перемещено" in res_mv
    assert moved.exists() and not src.exists()

    # Overwrite=True must replace atomically and preserve existing target if cross-drive copy fails partway
    src2 = tmp_path / "beta.txt"
    src2.write_text("new content", encoding="utf-8")
    res_ow = await move_file(str(src2), str(moved), overwrite=True)
    assert "Успешно перемещено" in res_ow
    assert moved.read_text(encoding="utf-8") == "new content"
    assert not src2.exists()

    # Overwriting an existing directory must be rejected
    dir_target = tmp_path / "keep_dir"
    (dir_target / "gamma.txt").mkdir(parents=True)
    src3 = tmp_path / "gamma.txt"
    src3.write_text("gamma", encoding="utf-8")
    res_dir_err = await move_file(str(src3), str(dir_target), overwrite=True)
    assert "Нельзя перезаписать существующую папку" in res_dir_err
    assert src3.exists()

    # Simulate cross-drive EXDEV + partial write failure in shutil.move -> original target must be restored
    import errno as _errno
    import os as _os
    import shutil as _shutil

    src4 = tmp_path / "delta.txt"
    src4.write_text("delta", encoding="utf-8")
    real_replace = _os.replace
    exdev_fired = {"done": False}

    def _fake_replace(a, b):
        if not exdev_fired["done"] and str(a) == str(src4) and str(b) == str(moved):
            exdev_fired["done"] = True
            raise OSError(_errno.EXDEV, "Cross-device link")
        return real_replace(a, b)

    def _failing_move(a, b):
        Path(b).write_text("CORRUPT_PARTIAL", encoding="utf-8")
        raise OSError("Simulated disk full")

    with monkeypatch.context() as mp:
        mp.setattr("capri.tools.fs.os.replace", _fake_replace)
        mp.setattr(_shutil, "move", _failing_move)
        res_fail = await move_file(str(src4), str(moved), overwrite=True)
    assert "Ошибка перемещения" in res_fail
    assert moved.read_text(encoding="utf-8") == "new content"
    assert not list(moved.parent.glob(".capri_bak_*.tmp"))

    zip_dst = tmp_path / "bundle.zip"
    res_zip = await create_zip_archive(str(folder), str(zip_dst))
    assert "ZIP-архив создан" in res_zip
    assert zip_dst.exists()
    orig_zip_bytes = zip_dst.read_bytes()
    with zipfile.ZipFile(zip_dst, "r") as zf:
        assert any("alpha.txt" in n for n in zf.namelist())

    # Existing archive must never be truncated, overwritten, or deleted on retry
    res_dup = await create_zip_archive(str(folder), str(zip_dst))
    assert "уже существует" in res_dup.lower()
    assert zip_dst.read_bytes() == orig_zip_bytes

    # Verify trash_file routes strictly through _send_to_recycle_bin_win32 (never permanent delete)
    trashed: list[Path] = []
    monkeypatch.setattr(
        "capri.tools.fs._send_to_recycle_bin_win32",
        lambda p: (trashed.append(p) or True, f"Отправлено в Корзину Windows: {p}"),
    )
    res_tr = await trash_file(str(moved))
    assert "Корзину Windows" in res_tr
    assert trashed == [moved.resolve()]


def test_event_watcher_registry_download_file_and_process(tmp_path: Path):
    reg = EventWatcherRegistry()

    # 1. download_complete ignores .crdownload and fires once real file appears
    dl_dir = tmp_path / "Downloads"
    dl_dir.mkdir()
    (dl_dir / "old.iso").write_bytes(b"old")
    reg.add("download_complete", str(dl_dir), label="Downloads")
    (dl_dir / "installer.exe.crdownload").write_bytes(b"part")
    assert reg.poll_triggered() == []

    (dl_dir / "installer.exe.crdownload").unlink()
    (dl_dir / "installer.exe").write_bytes(b"done")
    hits = reg.poll_triggered()
    assert len(hits) == 1 and "installer.exe" in hits[0][1]

    # 2. process_exit waits until seen process exits
    reg.add("process_exit", "cargo", label="cargo build")
    assert reg.poll_triggered(process_names_fn=lambda: ["cargo.exe", "explorer.exe"]) == []
    hits2 = reg.poll_triggered(process_names_fn=lambda: ["explorer.exe"])
    assert len(hits2) == 1 and "cargo build" in hits2[0][1]


def test_policy_engine_gates_v06_daily_utility_tools():
    safe_pol = ToolPolicyEngine(mode="safe")
    ask_pol = ToolPolicyEngine(mode="ask")
    trusted_pol = ToolPolicyEngine(mode="trusted")

    # Read-only utilities allowed in all modes (except sensitive paths in read_document)
    for t in ("list_reminders", "list_notes", "get_brightness", "list_audio_outputs", "list_watchers"):
        assert safe_pol.evaluate(t, {}).action == "allow"

    # Clipboard reads are protected against silent prompt-injection exfiltration in SAFE/ASK, seamless in TRUSTED
    assert safe_pol.evaluate("read_clipboard", {}).action == "deny"
    assert ask_pol.evaluate("read_clipboard", {}).action == "ask"
    assert trusted_pol.evaluate("read_clipboard", {}).action == "allow"

    # watch_event rejects sensitive paths in SAFE and prompts in ASK/TRUSTED
    assert safe_pol.evaluate("watch_event", {"kind": "file_ready", "target": r"C:\Users\demo\.env"}).action == "deny"
    assert trusted_pol.evaluate("watch_event", {"kind": "file_ready", "target": r"C:\Users\demo\.env"}).action == "ask"

    assert safe_pol.evaluate("read_document", {"path": r"C:\Users\demo\Documents\report.pdf"}).action == "allow"
    assert safe_pol.evaluate("read_document", {"path": r"C:\Users\demo\.env"}).action == "deny"

    # trash_file & schedule_pc_power ALWAYS require confirmation in ask & trusted, denied in safe
    assert safe_pol.evaluate("trash_file", {"path": r"C:\Temp\a.txt"}).action == "deny"
    assert ask_pol.evaluate("trash_file", {"path": r"C:\Temp\a.txt"}).action == "ask"
    assert trusted_pol.evaluate("trash_file", {"path": r"C:\Temp\a.txt"}).action == "ask"

    assert safe_pol.evaluate("schedule_pc_power", {"action": "shutdown", "minutes": 30}).action == "deny"
    assert ask_pol.evaluate("schedule_pc_power", {"action": "shutdown", "minutes": 30}).action == "ask"
    assert trusted_pol.evaluate("schedule_pc_power", {"action": "shutdown", "minutes": 30}).action == "ask"
    assert safe_pol.evaluate("schedule_pc_power", {"action": "cancel"}).action == "allow"

    # move_file / create_zip_archive allowed in trusted for normal paths, ask on sensitive paths
    assert trusted_pol.evaluate("move_file", {"source": r"C:\Temp\a.txt", "destination": r"C:\Temp\b.txt"}).action == "allow"
    assert trusted_pol.evaluate("move_file", {"source": r"C:\Temp\a.txt", "destination": r"C:\Windows\System32\x.dll"}).action == "ask"


def test_start_menu_lnk_ranking_skips_uninstallers(tmp_path: Path, monkeypatch):
    from capri.tools.desktop import _resolve_windows_app_target

    prog = tmp_path / "StartMenu" / "Programs"
    prog.mkdir(parents=True)
    (prog / "Uninstall MyTool.lnk").write_bytes(b"")
    (prog / "MyTool.lnk").write_bytes(b"")

    monkeypatch.setenv("APPDATA", str(tmp_path))
    monkeypatch.setenv("ProgramData", str(tmp_path / "empty_pd"))
    # Create matching Microsoft\Windows\Start Menu\Programs under tmp_path
    sm_dir = tmp_path / "Microsoft" / "Windows" / "Start Menu" / "Programs"
    sm_dir.mkdir(parents=True)
    (sm_dir / "Uninstall MyTool.lnk").write_bytes(b"")
    real_lnk = sm_dir / "MyTool.lnk"
    real_lnk.write_bytes(b"")

    found = _resolve_windows_app_target("mytool")
    assert found == real_lnk


@pytest.mark.asyncio
async def test_hardening_xml_entity_past_reminder_and_self_move(tmp_path: Path, monkeypatch):
    from capri.tools.fs import move_file
    from capri.tools.organizer import add_reminder

    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(tmp_path / "cfg"))

    # 1. XML DTD/ENTITY bomb rejected inside .docx
    evil_docx = tmp_path / "evil.docx"
    with zipfile.ZipFile(evil_docx, "w") as zf:
        zf.writestr(
            "word/document.xml",
            '<?xml version="1.0"?><!DOCTYPE lolz [<!ENTITY lol "lol">]><root>&lol;</root>',
        )
    with pytest.raises(ValueError, match="DTD/entity"):
        extract_document_text(evil_docx)

    # 2. Explicit past one-shot reminder rejected
    past_res = await add_reminder("Старый год", "2020-01-01 10:00", recurrence="none")
    assert "в прошлом" in past_res

    # 3. Moving a directory into itself is rejected cleanly
    parent_dir = tmp_path / "project"
    sub_dir = parent_dir / "nested"
    sub_dir.mkdir(parents=True)
    self_mv = await move_file(str(parent_dir), str(sub_dir))
    assert "внутрь самой себя" in self_mv


@pytest.mark.asyncio
async def test_audit_regression_junctions_utf16_xml_pdf_bomb_watchers_and_session_exclusions(
    tmp_path: Path, monkeypatch
):
    import subprocess
    import sys
    import zlib
    from capri.core.doc_reader import _fallback_extract_pdf_text
    from capri.tools.fs import create_zip_archive, move_file, trash_file

    # M1 & M2: Real Windows NTFS junction must be blocked by trash_file/move_file and skipped by create_zip_archive
    if sys.platform == "win32":
        secret_dir = tmp_path / "secret_target"
        secret_dir.mkdir()
        (secret_dir / "secret.txt").write_text("TOP_SECRET", encoding="utf-8")

        work_dir = tmp_path / "work"
        work_dir.mkdir()
        (work_dir / "normal.txt").write_text("hello", encoding="utf-8")
        junc = work_dir / "link_to_secret"
        subprocess.run(
            ["cmd.exe", "/c", "mklink", "/J", str(junc), str(secret_dir)],
            check=True,
            capture_output=True,
        )

        called_recycle = []
        monkeypatch.setattr(
            "capri.tools.fs._send_to_recycle_bin_win32",
            lambda p: (called_recycle.append(p) or True, "ok"),
        )
        res_trash = await trash_file(str(junc))
        assert "Отклонено" in res_trash and called_recycle == []

        # Nested junction inside a folder must also block both trash_file(work_dir) and move_file(work_dir, ...)
        res_trash_parent = await trash_file(str(work_dir))
        assert "Отклонено" in res_trash_parent and called_recycle == []

        res_mv = await move_file(str(junc), str(tmp_path / "moved_junc"))
        assert "Отклонено" in res_mv and secret_dir.exists()

        res_mv_parent = await move_file(str(work_dir), str(tmp_path / "moved_work_dir"))
        assert "Отклонено" in res_mv_parent and work_dir.exists() and not (tmp_path / "moved_work_dir").exists()

        zip_out = tmp_path / "safe.zip"
        res_zip = await create_zip_archive(str(work_dir), str(zip_out))
        assert "ZIP-архив создан" in res_zip
        with zipfile.ZipFile(zip_out, "r") as zf:
            names = zf.namelist()
            assert any("normal.txt" in n for n in names)
            assert not any("secret.txt" in n for n in names)

        # Clean up junction safely before tmp_path teardown
        subprocess.run(["cmd.exe", "/c", "rmdir", str(junc)], capture_output=True)

        # M5: _verify_recycle_bin_safe_win32 must fail-closed if BitBucket registry cannot be read
        import winreg
        from capri.tools.fs import _verify_recycle_bin_safe_win32

        sample_f = tmp_path / "rb_check.txt"
        sample_f.write_text("hi", encoding="utf-8")
        orig_open_key = winreg.OpenKey

        def _fail_bitbucket(hive, sub_key, *a, **kw):
            if "BitBucket" in str(sub_key):
                raise FileNotFoundError("BitBucket volume key missing")
            return orig_open_key(hive, sub_key, *a, **kw)

        monkeypatch.setattr(winreg, "OpenKey", _fail_bitbucket)
        rb_ok, rb_err = _verify_recycle_bin_safe_win32(sample_f)
        assert rb_ok is False and "безвозвратное удаление запрещено" in rb_err

    # M3: UTF-16LE XML and >4KB comment preamble billion-laughs must both be rejected by Expat handler
    utf16_docx = tmp_path / "utf16_evil.docx"
    utf16_xml = (
        '<?xml version="1.0" encoding="utf-16"?>'
        '<!DOCTYPE lolz [<!ENTITY a "xxxxxxxxxx">]>'
        '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>&a;</w:t></w:r></w:p></w:body></w:document>'
    ).encode("utf-16")
    with zipfile.ZipFile(utf16_docx, "w") as zf:
        zf.writestr("word/document.xml", utf16_xml)
    with pytest.raises(ValueError, match="DTD/entity"):
        extract_document_text(utf16_docx)

    padded_docx = tmp_path / "padded_evil.docx"
    padding = "<!-- " + ("A" * 5000) + " -->"
    padded_xml = (
        f'<?xml version="1.0" encoding="UTF-8"?>{padding}'
        '<!DOCTYPE lolz [<!ENTITY a "bbbbbbbbbb">]>'
        '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>&a;</w:t></w:r></w:p></w:body></w:document>'
    )
    with zipfile.ZipFile(padded_docx, "w") as zf:
        zf.writestr("word/document.xml", padded_xml)
    with pytest.raises(ValueError, match="DTD/entity"):
        extract_document_text(padded_docx)

    # L6: move_file and create_zip_archive must be excluded from session-level approval bypass in ASK mode
    ask_pol = ToolPolicyEngine(mode="ask")
    ask_pol.approve_for_session("move_file", session_id="s1")
    ask_pol.approve_for_session("create_zip_archive", session_id="s1")
    assert "move_file" not in ask_pol._session_approved_tools
    assert "create_zip_archive" not in ask_pol._session_approved_tools

    # L7: Pre-1970 ISO dates on Windows must return None cleanly instead of raising OSError
    for pre_epoch in ("1970-01-01 00:00", "1960-01-01 00:00", "0001-01-01 00:00"):
        assert parse_reminder_due_time(pre_epoch) is None

    # L8: Exact process matching ("car" != "cargo") and 0-byte file_ready support
    reg = EventWatcherRegistry()
    reg.add("process_exit", "car", label="car")
    # First poll: "cargo.exe" is running, NOT "car.exe" -> must not mark seen_running=True
    assert reg.poll_triggered(process_names_fn=lambda: ["cargo.exe"]) == []
    assert reg.list_all()[0].seen_running is False

    empty_file = tmp_path / "empty.flag"
    empty_file.write_bytes(b"")
    reg.add("file_ready", str(empty_file), label="empty.flag")
    assert reg.poll_triggered() == []  # first observation records last_size=0
    hits_empty = reg.poll_triggered()  # second observation confirms stable 0-byte file
    assert len(hits_empty) == 1 and "empty.flag" in hits_empty[0][1]

    # L9/L3: Oversized >4MB FlateDecode stream is safely skipped without aborting extraction of remaining PDF text
    bomb_stream = zlib.compress(b"A" * (5 * 1024 * 1024))
    ok_stream = zlib.compress(b"BT /F1 12 Tf (After Big Stream) Tj ET")
    bomb_pdf = (
        b"%PDF-1.4\nstream\n" + bomb_stream + b"\nendstream\n"
        b"stream\n" + ok_stream + b"\nendstream\n%%EOF"
    )
    extracted_after_skip = _fallback_extract_pdf_text(bomb_pdf)
    assert "After Big Stream" in extracted_after_skip
