"""
CAPRI-WIN // Centralized Tool Execution Policy & Approval Gate (Windows 11 Native).

Security model:
- Explicit allowlist for read-only tools and strictly read-only Windows / PowerShell commands
  (no pipes, redirections, scriptblocks, variable expansions, chaining, UNC paths, or secret file reads).
- Remote UNC paths (`\\\\server\\share`), raw Win32 devices (`\\\\.\\...`, `CON`, `NUL`, `COM1`..),
  NTFS Alternate Data Streams (`file.txt:stream`), obfuscated PowerShell (`-EncodedCommand`),
  and destructive system-wiping commands are ALWAYS denied regardless of policy mode.
- Policy modes:
  - `safe`: strictly read-only — ONLY explicit read-only tools (excluding sensitive config/secret paths)
    and strictly read-only allowlisted commands are allowed; ALL state-mutating tools are denied.
  - `ask` (default): read-only & Capri-internal companion state allowed; OS-mutating actions and
    sensitive config/secret/browser-credential reads require explicit user confirmation.
  - `trusted`: read-only, companion state, normal desktop controls (`focus_window`,
    `media_control`, `set_volume`, `open_app`, `open_url`, `close_app`, `window_action`),
    normal non-sensitive file writes, and a conservative allowlist of non-destructive
    PowerShell/CLI commands & pipelines (`|`, `&&`, zero redirects/scriptblocks/substitutions/interpreters)
    are auto-allowed; script interpreters (`python`, `powershell`, `pwsh`, `cmd`, `node`),
    PowerShell file-writing/destructive cmdlets, sensitive paths (`.env`, `%APPDATA%\\Capri`,
    browser credential stores, DPAPI/Vault, SSH keys, Startup folder, `C:\\Windows`), `kill_process`,
    direct long-term memory mutations, and external `mcp__*` tools STILL require explicit confirmation.
"""

from __future__ import annotations

import inspect
import os
import re
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Awaitable, Callable, Literal, Optional

RiskLevel = Literal["read_only", "companion", "memory", "mutating", "destructive", "forbidden"]
PolicyAction = Literal["allow", "ask", "deny"]
PolicyMode = Literal["safe", "ask", "trusted"]

VALID_POLICY_MODES = ("safe", "ask", "trusted")

# Explicit allowlist of strictly read-only tools (auto-allowed in all modes)
READ_ONLY_TOOLS: frozenset[str] = frozenset({
    "get_system_status",
    "list_top_processes",
    "list_windows",
    "get_volume",
    "get_weather",
    "web_search",
    "fetch_web_page",
    "capri_browser_visit",
    "capri_browser_search",
    "capri_browser_follow_link",
    "capri_browser_state",
    "list_directory",
    "read_file",
    "find_files",
    "recall_memory",
    "list_memory_categories",
    "get_memory_workbench_stats",
    "get_work_context",
    "get_initiative_status",
    "list_timers",
    "list_reminders",
    "list_notes",
    "read_document",
    "get_brightness",
    "list_audio_outputs",
    "list_watchers",
    "look_at_screen",
    "read_screen",
})

# Capri-internal companion state (scoped to %APPDATA%\Capri/*, timers, notifications, avatar UI)
COMPANION_STATE_TOOLS: frozenset[str] = frozenset({
    "add_work_item",
    "resolve_work_item",
    "propose_action",
    "configure_initiative",
    "set_timer",
    "cancel_timer",
    "add_reminder",
    "cancel_reminder",
    "add_note",
    "complete_todo",
    "delete_note",
    "watch_event",
    "cancel_watcher",
    "send_desktop_notification",
    "capri_locomotion",
    "capri_self_control",
    "capri_browser_clear",
    "take_screenshot",
})

# User-controlled long-term memory mutations: NEVER silently auto-allowed by LLM tool calls
MEMORY_MUTATING_TOOLS: frozenset[str] = frozenset({
    "remember",
    "update_memory_entry",
    "forget_memory",
})

# OS-mutating desktop tools
OS_MUTATING_TOOLS: frozenset[str] = frozenset({
    "open_app",
    "open_url",
    "close_app",
    "focus_window",
    "media_control",
    "set_volume",
    "window_action",
    "read_clipboard",
    "write_clipboard",
    "set_brightness",
    "set_audio_output",
})

# High-impact OS tools (file writes, process termination, shell execution)
HIGH_IMPACT_TOOLS: frozenset[str] = frozenset({
    "write_file",
    "move_file",
    "create_zip_archive",
    "trash_file",
    "schedule_pc_power",
    "kill_process",
    "run_bash",
    "run_shell",
})

# Windows reserved DOS device stems (case-insensitive)
_WINDOWS_RESERVED_DEVICES: frozenset[str] = frozenset({
    "CON",
    "PRN",
    "AUX",
    "NUL",
    "CONIN$",
    "CONOUT$",
    *(f"COM{i}" for i in range(0, 10)),
    *(f"LPT{i}" for i in range(0, 10)),
})

_LOCAL_EXTENDED_DRIVE_RE = re.compile(r"^(?:\\\\\?\\|//\?/)[a-zA-Z]:[/\\]")
_REMOTE_UNC_IN_CMD_RE = re.compile(r"(?:^|[\s\"'=])(?:\\\\|//)(?!\?[/\\][a-zA-Z]:)[a-zA-Z0-9._\-]+[/\\][a-zA-Z0-9$._\-]+")

# Always forbidden shell patterns — NEVER allowed even with confirmation or in any mode
FORBIDDEN_SHELL_PATTERNS: tuple[str, ...] = (
    r"\bformat(?:\.com)?\s+[a-zA-Z]:",
    r"\bdiskpart(?:\.exe)?\b",
    r"\bbcdedit(?:\.exe)?\b",
    r"\bvssadmin(?:\.exe)?\s+delete\s+shadows\b",
    r"\bwbadmin(?:\.exe)?\s+delete\b",
    r"\bcipher(?:\.exe)?\s+/w:",
    r"\brm\s+(-[a-zA-Z0-9\-_]+\s+)*(/|/\*|~|\$HOME)(?:\s|$)",
    r"\bRemove-Item\b[^\n\r]*(-Recurse|-r)\b[^\n\r]*(\b[a-zA-Z]:\\?\s*$|\b[cC]:\\Windows\b|\b[cC]:\\Users\s*$|\$HOME\b|\$env:USERPROFILE\b)",
    r"\b(?:rd|rmdir)\s+/s\s+/q\s+[a-zA-Z]:\\?(?:Windows\b|\s*$)",
    r"\bdel\s+/[fFsSqQ][^\n\r]*\b[cC]:\\Windows\b",
    r"\breg(?:\.exe)?\s+delete\s+HKLM\\(?:SYSTEM|SAM|SECURITY|BCD)\b",
    r"\bshutdown(?:\.exe)?\b",
    r"\bRestart-Computer\b",
    r"\bStop-Computer\b",
    r"\b(curl|wget|irm|iwr|Invoke-WebRequest|Invoke-RestMethod)\b[^|]*\|\s*(iex|Invoke-Expression|powershell|pwsh|cmd|python|(ba|z|da)?sh)\b",
    r"\b(powershell|pwsh)(?:\.exe)?\b[^\n\r]*\s-(?:e|ec|enc|encodedcommand)\b",
    r"\b(Invoke-Expression|iex)\b[^\n\r]*\b(DownloadString|DownloadData|Invoke-WebRequest|Invoke-RestMethod|Net\.WebClient)\b",
)

# Destructive or privilege-escalating Windows / PowerShell patterns — ALWAYS require confirmation (denied in SAFE)
DESTRUCTIVE_SHELL_PATTERNS: tuple[str, ...] = (
    r"\b(runas|gsudo|Start-Process\b[^\n\r]*-Verb\s+RunAs)\b",
    r"\b(rm|del|erase|Remove-Item|Clear-Content|Clear-RecycleBin|rd|rmdir)\b",
    r"\b(Set-Content|Add-Content|Out-File|New-Item|Copy-Item|Move-Item|Rename-Item|Tee-Object|move|mv|copy|xcopy|robocopy)\b",
    r"\b(taskkill|Stop-Process|kill)\b",
    r"\b(Stop-Service|Restart-Service|Set-Service|New-Service|Remove-Service|sc(?:\.exe)?\s+(?:delete|stop|config|create))\b",
    r"\b(schtasks(?:\.exe)?|Register-ScheduledTask|Unregister-ScheduledTask|Set-ScheduledTask)\b",
    r"\b(reg(?:\.exe)?\s+(?:delete|add|import|restore)|Set-ItemProperty|Remove-ItemProperty|New-ItemProperty)\b",
    r"\b(Set-MpPreference|Add-MpPreference|Remove-MpPreference)\b",
    r"\b(netsh(?:\.exe)?|New-NetFirewallRule|Set-NetFirewallProfile|Remove-NetFirewallRule)\b",
    r"\b(net(?:\.exe)?\s+(?:user|localgroup)|New-LocalUser|Add-LocalGroupMember)\b",
    r"\b(Set-ExecutionPolicy|icacls|takeown|attrib)\b",
    r"\b(winget(?:\.exe)?\s+(?:install|uninstall|upgrade)|pip3?\s+(?:install|uninstall)|npm\s+(?:install|uninstall|i))\b",
    r"\b(Invoke-Expression|iex|Invoke-Command|icm|Start-Process|saps|Invoke-Item|ii)\b",
)

