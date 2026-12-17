# Capri for Windows 11 — IPC & Process Supervision Contracts (`v1`)

This directory defines the canonical, cross-runtime contracts connecting:
1. **Desktop Host (C# / .NET 10 WPF)** — primary user application, tray, global hotkeys, WinRT SMTC, screen region overlay, and process supervisor.
2. **Capri Brain (Python, headless, zero Qt)** — LLM streaming, `ToolPolicyEngine` (`SAFE`/`ASK`/`TRUSTED`), SQLite sessions, long-term memory, emotions, MCP, and voice (STT/TTS/Wake-Word).
3. **Native Avatar Runtime (Rust Win32)** — layered hardware-composited 2D desktop overlay (`capri-avatar-win.exe`).

---

## 1. Windows Named Pipe Channels

| Channel | Pipe Name Template | Owner (Server) | Clients | `max_line_bytes` | Schema |
|---|---|---|---|---:|---|
| `brain_ipc` | `\\.\pipe\capri-brain-<user>` | Python `capri-brain` | C# Desktop Host, CLI | `262144` (256 KiB) | [`schemas/brain_ipc.v1.schema.json`](schemas/brain_ipc.v1.schema.json) |
| `avatar_ipc` | `\\.\pipe\capri-avatar-<user>` | Rust `capri-avatar-win` | Python `capri-brain`, C# Desktop Host | `65536` (64 KiB) | [`schemas/avatar_ipc.v1.schema.json`](schemas/avatar_ipc.v1.schema.json) |
| `desktop_ipc` | `\\.\pipe\capri-cyberdeck-<user>` | C# Desktop Host (or legacy Cyberdeck) | Rust `capri-avatar-win`, CLI | `65536` (64 KiB) | [`schemas/desktop_ipc.v1.schema.json`](schemas/desktop_ipc.v1.schema.json) |

### Security Requirements (Mandatory, Fail-Closed)
Every Named Pipe server across all three runtimes MUST enforce:
- **Explicit Owner-Only DACL (SDDL):** `D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)` (Creator Owner, Built-in Administrators, Local System only).
- **Remote Client Blocking:** `PIPE_REJECT_REMOTE_CLIENTS` enabled on pipe creation.
- **Fail-Closed Creation:** If building the Security Descriptor or applying the ACL fails, the server MUST refuse to create/bind the pipe and MUST NOT fall back to a default unrestricted DACL.
- **Line Framing & Size Cap:** UTF-8 Newline-Delimited JSON (NDJSON, `\n`-terminated). Any frame exceeding the channel's `max_line_bytes`, invalid UTF-8, non-object JSON, or unsupported protocol version `v != 1` MUST be dropped/rejected safely without crashing the server.

---

## 2. Protocol Semantics (`v: 1`)

### Versioning
Every structured v1 frame MUST include `"v": 1` (integer). Legacy unversioned objects without `"v"` remain tolerated only on `avatar_ipc` and `desktop_ipc` during v0.2→v0.3 migration; `brain_ipc` strictly requires `"v": 1` and `"request_id"`.

### Request Correlation & Streaming (`brain_ipc`)
- Every client request MUST carry a non-empty string `request_id` (e.g. UUIDv4).
- All server replies (`kind: "response"` or `kind: "error"`) and streamed events (`kind: "event"`, e.g. `chat.delta`, `chat.tool_call`, `approval.request`, `chat.done`, `chat.cancelled`) MUST echo the originating `request_id`.
- Unsolicited server events (e.g. `voice.state`, `voice.level`, `avatar.event`, `system.status`) MUST use the sentinel `"request_id": "__event__"`.
- **Cancellation:** Sending `method: "chat.cancel"` with `params: { "target_request_id": "<id>" }` MUST abort the matching in-flight LLM stream or cancellable tool task and emit a terminal `event_type: "chat.cancelled"` for `<id>`.

### Standard Timeouts
- `connect_ms`: `500` ms
- `request_ms`: `15000` ms (unary RPC requests like `session.*`, `config.*`, `diagnostics.*`)
- `stream_idle_ms`: `60000` ms (max silence between streamed `chat.delta` / `event` frames before timeout)
- `heartbeat_ms`: `5000` ms (`ping` → `pong`)
- `shutdown_grace_ms`: `3000` ms (graceful exit after `shutdown` / `quit` before hard termination)

### Client Disconnect Semantics (Fail-Closed)
If the Desktop Host disconnects unexpectedly from `brain_ipc`:
1. Cancel any active LLM generation for that client connection.
2. **Deny all pending `ASK` tool approvals fail-closed** (never auto-approve on disconnect).
3. Release active microphone capture / Wake-Word audio streams if requested exclusively by that turn, and stop active TTS utterance playback.

---

## 3. Single Process Owner & Lifecycle Supervision

To eliminate race conditions between independent watchdogs:
- The **C# Desktop Host** is the **Single Process Owner** of both `capri-brain` and `capri-avatar-win`.
- Both child processes MUST be assigned to a shared Win32 Job Object configured with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`, guaranteeing instant zero-orphan cleanup if the Desktop Host crashes or is killed.
- **Health Checks & Restart Policy:**
  - Desktop Host probes `brain_ipc` (`method: "ping"`) and `avatar_ipc` (`control: "ping"` / process handle wait) every `5000` ms.
  - On unexpected crash/exit, Desktop Host restarts the failed child with exponential backoff (`500 ms → 1000 ms → 2000 ms → 5000 ms`), capped at **5 restarts per 60 seconds** (after which it surfaces a clear user error card instead of looping).
- **Graceful Shutdown:** Desktop Host sends `shutdown` to `brain_ipc` and `quit` to `avatar_ipc`, waits up to `3000` ms, then lets Job Object close terminate any stragglers.
- `--parent-pid` remains supported as a fallback safety guard only when a child is launched standalone outside a Job Object (e.g., E2E tests or direct CLI launch).

---

## 4. Rollback-Safe Profile Split (`config.yaml` vs `desktop_v03.json`)

Because already-released `v0.2.0-beta` binaries deserialize `%APPDATA%\Capri\config.yaml` without `extra="allow"`, storing `v0.3`-only settings inside `config.yaml` would risk losing them if a user rolls back to `v0.2.0-beta` and clicks Save:
- `%APPDATA%\Capri\config.yaml` stays strictly limited to shared `v0.2.0`-compatible settings (`llm`, `voice`, `vision`, `companion`, `ui`, `safety`, `mcp`).
- All `v0.3`-exclusive Desktop Host settings (Mica theme, WPF layout geometry, supervisor options) MUST be stored in `%APPDATA%\Capri\desktop_v03.json` so rollback to `v0.2.0-beta` is completely non-destructive.
