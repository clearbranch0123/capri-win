"""
CAPRI-WIN // Windows 11 Quick Controls & Background Event Watchers (Zero-Qt).

Provides:
- Screen brightness get/set (WMI WmiMonitorBrightness / WmiMonitorBrightnessMethods)
- Audio output device listing & switching (Windows Core Audio / pycaw + IPolicyConfig)
- Scheduled PC power actions (`sleep`, `shutdown`, `restart`, `cancel`) — gated by PolicyEngine
- Lightweight background event watchers (`download_complete`, `file_ready`, `process_exit`)
"""

from __future__ import annotations

import asyncio
import ctypes
import logging
import os
import subprocess
import sys
import threading
import time
import uuid
from dataclasses import dataclass
from pathlib import Path
from typing import Optional

from ..core.policy import _touches_sensitive_path, is_unsafe_windows_fs_path
from .registry import tool

logger = logging.getLogger(__name__)

_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
_DOWNLOAD_TEMP_SUFFIXES = (".crdownload", ".part", ".tmp", ".download", ".partial")


# =============================================================================
# 1. Screen Brightness (WMI)
# =============================================================================

def _get_brightness_sync() -> tuple[bool, str]:
    if sys.platform != "win32":
        return False, "Управление яркостью поддерживается только на Windows."
    try:
        res = subprocess.run(
            [
                "powershell.exe",
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                "(Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightness -ErrorAction Stop | Select-Object -First 1).CurrentBrightness",
            ],
            capture_output=True,
            text=True,
            errors="replace",
            timeout=5,
            creationflags=_NO_WINDOW,
        )
        val = (res.stdout or "").strip()
        if res.returncode == 0 and val.isdigit():
            return True, f"Текущая яркость экрана: {val}%."
        return False, "Монитор не поддерживает программное чтение яркости через WMI (часто бывает на внешних ПК-мониторах без DDC/CI)."
    except Exception as e:
        return False, f"Ошибка чтения яркости экрана: {e}"


def _set_brightness_sync(level: int) -> tuple[bool, str]:
    if sys.platform != "win32":
        return False, "Управление яркостью поддерживается только на Windows."
    pct = max(0, min(100, int(level)))
    try:
        res = subprocess.run(
            [
                "powershell.exe",
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                f"(Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightnessMethods -ErrorAction Stop | Select-Object -First 1) | Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{{Brightness={pct}; Timeout=1}} | Out-Null",
            ],
            capture_output=True,
            text=True,
            errors="replace",
            timeout=5,
            creationflags=_NO_WINDOW,
        )
        if res.returncode == 0:
            return True, f"Яркость экрана установлена на {pct}%."
        return False, "Монитор не поддерживает программную регулировку яркости через WMI (для внешних мониторов используйте кнопки монитора или DDC/CI)."
    except Exception as e:
        return False, f"Ошибка установки яркости экрана: {e}"


@tool(description="Узнать текущую яркость экрана Windows 11 (в процентах).")
async def get_brightness() -> str:
    _, msg = await asyncio.to_thread(_get_brightness_sync)
    return msg


@tool(description="Установить яркость экрана Windows 11. level: число от 0 до 100 (проценты).")
async def set_brightness(level: int) -> str:
    _, msg = await asyncio.to_thread(_set_brightness_sync, level)
    return msg


# =============================================================================
# 2. Audio Output Devices (Windows Core Audio / pycaw + IPolicyConfig)
# =============================================================================

def _list_audio_outputs_sync() -> list[tuple[str, str]]:
    """Return list of `(device_id, friendly_name)` for active Windows audio render endpoints."""
    if sys.platform != "win32":
        return []
    try:
        import comtypes
        from pycaw.pycaw import AudioUtilities

        comtypes.CoInitialize()
        devices = None
        d = None
        try:
            devices = AudioUtilities.GetAllDevices()
            out: list[tuple[str, str]] = []
            for d in devices:
                # Filter to active render (output) endpoints: state == 1 (ACTIVE), id starts with "{0.0.0."
                dev_id = str(getattr(d, "id", "") or "")
                name = str(getattr(d, "FriendlyName", "") or "").strip()
                state = getattr(d, "state", None)
                state_val = getattr(state, "value", state)
                if dev_id.startswith("{0.0.0.") and name and (state_val is None or int(state_val) == 1):
                    out.append((dev_id, name))
            return out
        finally:
            d = None
            devices = None
            comtypes.CoUninitialize()
    except Exception as e:
        logger.debug("list_audio_outputs failed: %s", e)
        return []


