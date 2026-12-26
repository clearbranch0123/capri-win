from __future__ import annotations

import asyncio
import os
from pathlib import Path
from typing import Optional

from ..core.policy import _is_sensitive_write_target, _touches_sensitive_path, is_unsafe_windows_fs_path
from .registry import tool

_IO_REPARSE_TAG_SYMLINK = 0xA000000C
_IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003
_IO_REPARSE_TAG_APPEXECLINK = 0x8000001B


def _is_appexec_link(p: Path) -> bool:
    """Detect Windows Store AppExecLink stubs (cannot be opened/archived as regular files)."""
    try:
        return getattr(os.lstat(p), "st_reparse_tag", 0) == _IO_REPARSE_TAG_APPEXECLINK
    except OSError:
        return False


def _is_reparse_or_symlink(p: Path) -> bool:
    """Detect symlinks and NTFS directory junctions/mount points without false-positiving on OneDrive/AppExecLink."""
    try:
        if p.is_symlink():
            return True
    except OSError:
        pass
    is_junc = getattr(p, "is_junction", None)
    if callable(is_junc):
        try:
            if is_junc():
                return True
        except OSError:
            pass
    try:
        st = os.lstat(p)
        tag = getattr(st, "st_reparse_tag", 0)
        if tag in (_IO_REPARSE_TAG_SYMLINK, _IO_REPARSE_TAG_MOUNT_POINT):
            return True
    except OSError:
        pass
    return False


def _check_nested_tree_safety(root: Path, *, max_entries: int = 25000) -> Optional[str]:
    """
    Inspect a directory tree off the event loop before move/trash.
    Returns an error reason string if the tree contains symlinks/junctions,
    unreadable subdirectories (fail-closed), or exceeds `max_entries`; None if safe.
    """
    if not root.is_dir():
        return None
    seen = 0
    walk_errors: list[OSError] = []

    def _on_err(err: OSError) -> None:
        walk_errors.append(err)

    for cur_root, dirs, files in os.walk(root, followlinks=False, onerror=_on_err):
        if walk_errors:
            return f"Отклонено политикой безопасности: нет доступа к вложенному подкаталогу ({walk_errors[0]})."
        for d in dirs:
            seen += 1
            if _is_reparse_or_symlink(Path(cur_root) / d):
                return "Отклонено политикой безопасности: папка содержит символическую ссылку или NTFS-junction."
            if seen >= max_entries:
                return f"Отклонено политикой безопасности: папка содержит более {max_entries} вложенных элементов."
        for fn in files:
            seen += 1
            if _is_reparse_or_symlink(Path(cur_root) / fn):
                return "Отклонено политикой безопасности: папка содержит символическую ссылку или NTFS-junction."
            if seen >= max_entries:
                return f"Отклонено политикой безопасности: папка содержит более {max_entries} вложенных элементов."
    if walk_errors:
        return f"Отклонено политикой безопасности: нет доступа к вложенному подкаталогу ({walk_errors[0]})."
    return None


def _expand_unnormalized_path(raw_path: str) -> Optional[Path]:
    raw = (raw_path or "").strip().strip("\"'")
    if not raw:
        return None
    expanded = Path(os.path.expandvars(os.path.expanduser(raw)))
    if not expanded.is_absolute():
        expanded = Path.home() / expanded
    return expanded


def _has_reparse_component(raw_path: str) -> bool:
    """Return True if the path itself or any existing ancestor component is a symlink/NTFS junction."""
    p = _expand_unnormalized_path(raw_path)
    if p is None:
        return False
    cur = p
    visited: set[str] = set()
    while True:
        key = str(cur)
        if key in visited:
            break
        visited.add(key)
        if _is_reparse_or_symlink(cur):
            return True
        parent = cur.parent
        if parent == cur:
            break
        cur = parent
    return False


def _is_protected_mutating_path(target: Path) -> bool:
    s = str(target)
    return _touches_sensitive_path(s) or _is_sensitive_write_target(s)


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


