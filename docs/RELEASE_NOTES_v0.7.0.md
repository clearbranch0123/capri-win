# ⚡ Capri for Windows 11 — v0.7.0

**Avatar-First Micro-HUD & Tethered Cyberdeck Projection** — a major UX overhaul making Capri's living desktop avatar the true centerpiece of everyday Windows 11 interaction, backed by a unified 4-tab **Micro-HUD** and a seamlessly tethered **Cyberdeck** projection (`Micro ↔ Full`).

---

## ✨ What's New in v0.7.0

### 🎨 Unified 4-Tab Capri Micro-HUD
- **Chat (`Ctrl+1`):** Live multi-turn mini-feed synced 1:1 with the active Cyberdeck session (native Markdown, copyable code cards, real-time streaming, `Stop`, `Snip`, `Mic`, and clean collapse into Passive Speech Island).
- **Tasks (`Ctrl+2`):** Inline To-Do list and 1-click preset reminders (`5m / 15m / 30m / 1h / Tomorrow 09:00`) backed by SQLite `organizer.db` and synchronized directly with Cyberdeck.
- **Actions (`Ctrl+3`):** Context-aware **Quick Actions** (Code/Terminal, Browser, Documents, Game/Media, Desktop) integrated right inside Micro-HUD — retiring the separate popup window.
- **Controls (`Ctrl+4`):** 1-screen companion remote for Companion Mode (`Normal / Focus / Quiet / Playful`), Focus Timer (`15m / 25m / 45m / Stop`), `TTS`, `WAKE`, `Game Mode`, and `To Window / Home`.
- **Shell-Level Toast Banner:** Auto-hiding status & reminder toast visible across all 4 tabs above the scroll fold with dynamic height reservation.

### 🔗 Tethered Cyberdeck Projection (`Micro ↔ Full`)
- **One Cohesive Interface:** Removed standalone `DragMove` and `— / □` window chrome from Cyberdeck — move Capri anywhere on your desktop or across monitors and her Cyberdeck folds cleanly during flight and re-anchors right beside her.
- **Directional Projection Tail:** Cyberdeck's chamfered hull now projects a glowing neon tail pointing directly at Capri (`Left` or `Right` depending on dock side).
- **1-Click `Micro ↔ Full` Switching:** Collapse Cyberdeck into Micro-HUD (`⤡ Micro`) or expand Micro-HUD into Cyberdeck (`Deck`) while staying on the matching workspace (`Chat`, `Tasks`, or `Hub/Controls`).

### 🛡️ Stability, Avatar Life & Security
- **Subtle Rust `nudge` Micro-Reactions:** Capri responds with a gentle holographic squash & aura pulse when interacting with Micro-HUD (respecting `Reduced Motion`, `Game Mode`, and `sleep`).
- **Oscillation-Free Anchoring:** Sticky placement locking (`preferredPlacement`) and reentrancy guards prevent `Above ↔ Left` layout oscillation on any monitor or DPI scale.
- **Atomic `move_file(overwrite=True)` (`capri/tools/fs.py`):** Same-volume atomic `os.replace` and cross-drive `.capri_bak_*.tmp` backup with full rollback on partial copy failures.
- **Verified across all 3 runtimes:** **160 Python** · **50 .NET 10 C#** · **18 Rust** tests (**228/228 passed**, `0` warnings, `clippy -- -D warnings` clean).

---

## 📦 Downloads

- **Recommended (All-in-One, includes `.NET 10 Desktop Runtime`):** `Capri-Win-v0.7.0-sc-Setup.exe` · `Capri-Win-v0.7.0-sc-Portable.zip`
- **Framework-Dependent (smaller, requires `.NET 10 Desktop Runtime`):** `Capri-Win-v0.7.0-fd-Setup.exe` · `Capri-Win-v0.7.0-fd-Portable.zip`
- **Checksums:** `SHA256SUMS-v0.7.0.txt`

> `v0.7.0` binaries are currently unsigned. Verify your download against `SHA256SUMS-v0.7.0.txt` using `Get-FileHash <file> -Algorithm SHA256`.
