# CAPRI-WIN // CHANGELOG

🇬🇧 **English** · 🇷🇺 **[Русский](CHANGELOG.ru.md)**

## v1.0.0 (Stable General Availability — January 1, 2027)

The first **1.0 General Availability** release of **Capri for Windows 11** — completing the 3-process native architecture (**.NET 10 WPF** · **Zero-Qt Python Brain** · **Rust Win32 2D Avatar**), Stitch Terminal UI, Offline Piper TTS, Skins Manager, Visual MCP Manager, API Keys Manager, and multi-pass security & reliability hardening:

- **Deep Security & Policy Hardening (`policy.py`, `desktop.py`, `attachments.py`, `doc_reader.py`, `config.py`, `mcp_client.py`, `web.py`):** blocked script interpreters and CLI flags in `open_app` while keeping multi-word Start Menu app launches working, excluded `open_app`/`close_app`/`window_action`/`mcp__*`/`MEMORY_MUTATING_TOOLS` from session auto-approval, added strict `git branch` read-only allowlisting, blocked `winget --proxy/--header`, `sort.exe /O`, and diagnostic remote-host flags (`-ComputerName`/`/S`/`/SERVER`) across all policy modes, wrapped chat attachments & `get_weather` / non-dict MCP outputs in `untrusted="true"` XML tags with Taint Guard persistence, blocked UNC/symlink/sensitive-file attachments, rejected `.env` newline injection, added bounded streaming ZIP decompression in `doc_reader`, and scrubbed `mcp.servers[*].env` literals from backups.
- **Agent, Voice & Storage Reliability (`agent.py`, `memory.py`, `living_loop.py`, `sessions.py`, `tts.py`, `wake.py`):** added Groq `429` OTPM `max_tokens` auto-retry (accounting for both `Limit` and `Used`), clean turn rollback on multi-iteration errors and mid-tool aborts, HTTP 400 fallback stripping stale `tool_calls`, resilient `MemoryStore.load()` (safe against `"entries"` keys and malformed items), reminder TTS wake-word echo suppression & avatar `idle` reset, Fish TTS temp cleanup, and wake-word thread generation safety.
- **WPF, Rust Avatar & Installer Polish (`sprites.rs`, `QuickAskWindow.xaml.cs`, `MainWindow.Hub.cs`, `ApiKeysWindow.xaml.cs`, `CapriUpdater.cs`, `capri_v03_setup.iss`, `build_v03_release.ps1`, `release.yml`):** clamped `slice_auto_sheet` to `1..=256` frames and added bundled-only fallback for corrupt user skin PNGs, fixed Micro-HUD `500px` expand and `320px` passive height ceilings in `AnchorTo()`, guarded `OnHudAttachFileClick` with `_modalDialogOpen`, added `try/catch` in `Restart Avatar` & `ApiKeysWindow.DragMove()`, stripped UTF-8 BOM in `CapriUpdater.ParseSha256Sums` & wrote BOM-free `SHA256SUMS`, added Inno Setup `[InstallDelete]` for clean `sc ↔ fd` upgrades, and guarded CI release uploads (`239` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **317/317 passed**).

## v0.9.1 (Dark Inno Setup 6, Decluttered Settings + Vision Picker, Token Optimization & Security Polish)

A focused polish, optimization, and hardening release built on `v0.9.0`:

- **Native Dark-Mode Inno Setup 6 (`capri_v03_setup.iss`, `wizard_small.bmp`, `release.yml`):** upgraded to Inno Setup `6.6+` (`WizardStyle=modern dynamic` following Windows 11 Dark Mode), enabled the Welcome page with Capri's Stitch Terminal banner, removed the raw `ASSETS_NOTICE.md` step and Start Menu folder page, and replaced the small corner banner with a clean minimal `C` monogram emblem.
- **Decluttered Settings & Filtered Vision Model Picker (`MainWindow.xaml`, `MainWindow.Settings.cs`):** removed redundant API key inputs from **Voice & Audio** and **Vision & Companion** (linking cleanly to **API Keys Manager**), grouped **Interface & Host** with a collapsible **Advanced (Host & System)** panel, and upgraded **Vision model** to an editable dropdown (`gemini-3.5-flash-lite`, `gemini-3-flash`, `gemini-2.5-flash-lite`, `gemini-2.5-flash`) with filtered `↻` discovery (`?pageSize=1000`, stripping non-vision noise models).
- **Token & Latency Optimization (`capri/core/agent.py`):** compacts stale completed-turn tool outputs (>600 chars) while preserving active-turn outputs and balanced untrusted XML tags, and skips SQLite FTS5 cross-session recall on trivial short greetings (<10 chars).
- **Security & Reliability Hardening (`policy.py`, `agent.py`, `piper_tts.py`, `AvatarSkinManager.cs`, `sprites.rs`, `release.yml`):** restores Taint Guard across startup auto-resume, session switches, and compacted turns (`skip_compacted=False`), enforces PNG `IHDR` pixel-bomb limits in C# & Rust with automatic fallback on corrupt PNGs, adds verified SHA-256 pinning for Piper TTS runtime & RU/EN models, and auto-creates GitHub Releases in `release.yml` (`238` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **316/316 passed**).

## v0.9.0 (Offline Piper TTS, Avatar Skins Manager, Visual MCP Manager, API Keys Manager & Security Hardening)

