from __future__ import annotations

import asyncio
import difflib
import math
import os
import shlex
import shutil
import subprocess
import sys
import time
import urllib.parse
import weakref
from pathlib import Path
from typing import Any, Optional

from .registry import tool

_LIVE_BRAIN_SERVICES: "weakref.WeakSet[Any]" = weakref.WeakSet()


def register_brain_service_for_self_control(service: Any) -> None:
    if service is not None:
        _LIVE_BRAIN_SERVICES.add(service)
from ..platform.windows import (
    capture_fullscreen_to_file,
    desktop_backend,
    get_cpu_usage_percent,
    get_memory_status,
    get_system_volume,
    get_uptime_str,
    send_windows_notification,
    set_system_volume,
)

APP_ALIASES: dict[str, str] = {
    "проводник": "explorer.exe",
    "файлы": "explorer.exe",
    "explorer": "explorer.exe",
    "файловый менеджер": "explorer.exe",
    "блокнот": "notepad.exe",
    "notepad": "notepad.exe",
    "калькулятор": "calc.exe",
    "calc": "calc.exe",
    "терминал": "wt.exe",
    "консоль": "wt.exe",
    "terminal": "wt.exe",
    "powershell": "powershell.exe",
    "cmd": "cmd.exe",
    "браузер": "msedge",
    "browser": "msedge",
    "edge": "msedge",
    "chrome": "chrome",
    "хром": "chrome",
    "firefox": "firefox",
    "фаерфокс": "firefox",
    "файрфокс": "firefox",
    "лиса": "firefox",
    "telegram": "Telegram",
    "телеграм": "Telegram",
    "телеграмм": "Telegram",
    "телега": "Telegram",
    "телегу": "Telegram",
    "тг": "Telegram",
    "spotify": "Spotify",
    "спотифай": "Spotify",
    "спотик": "Spotify",
    "музыка": "Spotify",
    "код": "code",
    "вскод": "code",
    "vscode": "code",
    "code": "code",
    "obsidian": "Obsidian",
    "обсидиан": "Obsidian",
    "дискорд": "Discord",
    "discord": "Discord",
    "стим": "steam",
    "steam": "steam",
    "настройки": "ms-settings:",
    "settings": "ms-settings:",
    "диспетчер задач": "taskmgr.exe",
    "taskmgr": "taskmgr.exe",
}


_COMMON_WIN_APP_PATHS: dict[str, tuple[str, ...]] = {
    "telegram": (
        r"%APPDATA%\Telegram Desktop\Telegram.exe",
        r"%LOCALAPPDATA%\Telegram Desktop\Telegram.exe",
    ),
    "spotify": (
        r"%APPDATA%\Spotify\Spotify.exe",
        r"%LOCALAPPDATA%\Microsoft\WindowsApps\Spotify.exe",
    ),
    "discord": (
        r"%LOCALAPPDATA%\Discord\Update.exe",
    ),
    "code": (
        r"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe",
        r"%ProgramFiles%\Microsoft VS Code\Code.exe",
    ),
    "obsidian": (
        r"%LOCALAPPDATA%\Programs\Obsidian\Obsidian.exe",
        r"%LOCALAPPDATA%\Obsidian\Obsidian.exe",
    ),
    "chrome": (
        r"%ProgramFiles%\Google\Chrome\Application\chrome.exe",
        r"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe",
        r"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe",
    ),
    "firefox": (
        r"%ProgramFiles%\Mozilla Firefox\firefox.exe",
        r"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe",
    ),
    "steam": (
        r"%ProgramFiles(x86)%\Steam\steam.exe",
        r"%ProgramFiles%\Steam\steam.exe",
    ),
}


