# ⚡ CAPRI-WIN // AI Companion for Windows 11 (v0.9.1)

🇬🇧 **English** · 🇷🇺 **[Русский](README.ru.md)** · 🐧 **[Linux Edition](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.9.1-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.9.1)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-238%20Py%20%7C%2058%20C%23%20%7C%2018%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)
[![Telegram](https://img.shields.io/badge/Telegram-@capri__win-26A5E4.svg?style=for-the-badge&logo=telegram&logoColor=white)](https://t.me/capri_win)

**Capri** is a free, lightweight **Windows 11 desktop AI companion** with a live 60 FPS 2D hologram avatar, voice & screen vision, everyday desktop tools, and a sleek dark **Cyberdeck** console.

**Local-first storage & zero telemetry:** Your chats, memory, mood state, tasks, screenshot previews, skins, and API keys live only on your PC (`%APPDATA%\Capri`) — Capri has no servers, accounts, or analytics. With **local Ollama / LM Studio** and offline voice (**Piper TTS** + **Vosk**), inference stays 100% on-device; if you connect a cloud API key (**DeepSeek, Groq, Gemini, OpenRouter, OpenAI, SambaNova**, cloud TTS/STT) or use web search/reading, only the active request goes directly to the provider you chose (see [`SECURITY.md`](SECURITY.md#4-cloud-provider-data-boundary)).

![Capri for Windows 11 — Avatar-First Micro-HUD & Tethered Cyberdeck](docs/screenshots/capri-demo.webp)

---

## ✨ What Capri Can Do

- **🎨 Stitch Terminal UI, Skins & Avatar-First Micro-HUD (`v0.9.1`):** Capri is the centerpiece of your desktop — resize her live (`75% / 100% / 125%`) at native 1:1 sharpness, **import custom `.zip` avatar skins** (including 1-frame static PNGs), **drag & drop files straight onto her** to attach them, click her for a sleek 3-tab **Micro-HUD** (**Chat · Tasks · Controls**), or expand into the 4-tab **Cyberdeck Terminal** (**Tasks · Hub · Memory · Settings**) with **Visual MCP Manager**, **API Keys Manager**, **Offline Piper TTS**, **In-App Updates**, **Profile Backup & Restore**, **Editable Care Check-Ins**, and **Zero-LLM Fast Commands**.
- **🚀 30-Second Setup (Local or Cloud):** Auto-detects **Ollama** and **LM Studio** in one click, or connects your own API key with a live connection check. Full **English & Russian** UI.
- **✅ Everyday Tasks & Reminders:** Persistent To-Do list and one-shot/recurring reminders right inside Micro-HUD and Cyberdeck, complete with a custom holographic chime & voice readout.
- **🛠️ Helpful Windows 11 Tools & Document Reader:** Organize files, create ZIP archives, safely move items to the Recycle Bin, attach or read `.pdf` / `.docx` / `.xlsx` files directly in chat, switch audio outputs, adjust brightness, set sleep timers, and search the web — all with clear permission controls (`SAFE` / `ASK` / `TRUSTED`).
- **🎙️ Voice, Wake-Word & Screen Vision:** Talk via Push-to-Talk or offline hands-free Wake-Word (Vosk), let Capri speak back with natural lip-sync, or snip/paste any screen region as a real inline chat image for instant explanations.
- **🧠 Living Memory & Sharp Personality:** Remembers facts you approve, tracks mood and trust over time, and talks like a real sharp-tongued companion — not a generic corporate chatbot.

---

## 📦 Install & Start in 30 Seconds

Download the latest release from **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

1. **Recommended (All-in-One):** Download **`Capri-Win-v0.9.1-sc-Setup.exe`** (includes `.NET 10`, installs per-user, **no admin rights required**).
   - *Lightweight option:* **`Capri-Win-v0.9.1-fd-Setup.exe`** (smaller, if you already have `.NET 10 Desktop Runtime`). Portable `.zip` builds are also available.
2. **Run Capri** — on first launch, the **Quick Setup Wizard** finds local **Ollama / LM Studio** models automatically or lets you paste a cloud API key.
3. **Click Capri on your desktop** to open her 3-tab **Micro-HUD** (or drag & drop a file right onto her!), or click **Deck** (or the tray icon) to expand her tethered **Cyberdeck**.

> **SmartScreen & Build Provenance note:** `v0.9.1` is built on GitHub Actions with **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v0.9.1-sc-Setup.exe -R clearbranch0123/capri-win`) and `SHA256SUMS-v0.9.1.txt`, though it does not yet carry a paid CA Authenticode certificate — so Windows SmartScreen may show *"Unknown publisher"* (*More info → Run anyway*). Upgrading from `v0.9.0` / `v0.8.x` / `v0.7.x` / `v0.6.x` / `v0.5.x` keeps all your chats, memory, and keys intact.

---

## ⌨️ Everyday Controls

- **Left-click Capri** — open/close her 3-tab **Micro-HUD** (`Ctrl+1..3`: **Chat · Tasks · Controls**, plus `Snip`, `Mic`, `Deck`).
- **Drag & drop Capri** — move her anywhere or perch her on any open window (`Shift + click` to pin); open Micro-HUD or tethered Cyberdeck moves cleanly with her.
- **Drag & drop files onto Capri** — drop any local image or document (`.png`, `.pdf`, `.docx`, `.xlsx`, `.txt`) right onto her avatar to open Micro-HUD with the file attached.
- **Right-click Capri** — minimal quick menu (**Cyberdeck**, **Pin here**, **Quit**).
- **Tray icon** — left-click opens **Cyberdeck**; right-click opens full controls.
- **Shortcuts** — `Esc` hides Micro-HUD / Cyberdeck cleanly; `Ctrl+N` new chat; `Ctrl+K` search chats; `Ctrl+V` paste screenshot. Optional global hotkeys (`Ctrl+Alt+Space / C / S`) can be enabled in **Settings → Interface & Host**.

---

<details>
<summary>📸 <strong>All Screenshots (3 Micro-HUD + 5 Cyberdeck views)</strong></summary>

<br>

| Micro-HUD — Chat | Micro-HUD — Tasks | Micro-HUD — Controls |
| :---: | :---: | :---: |
| ![Micro-HUD Chat](docs/screenshots/microhud-chat.webp) | ![Micro-HUD Tasks](docs/screenshots/microhud-tasks.webp) | ![Micro-HUD Controls](docs/screenshots/microhud-controls.webp) |

| Tasks & Reminders | Control Hub |
| :---: | :---: |
| ![Cyberdeck Tasks & Reminders](docs/screenshots/cyberdeck-tasks.webp) | ![Cyberdeck Hub](docs/screenshots/cyberdeck-hub.webp) |

| Capabilities Overview | Memory & Backup | Settings |
| :---: | :---: | :---: |
| ![Cyberdeck Capabilities](docs/screenshots/cyberdeck-capabilities.webp) | ![Cyberdeck Memory](docs/screenshots/cyberdeck-memory.webp) | ![Cyberdeck Settings](docs/screenshots/cyberdeck-settings.webp) |

</details>

<details>
<summary>💻 <strong>Architecture & Build from Source (Developers)</strong></summary>

<br>

Capri runs as 3 isolated native processes communicating over owner-only Windows Named Pipes (`v1`):
- **`.NET 10 WPF` Host (`Capri.Desktop.exe`)** — 3-tab Micro-HUD, tethered Cyberdeck UI, tray & process supervision (`Win32JobObject`).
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

# Build Setup.exe + Portable.zip + SHA256SUMS-v0.9.1.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

</details>

---

## 📄 Links, Security & License

- **What's New & Plans:** [`CHANGELOG.md`](CHANGELOG.md) · [`v0.9.1 Release Notes`](docs/RELEASE_NOTES_v0.9.1.md) · [`ROADMAP.md`](ROADMAP.md) *(next up: `v1.0.0` Stable General Availability)*
- **Feedback & Security:** Report bugs in **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (use **Copy Bug Report** in Hub) · Report vulnerabilities privately via [`SECURITY.md`](SECURITY.md).
- **License & Fan-Project Notice:** Capri for Windows 11 is an independent, non-commercial fan project and is **not affiliated with CD PROJEKT RED, Studio TRIGGER, or Netflix**. Source code is licensed under **MIT** ([`LICENSE`](LICENSE)); bundled character art and audio under `capri/assets/` carry separate non-commercial terms — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
