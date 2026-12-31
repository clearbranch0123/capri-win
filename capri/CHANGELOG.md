# CAPRI-WIN // CHANGELOG

🇬🇧 **English** · 🇷🇺 **[Русский](CHANGELOG.ru.md)**

## v1.0.0 (Stable General Availability — January 1, 2027)
- **Full-Stack Security & Policy Hardening:** hardened `open_app` against script interpreters & CLI flags, strict `git branch` allowlist, blocked `winget`/`sort.exe`/remote-host NTLMv2 bypasses, `<attachment_content untrusted="true">` framing + Taint Guard persistence, bounded ZIP reads in `doc_reader`, `.env` newline rejection, and `mcp.servers[*].env` backup scrubbing.
- **Runtime, Voice, WPF, Rust & Installer Polish:** Groq 429 OTPM `max_tokens` auto-retry, clean mid-tool error/abort history rollback, resilient `MemoryStore.load()`, reminder TTS wake-word & avatar `idle` cleanup, Micro-HUD `500px` expand fix, Rust corrupt-PNG bundled fallback & `slice_auto_sheet` OOM clamp, BOM-free `SHA256SUMS`, and Inno Setup `[InstallDelete]` (`239` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = `317/317` tests).

## v0.9.1 (Dark Inno Setup 6, Decluttered Settings + Vision Picker, Token Optimization & Security Polish)
- **Dark Inno Setup 6 & Decluttered Settings:** native Windows 11 Dark Mode installer (`WizardStyle=modern dynamic`), cleaner Welcome flow & emblem, decluttered Voice/Vision/Host Settings with collapsible **Advanced (Host)**, and curated editable **Vision model picker** (`gemini-3.5-flash-lite` + filtered `↻`).
- **Token Optimization & Security Polish:** stale completed-turn tool-output compaction with balanced untrusted XML tags, Taint Guard persistence across startup/resume/compacted turns, PNG `IHDR` pixel-bomb limits in C# & Rust with corrupt-PNG fallback, verified SHA-256 pinning for Piper TTS, and auto-create GitHub Release in `release.yml` (`238` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = `316/316` tests).

