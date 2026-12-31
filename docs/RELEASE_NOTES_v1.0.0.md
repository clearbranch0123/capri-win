# CAPRI-WIN v1.0.0 — Stable General Availability (January 1, 2027)

> **Download the recommended all-in-one installer:** `Capri-Win-v1.0.0-sc-Setup.exe` (includes `.NET 10`, installs per-user without admin rights).
> **Lightweight option** (if `.NET 10 Desktop Runtime` is already installed): `Capri-Win-v1.0.0-fd-Setup.exe`. Portable `.zip` builds and `SHA256SUMS-v1.0.0.txt` are attached below.
> **Upgrading from `v0.9.x` / `v0.8.x`?** Update directly inside Capri via **Hub → Controls → Check** — or run the installer directly; all chats, memory, tasks, skins, and API keys are preserved.

> **Trust & Verification:**
> - **Open Source (MIT)** — built automatically on GitHub Actions with **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v1.0.0-sc-Setup.exe -R clearbranch0123/capri-win`) and `SHA256SUMS-v1.0.0.txt`.
> - **VirusTotal Scans:** [`Capri-Win-v1.0.0-sc-Setup.exe` (`0/64` clean)](https://www.virustotal.com/gui/file/a5c83d862fc63ab3243a8fb594237e9b4b92eb98e3464de832c34c3ce70c52da) · [`Capri-Win-v1.0.0-fd-Setup.exe` (`1/55`, DeepInstinct ML heuristic; 54/55 clean incl. Microsoft/BitDefender/ESET/CrowdStrike)](https://www.virustotal.com/gui/file/8bc8658bdfd30d479de03d1a9434dbe0d1598d70068113aeeebcffdae713ffeb)
> - **Zero telemetry** — chats, memory, tasks, skins, and API keys stay strictly local in `%APPDATA%\Capri`.

---

## What's New in `v1.0.0`

**Capri for Windows 11 `v1.0.0`** marks the first stable General Availability release of the 3-process native Windows 11 companion (**.NET 10 WPF** · **Zero-Qt Python Brain** · **60 FPS Rust Win32 2D Avatar**), following a multi-pass full-stack audit across security, runtime stability, UI, and packaging.

### 1. Deep Security & Policy Hardening
- **`open_app` Hardening:** blocks script interpreters (`powershell`, `cmd`, `python`, `mshta`, `rundll32`, `shutdown`, etc.) and CLI flags (`-`/`/`) while keeping multi-word Start Menu app launches (`Google Chrome`, `OBS Studio`, `Telegram Desktop`) working smoothly; excluded `open_app`, `close_app`, `window_action`, `mcp__*`, and memory-mutating tools from session auto-approval.
- **Attachments & Taint Guard:** wraps attached PDF/DOCX/XLSX/TXT/image content in `<attachment_content untrusted="true">` with full Taint Guard persistence across restarts/compacted sessions; rejects UNC paths, symlinks, and sensitive files (`.env`, SSH, browser stores) before reading.
- **Shell & Network Policy:** strict read-only allowlist for `git branch` (blocking `-f` and branch creation), blocked `winget --proxy/--header`, `sort.exe /O`, and diagnostic remote-host flags (`-ComputerName`, `/S`, `/SERVER`, aliases & Unicode dashes) across all policy modes; added `get_weather` to Taint Guard with `<web_page_content untrusted="true">` framing.
- **Secrets & Archive Defense:** blocks `\r`/`\n`/`\x00` newline injection in `.env`, scrubs `mcp.servers[*].env` literals from backups, enforces bounded streaming ZIP reads in `doc_reader.py`, and wraps non-dict MCP tool outputs in `<mcp_tool_output untrusted="true">`.

### 2. Agent, Voice & Storage Reliability
- **Groq `429` OTPM Auto-Retry:** automatically parses `Limit` and `Used` output-token budgets on Groq `429` responses and retries cleanly with a safe capped `max_tokens`.
- **Clean History Rollback:** truncates dangling `assistant(tool_calls)` / `role="tool"` entries on multi-iteration errors and mid-tool aborts without losing the user's turn; strips stale `tool_calls` on HTTP 400 fallback.
- **Memory, Reminders & Voice:** resilient `MemoryStore.load()` (safe against `"entries"` keys and malformed entries), reminder TTS wake-word echo suppression & avatar `idle` reset + clean task cancellation on shutdown, Fish TTS temp `.mp3` cleanup, and wake-word thread generation safety.

### 3. WPF, Rust Avatar & Installer Stability
- **Rust Avatar (`sprites.rs`):** clamped `slice_auto_sheet` to `1..=256` frames (preventing wide-PNG OOM) and added explicit bundled-sprite fallback when a custom skin PNG is corrupted.
- **Micro-HUD & Cyberdeck:** fixed `AnchorTo()` overwriting Micro-HUD's `500px` expand (`↕`) and `320px` passive height ceilings, guarded `OnHudAttachFileClick` with `_modalDialogOpen`, and added `try/catch` protection to `Restart Avatar` and `ApiKeysWindow.DragMove()`.
- **Updater & Dark Inno Setup 6:** strips UTF-8 BOM in `CapriUpdater.ParseSha256Sums`, writes BOM-free `SHA256SUMS`, adds `[InstallDelete]` for clean `sc ↔ fd` upgrades, and enforces `publish_mode='both'` for GitHub Release uploads.

---

## Verification

- **Automated Test Suite:** `239` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **317/317 passed** (`cargo clippy -- -D warnings` & `dotnet build -c Release` with 0 warnings).

---

## Кратко по-русски

**`v1.0.0` (1 января 2027)** — первый стабильный релиз **Capri для Windows 11** после двух раундов независимого аудита по всем трём стекам:

- **Безопасность:** закрыты обходы `open_app` (интерпретаторы/CLI-флаги), `git branch -f`, `winget`/`sort.exe`/remote-флаги (NTLMv2), вложения обёрнуты в `<attachment_content untrusted="true">` с Taint Guard, защищены `.env` (от newline-инъекций), `doc_reader` (от ZIP-бомб) и бэкапы (очистка `mcp.servers[*].env`).
- **Надёжность ядра и голоса:** авто-ретрай Groq `429` OTPM по `max_tokens`, чистый откат истории при сбое/отмене tool-вызовов, устойчивый `MemoryStore.load()`, сброс аватара в `idle` и подавление эха после напоминаний, чистка temp-файлов Fish TTS.
- **WPF, Rust и установщик:** починен `500px` expand в Micro-HUD, фоллбэк и защита от OOM в `sprites.rs`, `SHA256SUMS` без BOM и чистые апгрейды `[InstallDelete]` в тёмном Inno Setup 6 (**317/317 тестов**).