def _set_default_audio_endpoint_sync(device_id: str) -> bool:
    """Switch Windows default audio render endpoint via undocumented but standard IPolicyConfig COM."""
    if sys.platform != "win32" or not device_id:
        return False
    try:
        import comtypes
        from comtypes import COMMETHOD, GUID, HRESULT

        CLSID_PolicyConfigClient = GUID("{870AF99C-171D-4F9E-AF0D-E63DF40C2BC9}")
        IID_IPolicyConfig = GUID("{F8679F50-850A-41CF-9C72-430F290290C8}")

        class IPolicyConfig(comtypes.IUnknown):
            _iid_ = IID_IPolicyConfig
            _methods_ = [
                COMMETHOD([], HRESULT, "GetMixFormat"),
                COMMETHOD([], HRESULT, "GetDeviceFormat"),
                COMMETHOD([], HRESULT, "ResetDeviceFormat"),
                COMMETHOD([], HRESULT, "SetDeviceFormat"),
                COMMETHOD([], HRESULT, "GetProcessingPeriod"),
                COMMETHOD([], HRESULT, "SetProcessingPeriod"),
                COMMETHOD([], HRESULT, "GetShareMode"),
                COMMETHOD([], HRESULT, "SetShareMode"),
                COMMETHOD([], HRESULT, "GetPropertyValue"),
                COMMETHOD([], HRESULT, "SetPropertyValue"),
                COMMETHOD(
                    [],
                    HRESULT,
                    "SetDefaultEndpoint",
                    (["in"], ctypes.c_wchar_p, "wszDeviceId"),
                    (["in"], ctypes.c_int, "eRole"),
                ),
                COMMETHOD([], HRESULT, "SetEndpointVisibility"),
            ]

        comtypes.CoInitialize()
        policy_cfg = None
        try:
            policy_cfg = comtypes.CoCreateInstance(
                CLSID_PolicyConfigClient, interface=IPolicyConfig
            )
            # Apply to all 3 roles: Console (0), Multimedia (1), Communications (2)
            for role in (0, 1, 2):
                policy_cfg.SetDefaultEndpoint(device_id, role)
            return True
        finally:
            policy_cfg = None
            comtypes.CoUninitialize()
    except Exception as e:
        logger.warning("SetDefaultEndpoint failed: %s", e)
        return False


@tool(description="Показать список активных устройств вывода звука Windows 11 (наушники, колонки, HDMI).")
async def list_audio_outputs() -> str:
    devices = await asyncio.to_thread(_list_audio_outputs_sync)
    if not devices:
        return "Не удалось получить список активных устройств вывода звука."
    lines = ["Активные устройства вывода звука:"]
    for idx, (_dev_id, name) in enumerate(devices, 1):
        lines.append(f"  {idx}. {name}")
    return "\n".join(lines)


@tool(description="Переключить устройство вывода звука Windows 11 по названию (например 'наушники', 'headphones', 'realtek', 'speakers').")
async def set_audio_output(device_name: str) -> str:
    query = (device_name or "").strip().lower()
    if not query:
        return "Укажи название устройства вывода звука (или вызови list_audio_outputs)."

    # Helpful RU->EN audio aliases
    alias_tokens = [query]
    if "наушник" in query:
        alias_tokens.extend(["headphone", "headset", "earphone", "airpods", "buds", "usb audio"])
    elif "колонк" in query or "динамик" in query:
        alias_tokens.extend(["speaker", "realtek", "line out", "monitor"])

    devices = await asyncio.to_thread(_list_audio_outputs_sync)
    if not devices:
        return "Не удалось получить список устройств вывода звука."

    matched: Optional[tuple[str, str]] = None
    for dev_id, name in devices:
        low_name = name.lower()
        if any(tok in low_name for tok in alias_tokens):
            matched = (dev_id, name)
            break
    if matched is None:
        names_str = ", ".join(n for _, n in devices)
        return f"Устройство '{device_name}' не найдено. Доступны: {names_str}"

    ok = await asyncio.to_thread(_set_default_audio_endpoint_sync, matched[0])
    if not ok:
        return f"Не удалось переключить вывод звука на '{matched[1]}'."
    return f"Вывод звука переключён на: {matched[1]}."


