"""
CAPRI-WIN // Persistent Organizer Store (SQLite: Reminders, Alarms, Notes & To-Do).

Zero-Qt, thread-safe SQLite store living at `%APPDATA%\\Capri\\organizer.db`
(overridable via `CAPRI_CONFIG_DIR` or explicit `db_path` for tests).
Reminders survive reboots and support one-shot and recurring schedules
(`none`, `daily`, `weekly`, `interval:<seconds>`).
"""

from __future__ import annotations

import contextlib
import logging
import re
import sqlite3
import threading
import time
import uuid
from dataclasses import dataclass
from datetime import datetime, timedelta
from pathlib import Path
from typing import Iterator, Optional

from .config import get_user_config_dir

logger = logging.getLogger(__name__)

_VALID_RECURRENCES = ("none", "daily", "weekly")
_INTERVAL_RE = re.compile(r"^interval:(\d+)$")


@dataclass
class ReminderRecord:
    id: str
    title: str
    due_at: float
    recurrence: str = "none"
    enabled: bool = True
    fired_count: int = 0
    last_fired_at: float = 0.0
    created_at: float = 0.0


@dataclass
class NoteRecord:
    id: str
    kind: str  # "note" | "todo"
    title: str
    body: str = ""
    done: bool = False
    tags: str = ""
    created_at: float = 0.0
    updated_at: float = 0.0


def normalize_recurrence(raw: str) -> str:
    val = (raw or "none").strip().lower()
    if val in ("", "once", "none", "однократно", "нет"):
        return "none"
    if val in ("daily", "everyday", "каждый день", "ежедневно"):
        return "daily"
    if val in ("weekly", "everyweek", "каждую неделю", "еженедельно"):
        return "weekly"
    m = _INTERVAL_RE.match(val)
    if m:
        secs = max(60, min(30 * 86400, int(m.group(1))))
        return f"interval:{secs}"
    return "none"


def parse_reminder_due_time(when: str, *, now: Optional[float] = None) -> Optional[float]:
    """
    Parse flexible RU/EN reminder time strings into a Unix timestamp:
    - Bare positive integer: minutes (e.g. '12' -> in 12 minutes; use '30s' for seconds)
    - Relative: '15m', '2h', '90s', '1h30m', 'через 20 минут', 'in 10 min', 'через 2 часа'
    - Clock time today/tomorrow: '18:30', 'в 09:00', 'завтра 10:15', 'tomorrow 08:00'
    - ISO / explicit date-time: '2026-12-26 09:30', '2026-12-26T09:30'
    """
    raw = (when or "").strip()
    if not raw:
        return None
    ts_now = time.time() if now is None else float(now)
    try:
        dt_now = datetime.fromtimestamp(ts_now)
    except (ValueError, OSError, OverflowError):
        return None
    low = raw.lower()

    # 1. Explicit ISO date-time
    iso_m = re.match(r"^(\d{4})-(\d{2})-(\d{2})[t\s]+(\d{1,2}):(\d{2})(?::(\d{2}))?$", low)
    if iso_m:
        try:
            dt = datetime(
                int(iso_m.group(1)),
                int(iso_m.group(2)),
                int(iso_m.group(3)),
                int(iso_m.group(4)),
                int(iso_m.group(5)),
                int(iso_m.group(6) or 0),
            )
            return dt.timestamp()
        except (ValueError, OSError, OverflowError):
            return None

    # 2. Bare positive integer -> minutes (e.g. "12" = in 12 minutes; use "30s" for seconds)
    if re.fullmatch(r"\d+", low):
        mins = int(low)
        if 1 <= mins <= 525_600:
            return ts_now + (mins * 60)
        return None

    # 3. Relative durations (e.g. "1h30m", "через 15 минут", "in 2 hours 10 min")
    rel_matches = re.findall(
        r"(\d+)\s*(дн\w*|д|days?|d|час\w*|ч|hours?|hrs?|h|мин\w*|м|minutes?|mins?|m|сек\w*|с|seconds?|secs?|s)(?![a-zA-Zа-яА-ЯёЁ])",
        low,
    )
    if rel_matches and not re.search(r"\d{1,2}:\d{2}", low):
        total_secs = 0
        for num_s, unit in rel_matches:
            n = int(num_s)
            if unit.startswith(("д", "d")):
                total_secs += n * 86400
            elif unit.startswith(("ч", "h")):
                total_secs += n * 3600
            elif unit.startswith(("м", "m")):
                total_secs += n * 60
            elif unit.startswith(("с", "s")):
                total_secs += n
        if total_secs > 0:
            return ts_now + total_secs

    # 4. Clock time ("18:30", "завтра 09:00", "tomorrow at 14:15")
    clock_m = re.search(r"\b(\d{1,2}):(\d{2})\b", low)
    if clock_m:
        hour = int(clock_m.group(1))
        minute = int(clock_m.group(2))
        if 0 <= hour <= 23 and 0 <= minute <= 59:
            target = dt_now.replace(hour=hour, minute=minute, second=0, microsecond=0)
            wants_tomorrow = bool(re.search(r"\b(завтра|tomorrow)\b", low))
            if wants_tomorrow:
                target = target + timedelta(days=1)
            elif target.timestamp() <= ts_now:
                target = target + timedelta(days=1)
            return target.timestamp()

    return None


