from __future__ import annotations

import asyncio
import os
import subprocess
import sys
from pathlib import Path
from typing import Optional

from .registry import tool
from ..core.policy import FORBIDDEN_SHELL_PATTERNS, is_forbidden_shell_command

DANGEROUS_PATTERNS = list(FORBIDDEN_SHELL_PATTERNS)
MAX_SUBPROCESS_OUTPUT_BYTES = 64 * 1024


async def _terminate_proc_safely(proc: asyncio.subprocess.Process) -> None:
    if proc.returncode is not None:
        return
    try:
        proc.terminate()
    except Exception:
        pass
    try:
        await asyncio.wait_for(proc.wait(), timeout=0.5)
        return
    except Exception:
        pass
    try:
        proc.kill()
    except Exception:
        pass
    try:
        await asyncio.wait_for(proc.wait(), timeout=1.0)
    except Exception:
        pass


async def communicate_bounded(
    proc: asyncio.subprocess.Process,
    timeout: float = 20.0,
    max_bytes: int = MAX_SUBPROCESS_OUTPUT_BYTES,
) -> tuple[bytes, bytes, bool, bool]:
    """Read stdout & stderr incrementally up to `max_bytes` per stream with strict timeout."""
    limit = max(1024, int(max_bytes))
    truncated = False

    is_real_stream = isinstance(getattr(proc, "stdout", None), asyncio.StreamReader) or isinstance(
        getattr(proc, "stderr", None), asyncio.StreamReader
    )
    if not is_real_stream:
        try:
            out_b, err_b = await asyncio.wait_for(proc.communicate(), timeout=timeout)
        except asyncio.TimeoutError:
            await _terminate_proc_safely(proc)
            return b"", b"", False, True
        out_b = out_b or b""
        err_b = err_b or b""
        if len(out_b) > limit:
            out_b = out_b[:limit]
            truncated = True
        if len(err_b) > limit:
            err_b = err_b[:limit]
            truncated = True
        return out_b, err_b, truncated, False

    async def _drain(stream: Optional[asyncio.StreamReader]) -> bytes:
        nonlocal truncated
        if stream is None:
            return b""
        buf = bytearray()
        while True:
            chunk = await stream.read(8192)
            if not chunk:
                break
            remaining = limit - len(buf)
            if remaining > 0:
                buf.extend(chunk[:remaining])
            if len(buf) >= limit and (len(chunk) > remaining or len(buf) == limit):
                if len(chunk) > remaining:
                    truncated = True
                    await _terminate_proc_safely(proc)
                    break
                extra = await stream.read(1)
                if extra:
                    truncated = True
                    await _terminate_proc_safely(proc)
                break
        return bytes(buf)

    async def _run() -> tuple[bytes, bytes]:
        out_b, err_b = await asyncio.gather(_drain(proc.stdout), _drain(proc.stderr))
        if proc.returncode is None:
            if truncated:
                await _terminate_proc_safely(proc)
            else:
                await proc.wait()
        return out_b, err_b

    try:
        out_bytes, err_bytes = await asyncio.wait_for(_run(), timeout=timeout)
        return out_bytes, err_bytes, truncated, False
    except asyncio.TimeoutError:
        await _terminate_proc_safely(proc)
        return b"", b"", truncated, True
    finally:
        transport = getattr(proc, "_transport", None)
        if transport is not None:
            try:
                transport.close()
            except Exception:
                pass


@tool(description="Выполнить безопасную команду PowerShell на Windows 11 (git status, dir, whoami, winget list, nvidia-smi).")
async def run_bash(command: str) -> str:
    """Выполняет PowerShell-команду на Windows 11 с таймаутом и жёстким лимитом вывода."""
    cmd_clean = (command or "").strip()
    if not cmd_clean:
        return "Ошибка: пустая команда."

    if is_forbidden_shell_command(cmd_clean):
        return (
            f"ВНИМАНИЕ: Команда '{cmd_clean}' расценена как потенциально опасная или разрушительная. "
            "Я заблокировала её автоматическое выполнение. Спроси прямо у пользователя подтверждение."
        )

    try:
        creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        proc = await asyncio.create_subprocess_exec(
            "powershell",
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            f"[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8; {cmd_clean}",
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.PIPE,
            cwd=str(Path.home()),
            creationflags=creationflags,
        )
        stdout, stderr, truncated, timed_out = await communicate_bounded(
            proc, timeout=20.0, max_bytes=MAX_SUBPROCESS_OUTPUT_BYTES
        )
        if timed_out:
            return f"Команда '{cmd_clean}' превысила лимит времени (20 сек) и была остановлена."

        out_str = stdout.decode("utf-8", errors="replace").strip()
        err_str = stderr.decode("utf-8", errors="replace").strip()

        max_chars = 3000
        if len(out_str) > max_chars:
            out_str = out_str[:max_chars] + f"\n... [вывод обрезан, всего {len(out_str)} символов]"
        if len(err_str) > max_chars:
            err_str = err_str[:max_chars] + f"\n... [stderr обрезан, всего {len(err_str)} символов]"
        if truncated:
            trunc_note = f"\n... [вывод превысил лимит {MAX_SUBPROCESS_OUTPUT_BYTES // 1024} KiB, процесс безопасно остановлен]"
            out_str = (out_str + trunc_note) if out_str else trunc_note.strip()

        if proc.returncode == 0 or truncated:
            return out_str if out_str else f"Команда '{cmd_clean}' выполнена успешно (вывод пуст)."
        res = []
        if out_str:
            res.append(f"STDOUT:\n{out_str}")
        if err_str:
            res.append(f"STDERR (код {proc.returncode}):\n{err_str}")
        return "\n".join(res) if res else f"Команда завершилась с кодом {proc.returncode}."
    except Exception as e:
        return f"Ошибка при запуске команды: {e}"