def _resolve_windows_app_target(name: str) -> Optional[Path]:
    """Find a Windows 11 executable or Start Menu `.lnk` shortcut for `name` (ranked best match)."""
    key = Path(name).stem.lower().strip()
    if not key:
        return None
    for raw_p in _COMMON_WIN_APP_PATHS.get(key, ()):
        expanded = Path(os.path.expandvars(raw_p))
        if expanded.exists():
            return expanded
    # Search user & system Start Menu shortcuts (`.lnk`), ranking exact > prefix > substring
    # and skipping uninstall/readme shortcuts so `open_app("telegram")` never launches an uninstaller.
    start_roots = [
        Path(os.path.expandvars(r"%APPDATA%\Microsoft\Windows\Start Menu\Programs")),
        Path(os.path.expandvars(r"%ProgramData%\Microsoft\Windows\Start Menu\Programs")),
    ]
    best_rank = 99
    best_path: Optional[Path] = None
    for root in start_roots:
        if not root.exists():
            continue
        try:
            for lnk in root.rglob("*.lnk"):
                stem = lnk.stem.lower()
                if any(bad in stem for bad in ("uninstall", "удалить", "удаление", "readme", "help")):
                    continue
                if stem == key:
                    return lnk
                if stem.startswith(key) and best_rank > 1:
                    best_rank = 1
                    best_path = lnk
                elif key in stem and best_rank > 2:
                    best_rank = 2
                    best_path = lnk
        except OSError:
            continue
    return best_path


def _resolve_app_alias(raw_name: str) -> str:
    """Resolve an app name against APP_ALIASES with typo-tolerant fuzzy matching."""
    raw = (raw_name or "").strip()
    cleaned = raw.lower()
    if not cleaned:
        return raw
    if cleaned in APP_ALIASES:
        return APP_ALIASES[cleaned]
    if len(cleaned) >= 4:
        close = difflib.get_close_matches(cleaned, APP_ALIASES.keys(), n=1, cutoff=0.78)
        if close:
            return APP_ALIASES[close[0]]
    return raw


@tool(description="Запустить приложение Windows 11 или перевести на него фокус (проводник, терминал, chrome, firefox, code, spotify, telegram).")
async def open_app(app_name: str) -> str:
    cleaned = (app_name or "").lower().strip()
    if not cleaned:
        return "Укажи имя приложения."
    target_cmd = _resolve_app_alias(app_name)

    # 1. Если окно уже открыто — переводим фокус через Win32
    try:
        if desktop_backend.is_available:
            windows = await desktop_backend.async_list_windows()
            target_check = Path(target_cmd.split()[0]).stem.lower()
            for w in windows:
                w_app = (w.get("app_id") or "").lower()
                w_title = (w.get("title") or "").lower()
                if cleaned in w_app or target_check in w_app or (len(cleaned) >= 3 and cleaned in w_title):
                    ok, _ = await desktop_backend.async_focus_window(w.get("id"))
                    if ok:
                        return f"Приложение '{app_name}' уже запущено (окно '{w.get('title')}'), фокус переведён на него."
    except Exception:
        pass

    # 2. URI-схемы вроде ms-settings:
    if target_cmd.endswith(":"):
        try:
            os.startfile(target_cmd)  # type: ignore[attr-defined]
            return f"Открыто системное окно '{target_cmd}'."
        except Exception as e:
            return f"Не удалось открыть '{target_cmd}': {e}"

    # 3. Запуск через PATH, известные пути Windows 11, ярлыки Start Menu или ShellExecute
    try:
        parts = shlex.split(target_cmd, posix=False)
    except ValueError:
        parts = [target_cmd]
    if not parts or parts[0].startswith("-"):
        return f"Некорректное имя исполняемого файла: '{app_name}'."

    # Block arbitrary CLI arguments and script interpreters / privileged system binaries in open_app
    # (shell/script execution must go through policy-gated run_bash/run_shell, never open_app).
    _BLOCKED_OPEN_APP_BINARIES = frozenset({
        "powershell", "pwsh", "cmd", "command", "bash", "sh", "wsl",
        "python", "python3", "pythonw", "py", "node", "deno", "bun", "ruby", "perl",
        "wscript", "cscript", "mshta", "rundll32", "regsvr32", "msiexec",
        "shutdown", "reboot", "reg", "regedit", "sc", "net", "net1", "netsh",
        "schtasks", "wmic", "certutil", "bitsadmin", "curl", "wget", "ssh", "scp", "ftp",
        "taskkill", "format", "diskpart", "bcdedit", "icacls", "takeown",
    })
    raw_bin_stem = Path(parts[0].strip('"\'')).stem.lower()
    if raw_bin_stem in _BLOCKED_OPEN_APP_BINARIES:
        return (
            f"Запуск системных интерпретаторов через open_app запрещён ('{app_name}'). "
            "Для запуска обычных приложений укажи только название программы."
        )

    has_cli_flags = any(p.startswith(("-", "/")) for p in parts[1:])
    if has_cli_flags:
        return (
            f"Передача CLI-аргументов через open_app запрещена ('{app_name}'). "
            "Укажи только название программы."
        )

    # Only launch via PATH when a single token was given (so multi-word names like "Google Chrome" /
    # "OBS Studio" fall through cleanly to Start Menu .lnk discovery via `_resolve_windows_app_target`).
    exe = shutil.which(parts[0]) if len(parts) == 1 else None
    try:
        if exe:
            creationflags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) | getattr(subprocess, "DETACHED_PROCESS", 0)
            subprocess.Popen(
                [exe],
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                stdin=subprocess.DEVNULL,
                creationflags=creationflags,
            )
            return f"Приложение '{app_name}' успешно запущено."

        resolved = _resolve_windows_app_target(target_cmd if len(parts) > 1 else parts[0])
        if resolved is not None:
            if resolved.name.lower() == "update.exe" and "discord" in str(resolved).lower():
                creationflags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) | getattr(subprocess, "DETACHED_PROCESS", 0)
                subprocess.Popen(
                    [str(resolved), "--processStart", "Discord.exe"],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    stdin=subprocess.DEVNULL,
                    creationflags=creationflags,
                )
            elif hasattr(os, "startfile"):
                os.startfile(str(resolved))  # type: ignore[attr-defined]
            else:
                subprocess.Popen([str(resolved)])
            return f"Приложение '{app_name}' успешно запущено ({resolved.name})."

        if len(parts) == 1 and hasattr(os, "startfile"):
            os.startfile(parts[0])  # type: ignore[attr-defined]
            return f"Приложение '{app_name}' успешно запущено."
        return f"Не удалось найти исполняемый файл для '{app_name}' ({parts[0]} не найден в PATH и меню «Пуск»)."
    except Exception as e:
        return f"Ошибка при запуске '{app_name}': {e}"