# =============================================================================
# 3. Scheduled PC Power Timer (Sleep / Shutdown / Restart / Cancel)
# =============================================================================

_POWER_TIMER_LOCK = threading.Lock()
_SLEEP_TIMER_OBJ: Optional[threading.Timer] = None
_SLEEP_TIMER_DUE: float = 0.0


def _cancel_sleep_timer_internal() -> bool:
    global _SLEEP_TIMER_OBJ, _SLEEP_TIMER_DUE
    with _POWER_TIMER_LOCK:
        if _SLEEP_TIMER_OBJ is not None:
            _SLEEP_TIMER_OBJ.cancel()
            _SLEEP_TIMER_OBJ = None
            _SLEEP_TIMER_DUE = 0.0
            return True
    return False


def _trigger_windows_sleep() -> None:
    global _SLEEP_TIMER_OBJ, _SLEEP_TIMER_DUE
    with _POWER_TIMER_LOCK:
        _SLEEP_TIMER_OBJ = None
        _SLEEP_TIMER_DUE = 0.0
    if sys.platform == "win32":
        try:
            import ctypes.wintypes as wt

            powrprof = ctypes.WinDLL("powrprof", use_last_error=True)
            powrprof.SetSuspendState.argtypes = [wt.BOOLEAN, wt.BOOLEAN, wt.BOOLEAN]
            powrprof.SetSuspendState.restype = wt.BOOLEAN
            powrprof.SetSuspendState(0, 0, 0)
        except Exception as e:
            logger.error("Failed to enter Windows sleep: %s", e)


@tool(
    description=(
        "Запланировать таймер питания ПК Windows 11 (требует подтверждения). "
        "action: 'sleep' (сон), 'shutdown' (выключение), 'restart' (перезагрузка), 'cancel' (отменить таймер). "
        "minutes: задержка в минутах (по умолчанию 30, минимум 1, максимум 720)."
    )
)
async def schedule_pc_power(action: str, minutes: int = 30) -> str:
    global _SLEEP_TIMER_OBJ, _SLEEP_TIMER_DUE
    act = (action or "").strip().lower()
    if act in ("cancel", "отмена", "отменить", "abort"):
        had_sleep = _cancel_sleep_timer_internal()
        if sys.platform == "win32":
            subprocess.run(["shutdown.exe", "/a"], capture_output=True, creationflags=_NO_WINDOW)
        return "Запланированный таймер питания ПК отменён." if had_sleep else "Отправлена команда отмены таймера выключения/перезагрузки Windows."

    mins = max(1, min(720, int(minutes)))
    secs = mins * 60

    if act in ("sleep", "сон", "suspend"):
        _cancel_sleep_timer_internal()
        with _POWER_TIMER_LOCK:
            t = threading.Timer(float(secs), _trigger_windows_sleep)
            t.daemon = True
            t.start()
            _SLEEP_TIMER_OBJ = t
            _SLEEP_TIMER_DUE = time.time() + secs
        return f"Таймер сна ПК установлен на {mins} мин. Отменить: schedule_pc_power(action='cancel')."

    if act in ("shutdown", "выключение", "выключить"):
        if sys.platform != "win32":
            return "Таймер выключения поддерживается только на Windows."
        res = subprocess.run(
            ["shutdown.exe", "/s", "/t", str(secs)],
            capture_output=True,
            text=True,
            errors="replace",
            creationflags=_NO_WINDOW,
        )
        if res.returncode != 0:
            return f"Не удалось запланировать выключение (код {res.returncode}): {(res.stderr or res.stdout).strip()}"
        return f"Выключение ПК запланировано через {mins} мин ({secs} сек). Отменить: schedule_pc_power(action='cancel')."

    if act in ("restart", "reboot", "перезагрузка", "перезагрузить"):
        if sys.platform != "win32":
            return "Таймер перезагрузки поддерживается только на Windows."
        res = subprocess.run(
            ["shutdown.exe", "/r", "/t", str(secs)],
            capture_output=True,
            text=True,
            errors="replace",
            creationflags=_NO_WINDOW,
        )
        if res.returncode != 0:
            return f"Не удалось запланировать перезагрузку (код {res.returncode}): {(res.stderr or res.stdout).strip()}"
        return f"Перезагрузка ПК запланирована через {mins} мин ({secs} сек). Отменить: schedule_pc_power(action='cancel')."

    return "Неизвестное действие. Доступно: 'sleep', 'shutdown', 'restart', 'cancel'."


