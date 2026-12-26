# ⚡ CAPRI-WIN // AI Companion for Windows 11 (v0.7.0)

🇬🇧 **English** · 🇷🇺 **[Русский](README.ru.md)** · 🐧 **[Linux Edition](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.7.0-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.7.0)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-160%20Py%20%7C%2050%20C%23%20%7C%2018%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

**Capri** is a free, lightweight **Windows 11 desktop AI companion** with a live 60 FPS 2D hologram avatar, voice & screen vision, everyday desktop tools, and a sleek dark **Cyberdeck** console.

Everything stays **100% local** on your PC (`%APPDATA%\Capri`): your chats, long-term memory, mood state, and API keys never go through any third-party Capri servers. Works with **local Ollama / LM Studio** (no API key needed) or your own cloud key (**DeepSeek, Groq, Gemini, OpenRouter, OpenAI, SambaNova**).

| 4-Tab Micro-HUD (`v0.7.0`) | Tethered Cyberdeck (`Micro ↔ Full`) |
| :---: | :---: |
| ![Capri 4-Tab Micro-HUD Demo](docs/screenshots/capri-microhud-demo.webp) | ![Capri Tethered Cyberdeck Demo](docs/screenshots/capri-demo.webp) |

---

## ✨ What Capri Can Do

- **🎨 Avatar-First Micro-HUD & Tethered Cyberdeck (`v0.7.0`):** Capri is the centerpiece of your desktop — click her to open a sleek 4-tab **Micro-HUD** (**Chat · Tasks · Actions · Controls**) with a directional projection tail, or expand seamlessly (`Micro ↔ Full`) into a tethered **Cyberdeck** that follows her across windows and monitors.
- **🚀 30-Second Setup (Local or Cloud):** Auto-detects **Ollama** and **LM Studio** in one click, or connects your own API key with a live connection check. Full **English & Russian** UI.
- **✅ Everyday Tasks, Reminders & Quick Actions:** Persistent To-Do list and one-shot/recurring reminders (with a custom holographic chime & voice readout), plus a 1-click **Quick Actions** palette that adapts to your active window (Code, Browser, Documents, Media).
- **🛠️ Helpful Windows 11 Tools:** Organize files, create ZIP archives, safely move items to the Recycle Bin, read `.pdf` / `.docx` / `.xlsx` files, switch audio outputs, adjust brightness, set sleep timers, and search the web — all with clear permission controls (`SAFE` / `ASK` / `TRUSTED`).
- **🎙️ Voice, Wake-Word & Screen Vision:** Talk via Push-to-Talk or offline hands-free Wake-Word (Vosk), let Capri speak back with natural lip-sync, or snip any screen region for instant explanations.
- **🧠 Living Memory & Sharp Personality:** Remembers facts you approve, tracks mood and trust over time, and talks like a real sharp-tongued companion — not a generic corporate chatbot.

---

## 📦 Install & Start in 30 Seconds

Download the latest release from **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

1. **Recommended (All-in-One):** Download **`Capri-Win-v0.7.0-sc-Setup.exe`** (includes `.NET 10`, installs per-user, **no admin rights required**).
   - *Lightweight option:* **`Capri-Win-v0.7.0-fd-Setup.exe`** (smaller, if you already have `.NET 10 Desktop Runtime`). Portable `.zip` builds are also available.
2. **Run Capri** — on first launch, the **Quick Setup Wizard** finds local **Ollama / LM Studio** models automatically or lets you paste a cloud API key.
3. **Click Capri on your desktop** to open her 4-tab **Micro-HUD**, or click **Deck** (or the tray icon) to expand her tethered **Cyberdeck**.

> **SmartScreen note:** `v0.7.0` is currently unsigned, so Windows SmartScreen may show *"Unknown publisher"* (*More info → Run anyway*). You can verify the file against `SHA256SUMS-v0.7.0.txt` using `Get-FileHash .\Capri-Win-v0.7.0-sc-Setup.exe -Algorithm SHA256`. Upgrading from `v0.6.x` / `v0.5.x` keeps all your chats, memory, and keys intact.

---

## ⌨️ Everyday Controls

