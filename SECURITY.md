# Security Policy

## Supported Versions

Security fixes are applied to the active `capri-win` Windows 11 release line on `main`:

| Version | Supported |
| ------- | --------- |
| `1.0.x` | Yes |
| `0.9.x` | Legacy (upgrade to `1.0.x`) |
| `0.8.x` | Legacy (upgrade to `1.0.x`) |
| `0.7.x` | Legacy (upgrade to `1.0.x`) |
| `0.6.x` | Legacy (upgrade to `1.0.x`) |
| `0.5.x` | Legacy (upgrade to `1.0.x`) |
| `0.4.x` | Legacy (upgrade to `1.0.x`) |
| `0.3.x` | Legacy (upgrade to `1.0.x`) |
| `0.2.x` | Legacy (upgrade to `1.0.x`) |

## Reporting a Vulnerability (Private Disclosure)

**Please do NOT open a public GitHub issue for security vulnerabilities.**

To report a suspected vulnerability privately, use **GitHub Private Vulnerability Reporting / Security Advisories** (**Security** tab → **Advisories** → **Report a vulnerability** on this repository).

When reporting, please include:
- A clear description of the vulnerability and potential impact;
- Minimal reproduction steps (commands, tool calls, or crafted inputs);
- Your Capri version (`Capri.Desktop.exe --version`), Windows 11 build, and tool policy mode (`SAFE` / `ASK` / `TRUSTED`);
- **Never include real API keys, `.env` contents, or personal chat logs.** If diagnostic context helps, attach the redacted output of **Copy Bug Report** (Cyberdeck → Hub) or `/bugreport`.

We aim to acknowledge reports within **72 hours** and release a fix + regression test before public disclosure.

## Security Model Overview (Windows 11)

`capri-win` is a local-first Windows 11 desktop AI companion with policy-gated tool execution, isolated web browsing, and MCP (Model Context Protocol) integrations.

### 1. Centralized Tool Policy (`ToolPolicyEngine`)
All tool executions pass through `ToolPolicyEngine` (fail-closed by default when no interactive approval handler is attached):
- **`SAFE` (strictly read-only):** Only explicit read-only tools (excluding sensitive paths like `.env`, `%APPDATA%\Capri`, PowerShell profiles, Startup folders, SSH/GPG/Cloud keys, browser credential databases, Messenger token vaults, and Windows `SAM`/`SECURITY` hives) and allowlisted read-only Windows / PowerShell commands (with backslash-preserving tokenization and zero pipes, redirections, scriptblocks `{...}`, variable expansions, or dangerous `git` flags) are allowed.
- **`ASK` (default):** Read-only tools and non-memory Capri-internal companion state are allowed; direct long-term memory mutations (`remember`, `update_memory_entry`, `forget_memory`), OS-mutating actions, file writes, sensitive path reads, PowerShell commands outside the read-only allowlist, and all external `mcp__*` tools require explicit user confirmation.
- **`TRUSTED`:** Auto-allows desktop controls (`focus_window`, `media_control`, `set_volume`, `open_app`, `open_url`, `close_app`, and explicitly allowlisted `window_action` operations such as `minimize`, `maximize`, `restore`, `snap-left`, `snap-right`), normal non-sensitive file writes, and a conservative allowlist of non-interpreter PowerShell/CLI commands & pipelines (`|`/`&&` without redirects, `{...}` scriptblocks, `$` substitutions, or file-writing cmdlets); script interpreters (`python`, `powershell`, `pwsh`, `cmd`, `node`), mutating/privileged commands (`Remove-Item`, `Set-Content`, `Out-File`, `Stop-Process`, `Set-MpPreference`, `reg`, `schtasks`, `sc.exe`, `netsh`, `winget install/uninstall`), sensitive file reads/writes (`C:\Windows`, `C:\Program Files`, `C:\ProgramData`, Startup folders, `.env`, browser credentials, `%APPDATA%\Capri`), `kill_process` (with critical Windows & VPN process protection by both name and PID), direct memory mutations, and all `mcp__*` tools **still** require explicit confirmation.
- **Unconditionally forbidden patterns:** Remote UNC paths (`\\server\share`, `\\?\UNC\...` — preventing outbound SMB NTLMv2 hash leaks), raw Win32 device namespaces (`\\.\...`, `\??\...`), reserved DOS device names (`CON`, `NUL`, `COM1`..`COM9`, `LPT1`..`LPT9`), NTFS Alternate Data Streams (`file.txt:stream`), obfuscated PowerShell (`-EncodedCommand` / `-enc`), download cradles (`irm ... | iex`), and system-destructive commands (`format`, `diskpart`, `bcdedit`, `vssadmin delete shadows`, `wbadmin delete`, `cipher /w:`, `shutdown`, `Restart-Computer`) are denied in **all** modes.

