"""v0.6.0 Stage 2 tests: onboarding probe/verify, capabilities snapshot, and organizer RPCs."""

from __future__ import annotations

from types import SimpleNamespace
from unittest.mock import AsyncMock, MagicMock, patch

import pytest

from capri.brain.handlers_v06 import (
    DailyCompanionHandlersMixin,
    _validate_verify_base_url,
    _verify_provider_connection,
)
from capri.brain.protocol import validate_brain_request


class _DummyService(DailyCompanionHandlersMixin):
    def __init__(self):
        self.config = SimpleNamespace(
            llm=SimpleNamespace(provider="deepseek", model="deepseek-chat", api_key=""),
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


def test_verify_base_url_validation():
    url, err = _validate_verify_base_url("https://api.deepseek.com/")
    assert err is None and url == "https://api.deepseek.com"

    url, err = _validate_verify_base_url("http://127.0.0.1:11434/v1")
    assert err is None and url == "http://127.0.0.1:11434/v1"

    assert _validate_verify_base_url("http://example.com/v1")[1] is not None
    assert _validate_verify_base_url("https://169.254.169.254/latest")[1] is not None
    assert _validate_verify_base_url("https://user:pass@api.openai.com/v1")[1] is not None
    assert _validate_verify_base_url("file:///C:/Windows/win.ini")[1] is not None


@pytest.mark.asyncio
async def test_verify_provider_connection_never_echoes_secret():
    secret = "sk-super-secret-token-9999"

    mock_resp = MagicMock()
    mock_resp.status_code = 401
    mock_client = AsyncMock()
    mock_client.__aenter__.return_value = mock_client
    mock_client.get.return_value = mock_resp

    with patch("capri.brain.handlers_v06.httpx.AsyncClient", return_value=mock_client):
        res = await _verify_provider_connection(
            provider="deepseek",
            base_url="https://api.deepseek.com",
            model="deepseek-chat",
            api_key=secret,
        )

    assert res["ok"] is False
    assert secret not in res["message"]
    assert "401" in res["message"]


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

    with patch("capri.brain.handlers_v06.httpx.AsyncClient", return_value=mock_client):
        res = await _verify_provider_connection(
            provider="custom",
            base_url="https://api.example.com/v1",
            model="demo-model",
            api_key="sk-test",
        )

    assert res["ok"] is True
    assert "demo-model" in res["message"]


@pytest.mark.asyncio
async def test_v06_rpc_handlers_end_to_end(monkeypatch, tmp_path):
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(tmp_path))
    svc = _DummyService()
    sent: list[dict] = []

    def send_fn(frame: dict) -> bool:
        sent.append(frame)
        return True

    # 1. onboarding.probe
    with (
        patch("capri.brain.handlers_v06._probe_ollama", AsyncMock(return_value={"available": True, "base_url": "http://127.0.0.1:11434/v1", "models": ["qwen2.5:7b"]})),
        patch("capri.brain.handlers_v06._probe_lmstudio", AsyncMock(return_value={"available": False, "base_url": "http://127.0.0.1:1234/v1", "models": []})),
    ):
        handled = await svc._handle_v06_rpc("c1", "r1", "onboarding.probe", {}, send_fn)
    assert handled is True
    assert sent[-1]["ok"] is True
    assert sent[-1]["result"]["ollama"]["available"] is True
    assert sent[-1]["result"]["has_api_key"] is False

    # 2. capabilities.snapshot
    handled = await svc._handle_v06_rpc("c1", "r2", "capabilities.snapshot", {}, send_fn)
    assert handled is True
    cats = sent[-1]["result"]["categories"]
    assert [c["id"] for c in cats] == ["desktop", "productivity", "communication", "intelligence", "entertainment"]

    # 3. organizer.mutate (add_note -> toggle_todo -> add_reminder -> snapshot -> delete/cancel)
    await svc._handle_v06_rpc("c1", "r3", "organizer.mutate", {"action": "add_note", "title": "Buy coffee", "kind": "todo"}, send_fn)
    assert sent[-1]["ok"] is True
    note_id = sent[-1]["result"]["note"]["id"]

    await svc._handle_v06_rpc("c1", "r4", "organizer.mutate", {"action": "add_reminder", "title": "Stretch", "when": "30m"}, send_fn)
    assert sent[-1]["ok"] is True
    rem_id = sent[-1]["result"]["reminder"]["id"]

    # Reject past reminder
    await svc._handle_v06_rpc("c1", "r4b", "organizer.mutate", {"action": "add_reminder", "title": "Old", "when": "2020-01-01 10:00"}, send_fn)
    assert sent[-1]["ok"] is False

    await svc._handle_v06_rpc("c1", "r5", "organizer.snapshot", {"include_done": False}, send_fn)
    assert len(sent[-1]["result"]["notes"]) == 1
    assert len(sent[-1]["result"]["reminders"]) == 1

    await svc._handle_v06_rpc("c1", "r6", "organizer.mutate", {"action": "toggle_todo", "id": note_id, "done": True}, send_fn)
    assert sent[-1]["result"]["updated"] is True

    await svc._handle_v06_rpc("c1", "r7", "organizer.mutate", {"action": "cancel_reminder", "id": rem_id}, send_fn)
    assert sent[-1]["result"]["cancelled"] == 1

    await svc._handle_v06_rpc("c1", "r8", "organizer.mutate", {"action": "delete_note", "id": note_id}, send_fn)
    assert sent[-1]["result"]["deleted"] is True


def test_v06_protocol_accepts_new_methods():
    for method, params in [
        ("onboarding.probe", {}),
        ("onboarding.verify", {"provider": "ollama"}),
        ("capabilities.snapshot", {}),
        ("organizer.snapshot", {}),
        ("organizer.mutate", {"action": "add_note", "title": "Hi"}),
    ]:
        import json

        frame = {"v": 1, "request_id": "req-v06", "method": method, "params": params}
        parsed, err = validate_brain_request((json.dumps(frame) + "\n").encode("utf-8"))
        assert err is None and parsed is not None