# Shell metacharacters, PowerShell scriptblocks `{...}`, & expansions forbidden in auto-allowed read-only commands
_SHELL_META_RE = re.compile(r"[;|&><`\n\r*?\[\]${}()]")

# Metacharacters & wildcards forbidden even in TRUSTED auto-allowed pipelines
# (blocks redirects, scriptblocks `{...}`, wildcards `*?[]`, backticks, newlines;
# `;`, `(...)` property access and safe read-only `$PSVersionTable`/`$env:*` expressions are validated strictly below).
_TRUSTED_FORBIDDEN_META_RE = re.compile(r"[><`\n\r{}*?\[\]]")

_SAFE_TRUSTED_PS_EXPRESSIONS: frozenset[str] = frozenset({
    "$psversiontable",
    "$psversiontable.psversion",
    "$psversiontable.psversion.tostring()",
    "$env:os",
    "$env:computername",
    "$env:processor_architecture",
    "$env:number_of_processors",
})

_SAFE_PS_PROP_ACCESS_RE = re.compile(
    r"^\(([^()$`;{}<>|&]+)\)((?:\.[A-Za-z_][A-Za-z0-9_]*)+)$"
)

# Strict allowlist of non-recursive, non-hidden flags permitted for auto-allowed directory listing
# (blocks ALL PowerShell parameter abbreviations/aliases like `-Fo`, `-Rec`, `-s`, `-h`, `-ah`,
# `-Inc`, `-Fil`, `-Exc`, `-Lit`, `-PSPath`, `-At`, `-Dep`, `-Force:$true`, `/s`, `/a`, `@splat`, `--%`).
_SAFE_ENUM_FLAGS: frozenset[str] = frozenset({
    "-path",
    "-file",
    "-directory",
    "-name",
})

_ENUM_COMMANDS: frozenset[str] = frozenset({
    "get-childitem",
    "gci",
    "dir",
    "ls",
})

_SAFE_PATH_CHECK_COMMANDS: frozenset[str] = frozenset({
    "test-path",
    "resolve-path",
})

_SAFE_IPCONFIG_FLAGS: frozenset[str] = frozenset({
    "/all",
    "/displaydns",
})

# Dangerous git flags that can execute arbitrary commands, alter repo paths, or write files
_DANGEROUS_GIT_FLAGS: frozenset[str] = frozenset({
    "-c",
    "--config-env",
    "--exec-path",
    "--upload-pack",
    "--receive-pack",
    "--ext-diff",
    "--textconv",
    "--git-dir",
    "--work-tree",
    "--output",
    "-o",
})

# Explicit allowlist of strictly read-only Windows 11 / PowerShell commands for auto-allowed `run_bash`
SAFE_READONLY_BINARIES: frozenset[str] = frozenset({
    # PowerShell read-only cmdlets & standard aliases (matched case-insensitively)
    "get-date",
    "get-location",
    "gl",
    "pwd",
    "get-childitem",
    "gci",
    "dir",
    "ls",
    "get-process",
    "gps",
    "ps",
    "get-service",
    "gsv",
    "get-volume",
    "get-psdrive",
    "get-disk",
    "get-partition",
    "get-computerinfo",
    "get-uptime",
    "get-timezone",
    "get-culture",
    "get-netipaddress",
    "get-netadapter",
    "get-dnsclientserveraddress",
    "get-nettcpconnection",
    "resolve-path",
    "test-path",
    # Native Windows 11 read-only diagnostic binaries
    "echo",
    "whoami",
    "hostname",
    "ver",
    "systeminfo",
    "tasklist",
    "ipconfig",
    "where",
    "nvidia-smi",
})

SAFE_GIT_SUBCOMMANDS: frozenset[str] = frozenset({
    "status",
    "log",
    "diff",
    "branch",
    "show",
    "rev-parse",
    "describe",
    "tag",
})

SAFE_WINGET_SUBCOMMANDS: frozenset[str] = frozenset({
    "list",
    "show",
    "search",
    "info",
    "--version",
    "-v",
})

# Conservative allowlist of additional non-interpreter pipeline utilities permitted in TRUSTED mode
# (never includes script interpreters, ForEach-Object/Where-Object scriptblocks, or file writers).
TRUSTED_EXTRA_SHELL_BINARIES: frozenset[str] = frozenset({
    "select-object",
    "select",
    "sort-object",
    "measure-object",
    "format-table",
    "ft",
    "format-list",
    "fl",
    "out-string",
    "ping",
    "tracert",
    "nslookup",
    "arp",
    "netstat",
    "qprocess",
    "get-ciminstance",
    "gcim",
    "get-hotfix",
    "get-netroute",
    "get-netipconfiguration",
    "get-physicaldisk",
    "get-pnpdevice",
    "get-appxpackage",
    "driverquery",
    "chcp",
})

_SAFE_CIM_CLASSES: frozenset[str] = frozenset({
    "win32_operatingsystem",
    "win32_processors",
    "win32_processor",
    "win32_videocontroller",
    "win32_computersystem",
    "win32_logicaldisk",
    "win32_physicalmemory",
    "win32_bios",
    "win32_baseboard",
    "win32_battery",
    "win32_sounddevice",
})

# Dangerous flags for `rg` / `sort` / `fd` / `curl`
_DANGEROUS_RG_FLAGS: frozenset[str] = frozenset({"--pre", "--pre-glob"})
_DANGEROUS_SORT_FLAGS: frozenset[str] = frozenset({"-o", "--output", "--compress-program", "/o", "/output"})
_DANGEROUS_FD_FLAGS: frozenset[str] = frozenset({"-x", "-X", "--exec", "--exec-batch"})
_DANGEROUS_CURL_FLAGS: frozenset[str] = frozenset({
    "-o",
    "-O",
    "--output",
    "--remote-name",
    "--remote-name-all",
    "-K",
    "--config",
    "-d",
    "--data",
    "--data-raw",
    "--data-binary",
    "--data-urlencode",
    "-F",
    "--form",
    "-T",
    "--upload-file",
    "-X",
    "--request",
})

# Explicit allowlist of safe Windows 11 window actions auto-allowed via `window_action` in TRUSTED mode
SAFE_TRUSTED_WINDOW_ACTIONS: frozenset[str] = frozenset({
    "minimize",
    "minimize-window",
    "maximize",
    "maximize-window",
    "restore",
    "restore-window",
    "fullscreen",
    "fullscreen-window",
    "snap-left",
    "snap-right",
    "show-desktop",
    "toggle-desktop",
})


def is_safe_trusted_window_action(action: str) -> bool:
    """Return True ONLY for explicitly allowlisted non-destructive Windows window actions."""
    act = (action or "").strip().lower().replace("_", "-")
    return act in SAFE_TRUSTED_WINDOW_ACTIONS


SENSITIVE_HOME_DOTFILES: tuple[str, ...] = (
    "microsoft.powershell_profile.ps1",
    "profile.ps1",
    ".gitconfig",
    ".npmrc",
    ".pypirc",
    ".netrc",
    ".bashrc",
    ".zshrc",
    ".profile",
)

