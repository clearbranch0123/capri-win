"""End-to-end Win32 Named Pipe IPC tests for headless `CapriBrainService` (`v1` contract)."""

from __future__ import annotations

import asyncio
import json
import os
import sys
import threading
import time
import uuid
from pathlib import Path

import pytest
import yaml
from jsonschema import Draft202012Validator

from capri.brain.client import BrainIpcClient
from capri.brain.protocol import BRAIN_IPC_MAX_LINE_BYTES
from capri.brain.server import run_brain_server
from capri.brain.service import CapriBrainService
from capri.core import config as cfg_mod
from capri.core.agent import AgentEvent, CapriAgent
from capri.core.sessions import SessionManager

pytestmark = pytest.mark.skipif(sys.platform != "win32", reason="Win32 Named Pipes required")

REPO_ROOT = Path(__file__).resolve().parent.parent
BRAIN_SCHEMA = json.loads(
    (REPO_ROOT / "contracts" / "schemas" / "brain_ipc.v1.schema.json").read_text(encoding="utf-8")
)
VALIDATOR = Draft202012Validator(BRAIN_SCHEMA)


def _assert_valid_frame(frame: dict) -> dict:
    assert isinstance(frame, dict)
    VALIDATOR.validate(frame)
    return frame


@pytest.fixture()
def isolated_brain_server(tmp_path, monkeypatch):
    cfg_dir = tmp_path / "CapriBrainCfg"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    for var in ("LLM_PROVIDER", "LLM_MODEL", "GROQ_MODEL", "DEEPSEEK_API_KEY", "GROQ_API_KEY"):
        monkeypatch.delenv(var, raising=False)
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(cfg_dir))
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_dir / "config.yaml")
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", cfg_dir / ".env")

    cfg = cfg_mod.AppConfig()
    cfg.llm.provider = "deepseek"
    cfg.llm.model = "deepseek-chat"
    cfg.safety.tool_policy = "ask"
    cfg_mod.save_config(cfg, cfg_dir / "config.yaml")

    sm = SessionManager(db_path=cfg_dir / "sessions.db")
    agent = CapriAgent(cfg, session_manager=sm)
    svc = CapriBrainService(config=cfg, session_manager=sm, agent=agent)

    pipe_name = f"capri-brain-test-{uuid.uuid4().hex[:12]}"
    ready = threading.Event()
    errors: list[BaseException] = []

    def _runner():
        try:
            asyncio.run(run_brain_server(pipe_name=pipe_name, service=svc, ready_event=ready))
        except BaseException as exc:
            errors.append(exc)
            ready.set()

    th = threading.Thread(target=_runner, name="TestBrainServer", daemon=True)
    th.start()
    assert ready.wait(timeout=5.0), "Brain server failed to start"
    assert not errors, f"Brain server crashed on start: {errors[0]}"

    try:
        yield pipe_name, svc, cfg_dir
    finally:
        if th.is_alive():
            try:
                with BrainIpcClient(pipe_name=pipe_name, connect_timeout=0.5) as cl:
                    cl.call("shutdown", timeout=2.0)
            except Exception:
                if svc._on_shutdown is not None:
                    svc._on_shutdown()
            th.join(timeout=3.0)
        assert not errors, f"Brain server raised error: {errors[0]}"
        os.environ.pop("DEEPSEEK_API_KEY", None)


def test_brain_ping_invalid_oversized_and_shutdown(isolated_brain_server):
    pipe_name, _svc, _cfg_dir = isolated_brain_server
    with BrainIpcClient(pipe_name=pipe_name) as cl:
        pong = _assert_valid_frame(cl.call("ping"))
        assert pong["kind"] == "response" and pong["ok"] is True
        assert pong["result"]["pong"] is True
        assert pong["result"]["pid"] > 0

        # Unsupported version & unknown method return strict ErrorResponse
        cl.send_raw(b'{"v":2,"request_id":"bad-ver","method":"ping"}\n')
        err1 = _assert_valid_frame(cl.read_frame(timeout=2.0))
        assert err1["kind"] == "error" and err1["ok"] is False
        assert err1["error"]["code"] == "unsupported_version"

        cl.send_raw(b'{"v":1,"request_id":"bad-chat","method":"chat.send","params":{}}\n')
        err2 = _assert_valid_frame(cl.read_frame(timeout=2.0))
        assert err2["kind"] == "error" and err2["error"]["code"] == "invalid_params"

        # Oversized line is rejected safely without breaking the connection
        huge = b'{"v":1,"request_id":"big","method":"ping","params":{"x":"' + (b"a" * (BRAIN_IPC_MAX_LINE_BYTES + 128)) + b'"}}\n'
        cl.send_raw(huge)
        err_big = _assert_valid_frame(cl.read_frame(timeout=2.0))
        assert err_big["kind"] == "error" and err_big["error"]["code"] == "oversized_line"

        pong2 = _assert_valid_frame(cl.call("ping"))
        assert pong2["result"]["pong"] is True

        shut = _assert_valid_frame(cl.call("shutdown"))
        assert shut["result"]["shutting_down"] is True