### 2. Isolated Browser, MCP Subprocess Isolation & SSRF Protection
- `capri_browser_*` and `fetch_web_page` enforce strict `http://`/`https://` scheme validation, single-DNS IP pinning (`_SSRFGuardedNetworkBackend`), per-hop redirect checking, and an ephemeral `_SSRFGuardProxy` for headless Chromium/Edge (`use_js=True`) blocking loopback, RFC1918 private networks, link-local/cloud metadata (`169.254.169.254`), CGNAT, and obfuscated IP literals.
- External stdio MCP servers (`capri/core/mcp_client.py`) run with `CREATE_NO_WINDOW` and a minimal allowlisted base environment (`MCP_ALLOWED_BASE_ENV_KEYS`, rejecting proxy URLs with embedded `user:pass@` credentials) plus only variables explicitly declared in `mcp.servers[*].env`, preventing Capri's `.env` API keys from leaking to third-party MCP processes.
- Untrusted web pages, MCP outputs, and screen captures are wrapped in explicit untrusted delimiters (`<web_page_content untrusted="true">`, `<mcp_tool_output untrusted="true">`) with closing-tag neutralization, and `ToolPolicyEngine` enforces session-scoped prompt-injection taint tracking: once external untrusted content enters a chat session, cross-boundary local reads, outbound web calls, mutating/clipboard/shell sinks, and quoted/piped shell enum commands escalate to `ask` (or `deny` in `safe`). `read_clipboard` always requires confirmation (`ask` even in `trusted`, `deny` in `safe`).

### 3. Secrets, Memory Gate & Local Privacy
- API keys are stored locally in `%APPDATA%\Capri\.env` (isolated by Windows NTFS user-profile ACLs) and are automatically scrubbed from `config.yaml` on save.
- Local IPC across the Desktop Host, headless Brain, and Rust 2D Avatar uses per-user Windows Named Pipes (`\\.\pipe\capri-brain-<user>`, `\\.\pipe\capri-avatar-<user>`, `\\.\pipe\capri-cyberdeck-<user>`) enforcing an explicit owner/Admin/SYSTEM SDDL DACL (`D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)`), `PIPE_REJECT_REMOTE_CLIENTS`, fail-closed ACL creation, bounded versioned NDJSON (`v: 1`) framing, and a `Win32JobObject` (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) single process supervisor.
- LLM-proposed memory facts are staged in `pending_memory.json` and never enter `memory.json` or system prompts without explicit user approval. A dedicated secret/credential filter blocks passwords, API keys, tokens, PINs, and private keys at proposal, edit, approval, tool, and slash-command boundaries.
- `/bugreport` and runtime error surfaces redact API keys, Bearer tokens, JWTs, URL credentials, MCP env secrets, and local `C:\Users\<user>` paths, and never include `sessions.db`, `memory.json`, `pending_memory.json`, `emotion.json`, or `.env`.

### 4. Cloud Provider Data Boundary
- Persistent state (`sessions.db`, `memory.json`, `pending_memory.json`, `emotion.json`, `context.json`, and `.env`) is stored locally on disk under `%APPDATA%\Capri` and is never uploaded as an archive.
- Using a local OpenAI-compatible server (Ollama / LM Studio) keeps LLM inference on-device; optional cloud providers (`DeepSeek`, `Groq`, `Gemini`, `SambaNova`, `OpenRouter`, `OpenAI`, `Fish Audio`, `ElevenLabs`, `Edge TTS`) receive only the active request payload required for their capability.

## Code Signing Policy

- Official Windows release artifacts (`Capri.Desktop.exe`, `capri-brain.exe`, `capri-avatar-win.exe`, `Capri-Win-*-Setup.exe`, and `Capri-Win-*-Portable.zip`) are built via `.github/workflows/release.yml` (running `packaging/windows/build_v03_release.ps1 -LockedSync`) from commits that pass the automated test suite (`.github/workflows/ci.yml`).
- Only repository **maintainers / committers** (`clearbranch0123`) are authorized to trigger release builds and manage code-signing configuration.
- Current release artifacts (`v1.0.0`) are built on GitHub Actions with **Sigstore Build Provenance Attestations** (`actions/attest-build-provenance`, verifiable via `gh attestation verify`) and SHA-256 integrity verification (`SHA256SUMS-v1.0.0.txt`, checked automatically by the in-app updater), though they are not yet Authenticode-signed by a commercial/OSS CA certificate. Trusted CA code signing via GitHub Actions is planned once a commercial/OSS CA certificate is available.
- **Privacy guarantee:** Capri for Windows 11 collects zero telemetry, zero analytics, and transmits zero user data to any external server unless the user explicitly configures a cloud LLM/TTS/STT/Vision API key or invokes an opt-in web/MCP tool.
