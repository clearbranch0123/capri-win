# ⚡ Capri for Windows 11 — v0.7.1

**Inline Screenshot Previews, Hardened Vision AI & Streamlined 3-Tab Micro-HUD** — a focused UX, Vision, and reliability release refining `v0.7.0`'s Avatar-First Micro-HUD into a crisp 3-tab interface (**Chat · Tasks · Controls**), rendering real inline screenshot previews right inside chat bubbles, and hardening the Gemini Vision & document attachment pipeline.

---

## ✨ What's New in v0.7.1

### 🖼️ Inline Chat Image Previews & Removable Thumbnail Strip
- **Real Screenshots Inside Chat Bubbles:** Sent screenshots (`Snip`, `Ctrl+V`, or Drag & Drop) now render directly as crisp inline image cards inside both **Micro-HUD** and **Cyberdeck** chat bubbles instead of raw `[IMG: filename.png]` text tags, persisting cleanly across restarts and session switches (`%APPDATA%\Capri\media\`, automatically purged on **Delete Chats** / **Full Reset**).
- **Removable Composer Thumbnail Strip:** Pasting or snipping an image in Micro-HUD or Cyberdeck shows a live thumbnail preview right above the input bar with a 1-click **`×`** remove button.
- **Bare Image & Native Document Sends:** Send screenshots or files with zero caption (no canned `"Analyze the attached files"` template injected into your chat bubble), attach `.pdf`, `.docx`, and `.xlsx` documents directly in the composer, and use **Regenerate** / **Inline Edit** on screenshot messages without losing the attached image.

### 👁️ Hardened Gemini Vision AI Pipeline (`capri/tools/screen.py`)
- **Header-Authenticated & Thinking-Safe:** Passes `GEMINI_API_KEY` via `x-goog-api-key` HTTP header (never in URL query strings), filters out internal `thought` parts on Gemini 2.5 / 3.x models, switches optical-sensor language (`RU` / `EN`) automatically, extends timeout to `25s`, and falls back across `[configured_model → gemini-2.5-flash → gemini-2.5-flash-lite → gemini-2.0-flash]`.

### 🎯 Streamlined 3-Tab Micro-HUD & Side-First Anchoring
- **Clean 3-Tab Micro-HUD (`Ctrl+1..3`):** Retired the redundant Quick Actions tab in favor of **Chat · Tasks · Controls** (`Snip`, `Mic`, `Deck`), widened reminder preset selector, and restored smooth hover/press scale animations across all Micro-HUD & `Stop` buttons with clip-safe margins.
- **Side-First Avatar Anchoring (`BubbleAnchorLayout.cs`):** Micro-HUD now always anchors **Left** or **Right** beside Capri (matching Tethered Cyberdeck) instead of floating above her head, and routes background proactive messages cleanly into Cyberdeck when expanded.
- **Verified across all 3 runtimes:** **165 Python** · **47 .NET 10 C#** · **18 Rust** tests (**230/230 passed**, `0` warnings, `clippy -- -D warnings` clean).

---

## 📦 Downloads

- **Recommended (All-in-One, includes `.NET 10 Desktop Runtime`):** `Capri-Win-v0.7.1-sc-Setup.exe` · `Capri-Win-v0.7.1-sc-Portable.zip`
- **Framework-Dependent (smaller, requires `.NET 10 Desktop Runtime`):** `Capri-Win-v0.7.1-fd-Setup.exe` · `Capri-Win-v0.7.1-fd-Portable.zip`
- **Checksums:** `SHA256SUMS-v0.7.1.txt`

> `v0.7.1` binaries are currently unsigned. Verify your download against `SHA256SUMS-v0.7.1.txt` using `Get-FileHash <file> -Algorithm SHA256`.