def _advance_recurrence(due_at: float, recurrence: str, now: float) -> Optional[float]:
    if recurrence == "daily":
        nxt = due_at + 86400.0
        while nxt <= now:
            nxt += 86400.0
        return nxt
    if recurrence == "weekly":
        nxt = due_at + 7 * 86400.0
        while nxt <= now:
            nxt += 7 * 86400.0
        return nxt
    m = _INTERVAL_RE.match(recurrence)
    if m:
        step = float(max(60, int(m.group(1))))
        nxt = due_at + step
        while nxt <= now:
            nxt += step
        return nxt
    return None


class OrganizerStore:
    """Thread-safe SQLite store for persistent reminders/alarms and notes/To-Do items."""

    def __init__(self, db_path: Optional[Path] = None):
        self._explicit_db_path = Path(db_path) if db_path is not None else None
        self._lock = threading.RLock()
        self._init_schema()

    @property
    def db_path(self) -> Path:
        if self._explicit_db_path is not None:
            return self._explicit_db_path
        return get_user_config_dir() / "organizer.db"

    @contextlib.contextmanager
    def _connect(self) -> Iterator[sqlite3.Connection]:
        path = self.db_path
        path.parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(str(path), timeout=5.0)
        conn.row_factory = sqlite3.Row
        try:
            yield conn
            conn.commit()
        except Exception:
            conn.rollback()
            raise
        finally:
            conn.close()

    def _init_schema(self) -> None:
        with self._lock, self._connect() as conn:
            conn.execute("PRAGMA journal_mode=WAL")
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS reminders (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    due_at REAL NOT NULL,
                    recurrence TEXT NOT NULL DEFAULT 'none',
                    enabled INTEGER NOT NULL DEFAULT 1,
                    fired_count INTEGER NOT NULL DEFAULT 0,
                    last_fired_at REAL NOT NULL DEFAULT 0.0,
                    created_at REAL NOT NULL
                )
                """
            )
            conn.execute(
                "CREATE INDEX IF NOT EXISTS idx_reminders_due ON reminders(enabled, due_at)"
            )
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS notes (
                    id TEXT PRIMARY KEY,
                    kind TEXT NOT NULL DEFAULT 'note',
                    title TEXT NOT NULL,
                    body TEXT NOT NULL DEFAULT '',
                    done INTEGER NOT NULL DEFAULT 0,
                    tags TEXT NOT NULL DEFAULT '',
                    created_at REAL NOT NULL,
                    updated_at REAL NOT NULL
                )
                """
            )
            conn.execute(
                "CREATE INDEX IF NOT EXISTS idx_notes_kind_done ON notes(kind, done, updated_at DESC)"
            )

    # ── Reminders & Alarms ──────────────────────────────────────────────

    def add_reminder(
        self,
        title: str,
        due_at: float,
        *,
        recurrence: str = "none",
        now: Optional[float] = None,
    ) -> ReminderRecord:
        clean_title = (title or "").strip()[:240]
        if not clean_title:
            raise ValueError("Reminder title cannot be empty")
        rec = normalize_recurrence(recurrence)
        ts = time.time() if now is None else float(now)
        rid = f"rem-{uuid.uuid4().hex[:8]}"
        item = ReminderRecord(
            id=rid,
            title=clean_title,
            due_at=float(due_at),
            recurrence=rec,
            enabled=True,
            fired_count=0,
            last_fired_at=0.0,
            created_at=ts,
        )
        with self._lock, self._connect() as conn:
            conn.execute(
                """
                INSERT INTO reminders (id, title, due_at, recurrence, enabled, fired_count, last_fired_at, created_at)
                VALUES (?, ?, ?, ?, 1, 0, 0.0, ?)
                """,
                (item.id, item.title, item.due_at, item.recurrence, item.created_at),
            )
        return item

    def list_reminders(self, *, include_disabled: bool = False) -> list[ReminderRecord]:
        sql = "SELECT * FROM reminders"
        if not include_disabled:
            sql += " WHERE enabled = 1"
        sql += " ORDER BY due_at ASC"
        with self._lock, self._connect() as conn:
            rows = conn.execute(sql).fetchall()
        return [
            ReminderRecord(
                id=r["id"],
                title=r["title"],
                due_at=float(r["due_at"]),
                recurrence=str(r["recurrence"]),
                enabled=bool(r["enabled"]),
                fired_count=int(r["fired_count"]),
                last_fired_at=float(r["last_fired_at"]),
                created_at=float(r["created_at"]),
            )
            for r in rows
        ]

    def cancel_reminder_by_id(self, reminder_id: str) -> int:
        rid = (reminder_id or "").strip()
        if not rid:
            return 0
        with self._lock, self._connect() as conn:
            cur = conn.execute("UPDATE reminders SET enabled = 0 WHERE id = ? AND enabled = 1", (rid,))
            return cur.rowcount

    def cancel_reminder(self, reminder_id_or_query: str) -> int:
        q = (reminder_id_or_query or "").strip()
        if not q:
            return 0
        with self._lock, self._connect() as conn:
            if q.lower() in ("all", "все", "всё"):
                cur = conn.execute("UPDATE reminders SET enabled = 0 WHERE enabled = 1")
                return cur.rowcount
            cur = conn.execute("UPDATE reminders SET enabled = 0 WHERE id = ? AND enabled = 1", (q,))
            if cur.rowcount > 0:
                return cur.rowcount
            cur = conn.execute(
                "UPDATE reminders SET enabled = 0 WHERE enabled = 1 AND lower(title) LIKE ?",
                (f"%{q.lower()}%",),
            )
            return cur.rowcount

    def pop_due_reminders(self, *, now: Optional[float] = None) -> list[ReminderRecord]:
        ts = time.time() if now is None else float(now)
        fired: list[ReminderRecord] = []
        with self._lock, self._connect() as conn:
            rows = conn.execute(
                "SELECT * FROM reminders WHERE enabled = 1 AND due_at <= ? ORDER BY due_at ASC",
                (ts,),
            ).fetchall()
            for r in rows:
                rec = str(r["recurrence"])
                nxt = _advance_recurrence(float(r["due_at"]), rec, ts)
                new_count = int(r["fired_count"]) + 1
                if nxt is not None:
                    conn.execute(
                        "UPDATE reminders SET due_at = ?, fired_count = ?, last_fired_at = ? WHERE id = ?",
                        (nxt, new_count, ts, r["id"]),
                    )
                else:
                    conn.execute(
                        "UPDATE reminders SET enabled = 0, fired_count = ?, last_fired_at = ? WHERE id = ?",
                        (new_count, ts, r["id"]),
                    )
                fired.append(
                    ReminderRecord(
                        id=r["id"],
                        title=r["title"],
                        due_at=float(r["due_at"]),
                        recurrence=rec,
                        enabled=nxt is not None,
                        fired_count=new_count,
                        last_fired_at=ts,
                        created_at=float(r["created_at"]),
                    )
                )
        return fired

    # ── Notes & To-Do ───────────────────────────────────────────────────

    def add_note(
        self,
        title: str,
        *,
        body: str = "",
        kind: str = "note",
        tags: str = "",
        now: Optional[float] = None,
    ) -> NoteRecord:
        clean_title = (title or "").strip()[:240]
        if not clean_title:
            raise ValueError("Note title cannot be empty")
        clean_kind = "todo" if str(kind or "").strip().lower() in ("todo", "task", "задача") else "note"
        clean_body = (body or "").strip()[:4000]
        clean_tags = (tags or "").strip()[:160]
        ts = time.time() if now is None else float(now)
        nid = f"{'todo' if clean_kind == 'todo' else 'note'}-{uuid.uuid4().hex[:8]}"
        item = NoteRecord(
            id=nid,
            kind=clean_kind,
            title=clean_title,
            body=clean_body,
            done=False,
            tags=clean_tags,
            created_at=ts,
            updated_at=ts,
        )
        with self._lock, self._connect() as conn:
            conn.execute(
                """
                INSERT INTO notes (id, kind, title, body, done, tags, created_at, updated_at)
                VALUES (?, ?, ?, ?, 0, ?, ?, ?)
                """,
                (item.id, item.kind, item.title, item.body, item.tags, item.created_at, item.updated_at),
            )
        return item

    def list_notes(
        self,
        *,
        kind: Optional[str] = None,
        include_done: bool = True,
        query: Optional[str] = None,
        limit: int = 50,
    ) -> list[NoteRecord]:
        clauses: list[str] = []
        params: list[object] = []
        if kind and kind.strip().lower() in ("note", "todo"):
            clauses.append("kind = ?")
            params.append(kind.strip().lower())
        if not include_done:
            clauses.append("done = 0")
        if query and query.strip():
            q = f"%{query.strip().lower()}%"
            clauses.append("(lower(title) LIKE ? OR lower(body) LIKE ? OR lower(tags) LIKE ?)")
            params.extend([q, q, q])
        sql = "SELECT * FROM notes"
        if clauses:
            sql += " WHERE " + " AND ".join(clauses)
        sql += " ORDER BY done ASC, updated_at DESC LIMIT ?"
        params.append(max(1, min(200, int(limit))))
        with self._lock, self._connect() as conn:
            rows = conn.execute(sql, params).fetchall()
        return [
            NoteRecord(
                id=r["id"],
                kind=str(r["kind"]),
                title=r["title"],
                body=r["body"],
                done=bool(r["done"]),
                tags=r["tags"],
                created_at=float(r["created_at"]),
                updated_at=float(r["updated_at"]),
            )
            for r in rows
        ]

    def toggle_todo_by_id(self, note_id: str, done: Optional[bool] = None) -> Optional[bool]:
        nid = (note_id or "").strip()
        if not nid:
            return None
        ts = time.time()
        with self._lock, self._connect() as conn:
            row = conn.execute("SELECT done FROM notes WHERE id = ?", (nid,)).fetchone()
            if row is None:
                return None
            target_done = (not bool(row["done"])) if done is None else bool(done)
            conn.execute(
                "UPDATE notes SET done = ?, updated_at = ? WHERE id = ?",
                (1 if target_done else 0, ts, nid),
            )
            return target_done

    def set_todo_done(self, note_id_or_query: str, done: bool = True) -> bool:
        q = (note_id_or_query or "").strip()
        if not q:
            return False
        ts = time.time()
        with self._lock, self._connect() as conn:
            cur = conn.execute(
                "UPDATE notes SET done = ?, updated_at = ? WHERE id = ?",
                (1 if done else 0, ts, q),
            )
            if cur.rowcount > 0:
                return True
            row = conn.execute(
                "SELECT id FROM notes WHERE lower(title) LIKE ? ORDER BY updated_at DESC LIMIT 1",
                (f"%{q.lower()}%",),
            ).fetchone()
            if row is None:
                return False
            conn.execute(
                "UPDATE notes SET done = ?, updated_at = ? WHERE id = ?",
                (1 if done else 0, ts, row["id"]),
            )
            return True

    def delete_note(self, note_id: str) -> bool:
        nid = (note_id or "").strip()
        if not nid:
            return False
        with self._lock, self._connect() as conn:
            cur = conn.execute("DELETE FROM notes WHERE id = ?", (nid,))
            return cur.rowcount > 0
