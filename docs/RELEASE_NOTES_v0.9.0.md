# CAPRI-WIN v0.9.0 — Offline Piper TTS, Avatar Skins, Visual MCP, API Keys Manager & Security Hardening

> **Download the recommended all-in-one installer:** `Capri-Win-v0.9.0-sc-Setup.exe` (includes `.NET 10`, installs per-user without admin rights).
> **Lightweight option** (if `.NET 10 Desktop Runtime` is already installed): `Capri-Win-v0.9.0-fd-Setup.exe`. Portable `.zip` builds and `SHA256SUMS-v0.9.0.txt` are attached below.
> **Upgrading from `v0.8.x`?** Update directly inside Capri via **Hub → Controls → Check** — or run the installer directly; all chats, memory, tasks, and API keys are preserved.

> **Trust & Verification:**
> - **Open Source (MIT)** — built automatically on GitHub Actions with **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v0.9.0-sc-Setup.exe -R clearbranch0123/capri-win`) and `SHA256SUMS-v0.9.0.txt`.
> - **VirusTotal Scans:** [`Capri-Win-v0.9.0-sc-Setup.exe` (`0/64` clean)](https://www.virustotal.com/gui/file/8a3c0c5069265d6f1ae126eafc5a31ded4de881540078556c067af0b84ad108c) · [`Capri-Win-v0.9.0-fd-Setup.exe` (`1/48`, DeepInstinct ML heuristic)](https://www.virustotal.com/gui/file/dbb05181d94279d27ef9ace4e2fec384c15e717dec48894c90b1002a3015fc80)
> - **Zero telemetry** — chats, memory, tasks, skins, and API keys stay strictly local in `%APPDATA%\Capri`.

---

## What's New in `v0.9.0`

### 1. Offline Piper TTS (RU & EN — Zero Cloud Keys)
- Added local CPU neural **Piper TTS** (`capri/voice/piper_tts.py` + `tts.py`), selectable directly under **Settings → Voice & Audio**.
- 1-click on-demand downloader with HTTPS host allowlist, zip-bomb/symlink protection, atomic staging, per-language RU/EN readiness indicators, and zero silent cloud fallback.

### 2. Avatar Skins / Sprite-Pack Manager
- Switch avatar skins live in Rust (`%APPDATA%\Capri\skins\<id>\`) via **Settings → Interface & Host**.
- Safe `.zip` importer (`AvatarSkinManager.cs`) supporting Windows nested-folder ZIPs, 1-frame static `240×384` PNGs, graceful fallback for partial `manifest.json` packs, PNG magic validation, stale-sprite cleanup, and 1-click template `.zip` export.

### 3. Visual MCP Manager (`Hub → MCP`)
- Enable/disable MCP and add, toggle, or remove external MCP servers directly in Cyberdeck with quote-aware argument parsing, live status badges (`connected` / `error` / `idle`), IPC secret redaction, serialized hot-reload with timeout, and automatic UI rollback on error.

### 4. Dedicated API Keys Manager
- New **API Keys (N)** button in the Settings header opens a grouped **Saved Keys** / **Available Providers** manager showing safe masked tails (`••••xxxx`), 1-click per-key delete or inline replace without editing `.env`, accurate per-provider `● SET` badges, Gemini native `/v1beta/models` refresh fallback, and direct **Get key ↗** links to official provider consoles.

### 5. Security Hardening & Stitch Installer
- **Prompt-Injection Taint Guard (`ToolPolicyEngine`):** once external untrusted content (web, MCP, screen) enters a session, cross-boundary local reads, outbound web calls, mutating/clipboard sinks, and quoted/piped shell enum commands escalate to `ask` (or `deny` in `safe`).
- **`read_clipboard` tightened:** always requires confirmation (`ask` even in `trusted`, `deny` in `safe`).
- **Hardened Drag & Drop & CI:** added `DriveType.Network` + fail-closed ancestor symlink checks, cached `LastKnownLatestVersion` update dot, `tag == GITHUB_SHA` verification in `release.yml`, and Stitch Terminal Inno Setup 6 branding.

---

## Verification

- **Automated Test Suite:** `235` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **313/313 passed** (`cargo clippy -- -D warnings` & `dotnet build -c Release` with 0 warnings).

---

## Кратко по-русски

- **Офлайн Piper TTS (RU и EN):** локальная нейросетевая озвучка на CPU с загрузкой в 1 клик в **Опции → Голос и Аудио** — голос работает полностью без облачных ключей.
- **Менеджер скинов аватара:** импорт `.zip`-скинов и живое переключение в Rust (поддержка вложенных папок, статичных PNG `240×384`, мягкий фоллбэк на дефолтную Капри) + экспорт шаблона.
- **Визуальный MCP-менеджер (`Пульт → MCP`):** управление внешними MCP-серверами с живыми статусами и hot-reload без правки `config.yaml`.
- **Менеджер API-ключей:** отдельное окно в шапке Настроек со списком всех ключей, безопасным хвостом `••••xxxx`, удалением/заменой в 1 клик и ссылками **«Получить ключ ↗»**.
- **Безопасность и установщик:** taint-guard от indirect prompt-injection, `read_clipboard` всегда с подтверждением, защита Drag & Drop от сетевых путей/симлинков и брендированный установщик Stitch Terminal.