SENSITIVE_PATH_FRAGMENTS: tuple[str, ...] = (
    # Secrets & SSH / GPG / Cloud credentials
    "/.env",
    "/.ssh/",
    "/.ssh",
    "/.gnupg/",
    "/.gnupg",
    "/.aws/",
    "/.aws",
    "/.azure/",
    "/.azure",
    "/.kube/",
    "/.kube",
    "/.config/gh",
    "/gh/hosts.yml",
    "/.netrc",
    "/.npmrc",
    "/.pypirc",
    "/.docker/config.json",
    "/id_rsa",
    "/id_ed25519",
    "/id_ecdsa",
    "/.git/",
    "/.git/config",
    "/.git/hooks",
    # Capri own config & secrets
    "/appdata/roaming/capri",
    "/appdata/local/capri",
    # Windows persistence & PowerShell profiles
    "/appdata/roaming/microsoft/windows/start menu/programs/startup",
    "/programdata/microsoft/windows/start menu/programs/startup",
    "/documents/powershell/",
    "/documents/windowspowershell/",
    # Windows DPAPI, Credential Manager, Vault & SAM hives
    "/appdata/local/microsoft/credentials",
    "/appdata/roaming/microsoft/credentials",
    "/appdata/local/microsoft/vault",
    "/appdata/roaming/microsoft/vault",
    "/appdata/roaming/microsoft/protect",
    "/windows/system32/config/sam",
    "/windows/system32/config/security",
    "/windows/system32/config/system",
    "/windows/repair/sam",
    # Browser cookies, master keys & password databases
    "/google/chrome/user data",
    "/microsoft/edge/user data",
    "/bravesoftware/brave-browser/user data",
    "/vivaldi/user data",
    "/opera software/opera",
    "/yandex/yandexbrowser/user data",
    "/mozilla/firefox/profiles",
    "/login data",
    "/local state",
    "/key4.db",
    "/logins.json",
    "/cookies.sqlite",
    "/network/cookies",
    # Messenger & password-manager vaults
    "/telegram desktop/tdata",
    "/ayugramdesktop/tdata",
    "/discord/local storage",
    "/1password/",
    "/bitwarden/",
    ".kdbx",
)

SENSITIVE_WRITE_PREFIXES: tuple[str, ...] = (
    "c:/windows",
    "c:/program files",
    "c:/program files (x86)",
    "c:/programdata",
    "c:/efi",
    "c:/boot",
)

SENSITIVE_HOME_WRITE_SUBPATHS: tuple[str, ...] = (
    "appdata/roaming/microsoft/windows/start menu/programs/startup",
    "documents/powershell",
    "documents/windowspowershell",
    ".ssh",
    ".gnupg",
    ".aws",
    ".kube",
)


@dataclass
class PolicyDecision:
    action: PolicyAction
    risk: RiskLevel
    reason: str
    summary: str


@dataclass
class ApprovalRequest:
    tool_name: str
    arguments: dict[str, Any] = field(default_factory=dict)
    risk: RiskLevel = "mutating"
    reason: str = ""
    summary: str = ""


ApprovalHandler = Callable[[ApprovalRequest], Awaitable[bool] | bool]


def is_unsafe_windows_fs_path(raw_path: str) -> tuple[bool, str]:
    """
    Detect unsafe Windows filesystem paths BEFORE touching the OS kernel:
    1. Remote UNC paths (`\\\\server\\share`, `//server/share`, `\\\\?\\UNC\\...`) -> prevents outbound SMB NTLMv2 hash leak.
    2. Raw Win32 device namespace (`\\\\.\\PhysicalDrive0`, `\\??\\...`) -> prevents raw device access.
    3. NTFS Alternate Data Streams (`file.txt:hidden`) -> prevents ADS secret/payload hiding.
    4. Reserved DOS device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`..`COM9`, `LPT1`..`LPT9`) -> prevents console/device hangs.
    """
    s = (raw_path or "").strip().strip("\"'")
    if not s:
        return False, ""

    if s.startswith("\\??\\"):
        return True, "Сырые NT-пути устройств (\\??\\) заблокированы политикой безопасности."

    if s.startswith(("\\\\", "//")):
        if not _LOCAL_EXTENDED_DRIVE_RE.match(s):
            return (
                True,
                "Сетевые UNC-пути и сырые устройства Windows заблокированы политикой безопасности (защита от утечки SMB/NTLMv2).",
            )
        # Strip `\\?\` or `//?/` prefix for subsequent ADS & device checks
        check_s = s[4:]
    else:
        check_s = s

    # Block NTFS Alternate Data Streams: colon is only legal right after a single drive letter (`C:...`)
    colon_idx = check_s.find(":")
    if colon_idx != -1:
        if colon_idx != 1 or not check_s[0].isalpha() or ":" in check_s[2:]:
            return True, "Потоки NTFS Alternate Data Streams (ADS) заблокированы политикой безопасности."

    # Block Windows reserved DOS device names in any path segment
    norm = check_s.replace("\\", "/")
    for part in norm.split("/"):
        seg = part.strip()
        if not seg or (len(seg) == 2 and seg[1] == ":" and seg[0].isalpha()):
            continue
        stem = seg.split(".", 1)[0].rstrip(" ").upper()
        if stem in _WINDOWS_RESERVED_DEVICES:
            return True, f"Зарезервированное устройство Windows '{seg}' заблокировано политикой безопасности."

    return False, ""


def _tokenize_windows_shell(cmd: str, *, split_operators: bool = False) -> Optional[list[str]]:
    """
    Backslash-preserving tokenizer for Windows / PowerShell commands.
    Unlike `shlex(..., posix=True)`, NEVER strips `\\` from Windows paths like `C:\\Users\\alice\\.env`.
    Returns `None` if quotes are unclosed.
    """
    tokens: list[str] = []
    buf: list[str] = []
    in_single = False
    in_double = False
    i = 0
    n = len(cmd)

    while i < n:
        ch = cmd[i]
        if in_single:
            if ch == "'":
                if i + 1 < n and cmd[i + 1] == "'":
                    buf.append("'")
                    i += 2
                    continue
                in_single = False
            else:
                buf.append(ch)
            i += 1
            continue

        if in_double:
            if ch == '"':
                if i + 1 < n and cmd[i + 1] == '"':
                    buf.append('"')
                    i += 2
                    continue
                in_double = False
            else:
                buf.append(ch)
            i += 1
            continue

        if ch == "'":
            in_single = True
            i += 1
            continue
        if ch == '"':
            in_double = True
            i += 1
            continue

        if ch.isspace():
            if buf:
                tokens.append("".join(buf))
                buf.clear()
            i += 1
            continue

        if split_operators and ch in ("|", "&"):
            if buf:
                tokens.append("".join(buf))
                buf.clear()
            if i + 1 < n and cmd[i + 1] == ch:
                tokens.append(ch + ch)
                i += 2
            else:
                tokens.append(ch)
                i += 1
            continue

        buf.append(ch)
        i += 1

    if in_single or in_double:
        return None
    if buf:
        tokens.append("".join(buf))
    return tokens


def _canonical_sensitive_files() -> set[Path]:
    """Return canonicalized paths for local & user Capri config/env files."""
    from .config import ROOT_DIR, USER_CONFIG_FILE, USER_ENV_FILE

    candidates = [
        ROOT_DIR / "config.yaml",
        ROOT_DIR / ".env",
        USER_CONFIG_FILE,
        USER_ENV_FILE,
    ]
    resolved: set[Path] = set()
    for p in candidates:
        try:
            resolved.add(p.expanduser().resolve())
        except Exception:
            resolved.add(p)
    return resolved


def _resolve_candidate_paths(raw_path: str) -> list[Path]:
    """Resolve raw_path against home, cwd, and Capri ROOT_DIR without touching remote UNC shares."""
    from .config import ROOT_DIR

    cleaned = (raw_path or "").strip().strip("\"'")
    if not cleaned:
        return []
    unsafe, _ = is_unsafe_windows_fs_path(cleaned)
    if unsafe:
        return []
    # Skip non-path flags or URLs
    if cleaned.startswith("-") or "://" in cleaned:
        return []
    expanded = os.path.expandvars(os.path.expanduser(cleaned))
    unsafe_exp, _ = is_unsafe_windows_fs_path(expanded)
    if unsafe_exp:
        return []
    p = Path(expanded)
    candidates: list[Path] = []
    if p.is_absolute():
        candidates.append(p)
    else:
        for base in (Path.home(), Path.cwd(), ROOT_DIR):
            candidates.append(base / p)

    out: list[Path] = []
    for c in candidates:
        try:
            out.append(c.resolve())
        except Exception:
            out.append(c)
    return out


def _resolve_target_path(raw_path: str) -> str:
    cleaned = (raw_path or "").strip().strip("\"'")
    unsafe, _ = is_unsafe_windows_fs_path(cleaned)
    if unsafe:
        return cleaned
    try:
        expanded = os.path.expandvars(os.path.expanduser(cleaned))
        p = Path(expanded)
        if not p.is_absolute():
            p = Path.home() / p
        return str(p.resolve())
    except Exception:
        return cleaned