@tool(description="Закрыть приложение или процесс Windows (chrome, spotify, telegram, discord). Сначала пробует мягко закрыть окно (WM_CLOSE).")
async def close_app(target: str) -> str:
    cleaned = (target or "").strip().lower()
    resolved_alias = _resolve_app_alias(target)
    kill_target = Path(str(resolved_alias).split()[0]).name if str(resolved_alias).strip() else target
    if cleaned and desktop_backend.is_available:
        try:
            target_stem = Path(str(resolved_alias).split()[0]).stem.lower()
            windows = await desktop_backend.async_list_windows()
            closed_titles: list[str] = []
            for w in windows:
                w_app = str(w.get("app_id") or "").lower()
                w_title = str(w.get("title") or "").lower()
                if cleaned == w_app or target_stem == w_app or (len(target_stem) >= 3 and target_stem in w_app) or (len(cleaned) >= 3 and cleaned in w_title):
                    ok, _ = await desktop_backend.async_dispatch_action("close", w.get("id"))
                    if ok:
                        closed_titles.append(str(w.get("title") or w_app))
            if closed_titles:
                return f"Отправлен мягкий сигнал закрытия (WM_CLOSE): {', '.join(closed_titles[:3])}."
        except Exception:
            pass
    from .shell import kill_process
    return await kill_process(kill_target)


@tool(description="Открыть URL-ссылку в браузере Windows по умолчанию.")
async def open_url(url: str) -> str:
    raw = (url or "").strip()
    if not raw or any(ch in raw for ch in ("\r", "\n", "\x00")):
        return "Ошибка: некорректный URL."
    parsed = urllib.parse.urlparse(raw)
    if parsed.scheme:
        if parsed.scheme.lower() not in ("http", "https"):
            return f"Ошибка: запрещённая схема URL '{parsed.scheme}' (разрешены только http:// и https://)."
        safe_url = raw
    else:
        if raw.startswith("-"):
            return "Ошибка: некорректный URL."
        safe_url = "https://" + raw
        parsed = urllib.parse.urlparse(safe_url)
    if not parsed.netloc:
        return "Ошибка: не указан домен/хост в URL."

    try:
        os.startfile(safe_url)  # type: ignore[attr-defined]
        return f"Ссылка {safe_url} открыта в браузере."
    except Exception as e:
        return f"Ошибка открытия ссылки {safe_url}: {e}"


