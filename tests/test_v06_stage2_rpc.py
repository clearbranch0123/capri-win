"""v0.6.0 Stage 2 tests: onboarding probe/verify, SSRF & secret isolation, capabilities, and organizer RPCs."""

from __future__ import annotations

import json
import re
import socket
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import AsyncMock, MagicMock, patch

import pytest

from capri.brain.handlers_v06 import (
    DailyCompanionHandlersMixin,
    _can_use_stored_api_key,
    _validate_verify_base_url,
    _verify_provider_connection,
)
from capri.brain.protocol import validate_brain_request
from capri.core.config import PROVIDER_DEFAULTS
from capri.tools.win_controls import event_watchers


class _DummyService(DailyCompanionHandlersMixin):
    def __init__(self):
        self.config = SimpleNamespace(
            llm=SimpleNamespace(
                provider="deepseek",
                base_url="https://api.deepseek.com",
                model="deepseek-flash",
                api_key="",
            ),
            safety=SimpleNamespace(tool_policy="ask"),
            voice=SimpleNamespace(
                tts_enabled=True,
                tts_engine="edge",
                fish_audio_api_key="",
                elevenlabs_api_key="",
                wake_word_enabled=False,
            ),
            vision=SimpleNamespace(enabled=False, provider="gemini", gemini_api_key=""),
            ui=SimpleNamespace(game_mode_enabled=True),
        )
        self.agent = SimpleNamespace(emotions=SimpleNamespace(mood="playful"))


def test_verify_base_url_ssrf_matrix():
    # Valid endpoints
    url, err = _validate_verify_base_url("https://api.deepseek.com/")
    assert err is None and url == "https://api.deepseek.com"

    url, err = _validate_verify_base_url("http://127.0.0.1:11434/v1")
    assert err is None and url == "http://127.0.0.1:11434/v1"

    url, err = _validate_verify_base_url("http://localhost:1234/v1/")
    assert err is None and url == "http://localhost:1234/v1"

    # Blocked SSRF / bypass vectors
    blocked_urls = [
        "",
        "http://example.com/v1",
        "http://127.0.0.1:8080/admin",
        "http://127.0.0.1/v1",
        "http://127.0.0.1:80/v1",
        "https://127.0.0.1:8443/v1",
        "https://localhost:8443/v1",
        "https://10.0.0.5/v1",
        "https://172.16.0.1/v1",
        "https://192.168.1.10/v1",
        "https://100.64.0.1/v1",
        "https://169.254.169.254/latest",
        "https://[::ffff:169.254.169.254]/latest",
        "https://[::ffff:127.0.0.1]/v1",
        "https://[fd00:ec2::254]/latest",
        "https://[fe80::1]/v1",
        "https://0.0.0.0/v1",
        "https://0x7f000001/v1",
        "https://2130706433/v1",
        "https://0177.0.0.1/v1",
        "https://metadata.google.internal/v1",
        "https://metadata.google.internal./v1",
        "https://intranet.local/v1",
        "https://corp.internal/v1",
        "https://user:pass@api.openai.com/v1",
        "https://api.openai.com/v1?foo=bar",
        "https://api.openai.com/v1#frag",
        "file:///C:/Windows/win.ini",
        "ftp://api.openai.com/v1",
    ]
    for bad in blocked_urls:
        clean, reason = _validate_verify_base_url(bad)
        assert clean is None and reason is not None, f"Expected SSRF validator to block: {bad}"


@pytest.mark.asyncio
async def test_verify_blocks_dns_rebinding_to_private_ips():
    mock_client = AsyncMock()
    with (
        patch("capri.brain.handlers_v06._resolve_host_ips_sync", return_value=["10.0.0.5"]),
        patch("capri.brain.handlers_v06.httpx.AsyncClient", return_value=mock_client) as client_cls,
    ):
        res = await _verify_provider_connection(
            provider="custom",
            base_url="https://rebind.example.com/v1",
            model="demo",
            api_key="sk-secret",
        )
    assert res["ok"] is False
    assert res["code"] == "invalid_url"
    assert "sk-secret" not in res["message"]
    client_cls.assert_not_called()

    with patch("capri.brain.handlers_v06._resolve_host_ips_sync", side_effect=socket.gaierror("nxdomain")):
        dns_res = await _verify_provider_connection(
            provider="custom",
            base_url="https://nonexistent.example.com/v1",
            model="demo",
            api_key="sk-secret",
        )
    assert dns_res["ok"] is False
    assert dns_res["code"] == "dns_error"
    assert "sk-secret" not in dns_res["message"]