@tool(
    description=(
        "Безопасно переместить или переименовать файл/папку. "
        "source: исходный путь, destination: новый путь или целевая папка, overwrite: перезаписать если цель существует (default false)."
    )
)
async def move_file(source: str, destination: str, overwrite: bool = False) -> str:
    import shutil

    if _has_reparse_component(source) or _has_reparse_component(destination):
        return "Отклонено политикой безопасности: перемещение символических ссылок, NTFS-junction или путей через них запрещено."

    src, err_s = _resolve_safe_path(source)
    if err_s or src is None:
        return err_s or "Некорректный исходный путь."
    dst, err_d = _resolve_safe_path(destination)
    if err_d or dst is None:
        return err_d or "Некорректный целевой путь."
    if _is_protected_mutating_path(src) or _is_protected_mutating_path(dst):
        return "Отклонено политикой безопасности: системные или чувствительные пути запрещены."
    if not src.exists():
        return f"Исходный путь не найден: {src}"
    if src.is_dir():
        tree_err = await asyncio.to_thread(_check_nested_tree_safety, src)
        if tree_err:
            return tree_err

    final_dst = (dst / src.name) if (dst.exists() and dst.is_dir()) else dst
    if _is_protected_mutating_path(final_dst):
        return "Отклонено политикой безопасности: системные или чувствительные пути запрещены."
    if final_dst == src:
        return f"Исходный и целевой пути совпадают: {src}"
    if src.is_dir() and final_dst.is_relative_to(src):
        return f"Нельзя переместить папку внутрь самой себя: {src} -> {final_dst}"
    if final_dst.exists() and not overwrite:
        return f"Цель уже существует: {final_dst}. Укажи overwrite=true для перезаписи."

    try:
        def _move() -> Path:
            import errno
            import tempfile

            final_dst.parent.mkdir(parents=True, exist_ok=True)
            if final_dst.exists() and overwrite:
                if final_dst.is_dir():
                    raise IsADirectoryError(f"Нельзя перезаписать существующую папку: {final_dst}")
                if src.is_file():
                    try:
                        os.replace(str(src), str(final_dst))
                        return final_dst
                    except OSError as exc:
                        if exc.errno != errno.EXDEV:
                            raise
                # Cross-drive or directory-over-file overwrite: stage existing target as backup with rollback on failure
                fd, bak_name = tempfile.mkstemp(prefix=".capri_bak_", suffix=".tmp", dir=str(final_dst.parent))
                os.close(fd)
                bak_path = Path(bak_name)
                try:
                    os.replace(str(final_dst), str(bak_path))
                except Exception:
                    try:
                        bak_path.unlink(missing_ok=True)
                    except OSError:
                        pass
                    raise
                try:
                    shutil.move(str(src), str(final_dst))
                except Exception:
                    # Clean up any partial copy at final_dst before restoring the original target
                    if final_dst.exists() or final_dst.is_symlink():
                        try:
                            if final_dst.is_dir() and not final_dst.is_symlink():
                                shutil.rmtree(final_dst, ignore_errors=True)
                            else:
                                final_dst.unlink(missing_ok=True)
                        except OSError:
                            pass
                    if bak_path.exists():
                        try:
                            os.replace(str(bak_path), str(final_dst))
                        except OSError:
                            pass
                    raise
                try:
                    bak_path.unlink(missing_ok=True)
                except OSError:
                    pass
                return final_dst
            shutil.move(str(src), str(final_dst))
            return final_dst

        moved = await asyncio.to_thread(_move)
        return f"Успешно перемещено: {src} -> {moved}"
    except Exception as e:
        return f"Ошибка перемещения {src} -> {final_dst}: {e}"


MAX_ZIP_FILES = 2000
MAX_ZIP_TOTAL_BYTES = 512 * 1024 * 1024


