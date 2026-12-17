# Capri for Windows 11 — `v0.2.0-beta` Baseline Metrics (`v0.3` Reference)

All measurements below were captured on an isolated profile (`CAPRI_CONFIG_DIR` / `CAPRI_RUNTIME_DIR` in `%TEMP%`) on **Windows 11 (`10.0.26300`, AMD64)** with **Python 3.12.10**, without modifying live user data.

---

## 1. Startup, Memory & Idle Overhead (`v0.2.0-beta`)

| Metric | Measured Value | Notes |
|---|---:|---|
| `Capri.exe --version` (cold run #1) | `11,466.6 ms` | First unpacked OneDir launch + PyInstaller/AV scan overhead |
| `Capri.exe --version` (warm runs #2, #3 / median) | `579.7 ms`, `580.9 ms` (**`580.9 ms`**) | Warm OS page cache |
| `Capri.exe` time to first visible Cyberdeck HWND | `1,009.6 ms` | Measured via `EnumWindows` PID match after warm cache |
| `capri-avatar-win.exe` solo startup to HWND | `916.4 ms` | `CapriAvatarWinOverlayClass` creation + initial `idle`/`blink` decode |
| `capri-avatar-win.exe` steady idle RAM / CPU | `39.1 MB` RSS / `0.14%` CPU | Native Rust Win32 layered overlay (`60 Hz` high-res waitable timer) |
| Full stack idle RAM (`Capri.exe` + `capri-avatar-win.exe`) | **`204.9 MB`** RSS | `Capri.exe = 165.6 MB` + `capri-avatar-win.exe = 39.3 MB` |
| Full stack normalized idle CPU (2.5s window) | **`0.11%`** CPU | `Capri.exe = 0.07%` + `capri-avatar-win.exe = 0.04%` |
| Local cancel signal latency (`threading.Event` path) | `0.0102 ms` | Pure local signal baseline before network stream abort |

---

## 2. Distribution & Package Footprint (`v0.2.0-beta`)

| Artifact / Directory | Exact Size (Bytes) | Size (MiB) |
|---|---:|---:|
| `dist\Capri-Win-v0.2.0-Setup.exe` | `77,366,728` | `73.78 MB` |
| `dist\Capri-Win-v0.2.0-Portable.zip` | `101,596,025` | `96.89 MB` |
| `dist\Capri\Capri.exe` | `25,139,240` | `23.97 MB` |
| `dist\Capri\_internal\capri-avatar-win.exe` | `1,145,224` | `1.09 MB` |
| `dist\Capri\_internal` (total unpacked) | `200,867,349` | `191.56 MB` |

Largest subdirectories inside `dist\Capri\_internal`:
- `vosk`: `51.6 MB`
- `PySide6` (+ `shiboken6`): `47.5 MB` + `1.1 MB` (`48.6 MB` combined Qt footprint)
- `numpy.libs` + `numpy`: `20.2 MB` + `6.1 MB`
- `PIL`: `12.9 MB`
- `capri`: `10.6 MB`
- `cryptography`: `9.8 MB`
- `pydantic_core`: `5.5 MB`

---

## 3. Target Stack & Clean-System Packaging Verification Plan (`v0.3`)

- **Desktop Host Runtime:** **.NET 10 LTS (WPF)** — official Microsoft LTS support runs through **November 14, 2028**.
- **Developer SDK vs. End-User Footprint:** Installing the `.NET 10 SDK` (~700 MB) is strictly a build-machine requirement and is never shipped to end users.
- **Honest Clean-VM Distribution Comparison (Stage 5 Gate):**
  Removing `PySide6` + `shiboken6` (`48.6 MB` unpacked) does **not** automatically equate to net installer savings once `.NET 10 WPF` is added. Before reporting any final `v0.3` size win, Stage 5 MUST benchmark both publication modes on a **clean Windows 11 VM without preinstalled .NET Desktop Runtime**:
  1. **`framework-dependent` (`win-x64`)**: smallest Capri installer (~45–55 MB target), requires `.NET 10 Desktop Runtime` (installed via Inno Setup bootstrap check if missing).
  2. **`self-contained` (`win-x64`, trimmed/ReadyToRun-checked)**: zero external prerequisites on clean Windows 11, larger installer footprint measured directly from compiled `Setup.exe` and `Portable.zip`.
- **Single Process Owner:** The C# WPF Desktop Host owns `capri-brain` and `capri-avatar-win` via Win32 Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`), with `ping`/`pong` heartbeat every `5000 ms` and bounded crash-restart backoff (`0.5s -> 1s -> 2s -> 5s`).
- **Acceptance Bar (`v0.3` vs `v0.2.0-beta`):**
  - Measurable improvement in warm/cold startup to first visible Cyberdeck HWND.
  - Lower or equal combined idle RAM across all 3 processes compared to `204.9 MB`.
  - `100%` backward compatibility for `%APPDATA%\Capri` profiles (`config.yaml`, `.env`, `sessions.db`, `memory.json`, `emotion.json`, `models/`).
  - **True Rollback-Safe Profile Split (against already-shipped `v0.2.0-beta`):**
    - `%APPDATA%\Capri\config.yaml` remains strictly scoped to shared `v0.2.0` schema keys (LLM, Voice, Vision, Companion, UI basics, Safety, MCP).
    - All new `v0.3`-only Desktop Host / WPF settings (Mica theme, Job Object tuning, window layout) are persisted exclusively in a dedicated sidecar `%APPDATA%\Capri\desktop_v03.json`, never mixed into `config.yaml`.
    - Because shipped `v0.2.0-beta` ignores/never touches `desktop_v03.json`, rolling back to `v0.2.0-beta` and saving settings there cannot overwrite or lose `v0.3` host preferences.
