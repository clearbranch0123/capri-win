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

### 1. Security & Tool Policy
- **`open_app`:** blocked script interpreters (`powershell`, `cmd`, `python`, `mshta`, `rundll32`, `shutdown`, etc.) and CLI flags (`-`/`/`); multi-word Start Menu apps (`Google Chrome`, `OBS Studio`, `Telegram Desktop`) launch normally. Excluded `open_app`, `close_app`, `window_action`, `mcp__*`, and memory-mutating tools from session auto-approval.
- **Chat attachments & Taint Guard:** wrapped attached PDF/DOCX/XLSX/TXT/image content in `<attachment_content untrusted="true">` with Taint Guard persistence across restarts; blocked UNC paths, symlinks, and sensitive files (`.env`, SSH, browser stores) before reading.
- **Shell & network allowlists:** switched `git branch` to a strict read-only flag allowlist (blocking `-f` and branch creation), blocked `winget --proxy/--header`, `sort.exe /O`, and diagnostic remote-host flags (`-ComputerName`, `/S`, `/SERVER`), and added `get_weather` to Taint Guard with `<web_page_content untrusted="true">`.
- **Secrets & archives:** blocked `\r`/`\n`/`\x00` in `.env`, scrubbed `mcp.servers[*].env` literals from backups, switched `doc_reader.py` to bounded streaming ZIP reads, and wrapped non-dict MCP outputs in `<mcp_tool_output untrusted="true">`.

### 2. Core, Voice & Storage Fixes
- **Groq `429` OTPM retry:** automatically caps `max_tokens` from Groq's `Limit`/`Used` budget and retries cleanly.
- **History & abort safety:** rolls back incomplete tool-call turns cleanly on errors and mid-tool aborts without leaving dangling `tool_calls` in SQLite; strips stale `tool_calls` on HTTP 400 fallback.
- **Memory, reminders & voice:** fixed `MemoryStore.load()` handling of `"entries"` keys and malformed records, added reminder TTS wake-word echo suppression + avatar `idle` reset + task cancellation on exit, cleaned up Fish TTS temp `.mp3` files on cancel, and fixed wake-word thread generation checks.

### 3. WPF UI, Rust Avatar & Installer Fixes
- **Rust Avatar (`sprites.rs`):** clamped `slice_auto_sheet` to `1..=256` frames and added bundled-sprite fallback when a custom skin PNG is corrupted.
- **Micro-HUD & Cyberdeck:** fixed `AnchorTo()` overwriting Micro-HUD's `500px` expand (`↕`) and `320px` passive heights, guarded file-attach dialog with `_modalDialogOpen`, and added error handling to `Restart Avatar` and `ApiKeysWindow.DragMove()`.
- **Updater & Installer:** stripped UTF-8 BOM in `CapriUpdater.ParseSha256Sums`, switched `SHA256SUMS` output to BOM-free UTF-8, added Inno Setup `[InstallDelete]` for clean `sc ↔ fd` upgrades, and required `publish_mode='both'` for release uploads.

---

## Verification

- **Automated Test Suite:** `239` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **317/317 passed** (`cargo clippy -- -D warnings` & `dotnet build -c Release` with 0 warnings).

---

## Кратко по-русски

- **Безопасность:** в `open_app` заблокированы интерпретаторы и CLI-флаги (обычные многословные приложения вроде Google Chrome / OBS Studio запускаются штатно), закрыты `git branch -f`, `winget --proxy/--header`, `sort.exe /O` и remote-флаги (NTLMv2); вложения обёрнуты в `<attachment_content untrusted="true">` с Taint Guard и защитой от UNC/симлинков/`.env`; закрыты newline-инъекции в `.env`, ZIP-бомбы в `doc_reader` и утечка `mcp.servers[*].env` в бэкапах.
- **Ядро, память и голос:** добавлен авто-ретрай Groq `429` OTPM по `max_tokens`, починен откат истории при ошибке/отмене во время tool-вызовов, исправлен `MemoryStore.load()`, добавлены подавление эха и сброс аватара в `idle` после напоминаний, чистка temp-файлов Fish TTS.
- **UI, Rust и установщик:** починен `500px` expand (`↕`) и пассивный лимит `320px` в Micro-HUD, добавлены фоллбэк и лимит `1..=256` кадров в `sprites.rs`, `SHA256SUMS` без BOM и `[InstallDelete]` для чистых апгрейдов в Inno Setup (**317/317 тестов**).
