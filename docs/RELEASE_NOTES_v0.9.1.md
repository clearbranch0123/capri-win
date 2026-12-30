# CAPRI-WIN v0.9.1 — Dark Inno Setup 6, Decluttered Settings, Vision Picker, Token Optimization & Security Polish

> **Download the recommended all-in-one installer:** `Capri-Win-v0.9.1-sc-Setup.exe` (includes `.NET 10`, installs per-user without admin rights).
> **Lightweight option** (if `.NET 10 Desktop Runtime` is already installed): `Capri-Win-v0.9.1-fd-Setup.exe`. Portable `.zip` builds and `SHA256SUMS-v0.9.1.txt` are attached below.
> **Upgrading from `v0.9.0` / `v0.8.x`?** Update directly inside Capri via **Hub → Controls → Check** — or run the installer directly; all chats, memory, tasks, and API keys are preserved.

> **Trust & Verification:**
> - **Open Source (MIT)** — built automatically on GitHub Actions with **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v0.9.1-sc-Setup.exe -R clearbranch0123/capri-win`) and `SHA256SUMS-v0.9.1.txt`.
> - **VirusTotal Scans:** [`Capri-Win-v0.9.1-sc-Setup.exe` (`1/59`, DeepInstinct ML heuristic; 58/59 clean incl. Microsoft/BitDefender/ESET/CrowdStrike)](https://www.virustotal.com/gui/file/62f1917eb4b2cc81266a334e5244f7f8b056efc897e724daf06652c673fdb34b) · [`Capri-Win-v0.9.1-fd-Setup.exe` (`2/60`, unsigned ML heuristics `Wacatac.B!ml` / DeepInstinct; 58/60 clean)](https://www.virustotal.com/gui/file/01cb04e381f362f5173788d033e1e6dd34e569fbc05604af26068dcdfcacaa9a)
> - **Zero telemetry** — chats, memory, tasks, skins, and API keys stay strictly local in `%APPDATA%\Capri`.

---

## What's New in `v0.9.1`

### 1. Native Dark-Mode Inno Setup 6 Installer
- Upgraded the Windows installer to **Inno Setup 6.6+** (`WizardStyle=modern dynamic`), automatically matching Windows 11 Dark Mode with zero third-party skin DLLs.
- Enabled the **Welcome** page with Capri's Stitch Terminal banner, removed the raw `ASSETS_NOTICE.md` step and Start Menu folder page, and replaced the corner badge with a clean minimal `C` emblem (`wizard_small.bmp`).

### 2. Decluttered Settings & Filtered Vision Model Picker
- Removed redundant API key boxes from **Voice & Audio** and **Vision & Companion**, linking cleanly to the dedicated **API Keys Manager**.
- Reorganized **Interface & Host** with a collapsible **Advanced (Host & System)** section so everyday controls fit cleanly without visual noise.
- Upgraded **Vision model** to an editable dropdown (`gemini-3.5-flash-lite`, `gemini-3-flash`, `gemini-2.5-flash-lite`, `gemini-2.5-flash`) with a filtered `↻` refresh button (`?pageSize=1000`, stripping non-vision noise models).

### 3. Token & Runtime Optimization
- Multi-turn **stale tool-output compaction** in `CapriAgent._prepare_messages_for_llm` trims completed-turn tool outputs (>600 chars) while keeping the active turn intact and preserving balanced `<web_page_content>` / `<mcp_tool_output>` untrusted tags.
- Skips SQLite FTS5 cross-session recall on trivial short greetings (<10 chars) to reduce per-turn latency.

### 4. Security & Reliability Hardening
- **Persisted Taint Guard:** restores `_session_tainted` and `_local_data_read` from full SQLite session history (`skip_compacted=False`) across startup auto-resume, session switches, and turn rollbacks.
- **PNG Pixel-Bomb Defense:** enforces `IHDR` dimension & pixel bounds in both C# (`AvatarSkinManager.cs`) and Rust (`sprites.rs`), falling back cleanly to bundled sprites if a user PNG is corrupted.
- **Piper TTS SHA-256 Pinning:** added verified SHA-256 digests for `piper_windows_amd64.zip` and both RU/EN ONNX models & configs in `capri/voice/piper_tts.py`.
- **CI Release Automation:** `.github/workflows/release.yml` now auto-creates GitHub Releases (respecting `--prerelease` vs `--latest`) before uploading assets.

---

## Verification

- **Automated Test Suite:** `238` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **316/316 passed** (`cargo clippy -- -D warnings` & `dotnet build -c Release` with 0 warnings).

---

## Кратко по-русски

- **Тёмный современный инсталлятор Inno Setup 6:** нативная тёмная тема Windows 11, стартовый Welcome-экран с баннером Капри, чистая эмблема `C` и минус лишние шаги.
- **Разгруженные Настройки и выбор Vision-моделей:** убраны дубли полей ключей в Голосе и Зрении, редкие опции Хоста скрыты под спойлер **Расширенные**, а в Зрении появился удобный список моделей (`gemini-3.5-flash-lite` и др.) с фильтруемой кнопкой `↻` без мусора.
- **Оптимизация токенов:** автоматическое сжатие старых длинных tool-выводов прошлых ходов и ускорение коротких реплик.
- **Безопасность и стабильность:** сохранение Taint Guard после перезапуска и компакции, защита скинов от PNG pixel-bomb (C# + Rust), проверка SHA-256 для Piper TTS и авто-создание релиза в CI.