def test_brain_chat_send_streaming_and_contract_validation(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server

    async def _fake_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        yield AgentEvent("tool_start", "read_file", {"path": "README.md"})
        yield AgentEvent("delta", "Привет, ")
        await asyncio.sleep(0.01)
        yield AgentEvent("delta", f"D! ({user_message})")
        yield AgentEvent("tool_result", "ok", {"ok": True})
        yield AgentEvent("done", f"Привет, D! ({user_message})")

    monkeypatch.setattr(svc.agent, "chat", _fake_chat)

    events: list[dict] = []
    with BrainIpcClient(pipe_name=pipe_name) as cl:
        resp = _assert_valid_frame(
            cl.call(
                "chat.send",
                {"text": "статус?", "source": "cyberdeck"},
                on_event=lambda ev: events.append(_assert_valid_frame(ev)),
            )
        )
        assert resp["kind"] == "response" and resp["ok"] is True
        assert resp["result"]["status"] == "completed"
        assert resp["result"]["text"] == "Привет, D! (статус?)"

    ev_types = [e["event_type"] for e in events]
    assert ev_types == ["chat.tool_call", "chat.delta", "chat.delta", "chat.tool_call", "chat.done"]
    assert "".join(e["data"]["text"] for e in events if e["event_type"] == "chat.delta") == "Привет, D! (статус?)"


def test_brain_chat_cancel_aborts_active_stream(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server

    async def _slow_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        yield AgentEvent("delta", "Начинаю...")
        for _ in range(100):
            if svc.agent._abort_requested:
                break
            await asyncio.sleep(0.03)
        yield AgentEvent("done", "[cancelled]")

    monkeypatch.setattr(svc.agent, "chat", _slow_chat)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        chat_rid = cl.send_request("chat.send", {"text": "долгий ответ", "source": "quick_ask"})
        first = _assert_valid_frame(cl.read_frame(timeout=3.0))
        assert first["event_type"] == "chat.delta" and first["request_id"] == chat_rid

        cancel_rid = cl.send_request("chat.cancel", {"target_request_id": chat_rid})
        seen_cancel_ev = False
        seen_chat_resp = None
        seen_cancel_resp = None
        deadline = time.monotonic() + 5.0
        while time.monotonic() < deadline and not (seen_cancel_ev and seen_chat_resp and seen_cancel_resp):
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["request_id"] == cancel_rid and fr["kind"] == "response":
                seen_cancel_resp = fr
            elif fr["request_id"] == chat_rid:
                if fr["kind"] == "event" and fr["event_type"] == "chat.cancelled":
                    seen_cancel_ev = True
                elif fr["kind"] == "response":
                    seen_chat_resp = fr

        assert seen_cancel_ev is True
        assert seen_cancel_resp is not None and seen_cancel_resp["result"]["cancelled"] is True
        assert seen_chat_resp is not None and seen_chat_resp["result"]["status"] == "cancelled"


def test_brain_ask_policy_approval_roundtrip(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server
    results: list[bool] = []

    async def _approval_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        allowed1, _dec1 = await svc.agent.policy_engine.authorize("run_shell", {"command": "Write-Output 'hi'"})
        results.append(allowed1)
        allowed2, _dec2 = await svc.agent.policy_engine.authorize("write_file", {"path": "x.txt", "content": "hi"})
        results.append(allowed2)
        yield AgentEvent("delta", f"{allowed1}/{allowed2}")
        yield AgentEvent("done", f"{allowed1}/{allowed2}")

    monkeypatch.setattr(svc.agent, "chat", _approval_chat)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        chat_rid = cl.send_request("chat.send", {"text": "запусти команду"})
        decisions = [True, False]
        idx = 0
        final_resp = None
        while final_resp is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=5.0))
            if fr["request_id"] == chat_rid and fr["kind"] == "event" and fr["event_type"] == "approval.request":
                aid = fr["data"]["approval_id"]
                reply = cl.send_request(
                    "approval.respond",
                    {"approval_id": aid, "approved": decisions[idx], "remember_for_session": False},
                )
                idx += 1
                # Drain approval.respond response before or alongside next event
                while True:
                    next_fr = _assert_valid_frame(cl.read_frame(timeout=5.0))
                    if next_fr["request_id"] == reply and next_fr["kind"] == "response":
                        assert next_fr["result"]["resolved"] is True
                        break
            elif fr["request_id"] == chat_rid and fr["kind"] == "response":
                final_resp = fr

    assert results == [True, False]
    assert final_resp["result"]["text"] == "True/False"


def test_brain_fail_closed_approval_on_client_disconnect(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server
    observed: dict[str, object] = {}
    done_ev = threading.Event()

    async def _blocking_approval_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        allowed, _dec = await svc.agent.policy_engine.authorize("write_file", {"path": "danger.txt", "content": "x"})
        observed["approved"] = allowed
        done_ev.set()
        yield AgentEvent("done", "aborted")

    monkeypatch.setattr(svc.agent, "chat", _blocking_approval_chat)

    cl = BrainIpcClient(pipe_name=pipe_name)
    cl.connect()
    cl.send_request("chat.send", {"text": "запиши файл"})
    req_frame = _assert_valid_frame(cl.read_frame(timeout=3.0))
    assert req_frame["event_type"] == "approval.request"
    # Abruptly disconnect without sending approval.respond!
    cl.close()

    assert done_ev.wait(timeout=3.0), "Approval was not resolved after disconnect"
    assert observed.get("approved") is False, "Pending approval MUST auto-deny fail-closed on disconnect!"

    # Healthy second client still talks normally to the server
    time.sleep(0.05)
    with BrainIpcClient(pipe_name=pipe_name) as cl2:
        pong = _assert_valid_frame(cl2.call("ping"))
        assert pong["result"]["pong"] is True


def test_brain_sessions_config_secrets_and_diagnostics(isolated_brain_server):
    pipe_name, _svc, cfg_dir = isolated_brain_server
    with BrainIpcClient(pipe_name=pipe_name) as cl:
        created = _assert_valid_frame(cl.call("session.create", {"title": "WPF test chat"}))
        sid = created["result"]["session"]["id"]

        listed = _assert_valid_frame(cl.call("session.list", {"limit": 10}))
        assert any(s["id"] == sid for s in listed["result"]["sessions"])

        loaded = _assert_valid_frame(cl.call("session.load", {"session_id": sid}))
        assert loaded["result"]["session"]["id"] == sid

        # config.get & config.update (enforcing desktop_v03.json sidecar split)
        got = _assert_valid_frame(cl.call("config.get"))
        assert got["result"]["config"]["ui"]["language"] == "ru"

        bad_patch = _assert_valid_frame(cl.call("config.update", {"patch": {"future_v03_host": {"x": 1}}}))
        assert bad_patch["kind"] == "error" and bad_patch["error"]["code"] == "invalid_patch"

        good_patch = _assert_valid_frame(
            cl.call("config.update", {"patch": {"ui": {"language": "en"}, "safety": {"tool_policy": "safe"}}})
        )
        assert good_patch["result"]["config"]["ui"]["language"] == "en"
        assert good_patch["result"]["config"]["safety"]["tool_policy"] == "safe"

        # secrets.set writes strictly to .env, never leaks in YAML or RPC response
        sec_resp = _assert_valid_frame(
            cl.call("secrets.set", {"key": "DEEPSEEK_API_KEY", "value": "sk-dummy-brain-ipc-secret"})
        )
        assert sec_resp["result"]["key"] == "DEEPSEEK_API_KEY"
        assert sec_resp["result"]["configured"] is True
        assert sec_resp["result"]["secrets_configured"]["llm_providers"]["deepseek"] is True
        assert "sk-dummy-brain-ipc-secret" not in json.dumps(sec_resp)
        assert "sk-dummy-brain-ipc-secret" not in (cfg_dir / "config.yaml").read_text(encoding="utf-8")
        assert "sk-dummy-brain-ipc-secret" in (cfg_dir / ".env").read_text(encoding="utf-8")

        got_after = _assert_valid_frame(cl.call("config.get"))
        assert "sk-dummy-brain-ipc-secret" not in json.dumps(got_after)

        # Deleting a secret via empty value removes it from .env and clears configured flags
        clr_resp = _assert_valid_frame(
            cl.call("secrets.set", {"key": "DEEPSEEK_API_KEY", "value": ""})
        )
        assert clr_resp["result"]["configured"] is False
        assert clr_resp["result"]["secrets_configured"]["llm_providers"]["deepseek"] is False
        assert "sk-dummy-brain-ipc-secret" not in (cfg_dir / ".env").read_text(encoding="utf-8")

        # diagnostics & headless command
        cmd_res = _assert_valid_frame(cl.call("command.run", {"command": "/policy safe"}))
        assert "safe" in cmd_res["result"]["output"].lower()

        doc = _assert_valid_frame(cl.call("diagnostics.doctor"))
        assert "markdown" in doc["result"] and len(doc["result"]["items"]) >= 3

        bug = _assert_valid_frame(cl.call("diagnostics.bugreport"))
        assert "CAPRI-WIN // BUG REPORT" in bug["result"]["report"]
        assert "sk-dummy-brain-ipc-secret" not in bug["result"]["report"]

        deleted = _assert_valid_frame(cl.call("session.delete", {"session_id": sid}))
        assert deleted["result"]["deleted"] is True


def test_brain_stalled_client_does_not_block_other_clients(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server
    chunk_text = "X" * 4096
    started_flood = threading.Event()
    finished_flood = threading.Event()

    async def _flood_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        started_flood.set()
        for i in range(320):
            yield AgentEvent("delta", chunk_text)
            if i % 16 == 0:
                await asyncio.sleep(0.001)
        finished_flood.set()
        yield AgentEvent("done", "flood_done")

    monkeypatch.setattr(svc.agent, "chat", _flood_chat)

    cl_stalled = BrainIpcClient(pipe_name=pipe_name)
    cl_stalled.connect()
    try:
        # Stalled client triggers ~1.3 MB of deltas (> kernel pipe buffer & > queue capacity) and NEVER reads.
        cl_stalled.send_request("chat.send", {"text": "flood me"})
        assert started_flood.wait(timeout=2.0)

        with BrainIpcClient(pipe_name=pipe_name) as cl_healthy:
            t0 = time.monotonic()
            pong = _assert_valid_frame(cl_healthy.call("ping", timeout=2.0))
            elapsed = time.monotonic() - t0
            assert pong["result"]["pong"] is True
            assert elapsed < 1.0, f"Event loop blocked by stalled client (ping took {elapsed:.3f}s)"

        assert finished_flood.wait(timeout=2.0), "Async chat handler stalled on blocked pipe writer"
    finally:
        cl_stalled.close()


def test_brain_unhashable_fields_return_clean_error_not_typeerror(isolated_brain_server):
    pipe_name, _svc, _cfg_dir = isolated_brain_server
    with BrainIpcClient(pipe_name=pipe_name) as cl:
        err1 = _assert_valid_frame(cl.call("chat.send", {"text": "hi", "source": []}))
        assert err1["kind"] == "error"
        assert err1["error"]["code"] == "invalid_params"

        err2 = _assert_valid_frame(
            cl.call("chat.send", {"text": "hi", "attachments": [{"path": "C:/tmp/a.txt", "kind": {}}]})
        )
        assert err2["kind"] == "error"
        assert err2["error"]["code"] == "invalid_params"

        err3 = _assert_valid_frame(cl.call("voice.start", {"mode": []}))
        assert err3["kind"] == "error"
        assert err3["error"]["code"] == "invalid_params"

        pong = _assert_valid_frame(cl.call("ping"))
        assert pong["result"]["pong"] is True


def test_brain_chat_cancel_enforces_client_ownership(isolated_brain_server, monkeypatch):
    pipe_name, svc, _cfg_dir = isolated_brain_server

    async def _slow_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        yield AgentEvent("delta", "working")
        for _ in range(150):
            if svc.agent._abort_requested:
                break
            await asyncio.sleep(0.02)
        yield AgentEvent("done", "aborted" if svc.agent._abort_requested else "finished")

    monkeypatch.setattr(svc.agent, "chat", _slow_chat)

    with BrainIpcClient(pipe_name=pipe_name) as cl_owner, BrainIpcClient(pipe_name=pipe_name) as cl_other:
        chat_rid = cl_owner.send_request("chat.send", {"text": "owned task"})
        first = _assert_valid_frame(cl_owner.read_frame(timeout=3.0))
        assert first["event_type"] == "chat.delta" and first["request_id"] == chat_rid

        # Different client MUST NOT be able to cancel owner's active chat request
        forged_cancel = _assert_valid_frame(cl_other.call("chat.cancel", {"target_request_id": chat_rid}))
        assert forged_cancel["kind"] == "response"
        assert forged_cancel["result"]["cancelled"] is False
        assert svc.agent._abort_requested is False

        # Owner cancels cleanly
        cancel_rid = cl_owner.send_request("chat.cancel", {"target_request_id": chat_rid})
        seen_cancel_resp = None
        seen_chat_resp = None
        seen_cancel_ev = False
        deadline = time.monotonic() + 5.0
        while time.monotonic() < deadline and not (seen_cancel_resp and seen_chat_resp and seen_cancel_ev):
            fr = _assert_valid_frame(cl_owner.read_frame(timeout=2.0))
            if fr["request_id"] == cancel_rid and fr["kind"] == "response":
                seen_cancel_resp = fr
            elif fr["request_id"] == chat_rid:
                if fr["kind"] == "event" and fr["event_type"] == "chat.cancelled":
                    seen_cancel_ev = True
                elif fr["kind"] == "response":
                    seen_chat_resp = fr

        assert seen_cancel_resp is not None and seen_cancel_resp["result"]["cancelled"] is True
        assert seen_cancel_ev is True
        assert seen_chat_resp is not None and seen_chat_resp["result"]["status"] == "cancelled"


def test_brain_continuous_voice_and_model_download_roundtrip(isolated_brain_server, monkeypatch):
    pipe_name, svc, cfg_dir = isolated_brain_server
    from capri.voice import wake as wake_mod

    # 1. Starting continuous voice without Vosk model returns vosk_model_missing
    with BrainIpcClient(pipe_name=pipe_name) as cl:
        cfg_before = _assert_valid_frame(cl.call("config.get"))
        assert cfg_before["result"]["vosk_model_ready"] is False
        assert cfg_before["result"]["continuous_voice_active"] is False

        v_missing = _assert_valid_frame(cl.call("voice.start", {"mode": "continuous"}))
        assert v_missing["kind"] == "error"
        assert v_missing["error"]["code"] == "vosk_model_missing"
        assert v_missing["error"]["retryable"] is False

        # 2. Unknown model id is rejected
        v_bad = _assert_valid_frame(cl.call("voice.model_download", {"model_id": "evil-model-../../x"}))
        assert v_bad["kind"] == "error"
        assert v_bad["error"]["code"] == "unknown_model"

        # 3. Valid model download writes strictly inside cfg_dir/models/<model_id> and emits progress
        seen_target_dirs = []

        def _fake_download(target_dir=None, progress_cb=None, cancel_event=None, url=None, expected_sha256=None):
            td = Path(target_dir)
            seen_target_dirs.append(td)
            assert td.resolve().is_relative_to(cfg_dir.resolve())
            assert url == wake_mod.VOSK_MODEL_URL
            assert expected_sha256 == wake_mod.VOSK_MODEL_SHA256
            if progress_cb is not None:
                progress_cb(50, 100)
                progress_cb(100, 100)
            (td / "am").mkdir(parents=True, exist_ok=True)
            (td / "conf").mkdir(parents=True, exist_ok=True)
            return True, "downloaded"

        monkeypatch.setattr(wake_mod, "download_vosk_model", _fake_download)

        dl_rid = cl.send_request("voice.model_download", {"model_id": wake_mod.VOSK_MODEL_NAME})
        dl_events = []
        dl_resp = None
        deadline = time.monotonic() + 5.0
        while time.monotonic() < deadline and dl_resp is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["request_id"] == dl_rid:
                if fr["kind"] == "event" and fr["event_type"] == "voice.state":
                    dl_events.append(fr["data"])
                elif fr["kind"] == "response":
                    dl_resp = fr

        assert dl_resp is not None and dl_resp["result"]["ready"] is True
        assert seen_target_dirs and seen_target_dirs[0].name == wake_mod.VOSK_MODEL_NAME
        assert any(e.get("state") == "downloading_model" for e in dl_events)

        cfg_after = _assert_valid_frame(cl.call("config.get"))
        assert cfg_after["result"]["vosk_model_ready"] is True

        # 4. Continuous wake listener starts, broadcasts standby/listening/transcribing/wake_ready, stops cleanly
        created_listeners = []

        class _FakeWakeListener:
            def __init__(self, stt_instance=None, on_text_ready=None, on_wake=None, on_transcribing=None, model_path=None, sample_rate=16000, loop=None, wake_words=None):
                self.on_text_ready = on_text_ready
                self.on_wake = on_wake
                self.on_transcribing = on_transcribing
                self.model_path = model_path
                self.loop = loop
                self.running = False
                self._paused = False
                created_listeners.append(self)

            def start(self, auto_download=False, cancel_event=None):
                assert auto_download is False
                self.running = True
                return True

            def pause(self):
                self._paused = True

            def resume(self):
                self._paused = False

            def stop(self):
                self.running = False

        monkeypatch.setattr(wake_mod, "WakeWordListener", _FakeWakeListener)
        svc.config.voice.stt_mode = "groq"

        observed = []
        v_rid = cl.send_request("voice.start", {"mode": "continuous"})
        v_cont = None
        deadline = time.monotonic() + 3.0
        while time.monotonic() < deadline and v_cont is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["kind"] == "event" and fr["event_type"] == "voice.state":
                observed.append(fr["data"])
            elif fr["request_id"] == v_rid and fr["kind"] == "response":
                v_cont = fr

        assert v_cont is not None
        assert v_cont["result"]["active"] is True
        assert v_cont["result"]["processing"] == "local"
        assert v_cont["result"]["stt_processing"] == "cloud"
        assert len(created_listeners) == 1
        listener = created_listeners[0]

        # Simulate wake lifecycle callbacks on listener thread
        listener.on_wake()
        listener.on_transcribing()
        asyncio.run_coroutine_threadsafe(listener.on_text_ready("проверь погоду"), listener.loop).result(timeout=2.0)

        # Drain unsolicited voice.state events and verify sequence
        deadline = time.monotonic() + 3.0
        while time.monotonic() < deadline and not any(e.get("state") == "wake_ready" for e in observed):
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["kind"] == "event" and fr["event_type"] == "voice.state":
                observed.append(fr["data"])

        states = [e.get("state") for e in observed]
        assert "standby" in states
        assert "listening" in states
        trans_ev = next(e for e in observed if e.get("state") == "transcribing")
        assert trans_ev.get("processing") == "cloud"
        wake_ev = next(e for e in observed if e.get("state") == "wake_ready")
        assert wake_ev.get("text") == "проверь погоду"

        # Stop via voice.stop
        stop_resp = _assert_valid_frame(cl.call("voice.stop"))
        assert stop_resp["result"]["stopped"] is True
        assert listener.running is False

        cfg_stopped = _assert_valid_frame(cl.call("config.get"))
        assert cfg_stopped["result"]["continuous_voice_active"] is False

        # Re-start and verify voice.wake_toggle(False) also stops listener
        v_cont2 = _assert_valid_frame(cl.call("voice.start", {"mode": "continuous"}))
        assert v_cont2["result"]["active"] is True
        wt_off = _assert_valid_frame(cl.call("voice.wake_toggle", {"enabled": False}))
        assert wt_off["result"]["wake_word_enabled"] is False
        assert created_listeners[-1].running is False

        # When wake_word_enabled is False, voice.start(continuous) fails with wake_disabled
        v_dis = _assert_valid_frame(cl.call("voice.start", {"mode": "continuous"}))
        assert v_dis["kind"] == "error"
        assert v_dis["error"]["code"] == "wake_disabled"

        # Re-enable via wake_toggle(True), start, then disable via config.update -> listener stops
        wt_on = _assert_valid_frame(cl.call("voice.wake_toggle", {"enabled": True}))
        assert wt_on["result"]["wake_word_enabled"] is True
        v_cont3 = _assert_valid_frame(cl.call("voice.start", {"mode": "continuous"}))
        assert v_cont3["result"]["active"] is True
        cu_off = _assert_valid_frame(cl.call("config.update", {"patch": {"voice": {"wake_word_enabled": False}}}))
        assert cu_off["result"]["config"]["voice"]["wake_word_enabled"] is False
        assert created_listeners[-1].running is False

        # Verify no duplicate voice.state frames were delivered to the model_download requester
        # (re-enable and run one download capturing ALL frames including unsolicited)
        wt_on2 = _assert_valid_frame(cl.call("voice.wake_toggle", {"enabled": True}))
        assert wt_on2["result"]["wake_word_enabled"] is True
        dl2_rid = cl.send_request("voice.model_download", {"model_id": wake_mod.VOSK_MODEL_NAME})
        dl2_unsol = []
        dl2_req = []
        dl2_resp = None
        deadline = time.monotonic() + 3.0
        while time.monotonic() < deadline and dl2_resp is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["kind"] == "event" and fr["event_type"] == "voice.state" and fr["data"].get("source") == "model_download":
                if fr["request_id"] == dl2_rid:
                    dl2_req.append(fr["data"])
                elif fr["request_id"] == "__event__":
                    dl2_unsol.append(fr["data"])
            elif fr["request_id"] == dl2_rid and fr["kind"] == "response":
                dl2_resp = fr
        assert dl2_resp is not None and dl2_resp["result"]["ready"] is True
        assert len(dl2_req) >= 1
        assert dl2_unsol == [], f"Unexpected duplicate broadcast events for download requester: {dl2_unsol}"


def test_brain_wake_stop_during_start_cancels_cleanly(isolated_brain_server, monkeypatch):
    pipe_name, svc, cfg_dir = isolated_brain_server
    from capri.voice import wake as wake_mod

    model_dir = cfg_dir / "models" / wake_mod.VOSK_MODEL_NAME
    (model_dir / "am").mkdir(parents=True, exist_ok=True)
    (model_dir / "conf").mkdir(parents=True, exist_ok=True)
    svc.config.voice.wake_word_enabled = True

    start_entered = threading.Event()
    stopped_flag = threading.Event()

    class _SlowStartListener:
        def __init__(self, **_kwargs):
            self.running = False

        def start(self, auto_download=False, cancel_event=None):
            start_entered.set()
            if cancel_event is not None:
                cancel_event.wait(timeout=3.0)
                if cancel_event.is_set():
                    return False
            self.running = True
            return True

        def stop(self):
            stopped_flag.set()
            self.running = False

    monkeypatch.setattr(wake_mod, "WakeWordListener", _SlowStartListener)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        start_rid = cl.send_request("voice.start", {"mode": "continuous"})
        assert start_entered.wait(timeout=2.0), "WakeWordListener.start was not entered"

        # Stop while start is still loading model -> start must cancel cleanly and never leak listener
        stop_rid = cl.send_request("voice.stop")
        seen_start = None
        seen_stop = None
        deadline = time.monotonic() + 4.0
        while time.monotonic() < deadline and (seen_start is None or seen_stop is None):
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["request_id"] == start_rid and fr["kind"] == "error":
                seen_start = fr
            elif fr["request_id"] == stop_rid and fr["kind"] == "response":
                seen_stop = fr

        assert seen_stop is not None and seen_stop["result"]["stopped"] is True
        assert seen_start is not None and seen_start["error"]["code"] == "cancelled"
        assert svc._wake_listener is None
        assert svc._wake_starting is False


def test_brain_voice_start_stop_and_transcribe_roundtrip(isolated_brain_server, monkeypatch):
    pipe_name, _svc, _cfg_dir = isolated_brain_server

    class _FakeStt:
        def __init__(self, voice_cfg):
            self.voice_cfg = voice_cfg

        def record_audio(self, max_duration=6.0, silence_timeout=1.3, stop_event=None):
            return [0.1, 0.2, 0.3]

        async def transcribe_audio_array(self, audio):
            return "привет капри"

    monkeypatch.setattr("capri.voice.stt.SpeechRecognizer", _FakeStt)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        v_rid = cl.send_request("voice.start", {"mode": "ptt"})
        states = []
        resp = None
        deadline = time.monotonic() + 5.0
        while time.monotonic() < deadline and resp is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["request_id"] == v_rid:
                if fr["kind"] == "event" and fr["event_type"] == "voice.state":
                    states.append(fr["data"]["state"])
                elif fr["kind"] == "response":
                    resp = fr

        assert resp is not None
        assert resp["result"]["text"] == "привет капри"
        assert resp["result"]["cancelled"] is False
        assert states == ["listening", "transcribing", "idle"]

    # Now test interruption via voice.stop while record_audio is blocking on stop_event
    listening_ev = threading.Event()

    class _BlockingStt:
        def __init__(self, voice_cfg):
            pass

        def record_audio(self, max_duration=6.0, silence_timeout=1.3, stop_event=None):
            listening_ev.set()
            if stop_event is not None:
                stop_event.wait(timeout=3.0)
            return []

        async def transcribe_audio_array(self, audio):
            return ""

    monkeypatch.setattr("capri.voice.stt.SpeechRecognizer", _BlockingStt)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        v_rid = cl.send_request("voice.start", {"mode": "ptt"})
        assert listening_ev.wait(timeout=3.0)
        stop_rid = cl.send_request("voice.stop")

        v_resp = None
        stop_resp = None
        deadline = time.monotonic() + 5.0
        while time.monotonic() < deadline and not (v_resp and stop_resp):
            fr = _assert_valid_frame(cl.read_frame(timeout=2.0))
            if fr["request_id"] == stop_rid and fr["kind"] == "response":
                stop_resp = fr
            elif fr["request_id"] == v_rid and fr["kind"] == "response":
                v_resp = fr

        assert stop_resp is not None and stop_resp["result"]["stopped"] is True
        assert v_resp is not None and v_resp["result"]["cancelled"] is True
        assert v_resp["result"]["text"] == ""


def test_brain_chat_send_processes_text_attachment(isolated_brain_server, monkeypatch, tmp_path):
    pipe_name, svc, _cfg_dir = isolated_brain_server
    seen_prompts: list[str] = []

    async def _capture_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
        seen_prompts.append(user_message)
        yield AgentEvent("delta", "attached_ok")
        yield AgentEvent("done", "attached_ok")

    monkeypatch.setattr(svc.agent, "chat", _capture_chat)

    note = tmp_path / "diag.txt"
    note.write_text("SECRET_DIAG_TOKEN_42", encoding="utf-8")

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        rid = cl.send_request(
            "chat.send",
            {
                "text": "check attached file",
                "source": "cyberdeck",
                "attachments": [{"path": str(note), "kind": "file"}],
            },
        )
        done = None
        while done is None:
            fr = _assert_valid_frame(cl.read_frame(timeout=3.0))
            if fr["request_id"] == rid and fr["kind"] == "response":
                done = fr

        assert done["result"]["status"] == "completed"
        assert len(seen_prompts) == 1
        assert "SECRET_DIAG_TOKEN_42" in seen_prompts[0]
        assert "check attached file" in seen_prompts[0]


def test_brain_session_delete_turn_and_rewind_rpc(isolated_brain_server):
    pipe_name, svc, _cfg_dir = isolated_brain_server
    sess = svc.agent.start_new_session(title="Turn Mutation Test")
    t1 = svc.session_manager.add_turn(sess.id, "First Q", "First A")
    t2 = svc.session_manager.add_turn(sess.id, "Second Q", "Second A")
    t3 = svc.session_manager.add_turn(sess.id, "Third Q", "Third A")
    svc.agent.resume_session(sess.id)

    with BrainIpcClient(pipe_name=pipe_name) as cl:
        # 1. Rewind non-inclusive from t2 removes t3 and reloads agent.history
        r1 = cl.send_request("session.rewind", {"session_id": sess.id, "turn_id": t2.id, "inclusive": False})
        f1 = _assert_valid_frame(cl.read_frame(timeout=3.0))
        assert f1["request_id"] == r1 and f1["kind"] == "response"
        assert f1["result"]["deleted_count"] == 1
        assert [t["id"] for t in f1["result"]["turns"]] == [t1.id, t2.id]
        assert [m["content"] for m in svc.agent.history[1:]] == ["First Q", "First A", "Second Q", "Second A"]

        # 2. Delete t2 removes it from SQLite and agent.history
        r2 = cl.send_request("session.delete_turn", {"session_id": sess.id, "turn_id": t2.id})
        f2 = _assert_valid_frame(cl.read_frame(timeout=3.0))
        assert f2["request_id"] == r2 and f2["kind"] == "response"
        assert f2["result"]["remaining_turns"] == 1
        assert [t["id"] for t in f2["result"]["turns"]] == [t1.id]
        assert [m["content"] for m in svc.agent.history[1:]] == ["First Q", "First A"]

        # 3. Missing turn fails cleanly with turn_not_found
        r3 = cl.send_request("session.delete_turn", {"session_id": sess.id, "turn_id": t3.id})
        f3 = _assert_valid_frame(cl.read_frame(timeout=3.0))
        assert f3["request_id"] == r3 and f3["kind"] == "error"
        assert f3["error"]["code"] == "turn_not_found"

        # 4. Mutating or switching/creating/deleting sessions while streaming returns chat_busy
        svc._active_chats["fake-stream-id"] = None  # type: ignore[assignment]
        try:
            for method, params in (
                ("session.rewind", {"session_id": sess.id, "turn_id": t1.id, "inclusive": True}),
                ("session.delete_turn", {"session_id": sess.id, "turn_id": t1.id}),
                ("session.load", {"session_id": sess.id}),
                ("session.create", {"title": "Blocked"}),
                ("session.delete", {"session_id": sess.id}),
                ("session.rename", {"session_id": sess.id, "title": "Blocked"}),
            ):
                rb = cl.send_request(method, params)
                fb = _assert_valid_frame(cl.read_frame(timeout=3.0))
                assert fb["request_id"] == rb and fb["kind"] == "error", f"{method} should fail with chat_busy"
                assert fb["error"]["code"] == "chat_busy", f"{method} returned {fb['error']}"
        finally:
            svc._active_chats.pop("fake-stream-id", None)

        # 5. Inclusive rewind on t1 clears session and agent.history cleanly
        r5 = cl.send_request("session.rewind", {"session_id": sess.id, "turn_id": t1.id, "inclusive": True})
        f5 = _assert_valid_frame(cl.read_frame(timeout=3.0))
        assert f5["request_id"] == r5 and f5["kind"] == "response"
        assert f5["result"]["remaining_turns"] == 0
        assert f5["result"]["target_user_text"] == "First Q"
        assert f5["result"]["turns"] == []
        assert len(svc.agent.history) == 1  # system prompt only