@tool(description="Громкость Windows (Core Audio). level: '+10%', '-10%', '50%', 'тише', 'громче', 'макс', 'mute'.")
async def set_volume(level: str) -> str:
    return await asyncio.to_thread(set_system_volume, level)


@tool(description="Текущий уровень громкости звука Windows.")
async def get_volume() -> str:
    return await asyncio.to_thread(get_system_volume)


@tool(description="Действие с активным окном Windows 11: 'minimize', 'maximize', 'restore', 'snap-left', 'snap-right', 'show-desktop', 'close'.")
async def window_action(action: str) -> str:
    act = (action or "").strip().lower()
    if not desktop_backend.is_available:
        return "Win32 API недоступен."
    ok, msg = await desktop_backend.async_dispatch_action(act)
    if ok:
        return f"Действие окна Windows '{act}' выполнено."
    return f"Не удалось выполнить '{act}': {msg}"


@tool(description="Скриншот экрана Windows 11 (Pillow ImageGrab). mode: 'fullscreen'|'select'.")
async def take_screenshot(mode: str = "fullscreen") -> str:
    screenshots_dir = Path.home() / "Pictures" / "Screenshots"
    screenshots_dir.mkdir(parents=True, exist_ok=True)
    filename = f"screenshot_{int(time.time())}.png"
    filepath = screenshots_dir / filename

    try:
        if mode == "select":
            from .screen import capture_screen_region_sync
            tmp_path, status = await asyncio.to_thread(capture_screen_region_sync)
            if status == "cancelled" or not tmp_path:
                return "Выделение области скриншота отменено пользователем."
            shutil.move(tmp_path, str(filepath))
        else:
            ok = await asyncio.to_thread(capture_fullscreen_to_file, filepath)
            if not ok:
                return "Не удалось захватить скриншот экрана."

        send_windows_notification("Капри", f"Скриншот сохранён: {filename}")
        return f"Скриншот успешно сохранён: {filepath}"
    except Exception as e:
        return f"Ошибка при создании скриншота: {e}"


@tool(description="Системная сводка Windows 11: загрузка CPU, RAM, NVIDIA GPU (VRAM, темп., нагрузка), Uptime.")
async def get_system_status() -> str:
    status_lines: list[str] = []

    cpu_pct = await asyncio.to_thread(get_cpu_usage_percent)
    if cpu_pct is not None:
        status_lines.append(f"CPU: {cpu_pct:.1f}%")

    mem = get_memory_status()
    if mem is not None:
        used_gb, total_gb, pct = mem
        status_lines.append(f"RAM: {used_gb:.1f} GB / {total_gb:.1f} GB ({pct}%)")

    # GPU via nvidia-smi
    if shutil.which("nvidia-smi"):
        try:
            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
            proc = await asyncio.create_subprocess_exec(
                "nvidia-smi",
                "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total",
                "--format=csv,noheader,nounits",
                stdout=asyncio.subprocess.PIPE,
                stderr=asyncio.subprocess.PIPE,
                creationflags=creationflags,
            )
            stdout, _ = await asyncio.wait_for(proc.communicate(), timeout=4.0)
            if proc.returncode == 0 and stdout.strip():
                first = stdout.decode("utf-8", errors="replace").strip().splitlines()[0]
                parts = [p.strip() for p in first.split(",")]
                if len(parts) >= 5:
                    name, temp, util, mem_used, mem_total = parts[:5]
                    status_lines.append(
                        f"GPU: {name} | Нагрузка: {util}% | Температура: {temp}°C | VRAM: {mem_used} MB / {mem_total} MB"
                    )
        except Exception:
            pass

    up = get_uptime_str()
    if up:
        status_lines.append(f"Uptime: {up}")

    return "\n".join(status_lines) if status_lines else "Не удалось собрать телеметрию системы."


