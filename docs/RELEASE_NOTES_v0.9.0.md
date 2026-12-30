# ⚡ Capri for Windows 11 — v0.9.0

**Offline Piper TTS · Avatar Skins Manager · Visual MCP Manager · API Keys Manager · Prompt-Injection Taint Guard**

`v0.9.0` brings 100% offline neural voice synthesis, customizable 2D avatar skins, visual MCP & API key management right inside Cyberdeck, branded Stitch Terminal installer visuals, and deeper cross-tool prompt-injection hardening.

---

## ✨ What's New

### 🎙️ Offline Piper TTS (RU & EN — Zero Cloud Keys)
- Added local CPU neural **Piper TTS** (`capri/voice/piper_tts.py` + `tts.py`), selectable directly under **Settings → Voice & Audio**.
- 1-click on-demand downloader with HTTPS host allowlist, zip-bomb/symlink protection, atomic staging, per-language RU/EN readiness indicators, and zero silent cloud fallback.

### 🎨 Avatar Skins / Sprite-Pack Manager
- Switch avatar skins live in Rust (`%APPDATA%\Capri\skins\<id>\`) via **Settings → Interface & Host**.
- Safe `.zip` importer (`AvatarSkinManager.cs`) supporting Windows nested-folder ZIPs, 1-frame static `240×384` PNGs, graceful fallback for partial `manifest.json` packs, PNG magic validation, stale-sprite cleanup, and 1-click template `.zip` export.

### 🔌 Visual MCP Manager (`Hub → MCP`)
- Enable/disable MCP and add, toggle, or remove external MCP servers directly in Cyberdeck with quote-aware argument parsing, live status badges (`connected` / `error` / `idle`), IPC secret redaction, serialized hot-reload with timeout, and automatic UI rollback on error.

### 🔑 Dedicated API Keys Manager
- New **API Keys (N)** button in the Settings header opens a clean grouped **Saved Keys** / **Available Providers** manager showing safe masked tails (`••••xxxx`), 1-click per-key delete or inline replace without editing `.env`, accurate per-provider `● SET` badges, Gemini native `/v1beta/models` refresh fallback, and direct **Get key ↗** links to official provider consoles.

### 🛡️ Security Hardening & Stitch Installer
- **Prompt-Injection Taint Guard (`ToolPolicyEngine`):** once external untrusted content (web, MCP, screen) enters a session, cross-boundary local reads, outbound web calls, mutating/clipboard sinks, and quoted/piped shell enum commands escalate to `ask` (or `deny` in `safe`).
- **`read_clipboard` tightened:** always requires confirmation (`ask` even in `trusted`, `deny` in `safe`).
- **Hardened Drag & Drop & CI:** added `DriveType.Network` + fail-closed ancestor symlink checks, cached `LastKnownLatestVersion` update dot, `tag == GITHUB_SHA` verification in `release.yml`, and Stitch Terminal Inno Setup 6 branding.

---

## 📦 Downloads & Integrity

- **Recommended (All-in-One):** `Capri-Win-v0.9.0-sc-Setup.exe` (includes `.NET 10`, installs per-user, no admin rights required) · **[VirusTotal (0/64 clean)](https://www.virustotal.com/gui/file/8a3c0c5069265d6f1ae126eafc5a31ded4de881540078556c067af0b84ad108c)**
- **Lightweight Installer:** `Capri-Win-v0.9.0-fd-Setup.exe` (requires `.NET 10 Desktop Runtime`) · **[VirusTotal (1/48 — DeepInstinct ML heuristic false positive; 47/48 clean)](https://www.virustotal.com/gui/file/dbb05181d94279d27ef9ace4e2fec384c15e717dec48894c90b1002a3015fc80)**
- **Portable Archives:** `Capri-Win-v0.9.0-sc-Portable.zip` / `Capri-Win-v0.9.0-fd-Portable.zip`
- **Checksums & Provenance:** `SHA256SUMS-v0.9.0.txt` + GitHub **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v0.9.0-sc-Setup.exe -R clearbranch0123/capri-win`)

> **Verification:** `235` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **313/313 tests passing** (0 clippy/build warnings).

---

## 🇷🇺 Кратко по-русски

- **Офлайн Piper TTS (RU и EN):** локальная нейросетевая озвучка на CPU с загрузкой в 1 клик в **Опции → Голос и Аудио** — голос работает полностью без облачных ключей.
- **Менеджер скинов аватара:** импорт `.zip`-скинов и живое переключение в Rust (поддержка вложенных папок, статичных PNG `240×384`, мягкий фоллбэк на дефолтную Капри) + экспорт шаблона.
- **Визуальный MCP-менеджер (`Пульт → MCP`):** управление внешними MCP-серверами с живыми статусами и hot-reload без правки `config.yaml`.
- **Менеджер API-ключей:** отдельное окно в шапке Настроек со списком всех ключей, безопасным хвостом `••••xxxx`, удалением/заменой в 1 клик и ссылками **«Получить ключ ↗»**.
- **Безопасность и установщик:** taint-guard от indirect prompt-injection, `read_clipboard` всегда с подтверждением, защита Drag & Drop от сетевых путей/симлинков и брендированный установщик Stitch Terminal.