# =============================================================================
# 4. Background Event Watchers (Downloads / File Ready / Process Exit)
# =============================================================================

@dataclass
class BackgroundWatcher:
    id: str
    kind: str  # "download_complete" | "file_ready" | "process_exit"
    target: str
    label: str
    created_at: float
    baseline_files: frozenset[str] = frozenset()
    last_size: int = -1
    stable_ticks: int = 0
    seen_running: bool = False


class EventWatcherRegistry:
    """In-memory background watchers polled by LivingCompanionController.tick_once()."""

    def __init__(self) -> None:
        self._lock = threading.RLock()
        self._watchers: dict[str, BackgroundWatcher] = {}

    def add(self, kind: str, target: str, *, label: str = "") -> BackgroundWatcher:
        clean_kind = (kind or "").strip().lower()
        if clean_kind not in ("download_complete", "file_ready", "process_exit"):
            raise ValueError("kind must be 'download_complete', 'file_ready', or 'process_exit'")
        clean_target = (target or "").strip()
        if clean_kind == "download_complete" and not clean_target:
            clean_target = str(Path.home() / "Downloads")
        if not clean_target:
            raise ValueError("target cannot be empty")

        baseline: frozenset[str] = frozenset()
        if clean_kind == "download_complete":
            p = Path(os.path.expandvars(os.path.expanduser(clean_target)))
            if p.exists() and p.is_dir():
                baseline = frozenset(
                    item.name
                    for item in p.iterdir()
                    if item.is_file() and not item.name.lower().endswith(_DOWNLOAD_TEMP_SUFFIXES)
                )

        wid = f"watch-{uuid.uuid4().hex[:6]}"
        w = BackgroundWatcher(
            id=wid,
            kind=clean_kind,
            target=clean_target,
            label=(label or clean_target).strip()[:120],
            created_at=time.time(),
            baseline_files=baseline,
        )
        with self._lock:
            if len(self._watchers) >= 20:
                oldest_key = min(self._watchers, key=lambda k: self._watchers[k].created_at)
                self._watchers.pop(oldest_key, None)
            self._watchers[wid] = w
        return w

    def list_all(self) -> list[BackgroundWatcher]:
        with self._lock:
            return list(self._watchers.values())

    def cancel_by_id(self, watcher_id: str) -> int:
        wid = (watcher_id or "").strip()
        if not wid:
            return 0
        with self._lock:
            if wid in self._watchers:
                del self._watchers[wid]
                return 1
            return 0

    def cancel(self, watcher_id: str) -> int:
        q = (watcher_id or "").strip()
        with self._lock:
            if q.lower() in ("all", "все", "всё"):
                n = len(self._watchers)
                self._watchers.clear()
                return n
            if q in self._watchers:
                del self._watchers[q]
                return 1
            return 0

    def poll_triggered(self, *, process_names_fn=None) -> list[tuple[BackgroundWatcher, str]]:
        """Evaluate all active watchers; atomically confirm & remove any that triggered."""
        with self._lock:
            items = list(self._watchers.values())
            needs_procs = any(w.kind == "process_exit" for w in items)

        running_procs: Optional[set[str]] = (
            _get_running_process_names(process_names_fn) if needs_procs else None
        )

        candidates: list[tuple[BackgroundWatcher, str]] = []
        for w in items:
            if w.kind == "file_ready":
                p = Path(os.path.expandvars(os.path.expanduser(w.target)))
                if p.exists() and p.is_file() and not p.name.lower().endswith(_DOWNLOAD_TEMP_SUFFIXES):
                    try:
                        sz = p.stat().st_size
                    except OSError:
                        continue
                    with self._lock:
                        if w.id not in self._watchers:
                            continue
                        if w.last_size >= 0 and sz == w.last_size:
                            w.stable_ticks += 1
                        else:
                            w.last_size = sz
                            w.stable_ticks = 0
                        ready = w.stable_ticks >= 1
                    if ready:
                        candidates.append((w, f"Файл готов: {p.name} ({sz / 1024:.1f} KB)"))

            elif w.kind == "download_complete":
                p = Path(os.path.expandvars(os.path.expanduser(w.target)))
                if not (p.exists() and p.is_dir()):
                    continue
                try:
                    entries = list(p.iterdir())
                except OSError:
                    continue
                has_temp = any(
                    e.is_file() and e.name.lower().endswith(_DOWNLOAD_TEMP_SUFFIXES)
                    for e in entries
                )
                new_completed = [
                    e.name
                    for e in entries
                    if e.is_file()
                    and not e.name.lower().endswith(_DOWNLOAD_TEMP_SUFFIXES)
                    and e.name not in w.baseline_files
                ]
                if new_completed and not has_temp:
                    names = ", ".join(new_completed[:3])
                    candidates.append((w, f"Загрузка завершена: {names}"))

            elif w.kind == "process_exit" and running_procs is not None:
                needle = w.target.lower().removesuffix(".exe")
                alive = needle in running_procs
                with self._lock:
                    if w.id not in self._watchers:
                        continue
                    if alive:
                        w.seen_running = True
                        exited = False
                    else:
                        exited = w.seen_running or (time.time() - w.created_at) >= 5.0
                if exited:
                    candidates.append((w, f"Процесс завершился: {w.label}"))

        confirmed: list[tuple[BackgroundWatcher, str]] = []
        if candidates:
            with self._lock:
                for w, msg in candidates:
                    if w.id in self._watchers:
                        self._watchers.pop(w.id, None)
                        confirmed.append((w, msg))
        return confirmed


