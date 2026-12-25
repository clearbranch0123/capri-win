"""
CAPRI-WIN // Native Windows 11 Clipboard Tools (Zero-Qt, Win32 ctypes).
Reads and writes CF_UNICODETEXT directly via user32/kernel32 without spawning PowerShell.
"""

from __future__ import annotations

import asyncio
import ctypes
import ctypes.wintypes as wt
import sys

from .registry import tool

CF_UNICODETEXT = 13
GMEM_MOVEABLE = 0x0002
MAX_CLIPBOARD_READ_CHARS = 16000
MAX_CLIPBOARD_WRITE_CHARS = 65536


def _get_clipboard_text_sync(max_chars: int = 4000) -> tuple[bool, str]:
    if sys.platform != "win32":
        return False, "Буфер обмена поддерживается только на Windows."

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

    user32.OpenClipboard.argtypes = [wt.HWND]
    user32.OpenClipboard.restype = wt.BOOL
    user32.CloseClipboard.argtypes = []
    user32.CloseClipboard.restype = wt.BOOL
    user32.IsClipboardFormatAvailable.argtypes = [wt.UINT]
    user32.IsClipboardFormatAvailable.restype = wt.BOOL
    user32.GetClipboardData.argtypes = [wt.UINT]
    user32.GetClipboardData.restype = wt.HANDLE
    kernel32.GlobalLock.argtypes = [wt.HGLOBAL]
    kernel32.GlobalLock.restype = ctypes.c_void_p
    kernel32.GlobalUnlock.argtypes = [wt.HGLOBAL]
    kernel32.GlobalUnlock.restype = wt.BOOL

    if not user32.OpenClipboard(None):
        return False, "Не удалось открыть буфер обмена Windows (занят другим приложением)."
    try:
        if not user32.IsClipboardFormatAvailable(CF_UNICODETEXT):
            return True, ""
        handle = user32.GetClipboardData(CF_UNICODETEXT)
        if not handle:
            return True, ""
        ptr = kernel32.GlobalLock(handle)
        if not ptr:
            return False, "Не удалось заблокировать память буфера обмена."
        try:
            text = ctypes.wstring_at(ptr)
        finally:
            kernel32.GlobalUnlock(handle)
        limit = max(64, min(MAX_CLIPBOARD_READ_CHARS, int(max_chars)))
        if len(text) > limit:
            return True, text[:limit] + f"\n... [обрезано до {limit} символов]"
        return True, text
    finally:
        user32.CloseClipboard()


def _set_clipboard_text_sync(text: str) -> tuple[bool, str]:
    if sys.platform != "win32":
        return False, "Буфер обмена поддерживается только на Windows."

    payload = (text or "")[:MAX_CLIPBOARD_WRITE_CHARS]
    encoded = payload.encode("utf-16-le") + b"\x00\x00"

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

    user32.OpenClipboard.argtypes = [wt.HWND]
    user32.OpenClipboard.restype = wt.BOOL
    user32.CloseClipboard.argtypes = []
    user32.CloseClipboard.restype = wt.BOOL
    user32.EmptyClipboard.argtypes = []
    user32.EmptyClipboard.restype = wt.BOOL
    user32.SetClipboardData.argtypes = [wt.UINT, wt.HANDLE]
    user32.SetClipboardData.restype = wt.HANDLE
    kernel32.GlobalAlloc.argtypes = [wt.UINT, ctypes.c_size_t]
    kernel32.GlobalAlloc.restype = wt.HGLOBAL
    kernel32.GlobalFree.argtypes = [wt.HGLOBAL]
    kernel32.GlobalFree.restype = wt.HGLOBAL
    kernel32.GlobalLock.argtypes = [wt.HGLOBAL]
    kernel32.GlobalLock.restype = ctypes.c_void_p
    kernel32.GlobalUnlock.argtypes = [wt.HGLOBAL]
    kernel32.GlobalUnlock.restype = wt.BOOL

    if not user32.OpenClipboard(None):
        return False, "Не удалось открыть буфер обмена Windows (занят другим приложением)."
    hmem = None
    try:
        if not user32.EmptyClipboard():
            return False, "Не удалось очистить буфер обмена."
        hmem = kernel32.GlobalAlloc(GMEM_MOVEABLE, len(encoded))
        if not hmem:
            return False, "Не удалось выделить память для буфера обмена."
        ptr = kernel32.GlobalLock(hmem)
        if not ptr:
            kernel32.GlobalFree(hmem)
            hmem = None
            return False, "Не удалось записать данные в буфер обмена."
        try:
            ctypes.memmove(ptr, encoded, len(encoded))
        finally:
            kernel32.GlobalUnlock(hmem)
        if not user32.SetClipboardData(CF_UNICODETEXT, hmem):
            kernel32.GlobalFree(hmem)
            hmem = None
            return False, "SetClipboardData вернул ошибку."
        # Ownership transferred to Windows clipboard
        hmem = None
        return True, f"Текст скопирован в буфер обмена ({len(payload)} символов)."
    finally:
        user32.CloseClipboard()


@tool(description="Прочитать текущий текст из буфера обмена Windows 11. max_chars: максимум символов (по умолчанию 4000).")
async def read_clipboard(max_chars: int = 4000) -> str:
    ok, result = await asyncio.to_thread(_get_clipboard_text_sync, max_chars)
    if not ok:
        return result
    if not result:
        return "Буфер обмена пуст или не содержит текста."
    return f"Содержимое буфера обмена:\n---\n{result}\n---"


@tool(description="Скопировать текст в буфер обмена Windows 11. text: строка для записи.")
async def write_clipboard(text: str) -> str:
    if text is None:
        return "Текст для записи в буфер обмена не указан."
    ok, msg = await asyncio.to_thread(_set_clipboard_text_sync, str(text))
    return msg
