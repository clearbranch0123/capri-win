# Capri for Windows 11 — `v0.3.0` Measured Benchmarks vs `v0.2.0-beta` Baseline

All `v0.3.0` measurements below were captured on **Windows 11 (`10.0.26300`, AMD64)** using an isolated `$env:TEMP` profile (`CAPRI_CONFIG_DIR`, `CAPRI_RUNTIME_DIR`, and dedicated test Named Pipes) without modifying `%APPDATA%\Capri`.

---

## 1. Distribution & Package Footprint (`v0.3.0` Locked Zero-Qt vs `v0.2.0-beta`)

Both `.NET 10 WPF` publication modes were compiled with [`build_v03_release.ps1 -PublishMode both -LockedSync`](../packaging/windows/build_v03_release.ps1), pinned `uv.lock` (`137` packages including `pyinstaller==6.22.3`), Zero-Qt [`capri_brain.spec`](../packaging/windows/capri_brain.spec), and Inno Setup [`capri_v03_setup.iss`](../packaging/windows/capri_v03_setup.iss):

| Artifact | Exact Bytes | Size (MiB) | Notes |
|---|---:|---:|---|
| `v0.2.0-beta` `Setup.exe` *(baseline)* | `77,366,728` | `73.78 MiB` | Single-runtime Python + `PySide6` (`48.6 MiB`) + `vosk` (`51.6 MiB`) |
| `v0.2.0-beta` `Portable.zip` *(baseline)* | `101,596,025` | `96.89 MiB` | Unpacked `_internal`: `191.56 MiB` (`200,867,349 B`) |
| `v0.3.0-fd` `Setup.exe` (`framework-dependent`) | **`52,043,163`** | **`49.63 MiB`** | **-32.7%** vs `v0.2.0-beta` installer; enforces `.NET 10 Desktop Runtime (x64)` preflight (`HKLM`/`HKCU`/`DOTNET_ROOT`) |
| `v0.3.0-fd` `Portable.zip` (`framework-dependent`) | **`62,472,339`** | **`59.58 MiB`** | **-38.5%** vs `v0.2.0-beta` portable ZIP |
| `v0.3.0-fd` unpacked (`dist\Capri-v0.3.0-fd`) | `115,490,860` | `110.14 MiB` | `brain\` = `103.61 MiB` (`108,639,169 B`) Zero-Qt; zero `PySide6`/`shiboken6`/`Qt6*.dll` |
| `v0.3.0-sc` `Setup.exe` (`self-contained`) | `103,412,521` | `98.62 MiB` | Recommended zero-prerequisite default installer |
| `v0.3.0-sc` `Portable.zip` (`self-contained`) | `136,135,459` | `129.83 MiB` | Bundles full `.NET 10 WindowsDesktop` runtime |
| `v0.3.0-sc` unpacked (`dist\Capri-v0.3.0-sc`) | `294,839,173` | `281.18 MiB` | Uncompressed self-contained runtime + `brain\` + `capri-avatar-win.exe` |

### Transparent Footprint & Release Recommendations
- Base `v0.3.0` bundles omit `PySide6` / `shiboken6` (`48.6 MiB`, replaced by `.NET 10 WPF`) **and** omit `vosk` (`51.6 MiB`, offline wake-word runtime).
- **`Capri-Win-v0.3.0-sc-Setup.exe`** (`self-contained`) is recommended as the **default zero-prerequisite download** for end users on clean Windows 11 systems.
- **`Capri-Win-v0.3.0-fd-Setup.exe`** (`framework-dependent`) includes an Inno Setup `[Code]` preflight (`RequireDotNetDesktop10=1`) checking `HKLM` (64/32-bit), `HKCU`, `DOTNET_ROOT`, and `{commonpf64}\dotnet` for `.NET 10 WindowsDesktop Runtime (x64)` and offering guided `winget` installation (`Microsoft.DotNet.DesktopRuntime.10`) or download fallback before proceeding; interactive/clean-VM installation testing on a machine without preinstalled `.NET 10` remains a pre-promotion check before making `fd` the primary installer.
- *Build variance note:* exact byte counts above reflect one representative `-LockedSync` build run; independent clean rebuilds may vary by ~15–30 KiB due to PE timestamps and ZIP/LZMA archive metadata.

---

## 2. Pinned Build Toolchain (Reproducibility)

| Component | Pin Mechanism | Verified Version |
|---|---|---|
| `.NET` WPF Host SDK | [`global.json`](../global.json) (`latestFeature`) | `.NET SDK 10.0.405` (`net10.0-windows`, `win-x64`) |
| Python Runtime & Deps | [`pyproject.toml`](../pyproject.toml) (`[dependency-groups].build`) + [`uv.lock`](../uv.lock) (`137` packages) | `Python 3.12.10`, `uv 0.13.13`, `PyInstaller 6.22.3` |
| Rust Native Avatar | [`Cargo.toml`](../rust/capri-avatar-win/Cargo.toml) + [`Cargo.lock`](../rust/capri-avatar-win/Cargo.lock) (`--locked`) | `rustc 1.100.1`, `cargo 1.100.1` |
| Unified Binary `--version` | Exact smoke-check across all 3 runtimes | `capri-desktop 0.3.0`, `capri-brain 0.3.0`, `capri-avatar-win 0.3.0` |

---

## 3. Startup Latency & Live 3-Process Idle Memory (`fd` Layout)

Captured on the same architecture in `fd` layout prior to final lock/metadata sync:

| Metric | `v0.2.0-beta` Baseline | `v0.3` Measured | Delta / Notes |
|---|---:|---:|---|
| Host `--version` (run #1 / #2 / #3) | `11,466.6 ms` cold / `580.9 ms` warm | **`153.7 ms` / `140.5 ms` / `140.6 ms`** | **~4.1× faster** warm CLI/host startup (`sc`: `224.7 ms` / `137.6 ms`) |
| `capri-brain.exe --version` (#1 / #2) | — | `512.5 ms` / `446.9 ms` | Frozen PyInstaller Zero-Qt headless Brain |
| First visible Cyberdeck HWND | `1,009.6 ms` (warm) | `1,218.1 ms` | Includes starting `Win32JobObject`, WPF window & `capri-brain.exe` |
| UI Host idle RSS (`Capri.exe` / `Capri.Desktop.exe`) | `165.6 MB` *(Python+Qt combined)* | `129.88 MiB` *(WPF `.NET 10`)* | Separate CLR/WPF process |
| Headless Brain idle RSS (`capri-brain.exe`) | *(combined above)* | `60.12 MiB` | Zero-Qt Python 3.12 process |
| Native Avatar idle RSS (`capri-avatar-win.exe`) | `39.3 MB` | `38.77 MiB` | Hardware-composited Rust Win32 overlay |
| **Combined stack idle RSS** | **`204.9 MB`** *(2 procs)* | **`228.77 MiB`** *(3 procs)* | `+23.9 MiB` overhead from dual `.NET 10 CLR` + `Python 3.12` runtimes |
| Graceful `quit` IPC shutdown (`DesktopIpcServer`) | — | **`True`, `0` surviving PIDs** | `Win32JobObject` + IPC `shutdown`/`quit` exited all 3 processes cleanly |

---

## 4. Architectural Wins Verified
1. **Zero Qt in Brain & Bundles:** Post-analysis PyInstaller guard and release post-build assertions guarantee zero `PySide6`, `shiboken6`, or `Qt6*.dll` files inside `dist\Capri-v0.3.0-fd` and `dist\Capri-v0.3.0-sc`.
2. **Single Process Owner:** `Capri.Desktop.exe` owns both `capri-brain.exe` and `capri-avatar-win.exe` via `Win32JobObject` (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`), eliminating orphan child processes on graceful exit or crash.
3. **Honest Optimization Focus Ahead:** While `fd` installer size dropped `-32.7%` and host startup dropped `4×`, running `.NET 10` + `Python` concurrently adds `~24 MiB` combined idle RSS compared to `v0.2.0-beta`'s single-runtime baseline — guiding post-`v0.3` memory/trimming tuning (`PublishReadyToRun`, GC workstation tuning).