@pytest.mark.asyncio
async def test_verify_provider_connection_never_echoes_secret_and_disables_redirects():
    secret = "sk-super-secret-token-9999"

    mock_resp = MagicMock()
    mock_resp.status_code = 401
    mock_client = AsyncMock()
    mock_client.__aenter__.return_value = mock_client
    mock_client.get.return_value = mock_resp

    with (
        patch("capri.brain.handlers_v06._resolve_host_ips_sync", return_value=["93.184.216.34"]),
        patch("capri.brain.handlers_v06.httpx.AsyncClient", return_value=mock_client) as client_cls,
    ):
        res = await _verify_provider_connection(
            provider="deepseek",
            base_url="https://api.deepseek.com",
            model="deepseek-flash",
            api_key=secret,
        )

    assert res["ok"] is False
    assert res["code"] == "auth_failed"
    assert res["http_status"] == 401
    assert secret not in res["message"]
    assert client_cls.call_args.kwargs.get("follow_redirects") is False


@pytest.mark.asyncio
async def test_verify_provider_connection_404_chat_fallback():
    resp_models = MagicMock()
    resp_models.status_code = 404
    resp_chat = MagicMock()
    resp_chat.status_code = 200

    mock_client = AsyncMock()
    mock_client.__aenter__.return_value = mock_client
    mock_client.get.return_value = resp_models
    mock_client.post.return_value = resp_chat

    with (
        patch("capri.brain.handlers_v06._resolve_host_ips_sync", return_value=["93.184.216.34"]),
        patch("capri.brain.handlers_v06.httpx.AsyncClient", return_value=mock_client),
    ):
        res = await _verify_provider_connection(
            provider="custom",
            base_url="https://api.example.com/v1",
            model="demo-model",
            api_key="sk-test",
        )

    assert res["ok"] is True
    assert res["code"] == "verified_chat"
    assert "demo-model" in res["message"]


@pytest.mark.asyncio
async def test_onboarding_verify_default_lookup_and_secret_isolation():
    svc = _DummyService()
    svc.config.llm.provider = "deepseek"
    svc.config.llm.base_url = "https://api.deepseek.com"
    svc.config.llm.api_key = "sk-stored-deepseek-secret"

    sent: list[dict] = []

    # 1. Omitted base_url and model (HIGH-1 regression check: no KeyError(0))
    #    Matches configured provider + canonical preset URL -> allowed to use stored key
    with patch("capri.brain.handlers_v06._verify_provider_connection", AsyncMock(return_value={"ok": True, "code": "connected"})) as mock_verify:
        handled = await svc._handle_v06_rpc("c1", "r-def", "onboarding.verify", {"provider": "deepseek"}, sent.append)
    assert handled is True and sent[-1]["ok"] is True
    assert mock_verify.await_args.kwargs == {
        "provider": "deepseek",
        "base_url": "https://api.deepseek.com",
        "model": "deepseek-flash",
        "api_key": "sk-stored-deepseek-secret",
    }

    # 2. Explicit empty strings for base_url / model also fall back cleanly
    with patch("capri.brain.handlers_v06._verify_provider_connection", AsyncMock(return_value={"ok": True, "code": "connected"})) as mock_verify:
        await svc._handle_v06_rpc("c1", "r-empty", "onboarding.verify", {"provider": "deepseek", "base_url": "", "model": ""}, sent.append)
    assert mock_verify.await_args.kwargs["base_url"] == "https://api.deepseek.com"
    assert mock_verify.await_args.kwargs["model"] == "deepseek-flash"

    # 3. HIGH-2 regression check: foreign HTTPS base_url MUST NOT receive stored API key!
    with patch("capri.brain.handlers_v06._verify_provider_connection", AsyncMock(return_value={"ok": False, "code": "auth_failed"})) as mock_verify:
        await svc._handle_v06_rpc(
            "c1",
            "r-foreign",
            "onboarding.verify",
            {"provider": "deepseek", "base_url": "https://attacker.example/v1", "model": "m"},
            sent.append,
        )
    assert mock_verify.await_args.kwargs["api_key"] == ""

    # 4. HIGH-2 regression check: local loopback HTTP base_url MUST NOT receive stored API key!
    with patch("capri.brain.handlers_v06._verify_provider_connection", AsyncMock(return_value={"ok": False, "code": "auth_failed"})) as mock_verify:
        await svc._handle_v06_rpc(
            "c1",
            "r-local",
            "onboarding.verify",
            {"provider": "deepseek", "base_url": "http://127.0.0.1:11434/v1", "model": "m"},
            sent.append,
        )
    assert mock_verify.await_args.kwargs["api_key"] == ""
    assert not _can_use_stored_api_key(
        provider="deepseek",
        target_base_url="http://127.0.0.1:11434/v1",
        configured_provider="deepseek",
        configured_base_url="http://127.0.0.1:11434/v1",
    )


