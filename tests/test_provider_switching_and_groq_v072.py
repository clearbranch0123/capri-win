"""Targeted tests for v0.7.2+ provider switching, compact Groq/local tool routing, sequential 413 fallback, and loop breaker."""

from __future__ import annotations

import asyncio
from types import SimpleNamespace

import pytest

import capri.tools  # noqa: F401 — ensure tool schemas are registered
from capri.brain.handlers_config import ConfigHandlersMixin
from capri.core import config as cfg_mod
from capri.core.agent import (
    CapriAgent,
    _GROQ_CONTEXT_TOOL_HINTS,
    _GROQ_CORE_TOOLS,
    _is_tool_loop,
    _select_tools_for_groq,
    _trim_messages_for_retry,
)
from capri.tools.registry import registry


def test_select_tools_for_groq_core_intent_hints_and_compactness():
    all_schemas = registry.get_schemas()
    real_names = {s["function"]["name"] for s in all_schemas}

    # Every single tool name referenced in core or intent hints MUST exist in the real registry
    missing_core = [n for n in _GROQ_CORE_TOOLS if n not in real_names]
    missing_hints = [n for _, names in _GROQ_CONTEXT_TOOL_HINTS for n in names if n not in real_names]
    assert not missing_core, f"Unknown tools in _GROQ_CORE_TOOLS: {missing_core}"
    assert not missing_hints, f"Unknown tools in _GROQ_CONTEXT_TOOL_HINTS: {missing_hints}"

    chat_tools = _select_tools_for_groq(all_schemas, "Привет, Капри!")
    chat_names = {t["function"]["name"] for t in chat_tools}

    assert len(chat_tools) <= 16
    assert "open_app" in chat_names
    assert "close_app" in chat_names
    assert "web_search" in chat_names
    assert "run_bash" in chat_names

    # Parameter descriptions should be stripped for token compactness
    for t in chat_tools:
        props = (t["function"].get("parameters") or {}).get("properties") or {}
        for pval in props.values():
            if isinstance(pval, dict):
                assert "description" not in pval

    # Intent-matched tools are prioritized BEFORE core tools so all file tools survive the [:16] cap
    file_tools = _select_tools_for_groq(all_schemas, "Сделай zip архив этой папки и удали лишний файл в корзину")
    file_names = {t["function"]["name"] for t in file_tools}
    assert len(file_tools) <= 16
    for expected in ("list_directory", "read_file", "write_file", "create_zip_archive", "trash_file", "read_document"):
        assert expected in file_names

    avatar_tools = {t["function"]["name"] for t in _select_tools_for_groq(all_schemas, "Потанцуй и сядь на окно")}
    assert "capri_locomotion" in avatar_tools
    assert "capri_self_control" in avatar_tools

    weather_tools = {t["function"]["name"] for t in _select_tools_for_groq(all_schemas, "Какая погода сегодня?")}
    assert "get_weather" in weather_tools


def test_trim_messages_for_retry_never_leaves_orphaned_tool_message():
    msgs = [
        {"role": "system", "content": "sys"},
        {"role": "user", "content": "old q"},
        {"role": "assistant", "content": None, "tool_calls": [{"id": "c1", "function": {"name": "web_search"}}]},
        {"role": "tool", "tool_call_id": "c1", "content": "result"},
        {"role": "assistant", "content": "old answer"},
        {"role": "user", "content": "new q"},
    ]
    trimmed = _trim_messages_for_retry(msgs, keep_tail=3)
    # Without safe trimming, msgs[-3:] would start with role="tool" (causing HTTP 400).
    assert trimmed[0]["role"] == "system"
    assert trimmed[1]["role"] == "user"
    assert all(m["role"] != "tool" for m in trimmed)


def test_tool_loop_breaker_allows_distinct_args_and_stops_duplicates_or_triple_spam():
    # Two legitimate calls to the same tool with different arguments must NOT trigger loop break
    assert not _is_tool_loop([
        {"name": "add_todo", "args": '{"title": "Buy milk"}'},
        {"name": "add_todo", "args": '{"title": "Call mom"}'},
    ])
    # Exact duplicate (name, args) back-to-back triggers loop break (even with different JSON key order)
    assert _is_tool_loop([
        {"name": "write_clipboard", "args": '{"text": "hello", "mode": "set"}'},
        {"name": "write_clipboard", "args": '{"mode": "set", "text": "hello"}'},
    ])
    # Three consecutive calls to the same tool (even with different args) triggers loop break
    assert _is_tool_loop([
        {"name": "write_clipboard", "args": '{"text": "a"}'},
        {"name": "write_clipboard", "args": '{"text": "b"}'},
        {"name": "write_clipboard", "args": '{"text": "c"}'},
    ])