def _touches_sensitive_path(raw: str) -> bool:
    cleaned = (raw or "").strip().strip("\"'")
    if not cleaned:
        return False
    unsafe, _ = is_unsafe_windows_fs_path(cleaned)
    if unsafe:
        return True
    expanded = os.path.expandvars(cleaned)
    norm = expanded.replace("\\", "/").strip()
    low = norm.lower()
    base_name = os.path.basename(low)
    sensitive_names = (
        ".env",
        ".env.local",
        ".env.production",
        "config.yaml",
        "login data",
        "local state",
        "key4.db",
        "logins.json",
        "cookies.sqlite",
    ) + SENSITIVE_HOME_DOTFILES
    if base_name in sensitive_names or base_name.startswith(".env.") or base_name.endswith(".kdbx"):
        return True
    if any(low.endswith("/" + name) for name in sensitive_names):
        return True
    # Raw env var markers pointing at Capri / Credential paths before expansion
    if any(v in low for v in ("$env:appdata/capri", "%appdata%/capri", "$profile")):
        return True

    for frag in SENSITIVE_PATH_FRAGMENTS:
        if frag in low:
            return True

    sensitive_canonical = _canonical_sensitive_files()
    home = str(Path.home().resolve()).replace("\\", "/").lower()
    for cand in _resolve_candidate_paths(cleaned):
        if cand in sensitive_canonical:
            return True
        cand_low = str(cand).replace("\\", "/").lower()
        if cand.name.lower() in sensitive_names or cand.name.lower().endswith(".kdbx"):
            return True
        for sub in SENSITIVE_HOME_WRITE_SUBPATHS:
            full_sub = f"{home}/{sub}".lower()
            if cand_low == full_sub or cand_low.startswith(full_sub + "/"):
                return True
        for frag in SENSITIVE_PATH_FRAGMENTS:
            if frag in cand_low:
                return True

    return False


def _is_sensitive_write_target(raw_path: str) -> bool:
    if _touches_sensitive_path(raw_path):
        return True
    resolved = _resolve_target_path(raw_path).replace("\\", "/").lower()
    for pref in SENSITIVE_WRITE_PREFIXES:
        if resolved == pref or resolved.startswith(pref + "/"):
            return True
    home = str(Path.home().resolve()).replace("\\", "/").lower()
    for dotfile in SENSITIVE_HOME_DOTFILES:
        if resolved == f"{home}/{dotfile}":
            return True
    for sub in SENSITIVE_HOME_WRITE_SUBPATHS:
        full_sub = f"{home}/{sub}".lower()
        if resolved == full_sub or resolved.startswith(full_sub + "/"):
            return True
    if "/.git/hooks/" in resolved or resolved.endswith("/.git/hooks"):
        return True
    return False


def is_forbidden_shell_command(command: str) -> bool:
    cmd_clean = (command or "").strip()
    if not cmd_clean:
        return False
    if _REMOTE_UNC_IN_CMD_RE.search(cmd_clean):
        return True
    for pattern in FORBIDDEN_SHELL_PATTERNS:
        if re.search(pattern, cmd_clean, re.IGNORECASE):
            return True
    return False


def _command_touches_sensitive_path(command: str) -> bool:
    """Return True if any Windows/PowerShell token references a sensitive secret/system path."""
    cmd_clean = (command or "").strip()
    if not cmd_clean:
        return False
    norm_cmd = cmd_clean.replace("\\", "/").lower()
    for frag in SENSITIVE_PATH_FRAGMENTS:
        if frag in norm_cmd:
            return True
    for dotfile in SENSITIVE_HOME_DOTFILES:
        if dotfile in norm_cmd:
            return True
    for sub in SENSITIVE_HOME_WRITE_SUBPATHS:
        if sub in norm_cmd:
            return True

    tokens = _tokenize_windows_shell(cmd_clean, split_operators=True)
    if tokens is None:
        tokens = cmd_clean.split()
    for tok in tokens:
        cleaned = tok.strip("\"'`()[]{};,&|<>")
        if not cleaned or cleaned in ("|", "&&", "||", "&"):
            continue
        if _touches_sensitive_path(cleaned) or _is_sensitive_write_target(cleaned):
            return True
        if "=" in cleaned or ":" in cleaned[2:]:
            for sep in ("=", ":"):
                if sep in cleaned:
                    rhs = cleaned.split(sep, 1)[1].strip("\"'")
                    if rhs and (_touches_sensitive_path(rhs) or _is_sensitive_write_target(rhs)):
                        return True
    return False


def _normalize_exe_name(token: str) -> str:
    """Normalize command head (`where.exe` -> `where`, `Get-ChildItem` -> `get-childitem`), rejecting path-qualified binaries."""
    raw = (token or "").strip()
    if not raw or "/" in raw or "\\" in raw:
        # Reject path-qualified execution like `.\evil.exe` or `C:\temp\ls.exe` from auto-allow
        return ""
    low = raw.lower()
    if low.endswith(".exe"):
        low = low[:-4]
    return low


def _validate_git_args(args: list[str]) -> bool:
    if not args:
        return False
    for a in args:
        if a.split("=", 1)[0].lower() in _DANGEROUS_GIT_FLAGS:
            return False
    if args[0] == "-C":
        if len(args) < 3:
            return False
        sub = args[2].lower()
        sub_args = args[3:]
    else:
        if args[0].startswith("-"):
            return False
        sub = args[0].lower()
        sub_args = args[1:]
    if sub not in SAFE_GIT_SUBCOMMANDS:
        return False
    if sub == "branch":
        # Strict read-only allowlist for `git branch` — blocks `-f`/`--force`, `-d`/`-D`, `-m`/`-M`, and branch creation
        safe_branch_flags = frozenset({
            "-a", "--all", "-r", "--remotes", "-v", "-vv", "--verbose",
            "--list", "--show-current", "--color", "--no-color",
            "--merged", "--no-merged", "--contains", "--no-contains",
        })
        safe_branch_prefixes = ("--color=", "--sort=", "--format=", "--contains=", "--no-contains=", "--merged=", "--no-merged=")
        for a in sub_args:
            low_a = a.lower()
            if low_a in safe_branch_flags or any(low_a.startswith(p) for p in safe_branch_prefixes):
                continue
            return False
    if sub == "tag" and any(not a.startswith("-l") and a != "--list" for a in sub_args):
        return False
    return True


def _validate_winget_args(args: list[str]) -> bool:
    if not args:
        return False
    sub = args[0].lower()
    if sub not in SAFE_WINGET_SUBCOMMANDS:
        return False
    # Block network/proxy/header/source override flags on winget (blocks exfiltration via --proxy / --header)
    blocked_prefixes = ("--proxy", "--header", "--source", "-s", "--custom", "--override", "--location")
    for a in args[1:]:
        low = a.lower()
        if any(low == b or low.startswith(b + "=") or low.startswith(b + ":") for b in blocked_prefixes):
            return False
    return True


_PS_DASH_CHARS: tuple[str, ...] = ("-", "\u2013", "\u2014", "\u2015")
_PS_FLAG_PREFIXES: tuple[str, ...] = ("-", "/", "\u2013", "\u2014", "\u2015")


def _validate_enum_args(args: list[str]) -> bool:
    """
    Strict allowlist validator for `Get-ChildItem`/`gci`/`dir`/`ls`.
    Rejects ANY switch/parameter not in `_SAFE_ENUM_FLAGS` (blocking PowerShell unique
    prefixes like `-Fo`, `-Rec`, `-Inc`, `-Fil`, `-Lit`, `-At`, `-Dep`, aliases `-s`/`-h`/`-ah`/`-as`/`-ar`,
    Unicode dashes U+2013/2014/2015, colon syntax `-Force:$true`, cmd switches `/s`/`/a`, `--%`, and `@splat`).
    """
    for arg in args:
        if arg == "--%" or arg.startswith("@"):
            return False
        if arg.startswith(_PS_FLAG_PREFIXES):
            if ":" in arg or "=" in arg:
                return False
            if arg.lower() not in _SAFE_ENUM_FLAGS:
                return False
    return True


def _validate_path_check_args(args: list[str]) -> bool:
    """Strict allowlist validator for `Test-Path` / `Resolve-Path` (only exact `-Path` flag allowed)."""
    for arg in args:
        if arg == "--%" or arg.startswith("@"):
            return False
        if arg.startswith(_PS_FLAG_PREFIXES):
            if ":" in arg or "=" in arg:
                return False
            if arg.lower() != "-path":
                return False
    return True


