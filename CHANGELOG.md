# CAPRI-WIN // CHANGELOG

🇬🇧 **English** · 🇷🇺 **[Русский](CHANGELOG.ru.md)**

## v0.4.1 (Full English & Russian UI Parity)

- **Full RU/EN localization across the entire .NET 10 WPF Desktop Host:** unified localization catalog (`UiStrings`) powering live `DynamicResource` switching with zero restart across Cyberdeck (Chat, Hub, Memory & Reset, 4-tab Settings), Quick Ask & Speech Island, Avatar right-click menu, System Tray & balloons, `ASK` Tool Approval dialog, and Screen Region Capture.
- **First-run Windows language auto-detection:** fresh installs on non-Russian Windows 11 automatically launch in English (syncing `ui.language = "en"` and `voice.stt_language = "en"` without overriding existing `%APPDATA%\Capri\config.yaml` profiles).
- **Bilingual Inno Setup installer (`english` / `russian`):** localized all custom tasks, shortcuts, launch prompts, and `.NET 10 Desktop Runtime` preflight dialogs.
- **Bilingual Changelog:** English [`CHANGELOG.md`](CHANGELOG.md) alongside Russian [`CHANGELOG.ru.md`](CHANGELOG.ru.md).

## v0.4.0 (Living Companion, Unified Cyberdeck, Memory & Speech Island)

A major interface and companion behavior upgrade: Capri launches directly on your desktop with calm living presence, Cyberdeck is redesigned into a unified borderless 4-tab window with Memory & Reset management, and quick interaction beside the avatar works via a synced Quick Ask bubble and floating Speech Island.

### Living Presence & Avatar
- **Avatar-First launch:** Capri appears directly on your desktop at startup without forcing the main window open; quick access lives in the custom cyberpunk right-click menu and system tray.
- **Calm in-place micro-life:** removed distracting random jumps and mid-air teleports in favor of natural breathing, blinking, rare subtle glitches, and a mood/voice-reactive aura.
- **Clean window-shelf detection:** system overlays, transparent helper windows, and Capri's own host windows are excluded so Capri perches only on real open windows.
- **Clear Game Mode recovery:** tray menu and balloon guidance make returning from Game Mode effortless when the avatar is hidden.

### Unified Cyberdeck, Memory & Reset
- **Borderless Cyberdeck (.NET 10 WPF):** custom dark titlebar (`— □ ×`), header **TTS ON/OFF** toggle, sidebar companion status card, and unified 4-tab left-rail navigation (**Chat · Hub · Memory · Settings**).
- **Memory & Personality tab:** live mood, trust, and irritation telemetry, approval/rejection queue for proposed memory facts (`pending_memory`), manual fact creation (with secret/credential guard) and deletion, and a scoped Reset Zone with confirmation (emotions, memory, chats, or full reset).
- **Active chat deletion handling:** deleting the currently open chat automatically switches Cyberdeck and Quick Ask to the next session or a clean conversation.
- **Opt-in global hotkeys:** disabled by default to avoid conflicts with games and desktop apps; enable anytime in **Settings → Interface & Host**.

### Dynamic Speech Island, Quick Ask & Voice
- **Floating Speech Island beside the avatar:** closing Quick Ask during a reply/TTS or hiding/minimizing Cyberdeck transitions smoothly into a compact speech island with a live **Stop** button and hover-pause auto-hide; hides cleanly while dragging the avatar and re-anchors once settled.
- **Full Quick Ask synchronization:** switching, creating, deleting, or resetting chats in Cyberdeck updates Quick Ask immediately without touching user-attached drag-and-drop files.
- **Non-blocking background TTS & instant Stop:** speech playback no longer stalls Quick Ask after finishing; **Stop**, cancel, or voice setting changes interrupt audio cleanly.
- **Reliable Brain restart:** restarting Python Brain from Hub cleanly reconnects Named Pipe IPC without restarting the entire app.

## v0.3.0-beta (Native .NET 10 WPF Desktop Host & Zero-Qt Architecture)

Major architectural release moving the desktop UI from PySide6 to native **.NET 10 WPF** and isolating the AI agent into a standalone Zero-Qt headless Brain process.

- **Native Windows 11 UI (`Capri.Desktop.exe`):** dark Mica interface with fast launch (~140 ms), tray integration, global hotkeys, session search/delete, copyable code cards, multi-monitor screen region snipping, drag-and-drop & `Ctrl+V` attachments with automatic temp cleanup, 4-tab Settings, Control Dashboard, Quick Ask, and fail-closed `ASK` approval modal.
- **Zero-Qt Headless Brain (`capri-brain.exe`):** Python core stripped of `PySide6`/`shiboken6`, supporting streaming chat, attachments, Push-to-Talk voice input, SQLite sessions, memory, MCP tools, and `ToolPolicyEngine`.
- **Single Process Supervisor (`Win32JobObject`) & Fail-Closed Named Pipes (`v1`):** owner-only SDDL ACLs (`OW`/`BA`/`SY`), `PIPE_REJECT_REMOTE_CLIENTS`, and zero orphan processes on exit.
- **Two Windows 11 distribution modes:** all-in-one self-contained Setup/Portable (`sc`) and lightweight framework-dependent Setup/Portable (`fd`) with automatic `.NET 10 Desktop Runtime` preflight.

## v0.2.0-beta (Native Rust 2D Avatar for Windows 11)

- **Native Rust 2D Avatar (`rust/capri-avatar-win/`, ~1.0 MB binary, ~27 MB RAM):** native Win32 `WS_EX_LAYERED` + `UpdateLayeredWindow` BGRA32 renderer (`tiny-skia` + `fontdue`), throw physics, mid-air catch hitbox, real window shelves, 3 window layers (`topmost` / `normal` / `desktop`), native Game Mode, and `v1` Named Pipe IPC.

## v0.1.1-beta (Fast Startup & Lightweight Installer)

- Lazy-loaded heavy imports (`openai`, `PIL`, `vosk`) off the startup path and moved the optional offline Vosk model (~87 MiB) into an on-demand download with SHA-256 verification.

## v0.1.0-beta (Windows 11 Native Edition)

- Initial public beta of Capri for Windows 11 featuring desktop 2D hologram avatar, Windows SMTC & Core Audio integration, automatic Game Mode, streaming TTS/STT voice, SQLite FTS5 sessions, long-term memory, SSRF-guarded web browsing, MCP support, and fail-closed `ToolPolicyEngine` (`SAFE` / `ASK` / `TRUSTED`).
