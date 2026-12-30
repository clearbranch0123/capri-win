# CAPRI-WIN // Roadmap (v0.9.1 – v1.0.0)

This roadmap outlines the evolution of **Capri for Windows 11** from the `v0.9.1` baseline into a dependable daily desktop companion. All releases remain **free**; source code stays under the **MIT License**, while bundled original fan-project character assets (`capri/assets/`) remain strictly noncommercial (see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md)).

## Current Baseline (`v0.9.1`)
- **Dark Inno Setup 6, Decluttered Settings + Vision Picker, Token Optimization & Security Hardening (`v0.9.1`):** native Windows 11 dark-mode Inno Setup 6 (`WizardStyle=modern dynamic`), cleaner Welcome/Finish flow & minimal emblem, decluttered Voice/Vision/Host Settings tabs with collapsible **Advanced (Host)** section, curated editable **Vision model picker** (`gemini-3.5-flash-lite` + filtered `↻`), multi-turn stale tool-output compaction, persisted Taint Guard restoration across restarts/compacted sessions, PNG IHDR pixel-bomb limits in C# & Rust with corrupt-PNG fallback, pinned SHA-256 verification for Piper TTS runtime & RU/EN models, and auto-create GitHub Release in `release.yml` (`238` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = `316/316` tests).
- **Offline Piper TTS, Avatar Skins Manager, Visual MCP Manager, API Keys Manager & Security Hardening (`v0.9.0`):** local CPU neural **Piper TTS** (RU & EN) with 1-click HTTPS-allowlisted downloader, custom `.zip` **Avatar Skins** manager with live Rust switching (supporting nested ZIPs, 1-frame static PNGs & safe fallback), **Visual MCP Manager** (`Hub → MCP`) with live status badges & hot-reload, dedicated **API Keys Manager** with masked tails & provider Get Key links, session-scoped **prompt-injection taint guard** in `ToolPolicyEngine`, `read_clipboard` always `ask`, Stitch Terminal Inno Setup branding, and `tag == GITHUB_SHA` release check (`235` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = `313/313` tests).
- **Avatar Drag & Drop, Build Provenance, Quiet Update Badge, Check-Ins UI & Markdown Export (`v0.8.2`):** drop local files straight onto the 2D avatar (strictly local drive paths, blocking UNC/symlinks), GitHub Actions Sigstore Build Provenance attestations (`actions/attest-build-provenance@v2`), silent 24-hour update check with Hub indicator dot, **Care check-ins** toggle & **Edit `check_ins.md`** button in Settings, and `↓ .md` chat export in Micro-HUD (`229` Python + `2` Rust E2E IPC + `57` C# + `18` Rust = `306/306` tests).
- **Live Avatar Sizing, Procedural UI SFX, Animated Micro-HUD & Editable Care Check-Ins (`v0.8.1`):** razor-sharp `75% / 100% / 125%` live avatar scaling with native 1:1 sprite decoding & proportionally scaled visuals/physics/hitboxes, GC-safe unmanaged-memory procedural UI hover ticks & voice chimes with toggle, smooth animated Micro-HUD delete & live Edit/Regenerate streaming, mixed-DPI avatar context menu, and editable local `%APPDATA%\Capri\check_ins.md` Care Check-Ins integrated into Profile Backup & Restore (`229` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = `305/305` tests).
- **Stitch Terminal UI, Redesigned 2D Avatar, Profile Backup, In-App Updater & Zero-LLM Fast Commands (`v0.8.0`):** unified 4-tab Cyberdeck (**Tasks · Hub · Memory · Settings**), compact Micro-HUD (`436×336`/`500px`) with hover-animated message controls, minimal non-overlapping RMB avatar menu, redesigned 2D Capri sprites & smoother physics, online SQLite (`sessions.db` + `organizer.db`) Profile Backup & Restore with opt-in allowlisted `.env`, SHA-256 verified In-App Updater with `/LAUNCHAFTER` relaunch, Zero-LLM Fast Commands with hybrid LLM fallback, live `↻` model refresh, and Gemini OpenAI-compat fixes (`223` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = `299/299` tests).
- **Avatar-First 3-Tab Micro-HUD, Inline Image Previews & Tethered Cyberdeck (`v0.7.0` / `v0.7.1`):** streamlined 3-tab **Capri Micro-HUD** (**Chat · Tasks · Controls**, `Ctrl+1..3`) docked strictly `Left`/`Right` beside Capri with live synced multi-turn chat feed, real inline screenshot previews inside chat bubbles + removable thumbnail strip above input, bare image & native `.pdf`/`.docx`/`.xlsx` sends, hardened Gemini Vision AI (`x-goog-api-key` + multi-model fallback), inline To-Do & preset reminders, 1-screen companion controls, shell-level toast banner, subtle Rust `nudge` micro-reactions, and a **Tethered Cyberdeck** projection with directional neon tail and `Micro ↔ Full` toggle (`166` Python · `47` C# · `18` Rust tests).
- **Daily Companion & 30-Second Onboarding (`v0.6.0`):** modularized WPF & Brain codebase, 30-second First-Run Onboarding Wizard (1-click Ollama/LM Studio detection + BYOK cloud providers with SSRF-hardened live verification), dedicated **Tasks & Reminders** tab (SQLite organizer + holographic reminder chime + TTS readout), zero-scroll 2-tab **Hub** (*Controls* | symmetric 2×2 *Capabilities* with clickable `SETUP →` shortcuts), context-aware `Quick Actions` HUD palette (Code/Terminal, Browser, Documents, Game/Media, Desktop), policy-gated clipboard, Recycle Bin–verified file management, Windows Core Audio/brightness/power controls, ranked `.lnk` discovery, background event watchers, and `.pdf`/`.docx`/`.xlsx` readers (`160` Python · `48` C# · `18` Rust tests).
- **Living Conflict Emotion Engine (`v0.5.3`):** consistent `annoyed`/`RUDE` irritation & trust dynamics (`TOXIC_PROVOCATION_RE`, blocked trust drift during conflict, tiered anger prompts) and sharp Project Capricorn gestalt pushback in RU & EN without passive HR clichés.
- **Capri HUD UI & Docked Cyberdeck (`v0.5.2`):** vector `ChamferedBorder` HUD frames with `#8B5CF6 → #FF2A6D` neon offset edges, redesigned speech island with dynamic directional tail and `#00F5A0` status badge, frameless docked Cyberdeck with mixed-DPI multi-monitor clamping (`CyberdeckDockLayout`) and smart avatar parking, unified `Hidden` / `QuickAsk` / `DockedCyberdeck` state, compact 5-action RMB quick menu + 1-click tray open, and smooth `5 px` LMB tap/drag threshold in Rust.
- **Native bilingual persona (`v0.5.1`):** separate compact Russian & English system prompts (~1430–1460 tokens each) with Project Capricorn voice, Bad→Good tone contrasts, strict Russian feminine grammar lock, and automatic per-turn language selection.
- **Zero-Qt Core & Chat Controls (`v0.5.0` / `v0.5.1`):** 100% Zero-Qt Python Brain, native WPF inline Markdown rendering (`**bold**`, `*italic*`, `` `code` ``, `~~strike~~`, `•` bullets), full chat message management (copy / inline edit & resend / regenerate / rewind / delete turn), smart topic auto-titling, inline dark sidebar chat renaming (`session.rename`), continuous offline Wake-Word voice with verified on-demand Vosk downloader (`~44 MB`, HTTPS-only + SHA-256), and live local/cloud microphone indicator.
- **Avatar & Cyberdeck UI:** original 2D digital-construct Capri model (`capri/assets/sprites_v2/*`), native-scale 60 FPS sprite rendering, unified speaking mouth lip-sync, pinned & animated `ApprovalDialog`, rounded keyboard focus rings, and 3-process architecture (**.NET 10 WPF**, **Zero-Qt Python Brain**, **Native Rust Win32 2D Avatar**) over owner-only Windows Named Pipes (`v1`) with full EN/RU parity.

---

## `v0.5.3` — Completed (Living Conflict Emotion Engine & Sharp Capricorn Persona)
- **Emotion/trust consistency (`emotions.py`):** enforced `RUDE` irritation/trust updates whenever `mood="annoyed"` or hostile provocations match (`HARD_RUDE_RE` / `TOXIC_PROVOCATION_RE`), blocked passive `+1` trust drift while annoyed, and added two-tier anger directives.
- **Sharp conflict persona (`prompts.py`):** replaced passive "boundary" wording with authentic Project Capricorn gestalt pushback and Bad→Good conflict examples in RU & EN (`137` Python tests).

## `v0.5.2` — Completed (Capri HUD UI, Docked Cyberdeck & Smooth Avatar Controls)
- **Vector Capri HUD Design System (`ChamferedBorder`):** 45° chamfered corners, neon offset edges, tactical dot-grid backdrop, redesigned speech island with directional tail & Markdown code cards, and unified HUD styling across Cyberdeck, `ApprovalDialog`, and quick menu.
- **Docked HUD Cyberdeck & Unified Surface State:** frameless Cyberdeck docks beside Capri across mixed-DPI multi-monitor setups (`CyberdeckDockLayout`), parks Capri beside the deck while respecting `Pinned`, `Peek`, and `Game Mode`, supports `Esc` quick-hide, and opens on a single LMB tray click.
- **Compact RMB Quick Menu & Rust Tap Fix:** streamlined 5-action quick menu with 60 FPS animations and delayed `begin_grab` past `5 px` so normal LMB taps never twitch the avatar.

## `v0.5.1` — Completed (Native RU/EN Persona, Inline Markdown & Chat Polish)
- **Native RU & EN system prompts (`prompts.py`, `agent.py`):** rebuilt Capri's persona into two lean native prompts with Bad→Good examples, anti-coach bans, Russian feminine morphology lock, automatic per-turn language selection, and expanded `persona_eval.py` checks.
- **Native WPF inline Markdown rendering:** parses `**bold**`, `*italic*`, `` `inline code` ``, `~~strikethrough~~`, and `•` bullets directly into crisp WPF `TextBlock` inlines with zero WebView overhead.
- **Smart chat titles & inline rename:** captures `chat_title` on direct and tool-calling turns, adds `session.rename` across `brain_ipc.v1` schema/fixtures/protocol/service/WPF with a dark inline editor, and clears `initiative_engine` on Full Reset.
- **`ApprovalDialog` & focus rings:** pinned footer (`Height="*"` command box), 60 FPS modal/button animations, and clean rounded `IsKeyboardFocused` borders across all buttons.

## `v0.5.0` — Completed (Living Voice, Chat Control & Clean Core)
- **Full chat message management** (Cyberdeck, SQLite `sessions.db`, and synced Quick Ask):
  - Edit & resend user messages (regenerating from that turn).
  - Regenerate Capri replies and copy any message in one click.
  - Delete individual messages and roll back the conversation to a selected turn.
  - Subtle hover-only action buttons to keep the feed uncluttered.
- **Continuous voice & microphone transparency:**
  - Continuous listening (`voice.start`, `mode="continuous"`) and Wake-Word support.
  - On-demand offline **Vosk** model downloader (~44 MB) with SHA-256 verification.
  - Clear live microphone indicator showing active listening state and local vs. cloud processing.
- **Emotion & lip-sync polish:**
  - Fix furrowed upper eyelids staying active in `sarcastic` mood after a reply ends.
  - Smoother emotional transitions, natural silent pauses in live lip-sync, and upper-screen perch teleport alignment.
- **Clean Zero-Qt codebase:**
  - Remove legacy PySide6 `capri/ui/*` modules, unused `capri/assets/sprites/*` and `capri/assets/3d/*`, old PyInstaller/Inno scripts, and `pyside6` dependency from `pyproject.toml`.

## `v0.6.0` — Completed (Daily Companion & 30-Second Onboarding)
- **Stage 0 — Codebase modularization:** split `desktop/Capri.Desktop/MainWindow.xaml.cs` into `MainWindowModels.cs` + 6 partial files (`Chat`, `Sessions`, `Voice`, `Settings`, `Hub`, `Memory`) and decomposed `capri/brain/service.py` into 5 Zero-Qt handler mixins.
- **Stage 1 — Everyday utility tools & PolicyEngine:** persistent SQLite reminders/alarms & notes/To-Do (`organizer.py`), Win32 clipboard (`clipboard.py`), safe `move_file`/`create_zip_archive`/Recycle Bin–verified `trash_file` (`fs.py`), Core Audio output switching, WMI brightness, sleep/shutdown timers & background watchers (`win_controls.py`), ranked Start Menu `.lnk` discovery (`desktop.py`), and `.pdf`/`.docx`/`.xlsx` readers (`doc_reader.py`).
- **Stage 2 — 30-Second First-Run Wizard, Dedicated Tasks Tab & 2-Tab Hub:** `OnboardingWizardWindow` with 1-click Ollama/LM Studio detection & SSRF-hardened `onboarding.verify`, dedicated `Tasks` tab (SQLite Reminders & To-Do with human presets, holographic chime & TTS), and zero-scroll 2-tab `Hub` (*Controls* | symmetric 2×2 `capabilities.snapshot` with clickable `SETUP →` links) (`handlers_v06.py`, `brain_ipc.v1` schema parity).
- **Stage 3 — Context-aware `Quick Actions` palette (retired in `v0.7.1`):** separate HUD palette (`QuickActionsWindow`) introduced in `v0.6.0` and later streamlined out in `v0.7.1` in favor of direct 3-tab Micro-HUD + inline `Snip`/screenshot chat.

## `v0.7.0` / `v0.7.1` — Completed (Avatar-First 3-Tab Micro-HUD, Inline Screenshots & Tethered Cyberdeck)
- **Streamlined 3-Tab Capri Micro-HUD & Inline Chat Images:** evolved `Quick Ask` into a side-anchored 3-tab **Micro-HUD** (`Chat · Tasks · Controls`, `Ctrl+1..3`) with live synced multi-turn chat feed, real inline screenshot cards inside bubbles + removable composer thumbnail strip, bare image & `.pdf`/`.docx`/`.xlsx` sends, inline To-Do & preset reminders, 1-screen companion controls, and a shell-level auto-hiding toast banner.
- **Tethered Cyberdeck Projection (`Micro ↔ Full`):** removed standalone window dragging and `— / □` chrome from Cyberdeck, added a directional neon projection tail (`ChamferedBorder.TailOffsetRatio=0.66`) pointing straight at Capri, bound Cyberdeck to hide/restore automatically when Capri moves across windows/monitors, and added 1-click `Micro ↔ Full` switching.
- **Vision, Stability & Security Polish:** hardened Gemini Vision (`x-goog-api-key`, `thought`-part filtering, multi-model fallback), added `media/` privacy purge on session/full reset, eliminated `TailSide` layout oscillation, added subtle Rust `nudge` micro-reactions, and hardened `move_file(overwrite=True)` with atomic `os.replace` and cross-drive rollback backup (`166` Python · `47` C# · `18` Rust tests).

## `v0.8.0` — Completed (Stitch Terminal Redesign, Backup, In-App Updater & Fast Commands)
- **Built-in SHA-256 verified updater (`Hub → Controls`):** checks `clearbranch0123/capri-win` GitHub Releases, picks the exact package (`sc` / `fd`, Setup / Portable), verifies `SHA256SUMS-vX.Y.Z.txt`, auto-backs up user data, cleanly shuts down all 3 processes, and launches Setup with `/LAUNCHAFTER`.
- **Profile Backup / Restore (`Memory`):** exports/imports `%APPDATA%\Capri` (`sessions.db`, `organizer.db`, memory, emotions, context, initiative, `desktop_v03.json`, scrubbed `config.yaml`) with an explicit opt-in toggle & allowlist filter for `.env` keys plus live Brain/UI hot-reload.
- **Stitch Terminal UI, Redesigned 2D Avatar & Zero-LLM Fast Commands:** 4-tab Cyberdeck, compact Micro-HUD with hover message controls, minimal RMB avatar menu, redesigned 2D sprites & calibrated physics, ~15 ms Zero-LLM Fast Commands with hybrid LLM fallback, and live `↻` model refresh.

## `v0.8.1` — Completed (Live Avatar Sizing, Procedural UI SFX, Animated Micro-HUD & Editable Care Check-Ins)
- **Razor-sharp live avatar sizing (`75% / 100% / 125%`):** direct native-scale sprite decoding (`SpriteStore::set_target_scale`), proportionally scaled aura/motes/rings/focus arc/glitch scanlines/hitbox/speech bubble/physics bounds, startup retry, and automatic re-sync on avatar restart.
- **Procedural UI SFX & Micro-HUD polish:** GC-safe unmanaged-memory hover ticks & voice chimes with a **UI sounds** toggle (`Settings → Interface & Host`), smooth 165 ms delete exit animation (re-entrancy & error-safe), live Edit/Regenerate streaming on turn 2+, mixed-DPI context menu positioning, and `ComboBox` dirty tracking.
- **Editable Care Check-Ins (`%APPDATA%\Capri\check_ins.md`):** Markdown-editable water/eyes/stretch/late-night reminders gated by Quiet/Focus/Game Mode/screen lock/active calls, live `ru ↔ en` default sync without overwriting user edits, UTF-8 BOM tolerance, warm avatar mood, and full Profile Backup & Restore inclusion (`305/305` tests).

## `v0.8.2` — Completed (Avatar Drag & Drop, Build Provenance, Quiet Update Badge, Check-Ins UI & Markdown Export)
- **Avatar Drag & Drop:** Win32 `WM_DROPFILES` support directly on the Rust 2D avatar (`avatar_drop_files`), hardened to local drive-rooted regular files (blocking UNC, `\??\`, and NTFS reparse points).
- **Distribution Trust & Daily Polish:** GitHub Actions Sigstore Build Provenance (`actions/attest-build-provenance@v2`), silent 24h update check with Hub indicator dot, **Care check-ins** toggle + **Edit `check_ins.md`** button in Settings, and `↓ .md` chat export in Micro-HUD (`306/306` tests).

## `v0.9.0` — Completed (Offline Piper TTS, Avatar Skins Manager, Visual MCP Manager, API Keys Manager & Security Hardening)
- **Offline Piper TTS (RU & EN):** local CPU neural TTS engine (`capri/voice/piper_tts.py`) with 1-click downloader in **Settings → Voice & Audio**, HTTPS allowlist, zip-bomb/symlink protection, atomic staging, and zero silent cloud fallback.
- **Avatar Skins / Sprite-Pack Manager:** live Rust skin switching (`%APPDATA%\Capri\skins\<id>\`), safe `.zip` import (nested folders, PNG magic checks, stale sprite cleanup, 1-frame static PNG support, graceful fallback on partial `manifest.json`) and template `.zip` export.
- **Visual MCP Manager (`Hub → MCP`) & API Keys Manager:** manage external MCP servers (master toggle, add/toggle/delete, live status badges, env redaction, hot-reload with rollback) and all `.env` API keys (grouped active/available list, masked `••••xxxx` tails, 1-click delete/replace, and provider Get Key links) directly in Cyberdeck.
- **Prompt-Injection Taint Guard & Stitch Installer:** cross-boundary taint escalation in `ToolPolicyEngine` (covering web/MCP/screen reads, quoted/piped shell commands, writes & clipboard), `read_clipboard` always `ask`, `DriveType.Network` + ancestor symlink checks on Drag & Drop, Stitch Terminal Inno Setup 6 branding, and `tag == GITHUB_SHA` CI verification (`313/313` tests).

## `v0.9.1` — Completed (Dark Inno Setup 6, Decluttered Settings + Vision Picker, Token Optimization & Security Polish)
- **Dark-Mode Inno Setup 6:** native Windows 11 Dark Mode (`WizardStyle=modern dynamic` via Inno Setup `6.6+`), Welcome banner flow, clean minimal `C` emblem, and removal of raw `ASSETS_NOTICE.md` / Start Menu folder steps.
- **Decluttered Settings & Filtered Vision Picker:** removed redundant API key inputs from **Voice & Audio** and **Vision & Companion** (linked cleanly to **API Keys Manager**), added a collapsible **Advanced (Host & System)** panel in **Interface & Host**, and upgraded **Vision model** to an editable dropdown (`gemini-3.5-flash-lite`, `gemini-3-flash`, `gemini-2.5-flash-lite`, `gemini-2.5-flash`) with filtered `↻` discovery (`?pageSize=1000`).
- **Token Optimization & Security Hardening:** multi-turn stale tool-output compaction with balanced untrusted XML tags, Taint Guard persistence across startup/resume/compacted sessions (`skip_compacted=False`), PNG `IHDR` pixel-bomb limits in C# & Rust with corrupt-PNG fallback, verified SHA-256 pinning for Piper TTS, and auto-create GitHub Release in `release.yml` (`316/316` tests).

## `v1.0.0` — Target: January 1, 2027 (Stable General Availability)
- **Clean-profile polish (`v0.9.x → v1.0.0`):** full end-to-end first-run verification on a fresh Windows 11 profile (Setup → Onboarding Wizard → Micro-HUD → Offline Piper TTS → Skins → MCP → API Keys Manager → In-App Updater).
- **Refreshed showcase & docs:** updated RU/EN screenshots and demo showcasing the complete `v1.0.0` Stitch Terminal UI, API Keys Manager, Offline Voice, Skins, and MCP Manager.
- **Contract stability & final audit:** frozen `v1` IPC, config, and backup schemas with backward-compatibility guarantees, cold-start & idle optimization, and final cross-stack security audit.

## Post-`1.0` Backlog
- **WinGet distribution:** official `winget` package manifest for one-command Windows 11 installation and upgrades alongside GitHub Releases.
- **Optional remote companion bridge (local LAN / Telegram):** strictly opt-in bridge to message Capri from your phone while your PC is running — routed through the same local Brain and `ToolPolicyEngine`, either directly over local LAN (zero external relays) or via your own Telegram bot token through the official Telegram Bot API (no Capri-hosted relay servers).

---

## Guiding Constraints
- Free & open-source core (MIT) with noncommercial fan-project assets (`ASSETS_NOTICE.md`).
- No unconfirmed destructive deletions outside the Recycle Bin, registry/system modifications, or sending external messages on the user's behalf.
- No bundled heavy ML runtimes (`llama.cpp` / CUDA DLLs) bloating the installer.
- Local-first privacy: chat history, memory, emotions, and API keys stay strictly in `%APPDATA%\Capri`.
