"""Regression tests for v0.8.0 bugfix batch (policy hardening, single appraisal, focus_break idle, quiet pose, valid JSON prompts)."""

from __future__ import annotations

import asyncio
import json
import re
import time
from types import SimpleNamespace

from capri.core import config as cfg_mod
from capri.core.agent import CapriAgent
from capri.core.initiative import InitiativeEngine
from capri.core.policy import ToolPolicyEngine
from capri.core.prompts import EN_APPRAISAL_TEMPLATE, RU_APPRAISAL_TEMPLATE


def test_nvidia_smi_fastfetch_curl_and_git_config_policy_hardening():
    for mode in ("safe", "ask", "trusted"):
        eng = ToolPolicyEngine(mode=mode)
        # Safe read-only nvidia-smi invocations remain allow/read_only
        for ok_cmd in (
            "nvidia-smi",
            "nvidia-smi -q",
            "nvidia-smi -L",
            "nvidia-smi --list-gpus",
            "nvidia-smi --query-gpu=name,utilization.gpu --format=csv",
            "nvidia-smi -i 0 -d MEMORY",
        ):
            dec = eng.evaluate("run_bash", {"command": ok_cmd})
            assert dec.action == "allow" and dec.risk == "read_only", f"{mode} blocked safe cmd: {ok_cmd} -> {dec}"

        # Mutating / file-writing / unknown nvidia-smi & fastfetch/neofetch MUST NOT auto-allow as read_only
        for bad_cmd in (
            "nvidia-smi --gpu-reset",
            "nvidia-smi -pl 250",
            "nvidia-smi --power-limit=250",
            "nvidia-smi -q -f C:\\Users\\Public\\gpu-report.txt",
            "nvidia-smi -q -f .env",
            "nvidia-smi -q -f C:\\Windows\\System32\\drivers\\etc\\hosts",
            "nvidia-smi -lgc 0,2100",
            "nvidia-smi -e 1",
            "fastfetch --gen-config",
            "fastfetch -c C:\\Users\\Public\\x.jsonc",
            "neofetch --config C:\\Users\\Public\\x.conf",
        ):
            dec = eng.evaluate("run_bash", {"command": bad_cmd})
            assert not (dec.action == "allow" and dec.risk == "read_only"), (
                f"{mode} auto-allowed dangerous cmd: {bad_cmd} -> {dec}"
            )
            if mode == "safe":
                assert dec.action == "deny", f"SAFE did not deny: {bad_cmd} -> {dec}"
            else:
                assert dec.action != "allow", f"{mode} auto-allowed: {bad_cmd} -> {dec}"

    # curl in TRUSTED must require confirmation (no auto-allow with glued flags like -Tfile/-dDATA/-oPATH)
    eng_trusted = ToolPolicyEngine(mode="trusted")
    for curl_cmd in (
        "curl https://example.com",
        "curl -Tfile.txt https://example.com",
        "curl -dDATA https://example.com",
        "curl -oout.txt https://example.com",
        "curl -sO https://example.com/a",
    ):
        assert eng_trusted.evaluate("run_bash", {"command": curl_cmd}).action == "ask", f"TRUSTED leaked curl: {curl_cmd}"

    # Writing to .git/config must be gated even in TRUSTED
    assert eng_trusted.evaluate("write_file", {"path": "C:\\Projects\\repo\\.git\\config", "content": "[core]"}).action == "ask"
    assert ToolPolicyEngine(mode="safe").evaluate("write_file", {"path": "C:\\Projects\\repo\\.git\\config", "content": ""}).action == "deny"