@tool(
    description=(
        "Создать ZIP-архив из файла или папки (можно несколько путей через ';'). "
        "source_paths: путь или пути через ';', archive_path: путь к итоговому .zip файлу."
    )
)
async def create_zip_archive(source_paths: str, archive_path: str) -> str:
    import zipfile

    raw_sources = [p.strip() for p in (source_paths or "").split(";") if p.strip()]
    if not raw_sources:
        return "Укажи хотя бы один файл или папку для архивации."
    if _has_reparse_component(archive_path):
        return "Отклонено политикой безопасности: путь архива не может проходить через символическую ссылку или NTFS-junction."
    dst, err_d = _resolve_safe_path(archive_path)
    if err_d or dst is None:
        return err_d or "Некорректный путь архива."
    if _is_protected_mutating_path(dst):
        return "Отклонено политикой безопасности: запрещено сохранять архив в системную/чувствительную папку."
    if dst.suffix.lower() != ".zip":
        dst = dst.with_suffix(".zip")
    if dst.exists():
        return f"Архив уже существует: {dst}. Укажи другое имя файла, чтобы не перезаписать существующий архив."

    resolved_sources: list[Path] = []
    for raw_s in raw_sources:
        if _has_reparse_component(raw_s):
            return f"Отклонено политикой безопасности: путь '{raw_s}' содержит символическую ссылку или NTFS-junction."
        sp, err_s = _resolve_safe_path(raw_s)
        if err_s or sp is None:
            return err_s or f"Некорректный путь: {raw_s}"
        if _is_protected_mutating_path(sp):
            return f"Отклонено политикой безопасности: чувствительный путь '{sp}' нельзя архивировать."
        if not sp.exists():
            return f"Путь не найден: {sp}"
        resolved_sources.append(sp)

    def _build_zip() -> tuple[int, int]:
        import tempfile

        dst.parent.mkdir(parents=True, exist_ok=True)
        if dst.exists():
            raise FileExistsError(f"Архив уже существует: {dst}")

        fd, tmp_name = tempfile.mkstemp(prefix=".capri_zip_", suffix=".tmp", dir=str(dst.parent))
        os.close(fd)
        tmp_path = Path(tmp_name)
        file_count = 0
        total_bytes = 0
        try:
            with zipfile.ZipFile(tmp_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
                for sp in resolved_sources:
                    if _is_reparse_or_symlink(sp) or _is_appexec_link(sp):
                        continue
                    if sp.is_file():
                        file_count += 1
                        total_bytes += sp.stat().st_size
                        if file_count > MAX_ZIP_FILES or total_bytes > MAX_ZIP_TOTAL_BYTES:
                            raise ValueError("Превышен лимит размера/количества файлов для ZIP-архива.")
                        zf.write(sp, arcname=sp.name)
                    elif sp.is_dir():
                        for root_dir, dirs, files in os.walk(sp, followlinks=False):
                            dirs[:] = [d for d in dirs if not _is_reparse_or_symlink(Path(root_dir) / d)]
                            for fn in files:
                                full = Path(root_dir) / fn
                                if _is_reparse_or_symlink(full) or _is_appexec_link(full):
                                    continue
                                resolved_full = full.resolve()
                                if resolved_full in (dst.resolve(), tmp_path.resolve()) or _is_protected_mutating_path(resolved_full):
                                    continue
                                file_count += 1
                                total_bytes += full.stat().st_size
                                if file_count > MAX_ZIP_FILES or total_bytes > MAX_ZIP_TOTAL_BYTES:
                                    raise ValueError("Превышен лимит размера/количества файлов для ZIP-архива.")
                                rel = Path(sp.name) / full.relative_to(sp)
                                zf.write(full, arcname=str(rel))
            if dst.exists():
                raise FileExistsError(f"Архив уже существует: {dst}")
            os.rename(tmp_path, dst)
        except Exception:
            if tmp_path.exists():
                try:
                    tmp_path.unlink()
                except OSError:
                    pass
            raise
        return file_count, total_bytes

    try:
        cnt, total_b = await asyncio.to_thread(_build_zip)
        size_kb = dst.stat().st_size / 1024 if dst.exists() else 0.0
        return f"ZIP-архив создан: {dst} ({cnt} файлов, исходно {total_b / 1024:.1f} KB, архив {size_kb:.1f} KB)."
    except Exception as e:
        return f"Ошибка создания ZIP-архива: {e}"


def _measure_path_bytes_capped(target: Path, limit_bytes: int) -> int:
    """Measure file or directory tree size without following symlinks/junctions, stopping past limit_bytes."""
    if target.is_file():
        return target.stat().st_size
    total = 0
    for root_dir, dirs, files in os.walk(target, followlinks=False):
        dirs[:] = [d for d in dirs if not _is_reparse_or_symlink(Path(root_dir) / d)]
        for fn in files:
            full = Path(root_dir) / fn
            if _is_reparse_or_symlink(full):
                continue
            try:
                total += full.stat().st_size
            except OSError:
                continue
            if total > limit_bytes:
                return total
    return total


def _verify_recycle_bin_safe_win32(target: Path) -> tuple[bool, str]:
    """
    Fail-closed verification that the real target volume (via GetVolumePathNameW)
    supports Windows Recycle Bin, is not blocked by HKCU/HKLM NoRecycleFiles or
    BitBucket NukeOnDelete, and has enough MaxCapacity to fit `target`.
    """
    import ctypes
    import ctypes.wintypes as wt
    import sys

    if sys.platform != "win32":
        return False, "Отправка в Корзину поддерживается только на Windows."

    try:
        import winreg

        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.GetVolumePathNameW.argtypes = [wt.LPCWSTR, wt.LPWSTR, wt.DWORD]
        k32.GetVolumePathNameW.restype = wt.BOOL
        mount_buf = ctypes.create_unicode_buffer(512)
        if not k32.GetVolumePathNameW(str(target), mount_buf, len(mount_buf)) or not mount_buf.value:
            return False, "Не удалось определить том Windows (GetVolumePathNameW) — безвозвратное удаление запрещено."
        mount_root = mount_buf.value
        if not mount_root.endswith("\\"):
            mount_root += "\\"

        DRIVE_FIXED = 3
        k32.GetDriveTypeW.argtypes = [wt.LPCWSTR]
        k32.GetDriveTypeW.restype = wt.UINT
        drive_type = int(k32.GetDriveTypeW(mount_root))
        if drive_type != DRIVE_FIXED:
            return False, f"Том {mount_root} (тип {drive_type}) не является локальным диском с Корзиной — безвозвратное удаление запрещено."

        # 1. Global Explorer policy: NoRecycleFiles (check both HKCU and HKLM; absent key/value is normal, other errors fail-closed)
        for hive in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
            try:
                with winreg.OpenKey(
                    hive,
                    r"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer",
                ) as pol_key:
                    no_recycle, _ = winreg.QueryValueEx(pol_key, "NoRecycleFiles")
                    if int(no_recycle) != 0:
                        return False, "Политика Windows (NoRecycleFiles) отключает Корзину — безвозвратное удаление запрещено."
            except FileNotFoundError:
                pass
            except (OSError, ValueError, TypeError) as pol_err:
                return False, f"Не удалось проверить политику Корзины Windows ({pol_err}) — безвозвратное удаление запрещено."

        # 2. Per-volume BitBucket settings (strictly fail-closed if volume GUID or settings cannot be verified)
        k32.GetVolumeNameForVolumeMountPointW.argtypes = [wt.LPCWSTR, wt.LPWSTR, wt.DWORD]
        k32.GetVolumeNameForVolumeMountPointW.restype = wt.BOOL
        vol_buf = ctypes.create_unicode_buffer(128)
        if not k32.GetVolumeNameForVolumeMountPointW(mount_root, vol_buf, len(vol_buf)):
            return False, f"Не удалось получить GUID тома {mount_root} — безвозвратное удаление запрещено."
        vol_str = vol_buf.value
        guid = vol_str.split("Volume", 1)[-1].rstrip("\\") if "Volume" in vol_str else ""
        if not guid:
            return False, f"Не удалось разобрать GUID тома {mount_root} — безвозвратное удаление запрещено."

        try:
            with winreg.OpenKey(
                winreg.HKEY_CURRENT_USER,
                rf"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{guid}",
            ) as vol_key:
                nuke, _ = winreg.QueryValueEx(vol_key, "NukeOnDelete")
                if int(nuke) != 0:
                    return False, f"Корзина Windows отключена для тома {mount_root} (NukeOnDelete=1) — безвозвратное удаление запрещено."
                max_cap_mb, _ = winreg.QueryValueEx(vol_key, "MaxCapacity")
                cap_bytes = int(max_cap_mb) * 1024 * 1024
                if cap_bytes <= 0:
                    return False, f"Лимит Корзины для тома {mount_root} равен 0 МБ — безвозвратное удаление запрещено."
                item_bytes = _measure_path_bytes_capped(target, cap_bytes)
                if item_bytes > cap_bytes:
                    return False, f"Объект превышает лимит Корзины для тома {mount_root} ({max_cap_mb} МБ) — безвозвратное удаление запрещено."
        except (OSError, ValueError, TypeError) as reg_err:
            return False, f"Не удалось подтвердить настройки Корзины Windows для тома {mount_root} ({reg_err}) — безвозвратное удаление запрещено."

        return True, ""
    except Exception as exc:
        return False, f"Ошибка проверки безопасности Корзины Windows ({exc}) — безвозвратное удаление запрещено."


def _send_to_recycle_bin_win32(target: Path) -> tuple[bool, str]:
    import ctypes
    import ctypes.wintypes as wt
    import sys

    if sys.platform != "win32":
        return False, "Отправка в Корзину поддерживается только на Windows."

    safe_ok, safe_err = _verify_recycle_bin_safe_win32(target)
    if not safe_ok:
        return False, safe_err

    FO_DELETE = 3
    FOF_SILENT = 0x0004
    FOF_NOCONFIRMATION = 0x0010
    FOF_ALLOWUNDO = 0x0040
    FOF_NOERRORUI = 0x0400

    class SHFILEOPSTRUCTW(ctypes.Structure):
        _fields_ = [
            ("hwnd", wt.HWND),
            ("wFunc", wt.UINT),
            ("pFrom", wt.LPCWSTR),
            ("pTo", wt.LPCWSTR),
            ("fFlags", ctypes.c_uint16),
            ("fAnyOperationsAborted", wt.BOOL),
            ("hNameMappings", ctypes.c_void_p),
            ("lpszProgressTitle", wt.LPCWSTR),
        ]

    shell32 = ctypes.WinDLL("shell32", use_last_error=True)
    shell32.SHFileOperationW.argtypes = [ctypes.POINTER(SHFILEOPSTRUCTW)]
    shell32.SHFileOperationW.restype = ctypes.c_int

    clean_str = str(target).rstrip("\\/")
    p_from_buf = ctypes.create_unicode_buffer(clean_str + "\0\0")
    op = SHFILEOPSTRUCTW()
    op.hwnd = None
    op.wFunc = FO_DELETE
    op.pFrom = ctypes.cast(p_from_buf, wt.LPCWSTR)
    op.pTo = None
    op.fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT

    rc = shell32.SHFileOperationW(ctypes.byref(op))
    if rc != 0 or op.fAnyOperationsAborted:
        return False, f"SHFileOperationW вернул код {rc} (aborted={bool(op.fAnyOperationsAborted)})."
    return True, f"Отправлено в Корзину Windows: {target}"


@tool(
    description=(
        "Безопасно удалить файл или папку В КОРЗИНУ Windows (можно восстановить; безвозвратное удаление запрещено). "
        "path: путь к файлу или папке."
    )
)
async def trash_file(path: str) -> str:
    if _has_reparse_component(path):
        return "Отклонено политикой безопасности: удаление символических ссылок, NTFS-junction или путей через них запрещено."
    target, err = _resolve_safe_path(path)
    if err or target is None:
        return err or "Некорректный путь."
    if _is_protected_mutating_path(target):
        return "Отклонено политикой безопасности: запрещено удалять системные или чувствительные файлы/папки."
    if not target.exists():
        return f"Путь не найден: {target}"
    if target == Path(target.anchor) or target == Path.home().resolve():
        return "Отклонено политикой безопасности: нельзя удалить корень диска или домашнюю папку."
    if target.is_dir():
        tree_err = await asyncio.to_thread(_check_nested_tree_safety, target)
        if tree_err:
            return tree_err

    ok, msg = await asyncio.to_thread(_send_to_recycle_bin_win32, target)
    return msg


@tool(
    description=(
        "Прочитать текст из документа Microsoft Office или PDF (.pdf, .docx, .xlsx). "
        "path: путь к документу, max_chars: лимит символов (по умолчанию 16000)."
    )
)
async def read_document(path: str, max_chars: int = 16000) -> str:
    from ..core.doc_reader import SUPPORTED_DOCUMENT_EXTENSIONS, extract_document_text

    target, err = _resolve_safe_path(path)
    if err or target is None:
        return err or "Некорректный путь."
    if not target.exists():
        return f"Документ не найден: {target}"
    if target.is_dir():
        return f"Путь {target} является директорией."
    if target.suffix.lower() not in SUPPORTED_DOCUMENT_EXTENSIONS:
        return f"Формат '{target.suffix}' не поддерживается read_document (используй read_file для текстовых файлов)."

    try:
        text = await asyncio.to_thread(extract_document_text, target, max_chars=max_chars)
        if not text.strip():
            return f"Документ {target.name} прочитан, но извлекаемого текста не найдено (возможно, это скан/изображение)."
        return f"Содержимое документа {target.name}:\n---\n{text}\n---"
    except Exception as e:
        return f"Ошибка чтения документа {target.name}: {e}"
