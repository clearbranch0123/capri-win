# ⚡ Capri for Windows 11 — v0.5.2

**Capri HUD UI overhaul**, **Docked frameless Cyberdeck**, **redesigned Speech Island**, **compact 5-action quick menu**, and **smooth LMB avatar tap**.

---

## ✨ Highlights

### ⚡ Capri HUD Design System & Speech Island
- **Vector `ChamferedBorder` frames:** 45° chamfered cyberpunk geometry, `#8B5CF6 → #FF2A6D` neon offset edges, and exact geometric child clipping across Cyberdeck, Speech Island, `ApprovalDialog`, and the quick menu.
- **Redesigned HUD Speech Island (`QuickAskWindow`):** dynamic directional tail pointing toward Capri (`Above` / `Left` / `Right` / `Below`), `#00F5A0` status badge (`READY` / `SYNC` / `REC`), vertical neon accent rule, Markdown code cards, and aligned 60 FPS controls.
- **Cyberdeck HUD polish:** subtle tactical dot-grid backdrop, neon offset edges on chat bubbles, `Composer Bar`, and `Companion` card, left-rail active indicator, and improved label legibility (`10.5–11 pt`) at 100%/125%/150% Windows DPI scaling.

### 🧭 Docked Cyberdeck, Unified State & Smooth Controls
- **Docked HUD Cyberdeck (`CyberdeckDockLayout`):** frameless Cyberdeck opens cleanly beside Capri with mixed-DPI multi-monitor clamping, monitor-aware expand/restore (double-click titlebar or `□`), and smart avatar parking that respects `Pinned`, `Peek`, and auto/manual `Game Mode` directly in Rust.
- **Unified surface state (`Hidden` / `QuickAsk` / `DockedCyberdeck`):** opening one surface cleanly dismisses others; `Esc` cancels active inline editing or open dropdowns first and otherwise hides Cyberdeck without closing Capri or resetting the chat.
- **Compact 5-action RMB menu & 1-click tray:** streamlined quick HUD menu (`Cyberdeck`, `To Window` / `Home`, `Pin Here`, `Game Mode`, `Quit`) with smooth 60 FPS animations; single LMB click on the system tray opens Cyberdeck.
- **Smooth LMB avatar tap (`win32_overlay.rs`):** delayed `begin_grab` past a `5 px` drag threshold eliminates twitching on normal LMB clicks while preserving drag/throw and `Shift` pin.

---

## 📦 Downloads

- **Recommended (All-in-One, includes `.NET 10 Desktop Runtime`):** `Capri-Win-v0.5.2-sc-Setup.exe` · `Capri-Win-v0.5.2-sc-Portable.zip`
- **Framework-Dependent (smaller, requires `.NET 10 Desktop Runtime`):** `Capri-Win-v0.5.2-fd-Setup.exe` · `Capri-Win-v0.5.2-fd-Portable.zip`
- **Checksums:** `SHA256SUMS-v0.5.2.txt`

> [!NOTE]
> `v0.5.2` binaries are currently unsigned. Verify your download against `SHA256SUMS-v0.5.2.txt` using `Get-FileHash <file> -Algorithm SHA256`.

---

## ✅ Verification
- **Rust (`capri-avatar-win`):** `cargo clippy --locked --all-targets -- -D warnings` clean · **17/17** tests passed
- **.NET 10 WPF (`Capri.Desktop`):** `Release` build 0 warnings / 0 errors · **33/33** tests passed
- **Python Brain (`capri`):** **135/135** tests passed