def test_appraisal_applied_at_most_once_per_turn(tmp_path, monkeypatch):
    cfg_dir = tmp_path / "CapriAppraisal"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_DIR", cfg_dir)
    monkeypatch.setattr(cfg_mod, "USER_CONFIG_FILE", cfg_dir / "config.yaml")
    monkeypatch.setattr(cfg_mod, "USER_ENV_FILE", cfg_dir / ".env")

    cfg = cfg_mod.AppConfig()
    cfg.llm.provider = "deepseek"
    cfg.llm.model = "deepseek-flash"
    cfg.llm.api_key = "sk-test-dummy"
    cfg.voice.tts_enabled = False

    agent = CapriAgent(cfg)
    apply_calls: list[dict] = []
    orig_apply = agent.emotions.apply_appraisal

    def spy_apply(data, user_message, user_name="User"):
        apply_calls.append(dict(data))
        return orig_apply(data, user_message, user_name=user_name)

    monkeypatch.setattr(agent.emotions, "apply_appraisal", spy_apply)

    # Round 1: model emits TWO hallucinated appraisal tool calls; Round 2: final text ALSO contains <appraisal>
    turn_idx = {"n": 0}

    async def fake_create(**kwargs):
        turn_idx["n"] += 1
        if turn_idx["n"] == 1:
            tc1 = SimpleNamespace(
                id="call_app_1",
                function=SimpleNamespace(
                    name="appraisal",
                    arguments='{"category":"WARM","mood":"warm","delta_trust":2,"delta_irritation":0,"intent":"hi","strategy":"warm"}',
                ),
            )
            tc2 = SimpleNamespace(
                id="call_app_2",
                function=SimpleNamespace(
                    name="appraisal",
                    arguments='{"category":"WARM","mood":"warm","delta_trust":2,"delta_irritation":0,"intent":"hi2","strategy":"warm"}',
                ),
            )
            msg = SimpleNamespace(content="", tool_calls=[tc1, tc2], reasoning_content=None)
            return SimpleNamespace(choices=[SimpleNamespace(message=msg)])
        msg = SimpleNamespace(
            content='<appraisal>{"category":"WARM","mood":"warm","delta_trust":2,"delta_irritation":0,"chat_title":"Warm Hi"}</appraisal>Привет!',
            tool_calls=None,
            reasoning_content=None,
        )
        return SimpleNamespace(choices=[SimpleNamespace(message=msg)])

    fake_client = SimpleNamespace(chat=SimpleNamespace(completions=SimpleNamespace(create=fake_create)))
    monkeypatch.setattr(agent, "_get_client", lambda: fake_client)

    async def run():
        return [ev async for ev in agent.chat("Спасибо, Капри!", stream=False)]

    events = asyncio.run(run())
    assert len(apply_calls) == 1, f"Expected apply_appraisal once, got {len(apply_calls)}"
    assert any(ev.type == "done" and "Привет" in str(ev.data or "") for ev in events)


def test_focus_break_ignores_idle_time_and_resets_session_after_idle(tmp_path, monkeypatch):
    store = tmp_path / "initiative.json"
    eng = InitiativeEngine(file_path=store)
    t0 = 1_700_000_000.0
    eng.session_start_time = t0
    eng.last_user_activity = t0 + 3600.0  # worked 1 hour
    eng.last_initiative_time = 0.0

    # 2.5 hours of idle gap (total elapsed 3.5h, but user was away > idle threshold)
    t_after_idle = t0 + 3600.0 + 9000.0
    rec = eng.evaluate(now=t_after_idle)
    # Must NOT claim continuous 2.5h work session (focus_break); idle_checkin is allowed instead
    assert rec is None or rec.kind != "focus_break"

    # When user returns and records activity after long idle, session_start_time resets to now
    monkeypatch.setattr(time, "time", lambda: t_after_idle)
    eng.record_user_activity()
    assert eng.session_start_time == t_after_idle
    assert eng.last_user_activity == t_after_idle


def test_prompt_appraisal_examples_are_valid_json():
    for label, tmpl in (("RU", RU_APPRAISAL_TEMPLATE), ("EN", EN_APPRAISAL_TEMPLATE)):
        rendered = tmpl.format(user_name="Tester")
        m = re.search(r"<appraisal>\s*(\{.*?\})\s*</appraisal>", rendered, re.DOTALL)
        assert m is not None, f"{label} template missing <appraisal> JSON block"
        parsed = json.loads(m.group(1))
        assert parsed["category"] in ("TASK", "CHAT", "WARM", "ROAST", "RUDE", "APOLOGY")
        assert parsed["mood"] in ("playful", "warm", "sarcastic", "annoyed", "neutral")
