from __future__ import annotations

import pytest

from capri.core.fast_commands import match_fast_command


@pytest.mark.parametrize(
    "text,expected_tool,expected_args",
    [
        ("пауза", "media_control", {"action": "pause"}),
        ("Капри, поставь на паузу!", "media_control", {"action": "pause"}),
        ("next track", "media_control", {"action": "next"}),
        ("скипни трек", "media_control", {"action": "next"}),
        ("тише", "set_volume", {"level": "-15%"}),
        ("Capri, volume up", "set_volume", {"level": "+15%"}),
        ("выключи звук", "set_volume", {"level": "mute"}),
        ("unmute", "set_volume", {"level": "unmute"}),
        ("громкость 45%", "set_volume", {"level": "45%"}),
        ("set volume to 80", "set_volume", {"level": "80%"}),
        ("яркость 60%", "set_brightness", {"level": 60}),
        ("окно влево", "window_action", {"action": "snap-left"}),
        ("snap right", "window_action", {"action": "snap-right"}),
        ("сверни всё", "window_action", {"action": "show-desktop"}),
        ("иди сюда", "capri_locomotion", {"action": "come"}),
        ("на базу", "capri_locomotion", {"action": "home"}),
        ("сядь на окно", "capri_locomotion", {"action": "teleport"}),
        ("stay here", "capri_locomotion", {"action": "stay"}),
        ("открой телеграм", "open_app", {"app_name": "телеграм"}),
        ("open discord", "open_app", {"app_name": "discord"}),
        ("закрой блокнот", "close_app", {"target": "блокнот"}),
        ("switch to spotify", "focus_window", {"target": "spotify"}),
    ],
)
def test_fast_commands_match_expected(text: str, expected_tool: str, expected_args: dict):
    m = match_fast_command(text)
    assert m is not None, f"Expected fast command match for: {text!r}"
    assert m.tool_name == expected_tool
    assert m.args == expected_args


@pytest.mark.parametrize(
    "text",
    [
        "",
        "привет, как дела?",
        "почему пауза не работает?",
        "открой телеграм и напиши другу привет",
        "открой report.pdf",
        "открой https://github.com",
        "открой этот файл",
        "выключи комп через 10 минут",
        "выключи голос",
        "выключи таймер",
        "kill 1234",
        "продолжи",
        "next",
        "закрой все вкладки",
        "open https://example.com",
        "open notes.txt",
        "can you explain how volume works?",
        "[Вложения пользователя: C:/shot.png] пауза",
        "открой приложение которое я вчера скачал в загрузки",
    ],
)
def test_fast_commands_never_hijack_normal_chat(text: str):
    assert match_fast_command(text) is None


@pytest.mark.asyncio
async def test_agent_executes_fast_command_without_api_key_or_llm(monkeypatch, tmp_path):
    from capri.core.config import AppConfig
    from capri.core.agent import CapriAgent
    from capri.tools.registry import registry

    cfg = AppConfig()
    cfg.llm.provider = "deepseek"
    cfg.llm.api_key = ""
    cfg.voice.tts_enabled = False
    cfg.data_dir = tmp_path

    agent = CapriAgent(cfg)

    called: list[tuple[str, str]] = []

    async def fake_execute(name: str, args_json: str, policy_engine=None):
        called.append((name, args_json))
        return "SMTC: paused"

    monkeypatch.setattr(registry, "execute", fake_execute)

    events = []
    async for ev in agent.chat("Капри, пауза!", speak=False, stream=True):
        events.append(ev)

    assert len(called) == 1
    assert called[0][0] == "media_control"
    assert '"action": "pause"' in called[0][1]
    types = [e.type for e in events]
    assert "error" not in types
    assert "tool_start" in types
    assert "tool_result" in types
    assert "done" in types
    done_ev = [e for e in events if e.type == "done"][-1]
    assert "паузу" in str(done_ev.data).lower()


@pytest.mark.asyncio
async def test_close_app_resolves_russian_alias_before_kill_process(monkeypatch):
    from capri.tools import desktop, shell

    captured: list[str] = []

    async def fake_list_windows():
        return []

    async def fake_kill(target: str) -> str:
        captured.append(target)
        return f"Процесс '{target}' успешно завершён."

    monkeypatch.setattr(desktop.desktop_backend, "async_list_windows", fake_list_windows)
    monkeypatch.setattr(shell, "kill_process", fake_kill)

    res = await desktop.close_app("стим")
    assert captured == ["steam"]
    assert "steam" in res.lower()

    captured.clear()
    res_typo = await desktop.close_app("Стимс")
    assert captured == ["steam"]
    assert "steam" in res_typo.lower()

    captured.clear()
    res_discord_typo = await desktop.close_app("дискорт")
    assert captured == ["Discord"]
    assert "discord" in res_discord_typo.lower()


@pytest.mark.asyncio
async def test_kill_process_decodes_oem_stderr_cleanly():
    from capri.tools.shell import kill_process

    res = await kill_process("definitely_not_running_capri_test_xyz")
    assert "definitely_not_running_capri_test_xyz" in res
    assert "\ufffd" not in res
    assert ".." not in res


@pytest.mark.asyncio
async def test_fast_command_miss_falls_back_to_llm_when_configured(monkeypatch, tmp_path):
    from capri.core.config import AppConfig
    from capri.core.agent import CapriAgent
    from capri.tools.registry import registry

    cfg = AppConfig()
    cfg.llm.provider = "deepseek"
    cfg.llm.api_key = "sk-test-key"
    cfg.voice.tts_enabled = False
    cfg.data_dir = tmp_path

    agent = CapriAgent(cfg)

    async def fake_execute(name: str, args_json: str, policy_engine=None):
        return 'Не удалось завершить \'торрент\': Ошибка: Не удается найти процесс "торрент.exe".'

    llm_reached = False

    def fake_get_client():
        nonlocal llm_reached
        llm_reached = True
        raise RuntimeError("stop-after-fallback-verified")

    monkeypatch.setattr(registry, "execute", fake_execute)
    monkeypatch.setattr(agent, "_get_client", fake_get_client)

    events = []
    async for ev in agent.chat("Закрой торрент", speak=False, stream=True):
        events.append(ev)

    assert llm_reached is True