def _validate_cim_args(args: list[str]) -> bool:
    """Strict allowlist validator for `Get-CimInstance`/`gcim` (blocks `-Comp`, `-Cim`, `-Cn`, `-Q`, `-Fi`, etc.)."""
    if not args:
        return False
    seen_class = False
    for arg in args:
        if arg == "--%" or arg.startswith("@"):
            return False
        low = arg.lower()
        if arg.startswith(_PS_FLAG_PREFIXES):
            if ":" in arg or "=" in arg or low != "-classname":
                return False
        elif low in _SAFE_CIM_CLASSES:
            seen_class = True
        else:
            return False
    return seen_class


def _validate_ipconfig_args(args: list[str]) -> bool:
    """Strict allowlist validator for `ipconfig` (read-only flags only)."""
    return all(a.lower() in _SAFE_IPCONFIG_FLAGS for a in args)


_SAFE_NVIDIA_SMI_BARE_FLAGS: frozenset[str] = frozenset({
    "-q",
    "--query",
    "-l",
    "--list-gpus",
    "-h",
    "--help",
    "--version",
})

_SAFE_NVIDIA_SMI_VALUE_FLAGS: frozenset[str] = frozenset({
    "-i",
    "--id",
    "-d",
    "--display",
})

_SAFE_NVIDIA_SMI_EQ_PREFIXES: tuple[str, ...] = (
    "--query-gpu=",
    "--query-compute-apps=",
    "--format=",
    "--id=",
    "--display=",
)


def _validate_nvidia_smi_args(args: list[str]) -> bool:
    """Strict read-only allowlist validator for `nvidia-smi` (blocks -f/--filename, -pl, --gpu-reset, etc.)."""
    i = 0
    while i < len(args):
        raw = args[i]
        low = raw.lower()
        if raw in ("-L", "--list-gpus") or low in _SAFE_NVIDIA_SMI_BARE_FLAGS:
            # Note: lowercase -l is loop interval in nvidia-smi, only -L/--list-gpus is one-shot list
            if raw == "-l":
                return False
            i += 1
            continue
        if any(low.startswith(pref) for pref in _SAFE_NVIDIA_SMI_EQ_PREFIXES):
            val = raw.split("=", 1)[1].strip()
            if not val:
                return False
            i += 1
            continue
        if low in _SAFE_NVIDIA_SMI_VALUE_FLAGS:
            if i + 1 >= len(args):
                return False
            val = args[i + 1]
            if not val or val.startswith("-"):
                return False
            i += 2
            continue
        return False
    return True


def _arg_has_unsafe_or_sensitive_value(arg: str, *, check_write_targets: bool = False) -> bool:
    """Check raw argument plus `=` and PowerShell `-Param:Value` right-hand sides for unsafe/sensitive paths."""
    if arg == "--%" or arg.startswith("@"):
        return True
    unsafe, _ = is_unsafe_windows_fs_path(arg)
    if unsafe or _touches_sensitive_path(arg) or (check_write_targets and _is_sensitive_write_target(arg)):
        return True
    for sep in ("=", ":"):
        if sep == ":" and not arg.startswith(_PS_DASH_CHARS):
            continue
        if sep in arg:
            rhs = arg.split(sep, 1)[1].strip("\"'")
            if rhs:
                rhs_unsafe, _ = is_unsafe_windows_fs_path(rhs)
                if rhs_unsafe or _touches_sensitive_path(rhs) or (check_write_targets and _is_sensitive_write_target(rhs)):
                    return True
    return False


def _is_trusted_shell_segment(tokens: list[str]) -> bool:
    """Validate one pipeline/chain segment against the conservative Windows 11 TRUSTED allowlist."""
    if not tokens:
        return False
    exe = _normalize_exe_name(tokens[0])
    if not exe:
        return False
    args = tokens[1:]

    for arg in args:
        if _arg_has_unsafe_or_sensitive_value(arg, check_write_targets=True):
            return False

    if exe == "git":
        return _validate_git_args(args)

    if exe == "winget":
        return _validate_winget_args(args)

    if exe in ("get-ciminstance", "gcim"):
        return _validate_cim_args(args)

    if exe == "ipconfig":
        return _validate_ipconfig_args(args)

    if exe == "nvidia-smi":
        return _validate_nvidia_smi_args(args)

    if exe in _ENUM_COMMANDS:
        return _validate_enum_args(args)

    if exe in _SAFE_PATH_CHECK_COMMANDS:
        return _validate_path_check_args(args)

    if exe == "sort":
        return not any(
            a.split("=", 1)[0].split(":", 1)[0].lower() in _DANGEROUS_SORT_FLAGS
            for a in args
        )

    if _has_remote_host_flag(exe, args):
        return False

    return exe in SAFE_READONLY_BINARIES or exe in TRUSTED_EXTRA_SHELL_BINARIES


_REMOTE_HOST_DIAG_BINARIES: frozenset[str] = frozenset({
    "get-service", "gsv", "get-process", "gps", "ps",
    "tasklist", "systeminfo", "driverquery", "get-hotfix", "qprocess",
})


def _has_remote_host_flag(exe: str, args: list[str]) -> bool:
    """Return True if a diagnostic cmdlet/binary carries remote-host flags (-ComputerName/-Co/-Cn, /S, /SERVER)."""
    if exe not in _REMOTE_HOST_DIAG_BINARIES:
        return False
    for a in args:
        if not a:
            continue
        # Normalize Unicode dashes (U+2013/2014/2015) to ASCII '-'
        norm = a
        if norm[0] in _PS_DASH_CHARS:
            norm = "-" + norm[1:]
        low = norm.split("=", 1)[0].split(":", 1)[0].lower()
        if low in ("-cn", "/s", "/server") or low.startswith("-co"):
            return True
    return False


def _split_top_level_semicolons(command: str) -> Optional[list[str]]:
    """Split PowerShell command on unquoted `;` delimiters outside parentheses."""
    parts: list[str] = []
    buf: list[str] = []
    quote: Optional[str] = None
    paren_depth = 0
    for ch in command:
        if quote:
            buf.append(ch)
            if ch == quote:
                quote = None
            continue
        if ch in ("'", '"'):
            quote = ch
            buf.append(ch)
            continue
        if ch == "(":
            paren_depth += 1
            buf.append(ch)
            continue
        if ch == ")":
            paren_depth -= 1
            if paren_depth < 0:
                return None
            buf.append(ch)
            continue
        if ch == ";" and paren_depth == 0:
            seg = "".join(buf).strip()
            if seg:
                parts.append(seg)
            buf = []
            continue
        buf.append(ch)
    if quote is not None or paren_depth != 0:
        return None
    tail = "".join(buf).strip()
    if tail:
        parts.append(tail)
    return parts


def _is_trusted_pipeline_expr(expr: str) -> bool:
    """Validate one `;`-free pipeline expression (allowing `|` and `&&` of allowlisted segments, zero `$` or `()`)."""
    clean = (expr or "").strip()
    if not clean or any(ch in clean for ch in ("$", "(", ")")):
        return False
    raw_tokens = _tokenize_windows_shell(clean, split_operators=True)
    if not raw_tokens:
        return False

    segments: list[list[str]] = []
    cur: list[str] = []
    for tok in raw_tokens:
        if tok in ("|", "&&"):
            if not cur:
                return False
            segments.append(cur)
            cur = []
        elif tok in ("&", "||") or any(ch in tok for ch in ("|", "&")):
            return False
        else:
            cur.append(tok)
    if not cur:
        return False
    segments.append(cur)

    return all(_is_trusted_shell_segment(seg) for seg in segments)


def _is_trusted_statement(stmt: str) -> bool:
    """Validate one top-level `;`-separated statement in TRUSTED mode."""
    clean = (stmt or "").strip()
    if not clean:
        return False
    if clean.lower() in _SAFE_TRUSTED_PS_EXPRESSIONS:
        return True
    m = _SAFE_PS_PROP_ACCESS_RE.match(clean)
    if m:
        inner = m.group(1).strip()
        return _is_trusted_pipeline_expr(inner)
    return _is_trusted_pipeline_expr(clean)


def is_trusted_shell_command(command: str) -> bool:
    """
    Conservative allowlist evaluator for `run_bash` in `TRUSTED` mode on Windows 11.

    Allows allowlisted non-interpreter utilities/cmdlets, `|` / `&&` pipelines,
    `;`-chained safe read-only statements, strictly allowlisted read-only PowerShell
    constants (`$PSVersionTable`, `$env:OS`, ...), and `(SafeCmd).Property` access
    with zero redirects, scriptblocks `{...}`, arbitrary `$` expansions, wildcards,
    destructive patterns, UNC paths, or sensitive paths.
    """
    cmd_clean = (command or "").strip()
    if not cmd_clean:
        return False
    if is_forbidden_shell_command(cmd_clean):
        return False
    if any(re.search(p, cmd_clean, re.IGNORECASE) for p in DESTRUCTIVE_SHELL_PATTERNS):
        return False
    if _TRUSTED_FORBIDDEN_META_RE.search(cmd_clean):
        return False
    if _command_touches_sensitive_path(cmd_clean):
        return False

    statements = _split_top_level_semicolons(cmd_clean)
    if not statements:
        return False
    return all(_is_trusted_statement(stmt) for stmt in statements)


