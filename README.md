# ⚡ CAPRI-WIN // Cyberpunk AI Companion for Windows 11 (v0.6.0)

🇬🇧 **English** · 🇷🇺 **[Русский](README.ru.md)** · 🐧 **[Linux Edition](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.6.0-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.6.0)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-160%20Py%20%7C%2048%20C%23%20%7C%2018%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-.NET%2010%20WPF%20%7C%20Rust%20Win32-e45c84.svg?style=for-the-badge)](desktop/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Unofficial fan project & license notice:** Capri for Windows 11 (`capri-win`) is an independent, non-commercial fan project and is **not affiliated with, endorsed by, or associated with CD PROJEKT RED, Studio TRIGGER, or Netflix**. The **MIT License** ([`LICENSE`](LICENSE)) applies **to source code only**; bundled visual and audio assets under `capri/assets/` (original `sprites_v2/*` noncommercial fan-project art and `capri.ico` / audio assets) carry separate non-commercial terms — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

A native **Windows 11** desktop AI companion built on a 3-process architecture: a **.NET 10 WPF Desktop Host** (`Capri.Desktop.exe`), a **Zero-Qt Headless Python Brain** (`capri-brain.exe`), and a **Native Rust Win32 2D Hologram Avatar** (`capri-avatar-win.exe`) communicating over owner-only Windows Named Pipes (`v1`).

Chat history (`sessions.db`), long-term memory (`memory.json`, `pending_memory.json`), emotional state (`emotion.json`), and API keys (`.env`) stay **100% local** under `%APPDATA%\Capri`.

![Capri for Windows 11 Live Demo](docs/screenshots/capri-demo.webp)

### Cyberdeck UI (`.NET 10 WPF`)

| Chat | Tasks & Reminders |
| :---: | :---: |
| ![Cyberdeck Chat](docs/screenshots/cyberdeck-chat.webp) | ![Cyberdeck Tasks & Reminders](docs/screenshots/cyberdeck-tasks.webp) |

| Control Hub | Capabilities Overview |
| :---: | :---: |
| ![Cyberdeck Hub](docs/screenshots/cyberdeck-hub.webp) | ![Cyberdeck Capabilities](docs/screenshots/cyberdeck-capabilities.webp) |

| Memory & Personality | Settings |
| :---: | :---: |
| ![Cyberdeck Memory](docs/screenshots/cyberdeck-memory.webp) | ![Cyberdeck Settings](docs/screenshots/cyberdeck-settings.webp) |

---

## ✨ Highlights in v0.6.0

- **🚀 30-Second First-Run Onboarding Wizard (`v0.6.0`):** Auto-detects local **Ollama** (`11434`) and **LM Studio** (`1234`) models in one click, or configures any BYOK cloud provider (`DeepSeek`, `Groq`, `Gemini`, `OpenRouter`, `OpenAI`, `SambaNova`, or `local`) with live SSRF-hardened connection verification (`onboarding.probe` / `onboarding.verify`), instant RU/EN toggle, and smart auto-skip for already-configured users.
- **🧭 Dedicated Tasks Tab, 2-Tab Control Hub, HUD Tabs & Eye-Friendly Palette (`v0.6.0`):** Dedicated **Tasks & Reminders** tab in the left rail (with human time/repeat presets, SQLite `organizer.db`, synthesized two-tone holographic reminder chime `E5 → B5`, and TTS voice readout), a zero-scroll 2-tab **Hub** (*Controls* | symmetric 2×2 *Capabilities* with plain-language descriptions and clickable `SETUP →` shortcuts), chamfered segmented HUD tabs with 60 FPS hover animations, and a calm Midnight Graphite + Muted Capricorn Rose/Mint palette across all HUD surfaces.
- **⚡ Context-Aware `Quick Actions` Palette (`v0.6.0`):** Separate 1-click HUD palette (`QuickActionsWindow`) tailored to your active Windows 11 foreground window (**Code / Terminal**, **Browser**, **Documents**, **Game / Media**, or **Desktop**) — debug clipboard errors, snip & explain, summarize/translate, save clipboard to To-Do, start a 25m Focus Timer, set a 15m reminder, or toggle Game Mode from the avatar RMB menu, system tray, or Quick Ask header.
- **🛠️ Everyday Windows 11 Companion Tools (`v0.6.0`):** Persistent one-shot & recurring reminders/alarms with proactive Speech Island delivery, quick notes & To-Do, policy-gated clipboard read/write (`CF_UNICODETEXT`), safe file organization (`move_file`, `create_zip_archive`, and Recycle Bin–verified `trash_file`), Windows Core Audio output switching, WMI brightness, sleep/shutdown timers, ranked Start Menu `.lnk` discovery, background event watchers (downloads/files/process exit), and native `.pdf` / `.docx` / `.xlsx` document readers.
- **🔥 Living Conflict Emotion Engine & Sharp Capricorn Persona (`v0.5.3`):** Fixed emotion/mood desync where `annoyed` could stay at `0/100` irritation while passive chatter raised trust; added provocation detection (`TOXIC_PROVOCATION_RE`), multi-tier anger prompts, and replaced passive corporate "boundary" lines with Capri's true sharp, willful Project Capricorn gestalt voice (RU & EN).
- **⚡ Capri HUD UI & Docked Cyberdeck (`v0.5.2`):** Full vector cyberpunk HUD overhaul (`ChamferedBorder`) with 45° chamfered frames, `#8B5CF6 → #FF2A6D` neon offset edges, tactical HUD dot-grid backdrop, frameless docked Cyberdeck that opens smoothly beside Capri across mixed-DPI multi-monitor setups (`CyberdeckDockLayout`) with smart avatar parking (respecting `Pinned`, `Peek`, and auto/manual `Game Mode`), unified `Hidden` / `QuickAsk` / `DockedCyberdeck` surface state, and `Esc` quick-hide.
- **💬 Redesigned HUD Speech Island, Compact RMB Quick Menu & Smooth LMB Tap (`v0.5.2`):** Dynamic directional speech tail pointing toward Capri with a crisp `#00F5A0` status badge (`READY` / `SYNC` / `REC`) and Markdown code cards; streamlined 5-action RMB quick HUD menu (`Cyberdeck`, `To Window` / `Home`, `Pin Here`, `Game Mode`, `Quit`) + single LMB tray click to open Cyberdeck; delayed Rust `begin_grab` past a `5 px` drag threshold so normal LMB taps never twitch the avatar.
- **🧠 Native Bilingual Persona Overhaul (`v0.5.1`):** Rebuilt Capri's system prompt into two lean, native **English** and **Russian** versions (~1430–1460 tokens each) with Bad→Good tone contrasts, strict Russian feminine grammar locking, automatic per-turn language switching (even across mismatched UI languages), and zero coach-speak or filler clichés.
- **✍️ Native WPF Inline Markdown Rendering (`v0.5.1`):** Cyberdeck chat bubbles now render `**bold**`, `*italic*`, `` `inline code` ``, `~~strikethrough~~`, and `•` bullets natively via `MarkdownInlineParser` + `MarkdownText` with zero WebView overhead and no raw asterisks.
- **🛡️ Hardened `ApprovalDialog`, Smart Chat Titles & Keyboard Focus (`v0.5.1`):** Pinned `ApprovalDialog` footer (`Height="*"` payload + bounded `ScrollViewer` reason) so long shell commands never clip buttons, smooth 60 FPS modal/button animations, clean rounded keyboard focus rings across all buttons, smart topic auto-titling on first turns, inline dark sidebar chat renaming (`session.rename` + `brain_ipc.v1` schema & fixtures), and full `initiative_engine` cleanup on Full Reset.

- **💬 Full Chat Message Management & Cyberdeck Polish:** Vector icon hover actions on bubbles to **Copy** (with green checkmark feedback), **Edit & Resend** inline (`Enter` / `Shift+Enter` / `Esc`), **Regenerate** reply, **Rewind** to a turn, and **Delete** individual turns with localized tooltips, plus **smart topic auto-titling** and **inline chat renaming** in the sidebar — synced atomically across SQLite `sessions.db`, Brain IPC `v1`, and Cyberdeck with fail-closed `chat_busy` and reentrancy guards, dark disabled controls, empty draft chat reuse, and smooth 60 FPS Cyberdeck micro-animations.
- **🎙️ Continuous Wake-Word Voice & Live Mic Indicator:** Header **`WAKE ON/OFF`** toggle powering offline Vosk continuous listening (`mode="continuous"`), a hardened on-demand Vosk downloader in Settings → Voice (per-hop HTTPS-only, mandatory SHA-256, Zip Slip & size limits, progress bar strictly inside `%APPDATA%\Capri\models\`), and a live mic pill clearly showing **LOCAL** vs **CLOUD** STT processing.
- **🧹 100% Zero-Qt Python Core, Avatar Mouth & Speech-Bubble Polish:** Removed legacy `PySide6`, 20 old `capri/ui/*` modules, and unused sprite/3D/icon packs (`-24,429` lines net); fixed furrowed eyelids lingering after `sarcastic` replies, unified the vector speaking mouth across `idle` and `perch` with natural silent pauses, sanitized/clamped avatar speech bubbles inside visible screen bounds, and aligned upper-screen window perch teleports.

- **🎨 Original Capri 2D Digital-Construct Avatar & Live Animations:** Brand-new independent `sprites_v2` model (`230×368` silhouette with electric-violet offset rim, luminous hair-crown sparkle, and zero-G levitating leg shards) powered by Live2D-style 2-joint limb rigging across `idle`, dedicated 16-frame `drag`, `perch` / `perch_music`, `dance`, `sleep`, and in-place seated `glitch`.
- **👁️ Live Cursor-Tracking Visor Eyes:** Native Rust Win32 glowing cyan visor pupils smoothly follow your cursor, perform natural autonomous micro-glances and blinks, stay vivid and open while speaking, and run on continuous monotonic timing with zero breathing wrap snap-backs.
- **🛡️ Redesigned Cyberpunk Tool Pills & Approval Dialog:** Compact collapsible tool pills merge start + result strictly *before* Capri's reply, the chat sidebar truncates cleanly without clipping, and the frameless Crimson Graphite `ApprovalDialog` offers `Enter`/`Esc` shortcuts, clean command display, and clear `TRUSTED`-mode confirmation guidance.
- **🌐 Full English & Russian UI Parity:** Every window in the .NET 10 WPF host (Cyberdeck, Quick Ask, Speech Island, Avatar right-click menu, System Tray, Tool Approval dialog, Screen Region Capture) and the Windows installer natively support both English and Russian with instant live switching (`Settings → Interface & Host` or `/lang en` / `/lang ru`) and automatic English detection on fresh non-Russian Windows 11 installs.

- **✨ Avatar-First Experience & Calm Living Presence:** Launches directly with Capri on your desktop — no intrusive main window required. Smooth in-place micro-life (dual-harmonic breathing, blinking, subtle glitches, mood-reactive aura) replaces distracting random jumps, with a custom cyberpunk right-click menu and clean window-shelf detection.
- **💬 Dynamic Speech Island & Synced Quick Ask:** A floating **Quick Ask** bubble anchors cleanly beside Capri and stays in sync with your active Cyberdeck chat (across chat switches, deletes, and resets). Closing Quick Ask or hiding Cyberdeck while Capri is answering or speaking transitions smoothly into a compact floating speech island with a live **Stop** control and hover-pause auto-hide.
- **🖥️ Unified Borderless Cyberdeck (.NET 10 WPF):** Redesigned cyberpunk shell with a custom window chrome titlebar, instant header **TTS ON/OFF** toggle, companion status card, and a 5-tab workspace:
  - **Chat** — streaming replies, session search/create/delete, copyable Markdown code cards, file/image attachments (picker, Drag & Drop, `Ctrl+V`, multi-monitor screen region snip), Push-to-Talk voice input, and slash commands;
  - **Tasks** — dedicated Tasks & Reminders workspace with human-friendly time & repeat presets backed by persistent SQLite storage;
  - **Hub** — 2-tab workspace (*Controls* | *Capabilities*) covering companion modes (`normal` / `focus` / `playful` / `quiet`), avatar window layer, Focus Timer, Game Mode, **Brain / Avatar restart**, `Doctor`, Bug Report copy, Setup Wizard, and the symmetric 2×2 Capabilities overview;
  - **Memory** — live emotion & trust gauges, approval/rejection queue for proposed memory facts (`pending_memory`), long-term fact management (with secret/credential filtering), and scoped Reset Zone (chats, emotions, memory, or full reset);
  - **Settings** — LLM providers & API keys, voice (TTS/STT), vision, tool security policy (`SAFE` / `ASK` / `TRUSTED`), and optional global hotkeys.
- **🔊 Non-Blocking Background Voice & Instant Stop:** Background TTS no longer stalls the UI after speech finishes; **Stop**, request cancel, or switching voice settings interrupts playback cleanly.
- **🔒 Single Process Owner & Fail-Closed Security:** `Capri.Desktop.exe` supervises both child processes inside a `Win32JobObject` (`KILL_ON_JOB_CLOSE`) — zero orphan background processes — over owner-only SDDL Named Pipes (`D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)`, `PIPE_REJECT_REMOTE_CLIENTS`) with fail-closed `ASK` tool confirmations.

---

## 📦 Installation & First Run (Windows 11)

Download the latest release from **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Option A — All-in-One Installer (Recommended, zero prerequisites)
1. Download **`Capri-Win-v0.6.0-sc-Setup.exe`** (includes `.NET 10 Desktop Runtime`).
2. Run the installer (installs per-user to `%LOCALAPPDATA%\Programs\Capri`, **no administrator privileges required**).
3. Launch **Capri** from the Start Menu or Desktop shortcut (or use **`Capri-Win-v0.6.0-sc-Portable.zip`** for portable extraction).

### Option B — Lightweight Installer (requires `.NET 10 Desktop Runtime x64`)
1. Download **`Capri-Win-v0.6.0-fd-Setup.exe`** or **`Capri-Win-v0.6.0-fd-Portable.zip`**.
2. The lightweight installer checks for **Microsoft .NET 10 Desktop Runtime (`x64`)** automatically and offers guided `winget` installation if it is missing.

> **Upgrading from v0.5.x / v0.3.x:** Your existing `%APPDATA%\Capri` chats, memory, emotions, `config.yaml`, `desktop_v03.json`, and `.env` API keys are preserved automatically.

### First-Time Setup (30-Second Wizard)
1. On first launch without a configured API key or local server, the **Capri Quick Setup** wizard opens automatically (also available anytime via **Cyberdeck → Hub → Setup Wizard**):
   - **Local (1-click):** Auto-detects running **Ollama** or **LM Studio** models with zero API keys.
   - **Cloud (BYOK):** DeepSeek, Groq, Gemini, OpenRouter, OpenAI, or SambaNova with a live **Verify Connection** check.
2. API keys are saved strictly in `%APPDATA%\Capri\.env` and are never written to `config.yaml`.

### Verifying Downloads & Windows SmartScreen Notice
`v0.6.0` binaries are currently **unsigned** (pending a trusted CA code-signing certificate), so **Windows SmartScreen** may show an "Unknown publisher" prompt. Always verify your download against `SHA256SUMS-v0.6.0.txt`:

```powershell
Get-FileHash .\Capri-Win-v0.6.0-sc-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Controls, Hotkeys & Commands

- **Desktop Avatar:**
  - **LMB tap** — open/close the floating HUD speech bubble (`Quick Ask` with `⚡` Quick Actions, `Snip`, `Mic`, and `Deck` buttons)
  - **LMB drag & throw** — move, catch mid-air, or perch Capri onto open window titlebars
  - **Shift + LMB release (or Shift + click)** — pin/unpin Capri in place
  - **RMB** — compact reserve HUD quick menu (**Cyberdeck**, **To Window / Home**, **Quick Actions**, **Pin Here**, **Game Mode**, **Quit**)
- **System Tray:** Single **LMB click** opens the Docked Cyberdeck beside Capri; **RMB** opens the full tray menu (Cyberdeck, Quick Ask, Quick Actions, Hub, Settings, Window Layer, Game Mode, Doctor, Quit).
- **In-App Shortcuts:** `Ctrl+N` (New Chat), `Ctrl+K` (Search Sessions), `Ctrl+V` (Paste clipboard screenshot), `Esc` (Dismiss Quick Ask or hide Docked Cyberdeck without closing Capri; cancels active inline editing or open dropdowns first), double-click Cyberdeck titlebar (expand/restore on current monitor).
- **Optional Global Hotkeys (off by default to avoid game/app conflicts; enable in Settings → Host):**
  - `Ctrl+Alt+Space` — Quick Ask floating bubble
  - `Ctrl+Alt+C` — Toggle Cyberdeck window
  - `Ctrl+Alt+S` — Interactive Screen Region Snip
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
.\run.ps1 desktop
```

Run all test suites and build Windows 11 release installers (`fd` + `sc`):

```powershell
dotnet test desktop\Capri.Desktop.sln -c Release --verbosity normal
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Reproducible v0.6.0 Setup.exe + Portable.zip + SHA256SUMS-v0.6.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

---

## ⚠️ Known Limitations

- **Code Signing:** `v0.6.0` binaries are not yet signed by a trusted public CA certificate; click *More info → Run anyway* in SmartScreen after verifying `SHA256SUMS-v0.6.0.txt`.
- **Voice Features:** Push-to-Talk (`Mic`), continuous Wake-Word (`WAKE ON/OFF`), and the verified on-demand offline Vosk model downloader (`~44 MB`) are built in; cloud STT (`groq`) requires a Groq API key, while `local` STT keeps audio processing on-device.
- **Platform:** Built and tested for **Windows 11 x64**. For Linux (Wayland / Niri / Hyprland), see [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).

---

## 🐛 Feedback, Security & Licensing

- **Bug reports & features:** **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (use **Copy Bug Report** in Cyberdeck → **Hub** or `/bugreport` — review output before posting).
- **Security vulnerabilities:** report **privately** via **GitHub Security Advisories** — see [`SECURITY.md`](SECURITY.md).
- **Source code:** **MIT License** ([`LICENSE`](LICENSE)).
- **Visual/audio assets (`capri/assets/`):** primary `sprites_v2/*` character art and animations are original to `capri-win` (non-commercial fan-project use); see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md) for full asset terms and legacy notices.
- **Release notes & architecture benchmarks:** [`CHANGELOG.md`](CHANGELOG.md) · [`docs/RELEASE_NOTES_v0.6.0.md`](docs/RELEASE_NOTES_v0.6.0.md) · [`ROADMAP.md`](ROADMAP.md) · [`docs/V03_BENCHMARKS.md`](docs/V03_BENCHMARKS.md).
