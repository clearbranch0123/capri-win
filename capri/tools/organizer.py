"""
CAPRI-WIN // Organizer Tools (Persistent Reminders, Alarms, Notes & To-Do).
Zero-Qt tool wrappers over `capri.core.organizer.OrganizerStore`.
"""

from __future__ import annotations

from datetime import datetime
from typing import Optional

from ..core.organizer import (
    OrganizerStore,
    normalize_recurrence,
    parse_reminder_due_time,
)
from .registry import tool


def _get_store() -> OrganizerStore:
    return OrganizerStore()


@tool(
    description=(
        "Создать постоянное напоминание или будильник (сохраняется в SQLite и переживает перезагрузку). "
        "title: текст напоминания, when: время ('15m', '2h', 'через 30 минут', '18:30', 'завтра 09:00', '2026-12-26 10:00'), "
        "recurrence: 'none'|'daily'|'weekly'|'interval:<сек>' (по умолчанию 'none')."
    )
)
async def add_reminder(title: str, when: str, recurrence: str = "none") -> str:
    clean_title = (title or "").strip()
    if not clean_title:
        return "Укажи текст напоминания."
    due_ts = parse_reminder_due_time(when)
    if due_ts is None:
        return (
            f"Не удалось разобрать время '{when}'. "
            "Примеры: '15m', '2h', 'через 20 минут', '18:30', 'завтра 09:00', '2026-12-26 10:00'."
        )
    import time as _time
    from ..core.organizer import _advance_recurrence

    now_ts = _time.time()
    rec = normalize_recurrence(recurrence)
    if due_ts <= now_ts:
        if rec == "none":
            return "Указанное время уже в прошлом — укажи будущее время для однократного напоминания."
        advanced = _advance_recurrence(due_ts, rec, now_ts)
        if advanced is not None:
            due_ts = advanced
    item = _get_store().add_reminder(clean_title, due_ts, recurrence=rec)
    due_str = datetime.fromtimestamp(item.due_at).strftime("%Y-%m-%d %H:%M")
    rec_part = f", повтор: {item.recurrence}" if item.recurrence != "none" else ""
    return f"Напоминание сохранено [{item.id}]: «{item.title}» на {due_str}{rec_part}."


@tool(description="Показать список активных напоминаний и будильников.")
async def list_reminders() -> str:
    items = _get_store().list_reminders(include_disabled=False)
    if not items:
        return "Активных напоминаний нет."
    lines = ["Активные напоминания:"]
    for item in items:
        due_str = datetime.fromtimestamp(item.due_at).strftime("%Y-%m-%d %H:%M")
        rec_part = f" [{item.recurrence}]" if item.recurrence != "none" else ""
        lines.append(f"  - [{item.id}] {due_str}{rec_part} — {item.title}")
    return "\n".join(lines)


@tool(description="Отменить напоминание по ID (например 'rem-a1b2c3d4'), части названия или 'all'.")
async def cancel_reminder(reminder_id: str) -> str:
    count = _get_store().cancel_reminder(reminder_id)
    if count <= 0:
        return f"Активное напоминание '{reminder_id}' не найдено."
    return f"Отменено напоминаний: {count}."


@tool(
    description=(
        "Сохранить быструю заметку или задачу в To-Do (SQLite). "
        "title: заголовок/текст задачи, body: подробности (опционально), "
        "kind: 'note'|'todo' (по умолчанию 'todo' для задач, 'note' для заметок), tags: теги через запятую."
    )
)
async def add_note(title: str, body: str = "", kind: str = "note", tags: str = "") -> str:
    clean_title = (title or "").strip()
    if not clean_title:
        return "Укажи заголовок заметки или задачи."
    item = _get_store().add_note(clean_title, body=body, kind=kind, tags=tags)
    label = "Задача To-Do" if item.kind == "todo" else "Заметка"
    return f"{label} сохранена [{item.id}]: {item.title}"


@tool(
    description=(
        "Показать список заметок и задач To-Do. "
        "kind: 'all'|'note'|'todo', include_done: показывать ли выполненные (default false), query: поиск."
    )
)
async def list_notes(kind: str = "all", include_done: bool = False, query: str = "") -> str:
    k_filter: Optional[str] = None if (kind or "all").strip().lower() == "all" else kind
    items = _get_store().list_notes(kind=k_filter, include_done=bool(include_done), query=query or None)
    if not items:
        return "Заметок и задач по этому фильтру нет."
    lines = ["Заметки и To-Do:"]
    for it in items:
        mark = "[x]" if it.done else ("[ ]" if it.kind == "todo" else "•")
        extra = f" — {it.body[:80]}" if it.body else ""
        lines.append(f"  {mark} [{it.id}] {it.title}{extra}")
    return "\n".join(lines)


@tool(description="Отметить задачу To-Do выполненной (done=true) или вернуть в работу (done=false). note_id: ID или часть названия.")
async def complete_todo(note_id: str, done: bool = True) -> str:
    ok = _get_store().set_todo_done(note_id, done=bool(done))
    if not ok:
        return f"Задача '{note_id}' не найдена."
    return f"Задача '{note_id}' отмечена как {'выполненная' if done else 'активная'}."


@tool(description="Удалить заметку или задачу To-Do по ID (например 'note-1234abcd' или 'todo-1234abcd').")
async def delete_note(note_id: str) -> str:
    ok = _get_store().delete_note(note_id)
    if not ok:
        return f"Запись '{note_id}' не найдена."
    return f"Запись '{note_id}' удалена."