@tool(description="Отправить системное уведомление Windows 11. title: заголовок, message: текст.")
async def send_desktop_notification(title: str, message: str) -> str:
    try:
        ok = send_windows_notification(str(title), str(message))
        return f"Уведомление '{title}' отправлено." if ok else f"Уведомление '{title}' поставлено в очередь."
    except Exception as e:
        return f"Ошибка отправки уведомления: {e}"


@tool(description="Список всех открытых окон Windows 11 с их HWND, app_id и заголовками.")
async def list_windows() -> str:
    if not desktop_backend.is_available:
        return "Win32 API недоступен."
    try:
        windows = await desktop_backend.async_list_windows()
        if not windows:
            return "Открытых окон не обнаружено."
        lines = []
        for w in windows:
            focused = " [FOCUSED]" if w.get("is_focused") else ""
            fs = " [FULLSCREEN]" if w.get("is_fullscreen") else ""
            app_id = w.get("app_id", "unknown")
            title = w.get("title", "")
            lines.append(f"• [HWND {w.get('id')}] {app_id}: \"{title}\"{focused}{fs}")
        return "\n".join(lines)
    except Exception as e:
        return f"Ошибка при получении списка окон: {e}"


@tool(description="Фокус на окно Windows 11 по названию ('capri', 'браузер', 'терминал', 'spotify', 'code') или HWND.")
async def focus_window(target: str = "capri") -> str:
    if not desktop_backend.is_available:
        return "Win32 API недоступен."
    cleaned = (target or "").strip().lower()
    try:
        windows = await desktop_backend.async_list_windows()
        if not windows:
            return "Нет открытых окон для фокуса."

        for w in windows:
            if str(w.get("id")).lower() == cleaned:
                w_id = w.get("id")
                await desktop_backend.async_focus_window(w_id)
                return f"Фокус переведён на окно HWND {w_id} ('{w.get('title')}')."

        alias_map = {
            "capri": ["capri", "pythonw", "python"],
            "себя": ["capri", "pythonw", "python"],
            "кибердек": ["capri"],
            "cyberdeck": ["capri"],
            "терминал": ["windowsterminal", "wt", "powershell", "pwsh", "cmd"],
            "консоль": ["windowsterminal", "wt", "powershell", "cmd"],
            "браузер": ["chrome", "msedge", "firefox", "brave", "opera", "zen"],
            "browser": ["chrome", "msedge", "firefox", "brave"],
            "chrome": ["chrome"],
            "хром": ["chrome"],
            "edge": ["msedge"],
            "firefox": ["firefox"],
            "фаерфокс": ["firefox"],
            "телеграм": ["telegram"],
            "телега": ["telegram"],
            "тг": ["telegram"],
            "spotify": ["spotify"],
            "спотифай": ["spotify"],
            "музыка": ["spotify", "yandexmusic"],
            "файлы": ["explorer"],
            "проводник": ["explorer"],
            "код": ["code"],
            "code": ["code"],
            "vscode": ["code"],
            "дискорд": ["discord"],
            "discord": ["discord"],
            "стим": ["steam"],
            "steam": ["steam"],
            "obsidian": ["obsidian"],
            "обсидиан": ["obsidian"],
        }

        matched_window = None
        for alias_key, app_keys in alias_map.items():
            is_match = (alias_key == cleaned) or (
                len(cleaned) >= 3 and (alias_key in cleaned or cleaned in alias_key)
            )
            if is_match:
                for w in windows:
                    w_app = (w.get("app_id") or "").lower()
                    w_title = (w.get("title") or "").lower()
                    if any(ak in w_app or ak in w_title for ak in app_keys):
                        matched_window = w
                        break
            if matched_window:
                break

        if not matched_window:
            for w in windows:
                w_app = (w.get("app_id") or "").lower()
                w_title = (w.get("title") or "").lower()
                if cleaned in w_app or cleaned in w_title:
                    matched_window = w
                    break

        if matched_window:
            w_id = matched_window.get("id")
            await desktop_backend.async_focus_window(w_id)
            return f"Фокус успешно переведён на окно '{matched_window.get('title')}' ({matched_window.get('app_id')}, HWND {w_id})."

        return f"Окно по запросу '{target}' не найдено среди активных окон."
    except Exception as e:
        return f"Ошибка при переводе фокуса: {e}"