A major ecosystem, offline-voice, and security-hardening release built on `v0.8.2`:

- **Offline Piper TTS (`capri/voice/piper_tts.py`, `tts.py`, `MainWindow.Voice.cs`):** fast local CPU neural voice synthesis for **Russian & English** with 1-click on-demand download in **Settings → Voice & Audio**, HTTPS host allowlist, zip-bomb & symlink protection, atomic staging, per-language readiness indicators, and zero silent cloud fallback.
- **Avatar Skins / Sprite-Pack Manager (`AvatarSkinManager.cs`, `sprites.rs`, `MainWindow.Settings.cs`):** import custom `.zip` sprite packs and switch avatar looks live in Rust (`%APPDATA%\Capri\skins\<id>\`), with nested ZIP folder unwrapping, 1-frame static `240×384` PNG support, graceful fallback for partial `manifest.json` packs, PNG magic validation, stale-file cleanup, and 1-click skin template export.
- **Visual MCP Manager (`Hub → MCP`, `MainWindow.Hub.cs`, `handlers_config.py`, `mcp_client.py`):** enable/disable MCP, add/toggle/delete external MCP servers with quote-aware argument parsing, live connection status badges, automatic IPC secret redaction, serialized hot-reload with timeout, and error rollback.
- **Dedicated API Keys Manager (`ApiKeysWindow.xaml/.cs`, `handlers_config.py`):** grouped **Saved Keys** / **Available Providers** dialog in Settings showing safe masked tails (`••••xxxx`), 1-click per-key delete or inline replace without editing `.env`, accurate per-provider `● SET` badges, Gemini native `/v1beta/models` refresh fallback, and direct **Get key ↗** links to official provider consoles.
- **Security Hardening & Stitch Installer (`policy.py`, `win32_overlay.rs`, `capri_v03_setup.iss`, `release.yml`):** session-scoped prompt-injection taint guard blocking cross-boundary exfiltration chains (including quoted/piped shell commands, screen/web/MCP ingest, writes, and clipboard), `read_clipboard` always requiring confirmation (`ask` even in `trusted`), `DriveType.Network` + fail-closed ancestor symlink checks on avatar Drag & Drop, cached `LastKnownLatestVersion` update dot, `tag == GITHUB_SHA` release check, and Stitch Terminal Inno Setup 6 branding (`235` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = **313/313 passed**).

## v0.8.2 (Avatar Drag & Drop, Build Provenance Attestations, Quiet Auto-Update Badge, Care Check-Ins UI & Markdown Export)

A focused usability, polish, and distribution-trust release built on `v0.8.1`:

- **Drag & Drop Files Directly onto Capri (`win32_overlay.rs`, `desktop_ipc.v1.schema.json`, `DesktopIpcServer.cs`, `App.xaml.cs`):** drop any local image or document (`.png`, `.pdf`, `.docx`, `.xlsx`, `.txt`, etc.) straight onto the 2D Capri avatar — she reacts with a playful bounce and opens Micro-HUD with the file attached. Hardened against UNC (`\\`, `//`, `\/`, `/\`), `\??\` device paths, and NTFS symlinks/reparse points.
- **GitHub Build Provenance Attestations (`.github/workflows/release.yml`):** official `actions/attest-build-provenance@v2` (Sigstore) attestations generated for every `Setup.exe`, `Portable.zip`, and `SHA256SUMS` artifact so users can cryptographically verify clean GitHub Actions builds (`gh attestation verify`).
- **Quiet 24-Hour Auto-Update Badge (`MainWindow.Hub.cs`, `MainWindow.xaml`, `DesktopSidecarConfig.cs`):** silently checks GitHub Releases once every 24 hours after startup (zero modal popups) and lights a subtle green indicator dot on the **Hub** tab when a newer release is available.
- **Care Check-Ins Settings UI & Toggle (`MainWindow.xaml`, `MainWindow.Settings.cs`, `config.py`, `living_loop.py`):** added a dedicated **Care check-ins** toggle (`companion.care_checkins_enabled`) and **Edit `check_ins.md`** button under **Settings → Companion & Vision** (creating a byte-exact localized template if missing).
- **Export Chat to Markdown (`QuickAskWindow.xaml/.cs`):** added a compact `↓ .md` export button inside the Micro-HUD sessions drawer (`☰`) with modal-dialog protection against avatar-motion auto-hide (`229` Python + `2` Rust E2E IPC + `57` C# + `18` Rust = **306/306 passed**).

## v0.8.1 (Live Avatar Sizing, Procedural UI SFX, Animated Micro-HUD & Editable Care Check-Ins)

A focused polish and quality-of-life release refining the `v0.8.0` Stitch Terminal & 2D Avatar experience across Rust, WPF, and Python:

### Razor-Sharp Live Avatar Sizing (`75% / 100% / 125%`) (`sprites.rs`, `renderer.rs`, `physics.rs`, `win32_overlay.rs`, `MainWindow.Settings.cs`)
- **Native 1:1 Scale Decoding:** `SpriteStore::set_target_scale` decodes sprites directly from the `240×384` source sheets at the target scale so `75%`, `100%`, and `125%` render razor-sharp with zero double-resampling blur.
- **Full-Stack Scaled Visuals & Physics:** Ground aura, holographic motes, audio rings, Pomodoro focus arc, glitch scanlines, microphone indicator, speech bubble clipping, catch hitbox, edge padding, window-perch repositioning, and locomotion bounds all scale proportionally. Avatar settings now retry on startup and re-sync automatically after avatar restart.

### Subtle Procedural UI Sounds & Micro-HUD Polish (`UiSoundEffects.cs`, `App.xaml.cs`, `QuickAskWindow.xaml.cs`, `AvatarContextMenuWindow.xaml.cs`)
- **Zero-Asset Procedural SFX:** Synthesizes subtle tactile hover ticks and voice listening start/stop chimes in unmanaged process-lifetime memory (`Marshal.AllocHGlobal` for GC-safe async Win32 playback), controlled by the new **UI sounds** toggle in **Settings → Interface & Host** (excluding scrollbar `RepeatButton`s).
- **Smooth Animated Delete & Live Edit/Regenerate Streaming:** Deleting a Micro-HUD message plays a smooth 165 ms fade/slide/scale-out animation guarded against double-clicks and restoring cleanly on error; **Edit** and **Regenerate** now stream tokens live into Micro-HUD even on turn 2+ after rewind.
- **Mixed-DPI Multi-Monitor Context Menu:** Fixed `avoidRect` and menu dimension math in `AvatarContextMenuWindow` across monitors with different DPI scales, and wired `ComboBox` `SelectionChanged` dirty tracking in Settings.

### Editable Care Check-Ins & Backup Integration (`care_checkins.py`, `living_loop.py`, `backup.py`)
- **Local `%APPDATA%\Capri\check_ins.md`:** Gentle, non-spammy wellbeing reminders (water, 20-20-20 eyes, stretch, late night) editable in plain Markdown, gated by Quiet/Focus modes, Game Mode, screen lock, and active calls, with live `ru ↔ en` default template sync (never overwriting custom user edits), UTF-8 BOM tolerance, warm avatar mood, and full inclusion in **Profile Backup & Restore** (`229` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = **305/305 passed**).

## v0.8.0 (Stitch Terminal Redesign, Redesigned 2D Avatar, Profile Backup, In-App Updater & Zero-LLM Fast Commands)

A major visual, architectural, and reliability release uniting the entire Windows 11 experience under the **Stitch Terminal** design language while adding verified In-App Updates, Full Profile Backup & Restore, Zero-LLM Fast Commands, and a cleaner redesigned 2D Capri avatar:

### Unified Stitch Terminal UI (`MainWindow.xaml/.cs`, `QuickAskWindow.xaml/.cs`, `AvatarContextMenuWindow.xaml/.cs`, `App.xaml`)
- **4-Tab Vertical Cyberdeck (`616×720`):** consolidated into **Tasks · Hub · Memory · Settings** (moving all chat cleanly into the Micro-HUD beside Capri), with unified `CapriTerminalCard` surfaces, last-tab persistence across reopen, green `● SET` API-key badges, collapsible Reset Zone, unsaved-settings indicator, and zero-scroll **Hub** and **Settings** tabs.
- **Compact Micro-HUD (`436×336`, `↕` toggle to `500px`) & Minimal RMB Menu:** decluttered Micro-HUD header with live status dot, vector `Attach / Snip / Mic` input icons, hover-animated message actions (`Copy · Edit · Regenerate · Rewind · Delete`), flicker-free layered-window opening, and a minimal 3-action avatar right-click menu (`Cyberdeck`, `Pin here`, `Quit`) that automatically avoids overlapping open Cyberdeck/Micro-HUD windows.

### Redesigned 2D Avatar & Physics Polish (`capri/assets/sprites_v2/*`, `rust/capri-avatar-win/src/*`)
- **Cleaner 2D Sprites & Articulated Drag:** refreshed Capri 2D sprites (`idle`, `perch`, `perch_music`, `drag`, `sleep`, `wake`, `glitch`), removed procedural visor eyes and retired the `dance` pose (with safe IPC coercion to `normal`).
- **Smoother Physics & Shelf Detection:** instant mid-air catch without teleport, 60 Hz physics during drag, proportional landing squash & floor deceleration slide, calibrated monitor floor bounds & perch seat offset, and hardened `win32_shelves.rs` occlusion/threshold filtering.

### Profile Backup & Restore + SHA-256 Verified In-App Updater (`backup.py`, `handlers_memory.py`, `CapriUpdater.cs`, `capri_v03_setup.iss`)
- **Profile Backup & Restore (`profile.export` / `profile.import`):** online SQLite backup & restore for `sessions.db` and `organizer.db`, plus memory, emotions, context, initiative, `desktop_v03.json`, and scrubbed `config.yaml` with SHA-256 manifest verification, bounded zip-bomb protection, pre-restore safety snapshot, allowlisted opt-in `.env` restore, and immediate Brain/UI hot-reload.
- **In-App Updater (`Hub → Controls`):** checks GitHub Releases, auto-detects installed edition (`sc`/`fd`, Setup/Portable), enforces HTTPS GitHub domains & `SHA256SUMS` verification, auto-backs up the profile, shuts down all 3 processes cleanly before launching Setup, and relaunches Capri automatically via `/LAUNCHAFTER`.

### Zero-LLM Fast Commands, Live Model Refresh & Security Hardening (`fast_commands.py`, `agent.py`, `config.py`, `policy.py`, `desktop.py`, `shell.py`)
- **Zero-LLM Fast Commands (~15 ms, 0 tokens):** local execution for unambiguous media, volume/brightness, window snapping, app open/close/focus (with typo-tolerant Russian/English alias resolution and Windows OEM stderr decoding), and avatar movement — still gated by `ToolPolicyEngine`, with seamless fallback to the LLM when an app/process isn't found locally.
- **Live Model Refresh (`↻`), Current Date Prompt & Gemini Fixes:** fetch live model lists from providers (safely using `.env` keys on matching HTTPS/loopback hosts), strip Google's `models/` prefix on Gemini refresh, recover cleanly from Gemini OpenAI-compat `HTTP 400` / `thought_signature` errors after tool calls, inject current local date/weekday into prompts, and harden `policy.py` rules (`223` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = **299/299 passed**).

## v0.7.2 (Reliable Provider Switching, Auto-Fill Settings & Groq/Local LLM Tool Stability)

A focused reliability and UX patch based on live multi-provider testing (**DeepSeek**, **Groq**, and **Custom / Local OpenAI-compatible 7B models**):

### Reliable Provider Switching & Smart Settings UI (`config.py`, `handlers_config.py`, `MainWindow.Settings.cs`, `App.xaml`)
- **Fixed Provider Revert Bug:** `config.yaml` is now the authoritative source of truth for `llm.provider` and `llm.model` (legacy `LLM_PROVIDER` / `LLM_MODEL` entries in `.env` no longer override saved UI changes and are cleaned up on LLM updates). Switching providers via `config.update` now reloads the newly selected provider's API key from `.env` instead of retaining the previous provider's key in memory.
- **Auto-Fill Base URL & Editable Model Dropdown:** selecting any provider in **Settings → LLM Core** (except `custom`) automatically fills its default **Base URL** and populates an editable **Model** dropdown (`IsEditable="True"`) with recommended models while still allowing any custom model name to be typed freely.

### Groq & Local/Custom LLM Stability (`capri/core/agent.py`)
- **Compact Intent-Matched Tool Schemas:** for **Groq** (tight free-tier 6k–8k ITPM limits) and **local/custom models** (`ollama`, `lmstudio`, `local`, `custom`), Capri sends a compact core + intent-matched subset of up to 16 tools (~700–1,050 tokens instead of ~6,500 tokens for all 67 schemas), eliminating `413 Request too large` errors on Groq and preventing context overload on 7B/8B local models.
- **Automatic `413` Fallback & Tool Loop Breaker:** added automatic retry without tools (or with trimmed history) on `413` / `context_length_exceeded`, plus a back-to-back repeated-tool loop breaker that forces clean final text synthesis (`166` Python · `47` C# · `18` Rust tests = **231/231 passed**).

## v0.7.1 (Inline Chat Image Previews, Hardened Vision AI & Streamlined 3-Tab Micro-HUD)

A focused UX, Vision, and reliability release refining `v0.7.0` based on live desktop testing: real inline screenshot previews inside chat bubbles, a removable thumbnail strip above the Micro-HUD & Cyberdeck composer, bare image & `.pdf`/`.docx`/`.xlsx` sends without canned prompt templates, hardened Gemini Vision AI (`x-goog-api-key` header, thinking-part filtering & multi-model fallback), side-first `Left`/`Right` Micro-HUD anchoring, and a cleaner 3-tab Micro-HUD (**Chat · Tasks · Controls**, `Ctrl+1..3`).

### Inline Image Previews, Bare Sends & Document Attachments (`ChatMediaTagParser.cs`, `QuickAskWindow`, `MainWindow`, `attachments.py`, `protocol.py`)
- **Inline Screenshots in Chat Bubbles:** sent images (`Snip`, `Ctrl+V`, Drag & Drop) render directly as rounded inline image previews inside both Micro-HUD and Cyberdeck bubbles instead of raw `[IMG: filename.png]` text, persisted under `%APPDATA%\Capri\media\` (with path-traversal protection and automatic purge on `Delete Chats` / `Full Reset`), and preserved across **Regenerate** and **Inline Edit**.
- **Removable Thumbnail Strip & Bare Sends:** added a live thumbnail strip with 1-click `×` removal right above the Micro-HUD input bar, removed canned `"Analyze the attached files"` prompt injection on bare image/file sends (`brain_ipc.v1` schema + `protocol.py`), and enabled native `.pdf` / `.docx` / `.xlsx` text extraction for composer attachments.

### Hardened Gemini Vision & Streamlined 3-Tab Micro-HUD (`screen.py`, `BubbleAnchorLayout.cs`, `QuickAskWindow.xaml`)
- **Hardened Gemini Vision (`capri/tools/screen.py`):** moved `GEMINI_API_KEY` to the `x-goog-api-key` header, skipped internal `thought` parts on Gemini 2.5/3.x models, localized optical-sensor prompts (`RU`/`EN`), extended timeout to `25s`, and added automatic model fallback (`configured → gemini-2.5-flash → gemini-2.5-flash-lite → gemini-2.0-flash`).
- **3-Tab Micro-HUD & Side-First Anchoring:** retired the redundant Quick Actions tab (`Chat · Tasks · Controls`), prioritized `Left`/`Right` placement beside Capri over above-head placement, restored clip-safe hover/press scale animations across all HUD & `Stop` buttons, fixed modal `RegionCaptureWindow` transparency capture, and surfaced proactive notices cleanly when Tethered Cyberdeck is open (`165` Python · `47` C# · `18` Rust tests = **230/230 passed**).

## v0.7.0 (Avatar-First Micro-HUD & Tethered Cyberdeck Projection)

A landmark UX overhaul putting Capri's living desktop avatar at the center of everyday interaction: a unified 4-tab **Capri Micro-HUD** (**Chat · Tasks · Actions · Controls**), a **Tethered Cyberdeck** projection with a directional neon tail and `Micro ↔ Full` switching, subtle Rust `nudge` micro-reactions, and atomic `move_file(overwrite=True)` safety.

### Avatar-First 4-Tab Micro-HUD (`QuickAskWindow.xaml`, `QuickAskWindow.Panels.cs`, `BubbleAnchorLayout.cs`)
- **4 Chamfered HUD Tabs (`Ctrl+1..4`):** **Chat** (live multi-turn mini-feed synced 1:1 with the active Cyberdeck session, native Markdown & code cards, streaming & `Stop`), **Tasks** (inline To-Do + quick preset reminders sharing the organizer mutex with zero double-reload), **Actions** (context-aware Quick Actions integrated directly inside Micro-HUD, retiring the separate `QuickActionsWindow`), and **Controls** (Companion Mode, Focus Timer, `TTS`, `WAKE`, `Game Mode`, `To Window / Home`).
- **Unified Shell-Level Toast Banner (`HudToastBanner`):** visible across all 4 tabs above the scroll fold with dynamic viewport height reservation (`UpdateScrollViewportBudgets`) and auto-hide, delivering reminders, proactive messages, and honest offline/error statuses.
- **Rock-Solid Anchoring:** dynamic `ComputeMaxHudHeight` capping on small/high-DPI displays, sticky `preferredPlacement` + `_isAnchoring` reentrancy guards eliminating `Above ↔ Left` `TailSide` layout oscillation, and full tab/draft preservation across avatar moves.

### Tethered Cyberdeck Projection & Living Avatar Sync (`MainWindow.xaml/.cs`, `ChamferedBorder.cs`, `protocol.rs`, `renderer.rs`)
- **Tethered Projection (`Micro ↔ Full`):** removed standalone `DragMove` and `— / □` chrome from Cyberdeck, added a directional neon projection tail (`TailOffsetRatio="0.66"`) pointing straight at Capri, bound Cyberdeck to hide/re-anchor automatically whenever Capri moves across windows or monitors, and added 1-click `Micro ↔ Full` switching preserving the active workspace.
- **Subtle Rust `nudge` Micro-Reaction:** non-destructive holographic squash & aura pulse when interacting with Micro-HUD (respecting `Reduced Motion`, `Game Mode`, and `sleep`).
- **Atomic `move_file(overwrite=True)` Safety (`capri/tools/fs.py`):** atomic `os.replace` on same-volume overwrites and staged `.capri_bak_*.tmp` backup with full rollback on cross-drive copy failures (`160` Python · `50` C# · `18` Rust tests = **228/228 passed**).

## v0.6.0 (Daily Companion & 30-Second Onboarding)

A major usability and daily-productivity release modularizing the Python Brain & WPF host, adding a 30-second First-Run Onboarding Wizard, introducing everyday Windows 11 companion tools (reminders, To-Do, clipboard, safe Recycle Bin file sorting, audio/brightness/power controls, background watchers, and `.pdf`/`.docx`/`.xlsx` readers), adding a symmetric 2×2 Capabilities Overview & compact Organizer inside **Hub**, and shipping a separate context-aware **Quick Actions** HUD palette.

### Stage 0 — Codebase Modularization
- Split `desktop/Capri.Desktop/MainWindow.xaml.cs` into `MainWindowModels.cs` + 6 focused partial files (`Chat`, `Sessions`, `Voice`, `Settings`, `Hub`, `Memory`).
- Split `capri/brain/service.py` into 5 Zero-Qt handler mixins (`handlers_chat.py`, `handlers_sessions.py`, `handlers_config.py`, `handlers_memory.py`, `handlers_voice.py`).

### Stage 1 — Everyday Windows 11 Utilities & PolicyEngine
- **Persistent Organizer (`capri/core/organizer.py`, `capri/tools/organizer.py`):** SQLite-backed one-shot & recurring reminders/alarms (proactively surfaced by `living_loop.py` via Speech Island) plus quick notes & To-Do items.
- **Policy-Gated Clipboard (`capri/tools/clipboard.py`):** Win32 `CF_UNICODETEXT` read/write gated via `PolicyEngine` (`deny` in `SAFE`, `ask` in `ASK`, `allow` in `TRUSTED`).
- **Safe File Organization (`capri/tools/fs.py`):** `move_file`, `create_zip_archive` (skipping `AppExecLink` reparse points), and `trash_file` strictly verified to move items to the Windows Recycle Bin (`_verify_recycle_bin_safe_win32` checking `DRIVE_FIXED`, `NoRecycleFiles`, `NukeOnDelete`, and `MaxCapacity`, with exact symlink/mount-point guards).
- **Windows Controls & Ranked App Discovery (`capri/tools/win_controls.py`, `capri/tools/desktop.py`):** WMI screen brightness, Core Audio output switching (`pycaw` + `IPolicyConfig`), sleep/shutdown timers, thread-safe background `EventWatcherRegistry` (downloads, file readiness, process exit), and ranked Start Menu `.lnk` shortcut discovery.
- **Document Readers (`capri/core/doc_reader.py`):** stdlib XML `.docx`/`.xlsx` readers with native Expat DTD/entity blocking and `.pdf` extraction via `pypdf` (32 MB cap).

### Stage 2 — 30-Second Onboarding Wizard, Capabilities & Hub Organizer
- **Brain RPCs (`capri/brain/handlers_v06.py`, `brain_ipc.v1`):** added `onboarding.probe`, `onboarding.verify` (SSRF/DNS-hardened with strict stored-secret isolation and zero secret echo), `capabilities.snapshot`, `organizer.snapshot`, and `organizer.mutate` (strict ID-only mutations and real To-Do inversion).
- **First-Run Wizard (`OnboardingWizardWindow`):** Capri HUD wizard with live RU/EN toggle, 1-click Ollama/LM Studio detection, BYOK cloud provider presets synced 1:1 with `PROVIDER_DEFAULTS`, live connection verification, busy/close guards, and smart auto-skip for already-configured users.
- **Control Hub, Tasks Tab & HUD Polish (`MainWindow.Hub.cs`, `App.xaml`, `HudChimePlayer.cs`):** dedicated **Tasks & Reminders** left-rail tab with human time/repeat presets, zero-scroll 2-tab **Control Hub** (*Controls* | symmetric 2×2 *Capabilities* with plain-language descriptions and clickable `SETUP →` links), chamfered segmented HUD tabs with 60 FPS hover animations, calm Midnight Graphite + Muted Capricorn Rose/Mint palette across all 7 WPF windows, and a synthesized two-tone holographic reminder chime (`E5 → B5`) with localized TTS voice readout.

### Stage 3 — Context-Aware `Quick Actions` HUD Palette
- **Foreground Window Classifier (`QuickActionModels.cs`, `ForegroundWindowNative.cs`):** classifies the active external Windows 11 window into **Code / Terminal**, **Browser**, **Documents**, **Game / Media**, or **Desktop** without losing focus when clicking Capri's avatar or tray.
- **Separate `QuickActionsWindow` Palette:** 1-click contextual actions (debug/explain clipboard, snip & analyze, summarize/translate, save clipboard to To-Do, 25m Focus Timer, 15m reminder, Game Mode toggle) accessible from the avatar RMB menu, system tray, and Quick Ask header (`160` Python · `48` C# · `18` Rust tests total).

## v0.5.3 (Living Conflict Emotion Engine & Sharp Capricorn Persona)

A focused behavioral and emotional accuracy patch fixing emotion/trust desynchronization under provocation and sharpening Capri's Project Capricorn persona so she bites back authentically instead of reciting passive corporate boundary scripts.

### Emotion Engine Fixes (`capri/core/emotions.py`)
- **Enforced `mood="annoyed"` / `RUDE` consistency:** when the LLM sets `mood: "annoyed"` (confidence ≥ 0.6) or the user message matches hostile/provocative patterns (`HARD_RUDE_RE` / `TOXIC_PROVOCATION_RE`), `apply_appraisal()` guarantees `category="RUDE"`, nonzero irritation gain, and trust reduction — eliminating `ANNOYED` at `0/100` irritation.
- **Provocation fallback & trust-gain lock:** added `TOXIC_PROVOCATION_RE` (RU & EN mockery/taunts), scaled sustained hostility (`negative_streak >= 3` up to `+22` irritation / `-6` trust), and blocked passive `+1` trust drift while `mood == "annoyed"` or `irritation >= 20`.
- **Tiered anger directives:** `get_prompt_context()` distinguishes sharp pushback (`irritation < 50`) from full Project Capricorn venom (`irritation >= 50` or `trust < 0`).

### Conflict Persona Overhaul (`capri/core/prompts.py`)
- **Authentic Project Capricorn gestalt voice (RU & EN):** removed passive "set boundaries" phrasing that triggered HR-style lectures, added Bad→Good conflict examples, and tightened `<appraisal>` rules for `RUDE`.
- **Expanded unit tests (`tests/test_emotions.py`):** added tests for `annoyed`-with-zero-deltas consistency, sustained provocation escalation, and blocked trust drift (`137` Python tests total).

## v0.5.2 (Capri HUD UI, Docked Cyberdeck & Smooth Avatar Controls)

A visual and UX overhaul unifying the speech bubble, Cyberdeck, approval dialog, and quick menu under a sharp chamfered cyberpunk HUD design system, docking Cyberdeck cleanly beside Capri, and polishing avatar interaction.

### Capri HUD Design System & Speech Island
- **Vector `ChamferedBorder` control (`Controls/ChamferedBorder.cs`):** renders crisp 45° chamfered corners, `#8B5CF6 → #FF2A6D` neon offset edges, optional speech tails, and exact geometric child clipping so highlights never bleed past frame edges.
- **Redesigned HUD Speech Island (`QuickAskWindow`):** dynamic directional tail pointing toward Capri (`Above` / `Left` / `Right` / `Below`), `#00F5A0` status badge (`READY` / `SYNC` / `REC`), vertical neon accent rule, Markdown code cards, and aligned 60 FPS animated HUD controls.
- **Cyberdeck, `ApprovalDialog` & Quick Menu HUD parity:** tactical dot-grid backdrop, neon offset edges on chat bubbles, `Composer Bar`, and `Companion` card, left-rail active indicator, and unified typography (`10.5–11 pt` minimum labels for crisp Windows DPI scaling).

### Docked Cyberdeck, Unified Surface State & Compact Controls
- **Docked HUD Cyberdeck (`CyberdeckDockLayout`):** frameless chamfered Cyberdeck opens smoothly beside Capri with mixed-DPI multi-monitor clamping (`6` unit tests in `CyberdeckDockLayoutTests`), monitor-aware expand/restore (`ToggleExpandedLayout`), and smart avatar parking that respects `Pinned`, `Peek`, and auto/manual `Game Mode` directly in Rust.
- **Unified surface state (`Hidden` / `QuickAsk` / `DockedCyberdeck`):** opening one surface cleanly dismisses others; `Esc` cancels active inline editing or open dropdowns first and otherwise hides Cyberdeck without quitting Capri or resetting the chat.
- **Compact 5-action RMB quick menu & 1-click tray:** streamlined `AvatarContextMenuWindow` (`Cyberdeck`, `To Window` / `Home`, `Pin Here`, `Game Mode`, `Quit`) with smooth 60 FPS animations; single LMB click on the system tray icon opens the Docked Cyberdeck.
- **Smooth LMB avatar tap (`win32_overlay.rs`):** delayed `begin_grab` past a `5 px` drag threshold so normal LMB taps never trigger grab twitching while preserving drag/throw and `Shift` pin.

## v0.5.1 (Native RU/EN Persona Overhaul, Smart Chat Titles & ApprovalDialog Polish)

A focused quality and personality release rebuilding Capri's system prompt into lean native Russian and English versions, adding smart topic auto-titling and inline chat renaming, and hardening the `ApprovalDialog` and keyboard focus visuals.

### Native Bilingual Persona & Prompt Overhaul
- **Separate native RU & EN prompts (`capri/core/prompts.py`, ~1430–1460 tokens each):** leaner, sharper Project Capricorn personality with Bad→Good tone contrasts, strict anti-coach / anti-cliché rules, and a morphological Russian feminine gender lock (`-ла` verbs + recency anchor) eliminating masculine drift.
- **Automatic per-turn language selection (`capri/core/agent.py`):** English user messages automatically run on the native English prompt (even in Russian UI) and Russian messages run on the native Russian prompt; `<situational_context>` no longer causes hallucinated tasks from background window titles on simple greetings.

### Smart Chat Titles, Inline Rename & Full Reset Hygiene
- **Smart topic auto-titling:** captures `chat_title` from `<appraisal>` on both direct and tool-calling turns, with a clean greeting-stripping fallback that preserves localized placeholders (`New Chat` / `Новый чат`).
- **Inline sidebar chat renaming (`session.rename`):** added `session.rename` to `brain_ipc.v1.schema.json`, `protocol.py`, `service.py`, `BrainIpcClient`, and Cyberdeck's `SessionListBox` (vector pencil button + double-click inline `CapriDarkTextBox` with `Enter`/`Esc` and concurrency guards).
- **Complete Full Reset:** `companion.reset(scope="full")` now also clears `initiative_engine` (`history`, `pending_proposals`, `last_initiative_time`) on disk.

### ApprovalDialog & Cyberdeck UI Polish
- **Native WPF inline Markdown rendering (`MarkdownInlineParser` + `MarkdownText`):** renders `**bold**`, `*italic*`, `` `inline code` ``, `~~strikethrough~~`, and `•` bullets natively inside Cyberdeck chat bubbles with zero WebView overhead and no raw asterisks.
- **Pinned `ApprovalDialog` footer:** switched payload card to `Height="*"` with bounded `ScrollViewer` on `ReasonText` and shell command deduplication so long `run_bash` commands never push `Deny` / `Allow Once` off-screen.
- **Clean keyboard focus rings & modal animations:** replaced WPF's default dashed focus rectangle (`FocusVisualStyle="{x:Null}"`) with rounded `IsKeyboardFocused` borders across all `App.xaml` and `ApprovalDialog.xaml` buttons, plus 60 FPS button scale and modal fade-in animations.

## v0.5.0 (Zero-Qt Core, Chat Message Management & Continuous Wake-Word Voice)

A major foundation and usability release completing the transition to a 100% Zero-Qt Python Brain, introducing full chat message controls across SQLite and Cyberdeck, shipping verified continuous Wake-Word voice with a live local/cloud microphone indicator, and polishing Cyberdeck UI animations and avatar visor, lip-sync, and speech-bubble behavior.

### Chat Message Management & Cyberdeck Polish
- **Vector icon hover actions & smart chat titles:** Copy (with green checkmark feedback), inline Edit & Resend (`Enter` / `Shift+Enter` / `Esc`), Regenerate reply, Rewind session to a selected message (non-inclusive), and Delete turn directly from any chat bubble with localized tooltips, plus smart topic auto-titling on the first turn and inline chat renaming (`session.rename`) in the sidebar.
- **Synced SQLite & Brain IPC `v1`:** new `session.delete_turn` and `session.rewind` RPCs with cross-session/soft-delete guards, atomic FTS5 & compaction consistency, `agent.resume_session` reload, and unified `is_busy()` (`chat_busy`) concurrency protection across `session.create` / `load` / `delete` / `delete_turn` / `rewind`.
- **Resilient & responsive WPF UI:** pinned `turn_session_id` during streaming, `_isHistoryMutationInFlight` reentrancy lock, dark disabled controls during active turns or mutations, empty draft chat reuse (no duplicate blank chats), smooth 60 FPS button/list/section micro-animations, prompt restoration into `InputBox` if resend fails after rewind, and `turn_id` stamping for cancelled turns.

### Continuous Wake-Word Voice, Verified Vosk Downloader & Mic Indicator
- **Continuous listening (`voice.start`, `mode="continuous"`):** offline Wake-Word detection (`WAKE ON/OFF` toggle in Cyberdeck header) with `vosk_model_missing` / `wake_disabled` guards, `cancel_event`-safe start/stop lifecycle locking, multi-reason pause tracking (`tts` vs `ptt` vs `stopped`), and automatic stop when Wake-Word is disabled in Settings.
- **Hardened on-demand Vosk downloader (`voice.model_download`):** allowlisted `SUPPORTED_VOSK_MODELS`, strict per-hop HTTPS-only redirect handler, mandatory SHA-256 verification (fail-closed on missing/mismatched checksum), archive size cap, Zip Slip protection, single-flight progress throttling strictly inside `%APPDATA%\Capri\models\`, and clean cancellation on disconnect/shutdown.
- **Live microphone indicator (`MicIndicatorPill`):** displays active mic state and processing origin (`MIC · LOCAL`, `LISTENING · LOCAL`, `STT · LOCAL` vs `STT · CLOUD`, `VOSK N%`) for both PTT and Continuous Wake-Word, with busy-chat `wake_ready` drafts preserved in `InputBox`.

### Zero-Qt Core, Avatar Emotions, Lip-Sync & Speech Bubble
- **100% Zero-Qt Python codebase:** removed legacy `PySide6` dependency, 20 legacy `capri/ui/*` modules, unused `capri/assets/sprites/*` & `3d/*` & `icons/*` packs, and obsolete scripts (`-24,429` lines net); updated `ASSETS_NOTICE.md`, `CONTRIBUTING.md`, `capri_brain.spec`, and `doctor` diagnostics.
- **Visor, mouth & speech-bubble polish:** fixed furrowed upper eyelids lingering after `sarcastic` replies, unified vector speaking mouth across `idle` and `perch` with natural silent pauses, sanitized/clamped avatar speech bubbles inside visible screen bounds, and aligned upper-screen window perch teleports.

## v0.4.2 (Original Capri 2D Avatar Model, Live Visor Eyes & Cyberdeck Tool/Approval Polish)

A visual and UX milestone replacing the primary desktop avatar (`sprites_v2`) with an original digital-construct character model, live visor eye tracking, smooth 2D limb animations, and redesigned Cyberdeck tool cards and tool approval modal.

### Original Capri 2D Avatar & Live Animations
- **Original `capri-win` digital-construct model (`capri/assets/sprites_v2/`):** brand-new crimson-magenta/mint/obsidian sprite pack (`230×368` silhouette on a `316×450` canvas) with electric-violet graphic offset rim, luminous hair-crown sparkle, and independently levitating leg shards.
- **Live2D-style 2-joint limb rigging:** organic continuous motion across `idle` (breathing, floating torso/arms, calibrated leg-shard orbits), dedicated 16-frame `drag` loop (dangling sway while carried), `perch` / `perch_music` (dangling legs seated flush on window titlebars), `dance`, `sleep`, and `glitch`.
- **Live cursor-tracking glowing visor eyes:** dynamic cyan-glow visor pupils in Rust Win32 (`renderer.rs`) that follow the mouse cursor smoothly, perform subtle autonomous micro-glances, blink naturally, and stay crisp and open while speaking or happy.
- **Smooth continuous physics & glitch fixes:**
  - Monotonic `anim_time: f64` eliminates the ~2.2-second breathing wrap snap-back.
  - Perched glitch now glitches in-place on window titlebars instead of snapping momentarily to standing.
  - Centered ground aura under symmetric feet, poll-rate-independent drag tilt (60..1000 Hz), and proper custom drop-in PNG priority over bundled `poses.json`.

### Cyberdeck UI, Tool Cards & Approval Modal
- **Redesigned frameless cyberpunk `ApprovalDialog`:** dark Crimson Graphite modal with clean command/arguments view, `Enter` (Allow Once) / `Esc` (Deny) shortcuts, hidden non-applicable `Allow Session` button for shell/write/kill/destructive calls, and an explicit callout explaining why dangerous actions still confirm in `TRUSTED` mode.
- **Compact ordered collapsible tool pills:** merged redundant start + result tool boxes into a single expandable pill strictly placed *before* Capri's reply (with empty reply bubbles hidden until text streams).
- **Left chat sidebar fix:** disabled horizontal scroll overflow on `SessionListBox` so session titles truncate cleanly with ellipsis and never clip past the border.
- **Direct avatar pose control:** updated system prompt guidance so pose requests call `capri_self_control` directly instead of running shell searches.
- **CI stability:** hardened Windows Named Pipe readiness retries in `tests/test_rust_avatar_win_e2e_ipc.py`.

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