def _get_running_process_names(override_fn=None) -> set[str]:
    if callable(override_fn):
        return {str(x).lower().removesuffix(".exe") for x in override_fn()}
    if sys.platform != "win32":
        return set()
    try:
        res = subprocess.run(
            ["tasklist.exe", "/FO", "CSV", "/NH"],
            capture_output=True,
            text=True,
            errors="replace",
            timeout=4,
            creationflags=_NO_WINDOW,
        )
        names: set[str] = set()
        for line in (res.stdout or "").splitlines():
            line = line.strip()
            if not line.startswith('"'):
                continue
            first = line.split('"', 2)[1].strip().lower().removesuffix(".exe")
            if first:
                names.add(first)
        return names
    except Exception:
        return set()


event_watchers = EventWatcherRegistry()


@tool(
    description=(
        "Поставить фоновый наблюдатель и уведомить, когда событие завершится. "
        "kind: 'download_complete' (новая загрузка в папке, по умолчанию ~/Downloads), "
        "'file_ready' (появление и стабилизация конкретного файла), "
        "'process_exit' (завершение процесса, например 'cargo' или 'blender'). "
        "target: путь или имя процесса, label: подпись для уведомления."
    )
)
async def watch_event(kind: str, target: str = "", label: str = "") -> str:
    clean_kind = (kind or "").strip().lower()
    if clean_kind in ("download_complete", "file_ready"):
        raw_t = target.strip() or (str(Path.home() / "Downloads") if clean_kind == "download_complete" else "")
        if raw_t:
            unsafe, reason = is_unsafe_windows_fs_path(raw_t)
            if unsafe:
                return f"Отклонено политикой безопасности: {reason}"
            expanded = Path(os.path.expandvars(os.path.expanduser(raw_t)))
            if not expanded.is_absolute():
                expanded = Path.home() / expanded
            resolved_str = str(expanded.resolve())
            if _touches_sensitive_path(raw_t) or _touches_sensitive_path(resolved_str):
                return "Отклонено политикой безопасности: системные/чувствительные пути нельзя отслеживать."
    try:
        w = event_watchers.add(clean_kind, target, label=label)
        return f"Наблюдатель запущен [{w.id}] ({w.kind}): {w.label}. Сообщу, как только завершится."
    except ValueError as e:
        return f"Ошибка параметров наблюдателя: {e}"


@tool(description="Показать список активных фоновых наблюдателей (загрузки, файлы, процессы).")
async def list_watchers() -> str:
    items = event_watchers.list_all()
    if not items:
        return "Активных фоновых наблюдателей нет."
    lines = ["Активные фоновые наблюдатели:"]
    for w in items:
        lines.append(f"  - [{w.id}] ({w.kind}) {w.label}")
    return "\n".join(lines)


@tool(description="Отменить фоновый наблюдатель по ID (например 'watch-a1b2c3') или 'all'.")
async def cancel_watcher(watcher_id: str) -> str:
    n = event_watchers.cancel(watcher_id)
    if n <= 0:
        return f"Наблюдатель '{watcher_id}' не найден."
    return f"Отменено наблюдателей: {n}."