@pytest.mark.asyncio
async def test_v06_rpc_handlers_end_to_end(monkeypatch, tmp_path):
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(tmp_path))
    svc = _DummyService()
    sent: list[dict] = []

    def send_fn(frame: dict) -> bool:
        sent.append(frame)
        return True

    # 1. onboarding.probe (cloud without key -> has_api_key False; local provider -> has_api_key True)
    with (
        patch("capri.brain.handlers_v06._probe_ollama", AsyncMock(return_value={"available": True, "base_url": "http://127.0.0.1:11434/v1", "models": ["llama3.2"]})),
        patch("capri.brain.handlers_v06._probe_lmstudio", AsyncMock(return_value={"available": False, "base_url": "http://127.0.0.1:1234/v1", "models": []})),
    ):
        handled = await svc._handle_v06_rpc("c1", "r1", "onboarding.probe", {}, send_fn)
        assert handled is True and sent[-1]["result"]["has_api_key"] is False

        svc.config.llm.provider = "local"
        svc.config.llm.base_url = "http://127.0.0.1:8080/v1"
        await svc._handle_v06_rpc("c1", "r1b", "onboarding.probe", {}, send_fn)
        assert sent[-1]["result"]["has_api_key"] is True

    # 2. capabilities.snapshot (symmetric 2x2: 4 categories x 4 items)
    handled = await svc._handle_v06_rpc("c1", "r2", "capabilities.snapshot", {}, send_fn)
    assert handled is True
    cats = sent[-1]["result"]["categories"]
    assert [c["id"] for c in cats] == ["desktop", "productivity", "companion", "intelligence"]
    assert all(len(c["items"]) == 4 for c in cats)

    # 3. organizer.mutate (add_note -> toggle_todo w/o done -> add_reminder -> strict ID cancel -> watcher cancel)
    await svc._handle_v06_rpc("c1", "r3", "organizer.mutate", {"action": "add_note", "title": "Buy coffee", "kind": "todo"}, send_fn)
    assert sent[-1]["ok"] is True
    note_id = sent[-1]["result"]["note"]["id"]

    # Omitting `done` must invert False -> True -> False
    await svc._handle_v06_rpc("c1", "r3t1", "organizer.mutate", {"action": "toggle_todo", "id": note_id}, send_fn)
    assert sent[-1]["ok"] is True and sent[-1]["result"] == {"updated": True, "done": True}
    await svc._handle_v06_rpc("c1", "r3t2", "organizer.mutate", {"action": "toggle_todo", "id": note_id}, send_fn)
    assert sent[-1]["ok"] is True and sent[-1]["result"] == {"updated": True, "done": False}

    await svc._handle_v06_rpc("c1", "r4", "organizer.mutate", {"action": "add_reminder", "title": "Stretch", "when": "30m"}, send_fn)
    assert sent[-1]["ok"] is True
    rem_id = sent[-1]["result"]["reminder"]["id"]

    # Reject past reminder (including recurring)
    await svc._handle_v06_rpc(
        "c1",
        "r4b",
        "organizer.mutate",
        {"action": "add_reminder", "title": "Old", "when": "2020-01-01 10:00", "recurrence": "daily"},
        send_fn,
    )
    assert sent[-1]["ok"] is False

    # Passing id="all" to cancel_reminder via RPC MUST NOT mass-cancel reminders
    await svc._handle_v06_rpc("c1", "r4c", "organizer.mutate", {"action": "cancel_reminder", "id": "all"}, send_fn)
    assert sent[-1]["ok"] is True and sent[-1]["result"]["cancelled"] == 0

    # Empty id returns invalid_params
    for act in ("cancel_reminder", "toggle_todo", "delete_note", "cancel_watcher"):
        await svc._handle_v06_rpc("c1", f"r-empty-{act}", "organizer.mutate", {"action": act, "id": ""}, send_fn)
        assert sent[-1]["ok"] is False and sent[-1]["error"]["code"] == "invalid_params"

    # Background watcher snapshot + strict cancel_by_id
    w = event_watchers.add("process_exit", "nonexistent_test_proc.exe", label="Test watcher")
    try:
        await svc._handle_v06_rpc("c1", "r5", "organizer.snapshot", {"include_done": False}, send_fn)
        assert len(sent[-1]["result"]["notes"]) == 1
        assert len(sent[-1]["result"]["reminders"]) == 1
        assert any(item["id"] == w.id for item in sent[-1]["result"]["watchers"])

        # id="all" must not clear watchers via RPC
        await svc._handle_v06_rpc("c1", "r5w-all", "organizer.mutate", {"action": "cancel_watcher", "id": "all"}, send_fn)
        assert sent[-1]["result"]["cancelled"] == 0

        await svc._handle_v06_rpc("c1", "r5w", "organizer.mutate", {"action": "cancel_watcher", "id": w.id}, send_fn)
        assert sent[-1]["result"]["cancelled"] == 1
    finally:
        event_watchers.cancel_by_id(w.id)

    await svc._handle_v06_rpc("c1", "r7", "organizer.mutate", {"action": "cancel_reminder", "id": rem_id}, send_fn)
    assert sent[-1]["result"]["cancelled"] == 1

    await svc._handle_v06_rpc("c1", "r8", "organizer.mutate", {"action": "delete_note", "id": note_id}, send_fn)
    assert sent[-1]["result"]["deleted"] is True

    # Invalid action -> invalid_params
    await svc._handle_v06_rpc("c1", "r9", "organizer.mutate", {"action": "drop_database"}, send_fn)
    assert sent[-1]["ok"] is False and sent[-1]["error"]["code"] == "invalid_params"