## v0.9.0 (Offline Piper TTS, Avatar Skins Manager, Visual MCP Manager, API Keys Manager & Security Hardening)
- **Offline Piper TTS & Skins Manager:** local CPU neural Piper TTS (RU/EN) with 1-click downloader, plus live Rust avatar skin switching (`%APPDATA%\Capri\skins\<id>\`) with safe `.zip` import (nested folders, 1-frame static PNGs, graceful partial-manifest fallback) and template export.
- **Visual MCP Manager, API Keys Manager & Security Hardening:** `Hub → MCP` live server management, dedicated **API Keys Manager** with masked tails & provider Get Key links, session-scoped prompt-injection taint guard in `ToolPolicyEngine`, `read_clipboard` always `ask`, Stitch Terminal Inno Setup 6 branding, and `tag == GITHUB_SHA` CI verification (`235` Python + `2` Rust E2E IPC + `58` C# + `18` Rust = `313/313` tests).

## v0.8.2 (Avatar Drag & Drop, Build Provenance Attestations, Quiet Auto-Update Badge, Care Check-Ins UI & Markdown Export)
- **Avatar Drag & Drop (`avatar_drop_files`):** drop local files directly onto the Rust 2D avatar to attach them in Micro-HUD (strictly drive-rooted local files; blocks UNC, `\??\`, and NTFS symlinks).
- **Build Provenance, Quiet 24h Update Badge, Care Check-Ins UI & Markdown Export:** Sigstore `actions/attest-build-provenance@v2` in `release.yml`, silent 24h update check with Hub dot badge, `companion.care_checkins_enabled` toggle + **Edit `check_ins.md`** button, and `↓ .md` chat export in Micro-HUD (`229` Python + `2` Rust E2E IPC + `57` C# + `18` Rust = `306/306` tests).

## v0.8.1 (Live Avatar Sizing, Procedural UI SFX, Animated Micro-HUD & Editable Care Check-Ins)
- **Razor-sharp live avatar sizing (`75% / 100% / 125%`):** direct native-scale sprite decoding, scaled aura/motes/rings/focus/hitbox/glitch/bubble/physics bounds, startup retry, and automatic re-sync on avatar restart.
- **Procedural UI SFX & Micro-HUD polish:** GC-safe unmanaged-memory hover ticks & voice chimes with a **UI sounds** toggle, smooth 165 ms delete exit animation (re-entrancy & error-safe), live Edit/Regenerate token streaming on turn 2+, and mixed-DPI multi-monitor context menu fixes.
- **Editable Care Check-Ins (`%APPDATA%\Capri\check_ins.md`):** Markdown-editable water/eyes/stretch/late-night reminders gated by Quiet/Focus/Game Mode/screen lock/calls, `ru ↔ en` default sync, UTF-8 BOM support, warm avatar mood, and Profile Backup & Restore inclusion (`229` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = `305/305` tests).

## v0.8.0 (Stitch Terminal Redesign, Redesigned 2D Avatar, Profile Backup, In-App Updater & Zero-LLM Fast Commands)
- **Unified Stitch Terminal UI:** 4-tab vertical Cyberdeck (**Tasks · Hub · Memory · Settings**; chat lives exclusively in the compact `436×336`/`500px` Micro-HUD), hover-animated message actions (`Copy/Edit/Regenerate/Rewind/Delete`), green `● SET` API-key badges, collapsible Reset Zone, and minimal non-overlapping RMB avatar menu.
- **Redesigned 2D Avatar & Physics:** refreshed Capri 2D sprites, retired procedural visor eyes and `dance` pose, mid-air catch without teleport, smooth landing slide, calibrated floor bounds & perch offset, and stricter shelf occlusion filtering.
- **Profile Backup & In-App Updater:** online SQLite (`sessions.db` + `organizer.db`) + profile `.capri-backup.zip` export/restore with opt-in allowlisted `.env`, and SHA-256 verified GitHub Releases updater with pre-update backup, clean 3-process shutdown, and `/LAUNCHAFTER` relaunch.
- **Zero-LLM Fast Commands & Multi-Provider Polish:** ~15 ms local commands (media, volume/brightness, windows, typo-tolerant app launch/close, avatar movement) with seamless LLM fallback, live `↻` model refresh, current date in system prompt, and Gemini OpenAI-compat `models/` + `HTTP 400` / `thought_signature` recovery (`223` Python + `2` Rust E2E IPC + `56` C# + `18` Rust = `299/299` tests).

## v0.7.2 (Reliable Provider Switching, Auto-Fill Settings & Groq/Local LLM Tool Stability)
- **Provider switching & Settings UX:** `config.yaml` now takes precedence over legacy `.env` `LLM_PROVIDER`/`LLM_MODEL` overrides, switching providers reloads the target provider's API key cleanly, and **Settings → LLM Core** auto-fills **Base URL** + offers an editable **Model** dropdown (`IsEditable="True"`) for every provider (except `custom`).
- **Groq & local/custom LLM stability:** compact intent-matched tool subsets (~700–1,050 tokens instead of ~6,500) prevent Groq `413 Request too large` errors and 7B/8B context overload, paired with automatic `413` fallback and a repeated-tool loop breaker (`166` Python · `47` C# · `18` Rust = `231/231` tests).

## v0.7.1 (Inline Chat Image Previews, Hardened Vision AI & Streamlined 3-Tab Micro-HUD)
- **Inline chat image previews & removable thumbnail strip:** sent screenshots render directly as images inside Micro-HUD & Cyberdeck bubbles (`%APPDATA%\Capri\media\`, purged on session/full reset, preserved across Regenerate/Edit), bare attachments send without canned template text, and `.pdf`/`.docx`/`.xlsx` extract natively in composer.
- **Hardened Gemini Vision & 3-tab side-anchored Micro-HUD:** `x-goog-api-key` header auth, Gemini 2.5/3.x `thought`-part filtering, multi-model fallback chain, streamlined 3-tab Micro-HUD (**Chat · Tasks · Controls**, `Ctrl+1..3`), and side-first `Left`/`Right` avatar anchoring (`165` Python · `47` C# · `18` Rust = `230/230` tests).

## v0.7.0 (Avatar-First Micro-HUD & Tethered Cyberdeck Projection)
- Unified 4-tab **Capri Micro-HUD** (**Chat · Tasks · Actions · Controls**, `Ctrl+1..4`) with live synced multi-turn chat feed, inline To-Do & preset reminders, integrated context-aware Quick Actions, 1-screen companion controls, and shell-level auto-hiding toast banner.
- **Tethered Cyberdeck Projection (`Micro ↔ Full`):** removed standalone `DragMove` / `— □` chrome, added directional neon projection tail pointing at Capri, automatic follow across avatar moves/monitors, and 1-click `Micro ↔ Full` switching.
- Subtle Rust `nudge` micro-reactions, oscillation-free sticky HUD anchoring, and atomic `move_file(overwrite=True)` with cross-drive rollback (`160` Python · `50` C# · `18` Rust tests).

## v0.6.0 (Daily Companion & 30-Second Onboarding)

- **Codebase modularization:** split `MainWindow.xaml.cs` into partial files and `capri/brain/service.py` into 5 Zero-Qt mixins.
- **Everyday Windows 11 utilities:** SQLite reminders/alarms & To-Do (`organizer.py`), policy-gated clipboard, Recycle Bin–verified `trash_file` + `move_file`/`create_zip_archive`, Core Audio output switching, WMI brightness, sleep/shutdown timers, ranked `.lnk` discovery, background event watchers, and `.pdf`/`.docx`/`.xlsx` document readers.
- **30-Second Onboarding Wizard & Control Hub:** 1-click Ollama/LM Studio auto-detect, SSRF-hardened `onboarding.verify`, symmetric 2×2 Capabilities Overview with clickable `SETUP →` shortcuts, and compact Hub Organizer UI.
- **Context-Aware `Quick Actions` Palette:** separate HUD palette tailored to the active foreground window (Code/Terminal, Browser, Documents, Game/Media, Desktop).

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