- **Left-click Capri** — open/close her 4-tab **Micro-HUD** (`Ctrl+1..4`: **Chat · Tasks · Actions · Controls**, plus `Snip`, `Mic`, `Deck`).
- **Drag & drop Capri** — move her anywhere or perch her on any open window (`Shift + click` to pin); open Micro-HUD or tethered Cyberdeck moves cleanly with her.
- **Right-click Capri** — compact quick menu (**Cyberdeck**, **Quick Actions**, **To Window / Home**, **Pin**, **Game Mode**, **Quit**).
- **Tray icon** — left-click opens **Cyberdeck**; right-click opens full controls.
- **Shortcuts** — `Esc` hides Micro-HUD / Cyberdeck cleanly; `Ctrl+N` new chat; `Ctrl+K` search chats; `Ctrl+V` paste screenshot. Optional global hotkeys (`Ctrl+Alt+Space / C / S`) can be enabled in **Settings → Interface & Host**.

---

<details>
<summary>📸 <strong>All Screenshots (4 Micro-HUD + 6 Cyberdeck views)</strong></summary>

<br>

| Micro-HUD — Chat | Micro-HUD — Tasks |
| :---: | :---: |
| ![Micro-HUD Chat](docs/screenshots/microhud-chat.webp) | ![Micro-HUD Tasks](docs/screenshots/microhud-tasks.webp) |

| Micro-HUD — Actions | Micro-HUD — Controls |
| :---: | :---: |
| ![Micro-HUD Actions](docs/screenshots/microhud-actions.webp) | ![Micro-HUD Controls](docs/screenshots/microhud-controls.webp) |

| Chat | Tasks & Reminders |
| :---: | :---: |
| ![Cyberdeck Chat](docs/screenshots/cyberdeck-chat.webp) | ![Cyberdeck Tasks & Reminders](docs/screenshots/cyberdeck-tasks.webp) |

| Control Hub | Capabilities Overview |
| :---: | :---: |
| ![Cyberdeck Hub](docs/screenshots/cyberdeck-hub.webp) | ![Cyberdeck Capabilities](docs/screenshots/cyberdeck-capabilities.webp) |

| Memory & Personality | Settings |
| :---: | :---: |
| ![Cyberdeck Memory](docs/screenshots/cyberdeck-memory.webp) | ![Cyberdeck Settings](docs/screenshots/cyberdeck-settings.webp) |

</details>

<details>
<summary>💻 <strong>Architecture & Build from Source (Developers)</strong></summary>

<br>

Capri runs as 3 isolated native processes communicating over owner-only Windows Named Pipes (`v1`):
- **`.NET 10 WPF` Host (`Capri.Desktop.exe`)** — 4-tab Micro-HUD, tethered Cyberdeck UI, tray & process supervision (`Win32JobObject`).
- **Zero-Qt Python Brain (`capri-brain.exe`)** — LLM routing, SQLite chats/organizer, memory, emotions, voice & tools.
- **Native Rust Win32 Avatar (`capri-avatar-win.exe`)** — 60 FPS layered 2D hologram, physics & window-shelf perching.

**Prerequisites:** Python 3.12, `.NET 10 SDK` ([`global.json`](global.json)), Rust (`cargo`), and `uv`.

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv sync --locked --extra all --extra test --group build
cargo build --locked --release --manifest-path rust\capri-avatar-win\Cargo.toml
.\run.ps1 desktop
```

**Tests & Release Build:**
```powershell
dotnet test desktop\Capri.Desktop.sln -c Release
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Build Setup.exe + Portable.zip + SHA256SUMS-v0.7.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

</details>

---

## 📄 Links, Security & License

- **What's New & Plans:** [`CHANGELOG.md`](CHANGELOG.md) · [`v0.7.0 Release Notes`](docs/RELEASE_NOTES_v0.7.0.md) · [`ROADMAP.md`](ROADMAP.md) *(next up: `v0.8.0` In-App Updater, Backup & Trust)*
- **Feedback & Security:** Report bugs in **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (use **Copy Bug Report** in Hub) · Report vulnerabilities privately via [`SECURITY.md`](SECURITY.md).
- **License & Fan-Project Notice:** Capri for Windows 11 is an independent, non-commercial fan project and is **not affiliated with CD PROJEKT RED, Studio TRIGGER, or Netflix**. Source code is licensed under **MIT** ([`LICENSE`](LICENSE)); bundled character art and audio under `capri/assets/` carry separate non-commercial terms — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