@tool(description="Показать топ процессов Windows по CPU или памяти. sort_by: 'cpu'|'mem', limit: число (default 6).")
async def list_top_processes(sort_by: str = "cpu", limit: int = 6) -> str:
    lim = max(1, min(20, int(limit)))
    prop = "CPU" if (sort_by or "cpu").lower() == "cpu" else "WorkingSet64"
    ps = (
        f"[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; "
        f"Get-Process | Sort-Object -Property {prop} -Descending | Select-Object -First {lim} | "
        "ForEach-Object { $mb=[math]::Round($_.WorkingSet64/1MB,1); $cpu=[math]::Round($_.CPU,1); "
        "\"{0,-24} {1,-8} {2,-10} {3} MB\" -f $_.ProcessName, $_.Id, $cpu, $mb }"
    )
    try:
        creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        proc = await asyncio.create_subprocess_exec(
            "powershell", "-NoProfile", "-Command", ps,
            stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.PIPE,
            creationflags=creationflags,
        )
        stdout, _ = await asyncio.wait_for(proc.communicate(), timeout=8.0)
        lines = [ln for ln in stdout.decode("utf-8", errors="replace").splitlines() if ln.strip()]
        header = f"{'PROCESS':<24} {'PID':<8} {'CPU(s)':<10} RAM"
        return "\n".join([header] + lines) if lines else "Не удалось получить список процессов."
    except Exception as e:
        return f"Не удалось получить список процессов: {e}"


@tool(description="Завершить процесс или приложение Windows по имени/PID (например: 'chrome', 'spotify', 'telegram').")
async def kill_process(target: str) -> str:
    target_clean = (target or "").strip()
    if not target_clean:
        return "Укажи имя процесса или PID."

    stem = target_clean.lower()
    if stem.endswith(".exe"):
        stem = stem[:-4]

    protected = frozenset({
        "explorer", "dwm", "csrss", "lsass", "svchost", "wininit", "winlogon",
        "services", "smss", "system", "registry", "fontdrvhost", "sihost",
        "capri", "capri-avatar", "capri-deck", "xray", "v2ray", "sing-box",
        "clash", "openvpn", "wireguard",
    })
    if stem in protected:
        return f"Процесс '{target_clean}' является критическим системным компонентом Windows или VPN. Завершение заблокировано."

    try:
        creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        if target_clean.isdigit():
            pid = int(target_clean)
            if pid <= 4 or pid == os.getpid():
                return f"Процесс PID {pid} является системным или процессом Capri. Завершение заблокировано."
            try:
                import psutil
                proc_name = (psutil.Process(pid).name() or "").lower()
                if proc_name.endswith(".exe"):
                    proc_name = proc_name[:-4]
                if proc_name in protected:
                    return f"Процесс PID {pid} ('{proc_name}') является критическим системным компонентом Windows или VPN. Завершение заблокировано."
            except Exception:
                pass
            proc = await asyncio.create_subprocess_exec(
                "taskkill", "/PID", str(pid), "/F",
                stdout=asyncio.subprocess.PIPE,
                stderr=asyncio.subprocess.PIPE,
                creationflags=creationflags,
            )
        else:
            img = target_clean if target_clean.lower().endswith(".exe") else f"{target_clean}.exe"
            proc = await asyncio.create_subprocess_exec(
                "taskkill", "/IM", img, "/F",
                stdout=asyncio.subprocess.PIPE,
                stderr=asyncio.subprocess.PIPE,
                creationflags=creationflags,
            )
        stdout, stderr = await asyncio.wait_for(proc.communicate(), timeout=6.0)
        if proc.returncode == 0:
            return f"Процесс '{target_clean}' успешно завершён."
        raw_err = stderr or stdout
        err = ""
        if raw_err:
            if sys.platform == "win32":
                try:
                    import ctypes
                    oem_cp = f"cp{ctypes.windll.kernel32.GetOEMCP()}"
                    err = raw_err.decode(oem_cp, errors="replace").strip()
                except Exception:
                    err = raw_err.decode("cp866", errors="replace").strip()
            else:
                err = raw_err.decode("utf-8", errors="replace").strip()
        err = err.rstrip(".")
        return f"Не удалось завершить '{target_clean}': {err or 'процесс не найден'}."
    except Exception as e:
        return f"Ошибка при завершении процесса '{target_clean}': {e}"
