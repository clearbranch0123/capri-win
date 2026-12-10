# Contributing to Capri-Win

Thanks for your interest in improving **Capri-Win — Cyberpunk AI Companion for Windows 11**!

## Development Setup (Windows 11 / PowerShell)

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv pip install --python .venv\Scripts\python.exe -e ".[all,test]"
```

Run the full automated test suite (offscreen Qt):

```powershell
$env:QT_QPA_PLATFORM = "offscreen"
.\.venv\Scripts\python.exe -m pytest tests -q
```

Run self-diagnostics and verify formatting before opening a pull request:

```powershell
.\.venv\Scripts\python.exe -m capri.cli --doctor
git diff --check
```

## Guidelines

1. **Windows 11 Native Only:** Keep `capri-win` clean of legacy Linux/Wayland/PipeWire/compositor code. All OS hooks belong in `capri/platform/windows.py`.
2. **Security & privacy first:**
   - Never log or persist API keys outside `%APPDATA%\Capri\.env`.
   - Keep `ToolPolicyEngine` fail-closed (`SAFE / ASK / TRUSTED`), block remote UNC/device/ADS paths, and add regression tests for any path, PowerShell, browser, or MCP boundary change.
   - Never include personal `.env`, `config.yaml`, chat logs, or `C:\Users\<user>` paths in commits or tests.
3. **Optional dependencies:** Core entrypoints (`capri`, `capri-deck`, `capri-avatar`) must import cleanly even when optional extras (`voice`, `local-stt`, `vision`, `web`) are not installed.
4. **Licensing:** Source code contributions are licensed under the **MIT License** ([`LICENSE`](LICENSE)). Visual and audio assets under `capri/assets/` are governed separately — see [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

## Reporting Bugs & Security Issues

- Attach redacted diagnostics from `.\.venv\Scripts\python.exe -m capri.cli --bugreport`.
- Report security vulnerabilities privately following [`SECURITY.md`](SECURITY.md).