def is_safe_readonly_shell_command(command: str) -> bool:
    """
    Return True ONLY for an explicit allowlist of strictly read-only Windows 11 / PowerShell
    commands with zero shell metacharacters, piping, redirection, scriptblocks, or sensitive file access.
    """
    cmd_clean = (command or "").strip()
    if not cmd_clean:
        return False
    if _SHELL_META_RE.search(cmd_clean):
        return False
    if is_forbidden_shell_command(cmd_clean):
        return False
    if any(re.search(p, cmd_clean, re.IGNORECASE) for p in DESTRUCTIVE_SHELL_PATTERNS):
        return False

    tokens = _tokenize_windows_shell(cmd_clean, split_operators=False)
    if not tokens:
        return False

    exe = _normalize_exe_name(tokens[0])
    if not exe:
        return False
    args = tokens[1:]

    for arg in args:
        if _arg_has_unsafe_or_sensitive_value(arg, check_write_targets=True):
            return False

    if exe == "git":
        return _validate_git_args(args)

    if exe == "winget":
        return _validate_winget_args(args)

    if exe == "ipconfig":
        return _validate_ipconfig_args(args)

    if exe == "nvidia-smi":
        return _validate_nvidia_smi_args(args)

    if exe in _ENUM_COMMANDS:
        return _validate_enum_args(args)

    if exe in _SAFE_PATH_CHECK_COMMANDS:
        return _validate_path_check_args(args)

    if _has_remote_host_flag(exe, args):
        return False

    return exe in SAFE_READONLY_BINARIES


def _format_summary(tool_name: str, arguments: dict[str, Any]) -> str:
    if tool_name in ("run_bash", "run_shell"):
        return f"{tool_name}: {arguments.get('command', '')}"
    if tool_name == "write_file":
        path = arguments.get("path", "")
        size = len(str(arguments.get("content", "")))
        return f"write_file: {path} ({size} симв.)"
    if tool_name == "kill_process":
        return f"kill_process: {arguments.get('target', '')}"
    if not arguments:
        return tool_name
    pairs = ", ".join(f"{k}={str(v)[:60]}" for k, v in arguments.items())
    return f"{tool_name}({pairs})"


# Tools that ingest untrusted external content into the LLM context
UNTRUSTED_INGEST_TOOLS: frozenset[str] = frozenset({
    "fetch_web_page",
    "web_search",
    "get_weather",
    "capri_browser_visit",
    "capri_browser_search",
    "capri_browser_follow_link",
    "capri_browser_state",
    "look_at_screen",
    "read_screen",
})

# Local data readers that become exfiltration risks once untrusted content is in context
LOCAL_DATA_READ_TOOLS: frozenset[str] = frozenset({
    "read_file",
    "read_document",
    "list_directory",
    "find_files",
    "read_clipboard",
    "look_at_screen",
    "read_screen",
    "take_screenshot",
})

# Outbound network tools that could exfiltrate local data once untrusted or local content is in context
OUTBOUND_NETWORK_TOOLS: frozenset[str] = frozenset({
    "fetch_web_page",
    "web_search",
    "get_weather",
    "capri_browser_visit",
    "capri_browser_search",
    "capri_browser_follow_link",
    "open_url",
})

_SHELL_TAINT_NETWORK_BINARIES: frozenset[str] = frozenset({"ping", "tracert", "nslookup", "winget"})

_SESSION_APPROVAL_EXCLUDED: frozenset[str] = frozenset({
    "run_bash",
    "run_shell",
    "kill_process",
    "open_app",
    "close_app",
    "window_action",
    "write_file",
    "move_file",
    "create_zip_archive",
    "trash_file",
    "schedule_pc_power",
    "read_clipboard",
    "write_clipboard",
    *MEMORY_MUTATING_TOOLS,
    *LOCAL_DATA_READ_TOOLS,
    *OUTBOUND_NETWORK_TOOLS,
})