def test_wizard_provider_presets_match_python_provider_defaults():
    repo_root = Path(__file__).resolve().parent.parent
    cs_path = repo_root / "desktop" / "Capri.Desktop" / "OnboardingWizardWindow.xaml.cs"
    text = cs_path.read_text(encoding="utf-8")
    parsed_entries = {
        m[0]: (m[1], m[2], m[3])
        for m in re.findall(r'\["([a-z0-9_]+)"\]\s*=\s*\("([^"]+)",\s*"([^"]+)",\s*"([^"]+)"\)', text)
    }

    def _norm_url(u: str) -> str:
        return u.strip().rstrip("/").replace("://localhost:", "://127.0.0.1:")

    for prov, py_def in PROVIDER_DEFAULTS.items():
        assert prov in parsed_entries, f"Provider {prov} missing from OnboardingWizardWindow.xaml.cs"
        base_url, default_model, env_key = parsed_entries[prov]
        assert _norm_url(base_url) == _norm_url(py_def["base_url"]), f"BaseUrl mismatch for {prov}"
        assert default_model == py_def["default_model"], f"Default model mismatch for {prov}"
        assert env_key == py_def["env_key"], f"Secret env_key mismatch for {prov}"

    assert "local" in parsed_entries
    assert parsed_entries["local"][0].startswith("http://127.0.0.1:")


def test_v06_protocol_accepts_new_methods():
    for method, params in [
        ("onboarding.probe", {}),
        ("onboarding.verify", {"provider": "ollama"}),
        ("capabilities.snapshot", {}),
        ("organizer.snapshot", {}),
        ("organizer.mutate", {"action": "add_note", "title": "Hi"}),
    ]:
        frame = {"v": 1, "request_id": "req-v06", "method": method, "params": params}
        parsed, err = validate_brain_request((json.dumps(frame) + "\n").encode("utf-8"))
        assert err is None and parsed is not None
