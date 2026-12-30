# CAPRI-WIN v0.8.2 — Avatar Drag & Drop, Build Provenance, Quiet Update Badge, Check-Ins UI & Markdown Export

> **Download the recommended all-in-one installer:** `Capri-Win-v0.8.2-sc-Setup.exe` (includes `.NET 10`, installs per-user without admin rights).
> **Lightweight option** (if `.NET 10 Desktop Runtime` is already installed): `Capri-Win-v0.8.2-fd-Setup.exe`. Portable `.zip` builds and `SHA256SUMS-v0.8.2.txt` are attached below.
> **Upgrading from `v0.8.0` / `v0.8.1`?** Update directly inside Capri via **Hub → Controls → Check** — or run the installer directly; all chats, memory, tasks, and API keys are preserved.

> **Trust & Verification:**
> - **Open Source (MIT)** — built automatically on GitHub Actions with **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v0.8.2-sc-Setup.exe -R clearbranch0123/capri-win`) and `SHA256SUMS-v0.8.2.txt`.
> - **VirusTotal Scans:** [`Capri-Win-v0.8.2-sc-Setup.exe` (`0/64` clean)](https://www.virustotal.com/gui/file/98d521cc81db1af680006b108d89ca0a2e8d58b837c14158534558db7fe11e26) · [`Capri-Win-v0.8.2-fd-Setup.exe` (`1/62`, DeepInstinct ML heuristic)](https://www.virustotal.com/gui/file/07d149eb8ced723f7cdab30ff2689414e47449c9c80fcf4022e71c880baa50c4)
> - **Zero telemetry** — chats, memory, tasks, and API keys stay strictly local in `%APPDATA%\Capri`.

---

## What's New in `v0.8.2`

### 1. Drag & Drop Files Directly onto Capri
- Drag any local image or document (`.png`, `.jpg`, `.pdf`, `.docx`, `.xlsx`, `.txt`, etc.) straight onto Capri's 2D avatar on your desktop — she bounces playfully and opens **Micro-HUD** with your file already attached and ready to ask about.
- Hardened across Rust (`WM_DROPFILES`) and C# IPC (`avatar_drop_files`): strictly accepts local drive-rooted regular files and blocks UNC (`\\`, `//`, `\/`, `/\`), `\??\` device paths, and NTFS symlinks/reparse points.

### 2. GitHub Build Provenance Attestations
- Added official `actions/attest-build-provenance@v2` (Sigstore) to `.github/workflows/release.yml` so every `Setup.exe`, `Portable.zip`, and `SHA256SUMS` file carries verifiable cryptographic proof that it was built cleanly from this repository on GitHub Actions.

### 3. Quiet 24-Hour Auto-Update Badge
- Silently checks GitHub Releases once every 24 hours after startup (zero modal popups) and displays a subtle green indicator dot on the **Hub** tab whenever a newer version is available.

### 4. Care Check-Ins Settings UI & Export Chat to Markdown
- **Settings → Companion & Vision:** added a dedicated **Care check-ins** toggle (`companion.care_checkins_enabled`) and **Edit `check_ins.md`** button so you can easily customize or mute wellbeing reminders without hunting for `%APPDATA%\Capri\check_ins.md`.
- **Micro-HUD Sessions Drawer (`☰`):** added a compact `↓ .md` button to export the active conversation to a clean Markdown file.

---

## Verification (`v0.8.2`)
- **Python test suite:** `229 passed` (+ `2` live Rust Win32 E2E IPC tests)
- **C# .NET 10 Release build & tests:** `0 warnings`, `0 errors`, `57 passed`
- **Rust Avatar tests & Clippy:** `18 passed`, `cargo clippy --locked --all-targets -- -D warnings` clean
- **Total:** **306 / 306 automated tests passing**

> **Windows SmartScreen Note:** `v0.8.2` does not yet carry a paid CA Authenticode certificate, so Windows SmartScreen may show *"Unknown publisher"* (*More info → Run anyway*). Verify integrity with `gh attestation verify` or `Get-FileHash .\Capri-Win-v0.8.2-sc-Setup.exe -Algorithm SHA256` against `SHA256SUMS-v0.8.2.txt`.
