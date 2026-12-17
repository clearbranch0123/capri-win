# ⚡ CAPRI-WIN // Cyberpunk AI Companion for Windows 11 (v0.3.0-beta)

🇬🇧 **English** · 🇷🇺 **[Русский](README.ru.md)** · 🐧 **[Linux Edition](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.3.0--beta-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.3.0-beta)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-154%20Py%20%7C%2017%20C%23%20%7C%209%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-.NET%2010%20WPF%20%7C%20Rust%20Win32-e45c84.svg?style=for-the-badge)](desktop/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Unofficial fan project & license notice:** Capri for Windows 11 (`capri-win`) is an independent, non-commercial fan project and is **not affiliated with, endorsed by, or associated with CD PROJEKT RED, Studio TRIGGER, or Netflix**. The **MIT License** ([`LICENSE`](LICENSE)) applies **to source code only**; bundled visual and audio assets under `capri/assets/` carry separate **PolyForm Noncommercial 1.0.0** terms — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

A native **Windows 11** desktop AI companion built on a clean 3-process architecture: a **.NET 10 WPF Desktop Host** with native Windows 11 Mica UI (`Capri.Desktop.exe`), a **Zero-Qt Headless Python Brain** (`capri-brain.exe`), and a **Rust Win32 2D Hologram Avatar** (`capri-avatar-win.exe`) communicating over owner-only Windows Named Pipes (`v1`).

Chat history (`sessions.db`), long-term memory (`memory.json`, `pending_memory.json`), emotional state (`emotion.json`), and API keys (`.env`) stay local on your machine under `%APPDATA%\Capri`. New `v0.3` host preferences are isolated in `%APPDATA%\Capri\desktop_v03.json` so your profile remains **100% upgrade- and rollback-compatible** with `v0.2.0-beta`.

---

## ✨ Highlights

- **🖥️ Native .NET 10 WPF Cyberdeck (New in v0.3):** Dark Windows 11 Mica interface with ~140 ms host launch, system tray & global Win32 hotkeys (`Ctrl+Alt+C`, `Ctrl+Alt+Space`, `Ctrl+Alt+S`), session search & management, copyable Markdown code cards, multi-monitor screen region snipping, drag-and-drop & `Ctrl+V` image paste (with automatic temporary screenshot cleanup), 4-tab Settings, Control Dashboard, Quick Ask pill, and fail-closed `ASK` tool approval modal.
- **🧠 Zero-Qt Headless Python Brain (`capri-brain.exe`):** Dedicated Python backend stripped of `PySide6`/`shiboken6`, providing streaming LLM responses, attachments, Push-to-Talk speech input, SQLite sessions, persistent memory, slash commands, diagnostics (`--doctor` / `--bugreport`), MCP tools, and `ToolPolicyEngine` (`SAFE` / `ASK` / `TRUSTED`).
- **🦀 Native Rust Win32 2D Avatar (`capri-avatar-win.exe`):** Hardware-composited `UpdateLayeredWindow` hologram locked at **60 FPS** with multi-monitor window-shelf tracking, 1000 Hz mouse drag & throw physics, mood-driven aura, **3 window layers** (`topmost` / `normal` / `desktop`), Focus Timer, and fullscreen Game Mode power saver.
- **🔒 Single Process Owner & Fail-Closed Security:** `Capri.Desktop.exe` supervises both child processes inside a Win32 Job Object (`KILL_ON_JOB_CLOSE`) — zero orphan background processes on exit or crash — over owner-only SDDL Named Pipes (`D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)`, `PIPE_REJECT_REMOTE_CLIENTS`).

---

## 📦 Installation & First Run (Windows 11)

Download the latest release from **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Option A — All-in-One Installer (Recommended, zero prerequisites)
1. Download **`Capri-Win-v0.3.0-sc-Setup.exe`** (`~98.6 MiB`, includes `.NET 10 Desktop Runtime`).
2. Run the installer (installs per-user to `%LOCALAPPDATA%\Programs\Capri`, **no administrator privileges required**).
3. Launch **Capri** from the Start Menu or Desktop shortcut (or use **`Capri-Win-v0.3.0-sc-Portable.zip`** for portable extraction).

### Option B — Lightweight Installer (requires `.NET 10 Desktop Runtime x64`)
1. Download **`Capri-Win-v0.3.0-fd-Setup.exe`** (`~49.6 MiB`) or **`Capri-Win-v0.3.0-fd-Portable.zip`** (`~59.6 MiB`).
2. The lightweight installer checks for **Microsoft .NET 10 Desktop Runtime (`x64`)** automatically and offers guided `winget` installation if it is missing.

> **Upgrading from v0.2.0-beta:** Your existing `%APPDATA%\Capri` chats, memory, `config.yaml`, and `.env` API keys are preserved automatically. Host-specific v0.3 settings live in `desktop_v03.json`, so rolling back to `v0.2.0-beta` never loses settings.

### First-Time Setup (API Key or Local LLM)
1. Open **Settings** in the Cyberdeck top bar (or run `/setup`) and choose your LLM provider:
   - **Cloud:** DeepSeek, Groq, Gemini, OpenRouter, OpenAI, or SambaNova (paste your API key).
   - **Local:** Ollama / LM Studio via OpenAI-compatible base URL.
2. API keys are saved strictly in `%APPDATA%\Capri\.env` and are never written to `config.yaml`.

### Verifying Downloads & Windows SmartScreen Notice
`v0.3.0-beta` binaries are currently **unsigned** (pending a trusted CA code-signing certificate), so **Windows SmartScreen** may show an "Unknown publisher" prompt. Always verify your download against `SHA256SUMS-v0.3.0.txt`:

```powershell
Get-FileHash .\Capri-Win-v0.3.0-sc-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Controls, Hotkeys & Commands

- **Global Hotkeys (`RegisterHotKey`):**
  - `Ctrl+Alt+Space` — Quick Ask floating bar
  - `Ctrl+Alt+C` — Toggle Cyberdeck window
  - `Ctrl+Alt+S` — Interactive Screen Region Snip (`RegionCaptureWindow`)
- **In-App Shortcuts:** `Ctrl+N` (New Chat), `Ctrl+K` (Search Sessions), `Ctrl+V` (Paste clipboard screenshot).
- **Desktop Avatar:**
  - **LMB drag & throw** — move, catch mid-air, or toss Capri onto open window titlebars
  - **Shift + LMB release** — pin Capri in place
  - **RMB** — quick menu (**Open Chat**, **Ask**, poses, physics, autonomous life, **Window Layer**, Focus timer, Game Mode, Voice, Region Snip)
- **Slash Commands:** `/setup`, `/doctor`, `/bugreport`, `/policy`, `/lang [ru|en]`, `/new`, `/sessions`, `/recall <query>`, `/memory`, `/context`, `/mood`, `/mode [normal|focus|playful|quiet]`, `/pomodoro [25|50|15|off]`, `/gamemode [auto|on|off]`, `/mcp`, `/browser`, `/look`.

---

## 💻 Quick Start (Source / Developers)

Requires **Python 3.12**, **`.NET 10 SDK`** (pinned in [`global.json`](global.json)), **Rust toolchain** (`cargo`), and **`uv`**:

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv sync --locked --extra all --extra test --group build
cargo build --locked --release --manifest-path rust\capri-avatar-win\Cargo.toml
.\run.ps1 v03
```

Run tests & build both Windows 11 v0.3 installers (`fd` + `sc`):

```powershell
dotnet test desktop\Capri.Desktop.sln -c Release --verbosity normal
$env:QT_QPA_PLATFORM = "offscreen"
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Reproducible v0.3.0 Setup.exe + Portable.zip + SHA256SUMS-v0.3.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

---

## ⚠️ Known Beta Limitations

- **Code Signing:** `v0.3.0-beta` is not yet signed by a trusted public CA certificate; click *More info → Run anyway* in SmartScreen after verifying `SHA256SUMS-v0.3.0.txt`.
- **Voice Features:** Push-to-Talk (`Mic`) is supported in v0.3.0; continuous listening mode (`voice.start` with `mode="continuous"`) and the built-in offline Vosk model downloader return `not_implemented` and are scheduled for a follow-up update.
- **Lightweight `fd` Installer:** Enforces `.NET 10 Desktop Runtime` preflight, while clean-VM install testing without `.NET 10` is still pending — use the `sc` (`self-contained`) installer for guaranteed zero-prerequisite setup.
- **Platform:** Built for **Windows 11 x64**. For Linux (Wayland / Niri / Hyprland), see [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).

---

## 🐛 Feedback, Security & Licensing

- **Bug reports & features:** **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (use the **Copy Bug Report** button in Dashboard or `/bugreport` — review output before posting).
- **Security vulnerabilities:** report **privately** via **GitHub Security Advisories** — see [`SECURITY.md`](SECURITY.md).
- **Source code:** **MIT License** ([`LICENSE`](LICENSE)).
- **Visual/audio assets (`capri/assets/`):** strictly **non-commercial personal use** with attribution to [`lachydotmcg/capri-desktop`](https://github.com/lachydotmcg/capri-desktop) (**PolyForm Noncommercial 1.0.0**) — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
- **Release notes & benchmarks:** [`CHANGELOG.md`](CHANGELOG.md) · [`docs/V03_BENCHMARKS.md`](docs/V03_BENCHMARKS.md).
