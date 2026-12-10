from __future__ import annotations

import asyncio
import os
from pathlib import Path
from typing import Optional

from ..core.policy import _touches_sensitive_path, is_unsafe_windows_fs_path
from .registry import tool


def _resolve_safe_path(p: str) -> tuple[Optional[Path], Optional[str]]:
    raw = (p or "").strip().strip("\"'")
    if not raw:
        return None, "Ошибка: путь не указан."
    unsafe, reason = is_unsafe_windows_fs_path(raw)
    if unsafe:
        return None, f"Отклонено политикой безопасности: {reason}"
    expanded = os.path.expandvars(os.path.expanduser(raw))
    unsafe_exp, reason_exp = is_unsafe_windows_fs_path(expanded)
    if unsafe_exp:
        return None, f"Отклонено политикой безопасности: {reason_exp}"
    path = Path(expanded)
    if not path.is_absolute():
        path = Path.home() / path
    resolved = path.resolve()
    unsafe_res, reason_res = is_unsafe_windows_fs_path(str(resolved))
    if unsafe_res:
        return None, f"Отклонено политикой безопасности: {reason_res}"
    return resolved, None


MAX_READ_LINES = 500
MAX_READ_CHARS = 16000


@tool(description="Прочитать текстовый файл (конфиг, скрипт, лог, код). path: путь, max_lines: максимум строк (default 150).")
async def read_file(path: str, max_lines: int = 150) -> str:
    target, err = _resolve_safe_path(path)
    if err or target is None:
        return err or "Некорректный путь."
    if not target.exists():
        return f"Файл не найден: {target}"
    if target.is_dir():
        return f"Путь {target} является директорией, используй list_directory."

    bounded_lines = max(1, min(MAX_READ_LINES, int(max_lines)))
    try:
        def _read():
            with open(target, "r", encoding="utf-8", errors="replace") as f:
                lines = []
                total_chars = 0
                for i in range(bounded_lines + 1):
                    line = f.readline(4096)
                    if not line:
                        break
                    if i >= bounded_lines:
                        lines.append(f"... [файл обрезан, показано {bounded_lines} строк]")
                        break
                    clean_ln = line.rstrip("\r\n")
                    if total_chars + len(clean_ln) > MAX_READ_CHARS:
                        remain = max(0, MAX_READ_CHARS - total_chars)
                        if remain > 0:
                            lines.append(f"{i+1:4d} | {clean_ln[:remain]}")
                        lines.append(f"... [файл обрезан по лимиту {MAX_READ_CHARS} символов]")
                        break
                    total_chars += len(clean_ln)
                    lines.append(f"{i+1:4d} | {clean_ln}")
                return "\n".join(lines)

        content = await asyncio.to_thread(_read)
        return f"Содержимое {target}:\n---\n{content}\n---"
    except Exception as e:
        return f"Ошибка при чтении файла {target}: {e}"


@tool(description="Записать текст content в файл по пути path.")
async def write_file(path: str, content: str) -> str:
    target, err = _resolve_safe_path(path)
    if err or target is None:
        return err or "Некорректный путь."
    try:
        def _write():
            target.parent.mkdir(parents=True, exist_ok=True)
            with open(target, "w", encoding="utf-8") as f:
                f.write(content)

        await asyncio.to_thread(_write)
        return f"Файл успешно записан: {target} ({len(content)} символов)."
    except Exception as e:
        return f"Ошибка при записи файла {target}: {e}"


@tool(description="Список файлов и папок в директории path (default '~').")
async def list_directory(path: str = "~") -> str:
    target, err = _resolve_safe_path(path)
    if err or target is None:
        return err or "Некорректный путь."
    if not target.exists():
        return f"Папка не существует: {target}"
    if not target.is_dir():
        return f"Путь {target} не является папкой."

    try:
        def _list():
            entries = []
            for item in sorted(target.iterdir()):
                if item.name.startswith(".") and not path.endswith(".*"):
                    continue
                prefix = "📁 [DIR] " if item.is_dir() else "📄 [FILE]"
                size_str = ""
                if item.is_file():
                    size_kb = item.stat().st_size / 1024
                    size_str = f" ({size_kb:.1f} KB)"
                entries.append(f"{prefix} {item.name}{size_str}")
                if len(entries) >= 60:
                    entries.append("... [список ограничен 60 элементами]")
                    break
            return entries

        items = await asyncio.to_thread(_list)
        return f"Содержимое {target}:\n" + "\n".join(items) if items else f"Папка {target} пуста."
    except Exception as e:
        return f"Ошибка при чтении директории {target}: {e}"


MAX_FIND_OUTPUT_BYTES = 64 * 1024


@tool(description="Рекурсивный поиск файлов по маске pattern (например '*.py', '*.yaml') в search_path.")
async def find_files(pattern: str, search_path: str = "~") -> str:
    import fnmatch

    pat = (pattern or "").strip()
    if not pat:
        return "Укажи маску поиска (например '*.py')."
    unsafe_pat, reason_pat = is_unsafe_windows_fs_path(pat)
    if unsafe_pat:
        return f"Отклонено политикой безопасности: {reason_pat}"
    target, err = _resolve_safe_path(search_path)
    if err or target is None:
        return err or "Некорректный путь."
    if not target.exists():
        return f"Путь {target} не существует."

    def _walk_search() -> list[str]:
        matches: list[str] = []
        base_depth = len(target.parts)
        for root_dir, dirs, files in os.walk(target):
            cur_depth = len(Path(root_dir).parts) - base_depth
            if cur_depth >= 4:
                dirs[:] = []
            dirs[:] = [
                d for d in dirs
                if d not in (".git", ".venv", "node_modules", "__pycache__", "AppData")
            ]
            for fname in files:
                if fnmatch.fnmatch(fname, pat):
                    full = os.path.join(root_dir, fname)
                    if not _touches_sensitive_path(full):
                        matches.append(full)
                        if len(matches) >= 200:
                            return matches
        return matches

    try:
        lines = await asyncio.to_thread(_walk_search)
        if not lines:
            return f"Файлы по шаблону '{pat}' в {target} не найдены."
        shown = lines[:25]
        suffix = [f"... и ещё {len(lines) - 25} файлов"] if len(lines) > 25 else []
        return f"Найдено {len(lines)} совпадений по '{pat}':\n" + "\n".join(shown + suffix)
    except Exception as e:
        return f"Ошибка при поиске файлов: {e}"
