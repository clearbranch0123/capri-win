# CAPRI-WIN v0.8.1 — Live Avatar Sizing, Procedural UI SFX, Animated Micro-HUD & Editable Care Check-Ins

> **Download the recommended all-in-one installer:** `Capri-Win-v0.8.1-sc-Setup.exe` (includes `.NET 10`, installs per-user without admin rights).
> **Lightweight option** (if `.NET 10 Desktop Runtime` is already installed): `Capri-Win-v0.8.1-fd-Setup.exe`. Portable `.zip` builds and `SHA256SUMS-v0.8.1.txt` are attached below.
> **Upgrading from `v0.8.0`?** You can update directly inside Capri via **Hub → Controls → Check** — or run the installer directly; all chats, memory, tasks, and API keys are preserved.

---

## What's New in `v0.8.1`

### 1. Razor-Sharp Live Avatar Sizing (`75% / 100% / 125%`)
- **Live Size Selector (`Settings → Interface & Host`):** resize Capri on the fly between **75%**, **100%**, and **125%**.
- **Native 1:1 Scale Decoding:** `SpriteStore::set_target_scale` decodes sprites directly from the `240×384` source sheets at the target scale — eliminating double-resampling blur at `125%`.
- **Proportional Visuals, Hitboxes & Physics:** ground aura, holographic motes, audio rings, Pomodoro focus arc, glitch scanlines, microphone indicator, speech bubble clamping, mid-air catch hitbox, window-perch offset, and locomotion bounds all scale cleanly with the avatar.
- **Reliable Startup & Restart Sync:** avatar config sync retries cleanly on startup and automatically re-applies your saved size/layer/physics if the avatar process restarts.

### 2. Subtle Procedural UI Sounds & Micro-HUD Polish
- **Zero-Asset Procedural SFX (`Settings → Interface & Host → UI sounds`):** soft, non-intrusive hover ticks on buttons/tabs and subtle voice listening start/stop chimes synthesized once in unmanaged memory (`Marshal.AllocHGlobal` for GC-safe async Win32 playback) — with scrollbar `RepeatButton`s excluded and a single checkbox to mute anytime.
- **Smooth Animated Message Delete:** clicking `×` on a Micro-HUD message plays a smooth 165 ms fade + slide + scale-out animation, guarded against double-clicks and restoring cleanly if deletion is skipped or fails.
- **Live Edit & Regenerate Streaming:** editing or regenerating a turn in Micro-HUD now streams Capri's reply token-by-token even on turn 2+ after rewind.
- **Mixed-DPI Multi-Monitor Context Menu:** fixed `avoidRect` and menu size calculations in the avatar right-click menu across monitors with different DPI scaling, and added `ComboBox` `SelectionChanged` dirty tracking in Settings.

### 3. Editable Care Check-Ins (`%APPDATA%\Capri\check_ins.md`)
- **Customizable Wellbeing Reminders:** gentle, non-spammy reminders for **Water**, **Eyes (20-20-20)**, **Stretch**, and **Late Night** stored locally in `%APPDATA%\Capri\check_ins.md`. Edit any bullet line to change what Capri says, or clear a section to silence it completely.
- **Smart Awareness & Backup:** automatically respects **Quiet / Focus** modes, **Game Mode**, **locked screens**, and **active calls**; switches unmodified default templates cleanly on `ru ↔ en` language change without touching user edits; tolerates Notepad UTF-8 BOM; sets avatar mood to `warm`; and is included in **Profile Backup & Restore**.

---

## Verification (`v0.8.1`)
- **Python test suite:** `229 passed` (+ `2` live Rust Win32 E2E IPC tests)
- **C# .NET 10 Release build & tests:** `0 warnings`, `0 errors`, `56 passed`
- **Rust Avatar tests & Clippy:** `18 passed`, `cargo clippy --locked --all-targets -- -D warnings` clean
- **Total:** **305 / 305 automated tests passing**

> **Windows SmartScreen Note:** `v0.8.1` is unsigned; verify downloads against `SHA256SUMS-v0.8.1.txt` via `Get-FileHash .\Capri-Win-v0.8.1-sc-Setup.exe -Algorithm SHA256`.