def test_sequential_413_fallback_strips_tools_then_trims_history(tmp_path, monkeypatch):
    cfg_dir = tmp_path / "Capri413"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_dir / "config.yaml")
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", cfg_dir / ".env")

    cfg = cfg_mod.AppConfig()
    cfg.llm.provider = "groq"
    cfg.llm.model = "qwen/qwen3.8-27b"
    cfg.llm.api_key = "gsk-dummy-test-key"
    cfg.voice.tts_enabled = False

    agent = CapriAgent(cfg)
    # Seed a long conversation history (> 5 messages)
    agent.history = [{"role": "system", "content": "sys"}] + [
        {"role": "user" if i % 2 == 0 else "assistant", "content": f"msg {i}"}
        for i in range(10)
    ]

    calls: list[dict] = []

    async def fake_create(**kwargs):
        calls.append({
            "has_tools": "tools" in kwargs,
            "msg_count": len(kwargs.get("messages") or []),
        })
        if len(calls) == 1:
            raise RuntimeError("Error code: 413 - Request too large (ITPM limit)")
        if len(calls) == 2:
            raise RuntimeError("Error code: 413 - Request too large even without tools")
        msg = SimpleNamespace(content="Короткий ответ после обрезки.", tool_calls=None, reasoning_content=None)
        return SimpleNamespace(choices=[SimpleNamespace(message=msg)])

    fake_client = SimpleNamespace(chat=SimpleNamespace(completions=SimpleNamespace(create=fake_create)))
    monkeypatch.setattr(agent, "_get_client", lambda: fake_client)

    async def run():
        events = []
        async for ev in agent.chat("Йоу, Капри", stream=False):
            events.append(ev)
        return events

    events = asyncio.run(run())
    assert len(calls) == 3
    assert calls[0]["has_tools"] is True and calls[0]["msg_count"] > 5
    assert calls[1]["has_tools"] is False and calls[1]["msg_count"] > 5
    assert calls[2]["has_tools"] is False and 2 <= calls[2]["msg_count"] <= 5  # system + safe user-anchored tail
    assert any(ev.type == "done" and "Короткий ответ" in str(ev.data or "") for ev in events)


def test_config_update_switches_provider_key_and_cleans_legacy_env(tmp_path, monkeypatch):
    cfg_dir = tmp_path / "CapriSwitch"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    env_path = cfg_dir / ".env"
    cfg_path = cfg_dir / "config.yaml"
    env_path.write_text(
        "LLM_PROVIDER=deepseek\nLLM_MODEL=deepseek-flash\nDEEPSEEK_API_KEY=sk-ds-old\nGROQ_API_KEY=gsk-groq-new\n",
        encoding="utf-8",
    )
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_path)
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", env_path)
    monkeypatch.setenv("LLM_PROVIDER", "deepseek")
    monkeypatch.setenv("LLM_MODEL", "deepseek-flash")
    monkeypatch.setenv("DEEPSEEK_API_KEY", "sk-ds-old")
    monkeypatch.setenv("GROQ_API_KEY", "gsk-groq-new")

    class _DummyService(ConfigHandlersMixin):
        def __init__(self):
            self._cfg_dir = cfg_dir
            self.config = cfg_mod.load_config(cfg_path)
            self._wake_listener = None
            self._wake_starting = False
            self.reloaded_cfg = None
            self.agent = SimpleNamespace(reload_config=lambda c: setattr(self, "reloaded_cfg", c))

        def _config_file_path(self):
            return cfg_path

        def _env_file_path(self):
            return env_path

        async def _stop_wake_listener(self, broadcast_idle: bool = True):
            pass

    svc = _DummyService()
    assert svc.config.llm.provider == "deepseek"
    assert svc.config.llm.api_key == "sk-ds-old"

    sent: list[dict] = []
    handled = asyncio.run(
        svc._handle_config_rpc(
            "c1",
            "req1",
            "config.update",
            {"patch": {"llm": {"provider": "groq", "model": "qwen/qwen3.8-27b", "base_url": ""}}},
            lambda frame: sent.append(frame) or True,
        )
    )
    assert handled is True
    assert sent and sent[0].get("ok") is True
    assert svc.config.llm.provider == "groq"
    assert svc.config.llm.model == "qwen/qwen3.8-27b"
    assert svc.config.llm.base_url == "https://api.groq.com/openai/v1"
    assert svc.config.llm.api_key == "gsk-groq-new"
    env_text = env_path.read_text(encoding="utf-8")
    assert "LLM_PROVIDER=" not in env_text
    assert "LLM_MODEL=" not in env_text
