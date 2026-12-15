# ⚡ CAPRI-WIN // Cyberpunk AI Companion for Windows 11 (v0.2.0-beta)

🇬🇧 **English** · 🇷🇺 **[Русский](README.ru.md)** · 🐧 **[Linux Edition](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.2.0--beta-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.2.0-beta)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-134%20Py%20%7C%209%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-Rust%20Win32%20%7C%20PySide6-e45c84.svg?style=for-the-badge)](rust/capri-avatar-win/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Unofficial fan project & license notice:** Capri for Windows 11 (`capri-win`) is an independent, non-commercial fan project and is **not affiliated with, endorsed by, or associated with CD PROJEKT RED, Studio TRIGGER, or Netflix**. The **MIT License** ([`LICENSE`](LICENSE)) applies **to source code only**; bundled visual and audio assets under `capri/assets/` carry separate **PolyForm Noncommercial 1.0.0** terms — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

A native **Windows 11** desktop AI companion built with **PySide6** and **Win32 APIs** (DWM, SMTC, Core Audio, Named Pipes), bringing the **Crimson Graphite** UI (**Cyberdeck**, **Quick Ask Bar**, **Relic Construct HUD**), a physics-driven 2D desktop hologram avatar that sits on real open windows, streaming voice synthesis, screen vision, persistent SQLite memory, and fail-closed security controls.

Chat history (`sessions.db`), long-term memory (`memory.json`, `pending_memory.json`), emotional state (`emotion.json`), and API keys (`.env`) stay local on your machine under `%APPDATA%\Capri`. When cloud APIs are enabled, only the active payload needed for that feature is sent to your chosen provider. Local OpenAI-compatible servers (**Ollama** / **LM Studio**) and local STT (**Whisper** / **Vosk**) are supported out of the box.

---

## ✨ Highlights

- **🎨 Crimson Graphite UI (Native Windows 11):** Frameless **Cyberdeck** with 8-way interactive resize, native Windows 11 typography (`Segoe UI Variable`, `Cascadia Mono`), crisp vector SVG icons, and 1-click **EN / RU** language switching.
- **🦀 Native Rust Win32 2D Avatar (Default in v0.2.0):** Standalone `~1.05 MB` Rust layered Win32 overlay (`capri-avatar-win.exe` — `tiny-skia` + `fontdue` + `UpdateLayeredWindow`) with locked **60 FPS** high-resolution waitable timer, off-thread multi-monitor window shelf probing (`DwmGetWindowAttribute` + `EnumDisplayMonitors`), 1000 Hz mouse drag/throw ballistics, mood-driven holographic aura, RGB glitch bands, motion-trail afterimages, fail-closed owner-only Named Pipe ACL (`PIPE_REJECT_REMOTE_CLIENTS`), **3 window layer modes**, and automatic fallback to the Python Qt6 overlay in Settings.
- **💎 Relic Construct HUD:** Live Windows 11 telemetry (**CPU / RAM / SMTC now-playing track**), engram sync bar, companion modes (`Normal` / `Focus` / `Playful` / `Quiet`), Game Mode toggle, and security policy switcher.
- **⚡ Quick Ask Bar & Screen Vision:** Compact resizable floating ask bar (`Ctrl+Alt+Space`), interactive screen region snip (`Ctrl+Alt+S`), and clipboard image paste (`Ctrl+V`).
- **🎵 Windows SMTC & Core Audio:** Real-time playback detection (Spotify, browsers, Yandex Music, VLC, etc.), `perch_music` vibe pose, media transport controls, and per-system volume control via `pycaw`.
- **🎮 Native Game Mode / Power Saver:** Detects fullscreen D3D games (`SHQueryUserNotificationState`) and game library executables (Steam, Epic, Riot, Battle.net, Xbox, etc.), hiding the avatar and pausing background activity automatically — plus a manual toggle in Cyberdeck, Relic, and the system tray.
- **🎙️ Streaming Voice & Barge-In:** Non-blocking token streaming with sentence-level TTS (**Fish Audio** / **ElevenLabs** / **Edge TTS** via `sounddevice` + `miniaudio`), instant speech interruption, Push-to-Talk, and voice input (**Groq** / local **Whisper** / **Vosk**).
- **🛡️ Hardened Windows Security (`ToolPolicyEngine`):** Fail-closed `SAFE` / `ASK` / `TRUSTED` policy with strict PowerShell allowlists (blocking flag abbreviations, wildcards, UNC/SMB paths, DOS devices, and NTFS ADS), chat-scoped approvals, SSRF-guarded browser/web tools, and isolated MCP servers.

---

## 📦 Installation & First Run (Windows 11)

Download the latest release from **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Option A — Windows 11 Installer (Recommended)
1. Download **`Capri-Win-v0.2.0-Setup.exe`**.
2. Run the installer (installs per-user to `%LOCALAPPDATA%\Programs\Capri`, **no administrator privileges required**).
3. Optionally check **Start Capri with Windows** during installation, then launch **Capri** from the Start Menu or Desktop shortcut.
4. Uninstalling Capri cleanly removes the app and startup entry while **preserving your profile** in `%APPDATA%\Capri`.

### Option B — Portable Archive
1. Download and extract **`Capri-Win-v0.2.0-Portable.zip`** into any folder.
2. Launch **`Capri.exe`**.

### First-Time Setup (API Key or Local LLM)
1. Open **Settings** in the Cyberdeck (or follow the first-run setup prompt) and select your LLM provider:
   - **Cloud:** DeepSeek, Groq, Gemini, OpenRouter, OpenAI, or SambaNova (paste your API key).
   - **Local:** Ollama / LM Studio via OpenAI-compatible base URL.
2. API keys are saved locally in `%APPDATA%\Capri\.env` and are never persisted in `config.yaml`.
3. Optionally configure voice output (**Edge TTS** works without an API key; **Fish Audio** / **ElevenLabs** supported) and voice input.

### Verifying Downloads & Windows SmartScreen Notice
`v0.2.0-beta` binaries (`Capri.exe`, `capri-avatar-win.exe`, and `Capri-Win-v0.2.0-Setup.exe`) are signed with a **self-signed** SHA-256 certificate, so **Windows SmartScreen** may display an "Unknown publisher" warning until a trusted CA code-signing certificate is added. Always verify your download against `SHA256SUMS.txt` from the release page:

```powershell
Get-FileHash .\Capri-Win-v0.2.0-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Controls, Hotkeys & Commands

- **Global Hotkeys (`RegisterHotKey`):**
  - `Ctrl+Alt+Space` *(fallback `Ctrl+Shift+Space`)* — Quick Ask Bar
  - `Ctrl+Alt+C` — Toggle Cyberdeck
  - `Ctrl+Alt+S` — Interactive Screen Region Snip (Vision AI)
- **Desktop Avatar:**
  - **LMB drag & throw** — move, catch mid-air, or toss Capri onto open window titlebars
  - **Shift + LMB release** — pin Capri in place
  - **RMB** — quick menu (**Open Chat**, **Ask**, poses, physics, autonomous life, **Window Layer**, Focus timer, Game Mode, Voice, Region Snip, Relic HUD)
- **Slash Commands:** `/setup`, `/doctor`, `/bugreport`, `/policy`, `/lang [ru|en]`, `/new`, `/sessions`, `/recall <query>`, `/memory`, `/context`, `/mood`, `/mode [normal|focus|playful|quiet]`, `/pomodoro [25|50|15|off]`, `/gamemode [auto|on|off]`, `/mcp`, `/browser`, `/look`, `/profile export`.

---

## 💻 Quick Start (Source / Developers)

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv pip install --python .venv\Scripts\python.exe -e ".[all,test]"
.\run.ps1 deck
```

Run the test suite & standalone release build:

```powershell
$env:QT_QPA_PLATFORM = "offscreen"
.\.venv\Scripts\python.exe -m pytest tests -q

# Build Capri.exe + Portable ZIP + Inno Setup Installer + SHA256SUMS.txt
.\packaging\windows\build_release.ps1 -Sign -SelfSigned
```

---

## 🩺 Troubleshooting

| Symptom | Cause & Fix |
|---|---|
| `API key not configured` | Open **Settings** (or run `/setup` in Cyberdeck), save your provider key to `%APPDATA%\Capri\.env`, and verify via `Capri.exe --doctor`. |
| Windows SmartScreen warning on `Setup.exe` | Expected for the self-signed `v0.2.0-beta` build. Verify SHA-256 against `SHA256SUMS.txt`, then click *More info → Run anyway*. |
| No TTS voice playback | Switch TTS to **Edge TTS** in Settings (no key needed) or check output device & volume in Windows Sound Settings. |
| Avatar covers a game or fullscreen video | Keep **Game Mode** on `AUTO` (default) or toggle **Game Mode** / **Window Layer → Normal** in the avatar RMB menu or system tray. |
| `Ctrl+Alt+Space` conflicts with another app | Capri automatically falls back to `Ctrl+Shift+Space`, or use the **Ask** button in the avatar RMB menu. |

---

## ⚠️ Known Beta Limitations

- **Code Signing:** `v0.2.0-beta` is signed with a self-signed certificate; Windows SmartScreen warnings will remain until a trusted CA certificate is configured.
- **Platform:** Built and tested specifically for **Windows 11 x64**. For Linux (Wayland / Niri / Hyprland), see [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).
- **Local Wake-Word (Vosk):** The offline Vosk model (~44 MB archive, ~300 MB RAM while active) is downloaded on demand with SHA-256 verification via **Settings → Voice → Download model** (`%APPDATA%\Capri\models\`).

---

## 🐛 Beta Feedback & Security

- Report bugs or feature requests via **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)**.
- Attach redacted diagnostics from `Capri.exe --bugreport` (or `/bugreport` in Cyberdeck) — always review before posting.
- Report security vulnerabilities **privately** via **GitHub Security Advisories** (**Security → Advisories → Report a vulnerability**) — see [`SECURITY.md`](SECURITY.md).

---

## 📄 License, Code Signing Policy & Attribution

### Code Signing Policy
- **Signing status:** Current `v0.2.0-beta` executables (`Capri.exe`, `capri-avatar-win.exe`, `Capri-Win-*-Setup.exe`) are signed with a local self-signed SHA-256 certificate and published with `SHA256SUMS.txt`. Trusted CA code signing (via GitHub Actions / SignPath or an equivalent CA certificate) is planned as the project grows.
- **Build & roles:** Official release artifacts (`Capri.exe`, `Capri-Win-*-Setup.exe`) are built reproducibly via GitHub Actions ([`.github/workflows/release.yml`](.github/workflows/release.yml)) from tested commits on `main`. Only repository maintainers / committers (`clearbranch0123`) are authorized to trigger release builds and approve signing requests.
- **Privacy policy:** Capri for Windows 11 collects **zero telemetry and zero analytics**. Chat history, memory, and API keys stay locally in `%APPDATA%\Capri` and are never transmitted to any external server unless the user explicitly configures an opt-in cloud provider or web/MCP tool (see full policy in [`SECURITY.md`](SECURITY.md#code-signing-policy)).

### License & Attribution
- **Source code:** licensed under the **MIT License** — see [`LICENSE`](LICENSE).
- **Visual assets, sprites, 3D model & audio (`capri/assets/`):** NOT covered by MIT; strictly for **non-commercial personal use** with attribution — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
- **Unofficial fan project:** Not affiliated with or endorsed by **CD PROJEKT RED**, **Studio TRIGGER**, or **Netflix**.
- Upstream companion attribution: [`lachydotmcg/capri-desktop`](https://github.com/lachydotmcg/capri-desktop) (**PolyForm Noncommercial License 1.0.0**).
- Full release notes: [`CHANGELOG.md`](CHANGELOG.md).