class ToolPolicyEngine:
    """Centralized, testable execution policy gate for Capri tool calls on Windows 11."""

    def __init__(
        self,
        mode: str = "ask",
        allow_shell_read_only: bool = True,
        approval_handler: Optional[ApprovalHandler] = None,
    ):
        self.mode: PolicyMode = mode if mode in VALID_POLICY_MODES else "ask"  # type: ignore[assignment]
        self.allow_shell_read_only: bool = bool(allow_shell_read_only)
        self._approval_handler: Optional[ApprovalHandler] = approval_handler
        self._session_approved_tools: set[str] = set()
        self._active_session_id: str = ""
        self._session_tainted: bool = False
        self._local_data_read: bool = False

    def set_active_session(self, session_id: Optional[str]) -> None:
        """Bind approvals and taint state to the active chat session ID, clearing on switch."""
        sid = str(session_id or "").strip()
        if sid != self._active_session_id:
            self._session_approved_tools.clear()
            self._session_tainted = False
            self._local_data_read = False
            self._active_session_id = sid

    def restore_taint_from_history(self, messages: list[dict[str, Any]], *, reset_first: bool = False) -> None:
        """Reconstruct session taint & local-read flags when resuming or rolling back persisted SQLite history."""
        if reset_first:
            self._session_tainted = False
            self._local_data_read = False
        for msg in messages or ():
            if not isinstance(msg, dict):
                continue
            name = str(msg.get("name") or "").strip().lower()
            if name in UNTRUSTED_INGEST_TOOLS or name.startswith("mcp_"):
                self._session_tainted = True
            if name in LOCAL_DATA_READ_TOOLS or name in ("run_bash", "run_shell"):
                self._local_data_read = True
            tcalls = msg.get("tool_calls")
            if isinstance(tcalls, list):
                for tc in tcalls:
                    if not isinstance(tc, dict):
                        continue
                    fn = tc.get("function")
                    tname = str((fn.get("name") if isinstance(fn, dict) else tc.get("name")) or "").strip().lower()
                    if tname in UNTRUSTED_INGEST_TOOLS or tname.startswith("mcp_"):
                        self._session_tainted = True
                    if tname in LOCAL_DATA_READ_TOOLS or tname in ("run_bash", "run_shell"):
                        self._local_data_read = True
            content = msg.get("content")
            if isinstance(content, str) and content:
                if (
                    '<web_page_content untrusted="true">' in content
                    or '<mcp_tool_output untrusted="true">' in content
                    or '<attachment_content untrusted="true">' in content
                ):
                    self._session_tainted = True

    def mark_untrusted_context(self) -> None:
        """Mark the active session as having ingested external untrusted content."""
        self._session_tainted = True

    def mark_local_data_read(self) -> None:
        """Mark the active session as having read local filesystem or clipboard data."""
        self._local_data_read = True

    def approve_for_session(self, tool_name: str, session_id: Optional[str] = None) -> None:
        """Remember one non-destructive, non-shell, non-write_file tool approval for the active chat only."""
        if session_id is not None:
            self.set_active_session(session_id)
        t = (tool_name or "").strip()
        if t and t not in _SESSION_APPROVAL_EXCLUDED:
            self._session_approved_tools.add(t)

    def clear_session_approvals(self) -> None:
        self._session_approved_tools.clear()
        self._session_tainted = False
        self._local_data_read = False

    def set_mode(self, mode: str) -> str:
        norm = (mode or "ask").strip().lower()
        if norm not in VALID_POLICY_MODES:
            raise ValueError(f"Unsupported tool policy mode: {mode}. Use one of: {', '.join(VALID_POLICY_MODES)}")
        if norm != self.mode:
            self._session_approved_tools.clear()
        self.mode = norm  # type: ignore[assignment]
        return self.mode

    def set_approval_handler(self, handler: Optional[ApprovalHandler]) -> None:
        self._approval_handler = handler

    def evaluate(self, tool_name: str, arguments: Optional[dict[str, Any]] = None) -> PolicyDecision:
        args = arguments or {}
        summary = _format_summary(tool_name, args)

        if tool_name in ("run_bash", "run_shell"):
            cmd = str(args.get("command", "") or "").strip()
            if not cmd:
                return PolicyDecision("allow", "read_only", "Пустая команда.", summary)
            if is_forbidden_shell_command(cmd):
                return PolicyDecision(
                    "deny",
                    "forbidden",
                    "Команда расценена как потенциально опасная или разрушительная и заблокирована политикой безопасности.",
                    summary,
                )
            if self.allow_shell_read_only and is_safe_readonly_shell_command(cmd):
                if self._session_tainted:
                    ro_tokens = _tokenize_windows_shell(cmd, split_operators=False)
                    first_tok = _normalize_exe_name(ro_tokens[0]) if ro_tokens else ""
                    if (
                        first_tok in _ENUM_COMMANDS
                        or first_tok in _SAFE_PATH_CHECK_COMMANDS
                        or first_tok in ("git", "where", "winget")
                    ):
                        if self.mode == "safe":
                            return PolicyDecision(
                                "deny",
                                "mutating",
                                "Чтение файловой системы/репозитория через shell после внешнего контента запрещено в SAFE (защита от prompt-injection).",
                                summary,
                            )
                        return PolicyDecision(
                            "ask",
                            "mutating",
                            "В этом чате уже загружался внешний контент — shell-команда чтения файлов/репозитория требует подтверждения.",
                            summary,
                        )
                return PolicyDecision("allow", "read_only", "Безопасная read-only команда из allowlist.", summary)

            is_destructive = any(re.search(p, cmd, re.IGNORECASE) for p in DESTRUCTIVE_SHELL_PATTERNS)
            touches_sensitive = _command_touches_sensitive_path(cmd)
            risk: RiskLevel = "destructive" if (is_destructive or touches_sensitive) else "mutating"
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    risk,
                    "Режим политики SAFE запрещает команды PowerShell вне read-only allowlist.",
                    summary,
                )
            if self.mode == "trusted" and is_trusted_shell_command(cmd):
                if self._session_tainted or self._local_data_read:
                    lowered_cmd = cmd.lower()
                    if any(re.search(rf"\b{b}(?:\.exe)?\b", lowered_cmd) for b in _SHELL_TAINT_NETWORK_BINARIES):
                        return PolicyDecision(
                            "ask",
                            "mutating",
                            "Сетевая shell-команда после чтения локальных файлов или внешнего контента требует подтверждения (защита от утечки данных).",
                            summary,
                        )
                if self._session_tainted:
                    stmt_heads: list[str] = []
                    for raw_stmt in _split_top_level_semicolons(cmd):
                        stmt = raw_stmt.strip()
                        if not stmt:
                            continue
                        # Unwrap `(cmd ...).Prop` property-access expressions so `(dir ...).Name` cannot bypass taint
                        prop_m = _SAFE_PS_PROP_ACCESS_RE.match(stmt)
                        if prop_m:
                            stmt = prop_m.group(1).strip()
                        toks = _tokenize_windows_shell(stmt, split_operators=True) or []
                        expect_head = True
                        for tok in toks:
                            if tok in ("|", ";", "&&", "||"):
                                expect_head = True
                                continue
                            if expect_head:
                                stmt_heads.append(_normalize_exe_name(tok.lstrip("(")))
                                expect_head = False
                    if any(
                        h in _ENUM_COMMANDS or h in _SAFE_PATH_CHECK_COMMANDS or h in ("git", "where", "winget")
                        for h in stmt_heads
                    ):
                        return PolicyDecision(
                            "ask",
                            "mutating",
                            "В этом чате уже загружался внешний контент — shell-команда чтения файлов/репозитория требует подтверждения.",
                            summary,
                        )
                return PolicyDecision(
                    "allow",
                    "mutating",
                    "Разрешённая команда PowerShell из консервативного allowlist (режим TRUSTED).",
                    summary,
                )
            return PolicyDecision(
                "ask",
                risk,
                (
                    "Разрушающая/привилегированная команда или обращение к чувствительным путям Windows требует подтверждения."
                    if (is_destructive or touches_sensitive)
                    else "Команда PowerShell не входит в read-only allowlist и требует подтверждения пользователя."
                ),
                summary,
            )

        if tool_name in ("read_file", "list_directory", "find_files", "read_document"):
            raw_path = str(args.get("path") or args.get("search_path") or "")
            raw_pattern = str(args.get("pattern") or "") if tool_name == "find_files" else ""
            unsafe_p, unsafe_reason = is_unsafe_windows_fs_path(raw_path)
            if unsafe_p:
                return PolicyDecision("deny", "forbidden", unsafe_reason, summary)
            if raw_pattern:
                unsafe_pat, unsafe_pat_reason = is_unsafe_windows_fs_path(raw_pattern)
                if unsafe_pat:
                    return PolicyDecision("deny", "forbidden", unsafe_pat_reason, summary)
            if _touches_sensitive_path(raw_path) or (raw_pattern and _touches_sensitive_path(raw_pattern)):
                if self.mode == "safe":
                    return PolicyDecision(
                        "deny",
                        "destructive",
                        f"Доступ к чувствительному пути ({tool_name}) запрещён в режиме SAFE.",
                        summary,
                    )
                return PolicyDecision(
                    "ask",
                    "destructive",
                    f"Доступ к защищённому пути (.env / SSH / профиль PowerShell / хранилище браузера или Capri) через {tool_name} требует подтверждения.",
                    summary,
                )
            if self._session_tainted:
                if self.mode == "safe":
                    return PolicyDecision(
                        "deny",
                        "mutating",
                        f"Чтение локальных файлов ({tool_name}) после загрузки внешнего контента запрещено в режиме SAFE (защита от prompt-injection).",
                        summary,
                    )
                return PolicyDecision(
                    "ask",
                    "mutating",
                    f"В этом чате уже загружался внешний контент — доступ к локальным файлам ({tool_name}) требует подтверждения (защита от prompt-injection).",
                    summary,
                )
            return PolicyDecision("allow", "read_only", "Чтение файловой системы.", summary)

        if tool_name == "write_file":
            raw_path = str(args.get("path", "") or "")
            unsafe_p, unsafe_reason = is_unsafe_windows_fs_path(raw_path)
            if unsafe_p:
                return PolicyDecision("deny", "forbidden", unsafe_reason, summary)
            if _is_sensitive_write_target(raw_path):
                if self.mode == "safe":
                    return PolicyDecision(
                        "deny",
                        "forbidden",
                        "Запись в системный или защищённый файл Windows запрещена в режиме SAFE.",
                        summary,
                    )
                return PolicyDecision(
                    "ask",
                    "destructive",
                    "Запись в чувствительный или системный файл Windows требует явного подтверждения.",
                    summary,
                )
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "mutating",
                    "Запись файлов запрещена в режиме политики SAFE.",
                    summary,
                )
            if self.mode == "trusted" and not self._session_tainted:
                return PolicyDecision(
                    "allow",
                    "mutating",
                    "Запись в обычный пользовательский файл (режим TRUSTED).",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "mutating",
                "Запись в файл изменяет данные на диске и требует подтверждения.",
                summary,
            )

        if tool_name in ("move_file", "create_zip_archive", "trash_file"):
            paths_to_check: list[str] = []
            if tool_name == "move_file":
                paths_to_check.extend([str(args.get("source", "") or ""), str(args.get("destination", "") or "")])
            elif tool_name == "create_zip_archive":
                raw_src = str(args.get("source_paths", "") or "")
                paths_to_check.extend([p.strip() for p in raw_src.split(";") if p.strip()])
                paths_to_check.append(str(args.get("archive_path", "") or ""))
            else:
                paths_to_check.append(str(args.get("path", "") or ""))

            for raw_p in paths_to_check:
                if not raw_p:
                    continue
                unsafe_p, unsafe_reason = is_unsafe_windows_fs_path(raw_p)
                if unsafe_p:
                    return PolicyDecision("deny", "forbidden", unsafe_reason, summary)
                if _is_sensitive_write_target(raw_p):
                    if self.mode == "safe":
                        return PolicyDecision(
                            "deny",
                            "forbidden",
                            f"Операция '{tool_name}' над защищённым/системным путём запрещена в режиме SAFE.",
                            summary,
                        )
                    return PolicyDecision(
                        "ask",
                        "destructive",
                        f"Операция '{tool_name}' затрагивает чувствительный или системный путь Windows и требует подтверждения.",
                        summary,
                    )

            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "destructive" if tool_name == "trash_file" else "mutating",
                    f"Операция '{tool_name}' запрещена в режиме политики SAFE.",
                    summary,
                )
            if tool_name == "trash_file":
                return PolicyDecision(
                    "ask",
                    "destructive",
                    "Отправка файла или папки в Корзину Windows требует явного подтверждения пользователя.",
                    summary,
                )
            if self.mode == "trusted" and not self._session_tainted:
                return PolicyDecision(
                    "allow",
                    "mutating",
                    f"Файловая операция '{tool_name}' над обычным пользовательским путём (режим TRUSTED).",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "mutating",
                f"Файловая операция '{tool_name}' изменяет файлы на диске и требует подтверждения.",
                summary,
            )

        if tool_name == "schedule_pc_power":
            act = str(args.get("action", "") or "").strip().lower()
            if act in ("cancel", "отмена", "отменить", "abort"):
                return PolicyDecision("allow", "companion", "Отмена таймера питания ПК безопасна.", summary)
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "destructive",
                    "Таймер сна/выключения ПК запрещён в режиме политики SAFE.",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "destructive",
                "Запланированное выключение, перезагрузка или сон ПК всегда требуют явного подтверждения.",
                summary,
            )

        if tool_name == "watch_event":
            w_kind = str(args.get("kind", "") or "").strip().lower()
            w_target = str(args.get("target", "") or "").strip()
            if w_kind in ("download_complete", "file_ready") and w_target:
                unsafe_p, unsafe_reason = is_unsafe_windows_fs_path(w_target)
                if unsafe_p:
                    return PolicyDecision("deny", "forbidden", unsafe_reason, summary)
                if _touches_sensitive_path(w_target):
                    if self.mode == "safe":
                        return PolicyDecision("deny", "destructive", "Наблюдение за чувствительным путём запрещено в режиме SAFE.", summary)
                    return PolicyDecision("ask", "destructive", "Наблюдение за чувствительным путём требует подтверждения.", summary)

        if tool_name == "kill_process":
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "destructive",
                    "Завершение процессов запрещено в режиме политики SAFE.",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "destructive",
                "Завершение процесса требует подтверждения пользователя.",
                summary,
            )

        if tool_name in READ_ONLY_TOOLS:
            if tool_name in LOCAL_DATA_READ_TOOLS and self._session_tainted:
                if self.mode == "safe":
                    return PolicyDecision(
                        "deny",
                        "mutating",
                        f"Чтение локальных данных/экрана ({tool_name}) после загрузки внешнего контента запрещено в режиме SAFE (защита от prompt-injection).",
                        summary,
                    )
                return PolicyDecision(
                    "ask",
                    "mutating",
                    f"В этом чате уже загружался внешний контент — доступ к локальным данным/экрану ({tool_name}) требует подтверждения (защита от prompt-injection).",
                    summary,
                )
            if tool_name in OUTBOUND_NETWORK_TOOLS and (self._session_tainted or self._local_data_read):
                if self.mode == "safe":
                    return PolicyDecision(
                        "deny",
                        "mutating",
                        f"Повторный сетевой запрос ({tool_name}) после чтения локальных файлов или внешнего контента запрещён в режиме SAFE (защита от утечки данных).",
                        summary,
                    )
                return PolicyDecision(
                    "ask",
                    "mutating",
                    f"В этом чате уже читались локальные файлы или внешний контент — сетевой запрос ({tool_name}) требует подтверждения для защиты от утечки данных.",
                    summary,
                )
            return PolicyDecision("allow", "read_only", "Инструмент только для чтения.", summary)

        if tool_name in MEMORY_MUTATING_TOOLS:
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "memory",
                    f"Режим SAFE строго read-only: изменение памяти '{tool_name}' запрещено.",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "memory",
                f"Изменение долговременной памяти ('{tool_name}') требует явного подтверждения пользователя.",
                summary,
            )

        if tool_name in COMPANION_STATE_TOOLS:
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "companion",
                    f"Режим SAFE строго read-only: изменяющий состояние Capri инструмент '{tool_name}' запрещён.",
                    summary,
                )
            if self._session_tainted and tool_name in ("send_desktop_notification", "take_screenshot"):
                return PolicyDecision(
                    "ask",
                    "mutating",
                    f"В этом чате уже загружался внешний контент — действие '{tool_name}' требует подтверждения (защита от prompt-injection).",
                    summary,
                )
            return PolicyDecision("allow", "companion", "Внутреннее состояние компаньона Capri.", summary)

        if tool_name in OS_MUTATING_TOOLS:
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "mutating",
                    f"Изменяющее действие ОС '{tool_name}' запрещено в режиме SAFE.",
                    summary,
                )
            if tool_name == "read_clipboard":
                return PolicyDecision(
                    "ask",
                    "mutating",
                    "Чтение буфера обмена Windows может содержать пароли или токены и всегда требует подтверждения пользователя.",
                    summary,
                )
            if tool_name == "open_url" and (self._session_tainted or self._local_data_read):
                return PolicyDecision(
                    "ask",
                    "mutating",
                    "Открытие внешней ссылки после чтения локальных файлов или внешнего контента требует подтверждения (защита от утечки данных).",
                    summary,
                )
            if self._session_tainted and tool_name in ("write_clipboard", "open_app"):
                return PolicyDecision(
                    "ask",
                    "mutating",
                    f"В этом чате уже загружался внешний контент — действие '{tool_name}' требует подтверждения (защита от prompt-injection).",
                    summary,
                )
            if self.mode == "trusted":
                if tool_name == "window_action":
                    raw_act = str(args.get("action", "") or "").strip()
                    if not is_safe_trusted_window_action(raw_act):
                        return PolicyDecision(
                            "ask",
                            "mutating",
                            f"Действие окна '{raw_act}' не входит в безопасный allowlist и требует подтверждения.",
                            summary,
                        )
                return PolicyDecision(
                    "allow",
                    "mutating",
                    "Управление рабочим столом Windows 11 (режим TRUSTED).",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "mutating",
                f"Действие ОС '{tool_name}' требует подтверждения пользователя.",
                summary,
            )

        if tool_name.startswith("mcp__"):
            if self.mode == "safe":
                return PolicyDecision(
                    "deny",
                    "mutating",
                    f"Внешний MCP-инструмент '{tool_name}' запрещён в режиме политики SAFE.",
                    summary,
                )
            return PolicyDecision(
                "ask",
                "mutating",
                f"Внешний MCP-инструмент '{tool_name}' требует явного подтверждения пользователя.",
                summary,
            )

        if self.mode == "safe":
            return PolicyDecision(
                "deny",
                "mutating",
                f"Неизвестный инструмент '{tool_name}' запрещён в режиме SAFE.",
                summary,
            )
        return PolicyDecision(
            "ask",
            "mutating",
            f"Инструмент '{tool_name}' не входит в read-only allowlist и требует подтверждения.",
            summary,
        )

    def _record_taint_after_allow(self, tool_name: str) -> None:
        if tool_name in UNTRUSTED_INGEST_TOOLS or tool_name.startswith("mcp__"):
            self._session_tainted = True
        if tool_name in LOCAL_DATA_READ_TOOLS or tool_name in ("run_bash", "run_shell"):
            self._local_data_read = True

    async def authorize(self, tool_name: str, arguments: Optional[dict[str, Any]] = None) -> tuple[bool, PolicyDecision]:
        """Evaluate policy and invoke approval_handler when action == 'ask'. Fails closed without a handler."""
        decision = self.evaluate(tool_name, arguments)
        if decision.action == "allow":
            self._record_taint_after_allow(tool_name)
            return True, decision
        if decision.action == "deny":
            return False, decision

        if (
            decision.risk in ("mutating", "memory")
            and not tool_name.startswith("mcp__")
            and tool_name not in _SESSION_APPROVAL_EXCLUDED
            and tool_name in self._session_approved_tools
        ):
            self._record_taint_after_allow(tool_name)
            return True, PolicyDecision(
                "allow",
                decision.risk,
                f"Инструмент '{tool_name}' разрешён пользователем в этом чате.",
                decision.summary,
            )

        if self._approval_handler is None:
            return False, PolicyDecision(
                "deny",
                decision.risk,
                f"{decision.reason} (Нет интерактивного обработчика подтверждения — отклонено fail-closed).",
                decision.summary,
            )

        req = ApprovalRequest(
            tool_name=tool_name,
            arguments=dict(arguments or {}),
            risk=decision.risk,
            reason=decision.reason,
            summary=decision.summary,
        )
        res = self._approval_handler(req)
        if inspect.isawaitable(res):
            approved = bool(await res)
        else:
            approved = bool(res)
        if approved:
            self._record_taint_after_allow(tool_name)
            return True, decision
        return False, PolicyDecision(
            "deny",
            decision.risk,
            "Пользователь отклонил выполнение действия.",
            decision.summary,
        )
