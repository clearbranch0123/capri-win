# Capri for Windows 11 — v0.8.0 (Stitch Terminal Redesign, Redesigned 2D Avatar, Profile Backup, In-App Updater & Zero-LLM Fast Commands)

A major visual, architectural, and reliability milestone for **Capri for Windows 11**: a complete **Stitch Terminal** redesign across **Cyberdeck**, **Micro-HUD**, and the **Avatar Context Menu**, a cleaner redesigned **2D Capri avatar** with smoother physics, **SHA-256 verified In-App Updates**, **Full Profile Backup & Restore** (including SQLite `sessions.db` + `organizer.db` with opt-in `.env`), **Zero-LLM Fast Commands** with hybrid LLM fallback, and full multi-provider polish (including Gemini OpenAI-compat live models & `thought_signature` HTTP 400 recovery).

---

## Highlights (EN)

### 1. Unified Stitch Terminal UI (Cyberdeck · Micro-HUD · Context Menu)
- **4-Tab Vertical Cyberdeck Terminal (`616×720`):** streamlined into **Tasks · Hub · Memory · Settings** (all chat now lives exclusively in the compact Micro-HUD beside Capri), with unified `CapriTerminalCard` surfaces, last-opened tab persistence, green `● SET` API-key badges, collapsible Reset Zone, unsaved-settings indicator, and zero-scroll **Hub** and **Settings** tabs.
- **Compact Micro-HUD (`436×336`, `↕` toggle to `500px`):** decluttered header with status dot, vector `Attach / Snip / Mic` input icons, hover-animated message actions (`Copy · Edit · Regenerate · Rewind · Delete`), and crisp flicker-free opening.
- **Minimal Avatar Right-Click Menu:** redesigned in the same semi-transparent Stitch Terminal style (`Cyberdeck`, `Pin here`, `Quit`) that automatically avoids overlapping open Cyberdeck/Micro-HUD windows.

### 2. Redesigned 2D Avatar & Physics Polish
- **Cleaner 2D Model & Articulated Drag (`capri/assets/sprites_v2/`):** updated `idle`, `perch`, `perch_music`, `drag`, `sleep`, `wake`, and `glitch` sprites, retired procedural visor eyes and the `dance` pose for crisp zero-jitter visuals.
- **Smoother Physics & Shelf Detection (`rust/capri-avatar-win`):** instant mid-air catch without teleport, 60 Hz physics stepping during drag, proportional landing squash & gentle floor slide, calibrated monitor floor bounds & perch seat offset, and hardened `win32_shelves.rs` occlusion filtering.

### 3. Profile Backup & Restore + In-App Updater
- **Full Profile Backup & Restore (`Memory` tab, `profile.export` / `profile.import`):** exports `sessions.db` and `organizer.db` (SQLite online backup API), memory, emotions, context, initiative, `desktop_v03.json`, and scrubbed `config.yaml` into a SHA-256 verified `.capri-backup.zip` archive. `.env` API keys are excluded by default with an explicit opt-in toggle and allowlist filtering on restore; live hot-reload updates Brain and UI immediately with a pre-restore safety snapshot.
- **SHA-256 Verified In-App Updater (`Hub → Controls`):** checks GitHub Releases, matches the exact installed edition (`sc` / `fd` Setup or Portable), verifies `SHA256SUMS-vX.Y.Z.txt`, auto-backs up your profile, cleanly shuts down all 3 processes to prevent file locks, and launches the verified installer with automatic relaunch (`/LAUNCHAFTER`).

### 4. Zero-LLM Fast Commands & Multi-Provider Reliability
- **Zero-LLM Fast Commands (`capri/core/fast_commands.py`):** unambiguous short commands for media (`pause`, `next track`, `previous track`), volume/brightness, active windows (`snap left/right`, `minimize`, `show desktop`), apps (`open/close/switch to` with typo-tolerant fuzzy Russian/English alias matching), and avatar movement (`come here`, `go home`, `sit on window`, `stay here`) execute locally in ~15 ms with **0 LLM tokens** (still gated by `ToolPolicyEngine`), and seamlessly fall back to the LLM if an app/process name isn't found locally.
- **Live Model Refresh (`↻`) & Gemini Fixes:** fetch live model lists directly from the provider endpoint (reading saved keys from `.env` safely), strip Google's `models/` prefix on Gemini refresh, and recover cleanly from Gemini OpenAI-compat `HTTP 400` / `thought_signature` errors after tool calls.
- **Verification:** **223** Python + **2** Live Rust Avatar Win32 E2E IPC + **56** C# + **18** Rust (`clippy -D warnings` clean) = **299/299 tests passed**.

---

## Что нового (RU)

- **Полный редизайн в стиле Stitch Terminal:** 4-вкладочный Cyberdeck (**Задачи · Пульт · Память · Опции** — чат полностью переехал в Micro-HUD), компактный Micro-HUD (`436×336` / `500px`) с действиями над сообщениями при наведении, минималистичное ПКМ-меню у аватара (без перекрытия окон и морганий), бейджи `● SET` на сохранённых ключах и запоминание последней вкладки.
- **Обновлённая 2D-модель Капри и физика:** новые спрайты, убраны процедурные глаза и поза `dance`, перехват в воздухе без телепорта, плавное приземление и скольжение, точные границы пола и фильтрация перекрытых окон.
- **Бэкап и восстановление профиля (`Память`):** онлайн-бэкап SQLite (`sessions.db` + `organizer.db`), памяти, эмоций и настроек в `.capri-backup.zip` с SHA-256 и защитой от zip-bomb; ключи `.env` исключены по умолчанию (включаются отдельным тумблером с фильтрацией по белому списку).
- **Встроенные обновления (`Пульт`):** проверка GitHub Releases, подбор нужной редакции (`sc`/`fd`, Setup/Portable), строгая проверка `SHA256SUMS`, автобэкап профиля, чистое закрытие всех 3 процессов и тихая установка с автозапуском (`/LAUNCHAFTER`).
- **Мгновенные команды без LLM (0 токенов):** управление медиа, громкостью/яркостью, окнами, приложениями (с нечётким поиском опечаток вроде `Стимс → steam`) и аватаром за ~15 мс с бесшовным fallback в нейросеть при промахе + кнопка `↻` обновления моделей и фикс `HTTP 400` на Gemini 2.5/3/4 при вызове инструментов.

---

## Verification & Downloads

All release packages are built by GitHub Actions on `windows-latest` and include a matching **`SHA256SUMS-v0.8.0.txt`**:
- **`Capri-Win-v0.8.0-sc-Setup.exe`** — Recommended all-in-one installer (no `.NET 10` prerequisite)
- **`Capri-Win-v0.8.0-fd-Setup.exe`** — Lightweight installer (requires `.NET 10 Desktop Runtime`)
- **`Capri-Win-v0.8.0-sc-Portable.zip`** / **`Capri-Win-v0.8.0-fd-Portable.zip`** — Portable editions (unzip and run `Capri.Desktop.exe`)
