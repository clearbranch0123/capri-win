# ⚡ Capri for Windows 11 — v0.6.0

**Daily Companion & 30-Second Onboarding** — a major feature and usability release turning Capri into an everyday Windows 11 desktop companion with a 30-second first-run setup wizard, categorized capabilities & organizer panels in **Hub**, everyday Windows 11 tools, and a separate context-aware **Quick Actions** HUD palette.

---

## ✨ What's New in v0.6.0

### 🚀 30-Second First-Run Onboarding Wizard
- Auto-detects local **Ollama** (`11434`) and **LM Studio** (`1234`) servers and available models in one click — zero API keys required.
- Supports BYOK cloud providers (**DeepSeek**, **Groq**, **Gemini**, **OpenRouter**, **OpenAI**, **SambaNova**, plus `local`) with instant **Verify Connection** (`onboarding.verify`, SSRF/DNS-hardened with strict stored-key isolation), live `RU / EN` switching, and automatic skip for already-configured users.

### 🧭 Dedicated Tasks Tab, 2-Tab Hub, Chamfered HUD Tabs & Eye-Friendly Palette
- **Dedicated Tasks & Reminders Tab** in the left rail with human-friendly time & repeat presets, backed by persistent SQLite storage (`%APPDATA%\Capri\organizer.db`), strict ID-only RPC mutations (`organizer.snapshot`, `organizer.mutate`), a synthesized two-tone holographic reminder chime (`E5 → B5`, zero external audio dependencies), and localized TTS voice readout.
- **Zero-Scroll 2-Tab Control Hub** (*Controls* | *Capabilities*) with chamfered segmented HUD tabs (60 FPS hover animations), a symmetric 2×2 Capabilities Map (*PC & Files / Tasks & Documents / Voice & Presence / Intelligence & Web*), plain-language descriptions, and clickable `SETUP →` shortcuts.
- **Refined Eye-Friendly Palette:** Midnight Graphite surfaces with muted Capricorn Rose and Soft Mint accents across Cyberdeck, Quick Ask, Quick Actions, Setup Wizard, RMB Menu, and Approval Dialog.

### ⚡ Context-Aware `Quick Actions` HUD Palette
- Separate from `Quick Ask`, detects your active external Windows 11 window (**Code / Terminal**, **Browser**, **Documents**, **Game / Media**, or **Desktop**) and offers 5 one-click actions tailored to what you're doing:
  - Debug/explain clipboard code or errors, snip & diagnose, summarize/translate clipboard, save clipboard directly to To-Do, start a 25-minute Focus Timer, set a 15-minute reminder, or toggle Game Mode.
- Accessible from Capri's right-click HUD menu, System Tray, and the `Quick Ask` header.

### 🛠️ Everyday Windows 11 Companion Tools
- Persistent one-shot & recurring **reminders/alarms** surfaced proactively via Speech Island.
- Policy-gated **Win32 clipboard** (`CF_UNICODETEXT`) read/write (`SAFE` deny / `ASK` confirm / `TRUSTED` allow).
- Safe file organization: `move_file`, `create_zip_archive`, and Recycle Bin–verified `trash_file` (fail-closed volume/registry/symlink verification).
- Windows controls: **Core Audio** output switching (headphones/speakers), **WMI brightness**, **sleep/shutdown timers**, **ranked Start Menu `.lnk` discovery**, and thread-safe **background event watchers** (downloads, file readiness, process exit).
- Native **document readers** for `.pdf`, `.docx`, and `.xlsx`.

### 🏗️ Modular Architecture & Verification
- Modularized `MainWindow.xaml.cs` (6 feature partials + `MainWindowModels.cs`) and `capri/brain/service.py` (5 Zero-Qt handler mixins).
- Verified across all 3 runtimes: **160 Python** · **48 .NET 10 C#** · **18 Rust** tests (**226/226 passed**, `0` compiler warnings, 100% Zero-Qt Python Brain).

---

## 📦 Downloads

- **Recommended (All-in-One, includes `.NET 10 Desktop Runtime`):** `Capri-Win-v0.6.0-sc-Setup.exe` · `Capri-Win-v0.6.0-sc-Portable.zip`
- **Framework-Dependent (smaller, requires `.NET 10 Desktop Runtime`):** `Capri-Win-v0.6.0-fd-Setup.exe` · `Capri-Win-v0.6.0-fd-Portable.zip`
- **Checksums:** `SHA256SUMS-v0.6.0.txt`

> `v0.6.0` binaries are currently unsigned. Verify your download against `SHA256SUMS-v0.6.0.txt` using `Get-FileHash <file> -Algorithm SHA256`.