@tool(description="Самоуправление Capri. action: 'focus', 'maximize', 'minimize', 'snap_left', 'snap_right', 'set_mode' (value: 'focus'|'normal'|'playful'|'quiet'), 'avatar_action' (value: 'normal'|'perch'|'perch_music'|'sleep'|'glitch'|'toggle'), 'mood'.")
async def capri_self_control(action: str, value: str = "") -> str:
    action_clean = (action or "").strip().lower()
    val_clean = (value or "").strip().lower()

    if action_clean in ("focus", "focus_self", "сфокусируй"):
        return await focus_window("capri")

    if action_clean in ("maximize", "разверни", "максимизируй"):
        await focus_window("capri")
        return await window_action("maximize")

    if action_clean in ("minimize", "сверни"):
        await focus_window("capri")
        return await window_action("minimize")

    if action_clean in ("move_left", "snap_left", "влево"):
        await focus_window("capri")
        return await window_action("snap-left")

    if action_clean in ("move_right", "snap_right", "вправо"):
        await focus_window("capri")
        return await window_action("snap-right")

    if action_clean in ("avatar_action", "avatar", "аватар", "pose"):
        from ..ui.client import notify_avatar, set_avatar_mode
        act = val_clean or "playful"
        if act in ("2d", "3d", "classic", "circle"):
            if set_avatar_mode(act):
                return f"Режим аватара переключен на '{act}'."
        if act == "toggle":
            from ..ui.avatar_ipc import get_avatar_pid_path, read_owned_pid_file
            from ..platform.windows import is_process_alive

            pid = read_owned_pid_file(get_avatar_pid_path())
            if pid and is_process_alive(pid):
                try:
                    subprocess.run(["taskkill", "/PID", str(pid), "/F"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                except Exception:
                    pass
                return "Плавающий аватар скрыт."
            from ..core.resources import build_avatar_spawn_argv

            cmd = build_avatar_spawn_argv(mode="2d", parent_pid=os.getpid())
            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
            subprocess.Popen(
                cmd,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                creationflags=creationflags,
            )
            return "Плавающий аватар запущен."

        if act in ("dance", "sleep", "perch", "perch_music", "normal"):
            ok = notify_avatar(None, text=None, metadata={"pose": act})
            return f"Поза аватара переключена на '{act}'." if ok else "Плавающий аватар не запущен."
        if act == "glitch":
            ok = notify_avatar("thinking", text=None)
            notify_avatar("idle", text=None)
            return "Глитч-эффект аватара запущен." if ok else "Плавающий аватар не запущен."
        if act in ("playful", "warm", "sarcastic", "annoyed", "neutral"):
            ok = notify_avatar(None, text=None, metadata={"mood": act})
            return f"Настроение аватара обновлено на '{act}'." if ok else "Плавающий аватар не запущен."
        return (
            "Неизвестное действие аватара. Доступно: 'dance', 'sleep', 'perch', 'perch_music', "
            "'normal', 'glitch', 'toggle', либо настроение ('playful'|'warm'|'sarcastic'|'annoyed'|'neutral')."
        )

    if action_clean in ("set_mode", "mode", "режим"):
        valid_modes = ("focus", "normal", "quiet", "playful")
        if val_clean in valid_modes:
            from ..core.config import load_config, save_config
            from ..ui.client import send_avatar_control
            live_svcs = list(_LIVE_BRAIN_SERVICES)
            if live_svcs:
                for svc in live_svcs:
                    try:
                        svc.apply_self_companion_mode(val_clean)
                    except Exception:
                        pass
            else:
                cfg = load_config()
                cfg.companion.mode = val_clean
                save_config(cfg)
            send_avatar_control({"type": "config_sync", "companion_mode": val_clean})
            return f"Режим Капри успешно переключен на [{val_clean.upper()}]."
        return f"Неверный режим '{value}'. Доступно: {', '.join(valid_modes)}."

    if action_clean in ("mood", "настроение", "эмоции", "status", "статус"):
        from ..core.config import load_config
        from ..core.emotions import EmotionEngine
        cfg = load_config()
        u_name = (getattr(getattr(cfg, "companion", None), "user_name", "") or "").strip() or "User"
        eng = EmotionEngine()
        return f"Текущее состояние Капри: Настроение={eng.mood}, Доверие к {u_name}={eng.trust}/100, Раздражение={eng.irritation}%."

    if action_clean in (
        "come", "ко мне", "подойди", "иди сюда", "сюда",
        "stay", "стой", "стой тут",
        "follow", "следуй",
        "home", "на базу", "домой", "в угол",
        "teleport", "teleport_window", "телепорт", "прыгни",
        "peek", "выгляни", "спрячься",
    ):
        return await capri_locomotion(action_clean, val_clean)

    return f"Неизвестное действие самоуправления: '{action}'."


@tool(description="Перемещение аватара на экране. action: 'teleport' (прыгнуть на окно или в 'x,y'), 'peek' (выглянуть у края: 'on'|'off' или toggle), 'come' (ко мне/к окну), 'stay' (стой на месте), 'home' (на базу в угол), 'follow' (value: 'on'|'off').")
async def capri_locomotion(action: str, value: str = "") -> str:
    from ..ui.client import notify_avatar_locomotion
    act_clean = (action or "").strip().lower()
    val_clean = (value or "").strip().lower()

    if act_clean in ("teleport", "teleport_window", "телепорт", "прыгни", "окно"):
        coords = [p.strip() for p in val_clean.split(",") if p.strip()]
        if len(coords) == 2:
            try:
                tx = float(coords[0])
                ty = float(coords[1])
                if math.isfinite(tx) and math.isfinite(ty) and -10000.0 <= tx <= 20000.0 and -10000.0 <= ty <= 20000.0:
                    ok = notify_avatar_locomotion("teleport", target_x=tx, target_y=ty)
                    return (
                        f"Аватар телепортируется в точку ({int(tx)}, {int(ty)})."
                        if ok
                        else "Плавающий аватар не запущен."
                    )
            except ValueError:
                pass
        ok = notify_avatar_locomotion("teleport_window")
        return "Аватар телепортируется на край открытого окна." if ok else "Плавающий аватар не запущен."

    if act_clean in ("peek", "выгляни", "спрячься", "край"):
        if val_clean in ("off", "0", "false", "нет", "выключи", "выйди", "out"):
            ok = notify_avatar_locomotion("peek", enabled=False)
            return "Аватар вышел из режима выглядывания (Peek Off)." if ok else "Плавающий аватар не запущен."
        if val_clean in ("on", "1", "true", "да", "включи", "in"):
            ok = notify_avatar_locomotion("peek", enabled=True)
            return "Аватар выглядывает с края экрана (Peek On)." if ok else "Плавающий аватар не запущен."
        ok = notify_avatar_locomotion("peek")
        return "Переключён режим выглядывания с края экрана (Peek)." if ok else "Плавающий аватар не запущен."

    if act_clean in ("come", "ко мне", "подойди", "иди сюда", "сюда", "быстро сюда"):
        ok = notify_avatar_locomotion("come")
        return "Команда перемещения 'КО МНЕ' отправлена аватару." if ok else "Плавающий аватар не запущен."

    if act_clean in ("stay", "стой", "стой тут", "стой на месте", "не двигайся", "останься", "зафиксируйся"):
        ok = notify_avatar_locomotion("stay")
        return "Аватар зафиксирован в текущей точке (Stay Mode)." if ok else "Плавающий аватар не запущен."

    if act_clean in ("follow", "следуй", "следование"):
        enable = val_clean not in ("off", "0", "false", "нет", "отключи")
        ok = notify_avatar_locomotion("follow", enabled=enable)
        state_str = "включено" if enable else "выключено"
        return f"Следование за активным экраном {state_str}." if ok else "Плавающий аватар не запущен."

    if act_clean in ("home", "на базу", "база", "домой", "в угол", "на место", "исходная"):
        ok = notify_avatar_locomotion("home")
        return "Аватар возвращается на базу (Home Base)." if ok else "Плавающий аватар не запущен."

    return f"Неизвестное действие перемещения: '{action}'. Доступно: 'teleport', 'peek', 'come', 'stay', 'follow', 'home'."
