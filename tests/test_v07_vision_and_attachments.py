"""
End-to-end regression tests for v0.7.x Vision AI hardening, bare image/document attachments,
IPC schema parity (`chat.send` with empty text + attachments), and `media/` privacy purge on reset.
"""

from __future__ import annotations

import json
import zipfile
from pathlib import Path
from typing import Any

import httpx
import pytest
from PIL import Image

from capri.brain.protocol import validate_brain_request
from capri.brain.service import CapriBrainService
from capri.core.attachments import (
    build_prompt_with_attachments,
    classify_attachment,
    format_user_display_with_attachments,
)
from capri.core.config import AppConfig
from capri.tools.screen import analyze_image_file


def _make_sample_png(path: Path) -> Path:
    im = Image.new("RGB", (64, 48), (24, 32, 64))
    im.save(path, format="PNG")
    return path


def _make_sample_docx(path: Path, text: str) -> Path:
    xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
        f"<w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>"
    )
    with zipfile.ZipFile(path, "w") as zf:
        zf.writestr("word/document.xml", xml.encode("utf-8"))
    return path


def test_protocol_and_json_schema_allow_bare_attachments_but_reject_truly_empty_chat() -> None:
    schema_path = Path(__file__).resolve().parents[1] / "contracts" / "schemas" / "brain_ipc.v1.schema.json"
    schema = json.loads(schema_path.read_text(encoding="utf-8"))
    jsonschema = pytest.importorskip("jsonschema")

    bare_img_req = {
        "v": 1,
        "request_id": "req-bare-1",
        "method": "chat.send",
        "params": {
            "text": "",
            "source": "quick_ask",
            "attachments": [{"path": "C:/temp/snip.png", "kind": "image"}],
        },
    }
    req, err = validate_brain_request(json.dumps(bare_img_req).encode("utf-8"))
    assert err is None and req is not None
    jsonschema.validate(instance=bare_img_req, schema=schema)

    empty_no_att = {
        "v": 1,
        "request_id": "req-empty-2",
        "method": "chat.send",
        "params": {"text": "", "source": "quick_ask"},
    }
    req2, err2 = validate_brain_request(json.dumps(empty_no_att).encode("utf-8"))
    assert req2 is None and err2 is not None
    with pytest.raises(jsonschema.ValidationError):
        jsonschema.validate(instance=empty_no_att, schema=schema)


@pytest.mark.asyncio
async def test_vision_uses_header_auth_skips_thought_parts_and_falls_back_across_models(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    img_path = _make_sample_png(tmp_path / "snip.png")
    seen_calls: list[tuple[str, dict[str, str]]] = []

    class FakeAsyncClient:
        def __init__(self, *args: Any, **kwargs: Any) -> None:
            pass

        async def __aenter__(self) -> "FakeAsyncClient":
            return self

        async def __aexit__(self, *args: Any) -> None:
            return None

        async def post(
            self,
            url: str,
            *,
            headers: dict[str, str] | None = None,
            json: Any = None,
            timeout: Any = None,
        ) -> httpx.Response:
            hdrs = dict(headers or {})
            seen_calls.append((url, hdrs))
            assert "secret-gem-key" not in url, "API key must never appear in URL query string"
            assert hdrs.get("x-goog-api-key") == "secret-gem-key"
            if "broken-preview-model" in url:
                return httpx.Response(404, text="model not found", request=httpx.Request("POST", url))
            body = {
                "candidates": [
                    {
                        "content": {
                            "parts": [
                                {"thought": True, "text": "internal chain of thought that must be skipped"},
                                {"text": "Clean visible UI summary from fallback model."},
                            ]
                        }
                    }
                ]
            }
            return httpx.Response(200, json=body, request=httpx.Request("POST", url))

    monkeypatch.setattr(httpx, "AsyncClient", FakeAsyncClient)

    cfg = AppConfig()
    cfg.ui.language = "en"
    cfg.vision.enabled = True
    cfg.vision.provider = "gemini"
    cfg.vision.model = "broken-preview-model"
    cfg.vision.gemini_api_key = "secret-gem-key"

    result = await analyze_image_file(img_path, query="", config=cfg)
    assert len(seen_calls) == 2
    assert "broken-preview-model" in seen_calls[0][0]
    assert "gemini-2.5-flash" in seen_calls[1][0]
    assert "[Capri Optical Sensor / Vision AI]:" in result
    assert "Clean visible UI summary from fallback model." in result
    assert "internal chain of thought" not in result


@pytest.mark.asyncio
async def test_bare_image_and_docx_attachments_have_zero_canned_template_text(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    img_path = _make_sample_png(tmp_path / "region.png")
    docx_path = _make_sample_docx(tmp_path / "spec.docx", "Project Capricorn confidential architecture notes")

    async def _fake_vision(path: Any, query: str = "", config: Any = None) -> str:
        assert query == ""
        return "[Оптический сенсор Capri / Vision AI]:\nСкриншот окна терминала."

    monkeypatch.setattr("capri.tools.screen.analyze_image_file", _fake_vision)

    img_item = classify_attachment(img_path)
    doc_item = classify_attachment(docx_path)
    assert img_item is not None and img_item.kind == "image"
    assert doc_item is not None and doc_item.kind == "document"

    disp = format_user_display_with_attachments("", [img_item])
    assert disp == "[IMG: region.png]"
    assert "Проанализируй" not in disp

    prompt = await build_prompt_with_attachments("", [img_item, doc_item])
    assert "Проанализируй прикреплённые материалы" not in prompt
    assert "Скриншот окна терминала." in prompt
    assert "Project Capricorn confidential architecture notes" in prompt


@pytest.mark.asyncio
async def test_companion_reset_purges_persisted_chat_media_directory(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    cfg_dir = tmp_path / "capri_cfg"
    run_dir = tmp_path / "capri_run"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    run_dir.mkdir(parents=True, exist_ok=True)
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(cfg_dir))
    monkeypatch.setenv("CAPRI_RUNTIME_DIR", str(run_dir))

    media_dir = cfg_dir / "media"
    media_dir.mkdir(parents=True, exist_ok=True)
    cached_snip = _make_sample_png(media_dir / "capri_region_deadbeef.png")
    assert cached_snip.exists()

    svc = CapriBrainService(config=AppConfig())
    sent: list[dict[str, Any]] = []
    await svc._dispatch(
        "test-client",
        "req-reset-1",
        "companion.reset",
        {"scope": "sessions"},
        lambda msg: (sent.append(msg) or True),
    )
    assert sent and sent[0].get("ok") is True
    assert not cached_snip.exists(), "Persisted screenshot in media/ must be deleted when sessions are reset"


@pytest.mark.asyncio
async def test_bare_unsupported_binary_attachment_never_sends_empty_prompt_to_agent(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    cfg_dir = tmp_path / "capri_cfg2"
    run_dir = tmp_path / "capri_run2"
    cfg_dir.mkdir(parents=True, exist_ok=True)
    run_dir.mkdir(parents=True, exist_ok=True)
    monkeypatch.setenv("CAPRI_CONFIG_DIR", str(cfg_dir))
    monkeypatch.setenv("CAPRI_RUNTIME_DIR", str(run_dir))

    bad_bin = tmp_path / "mystery.bin"
    bad_bin.write_bytes(b"\x00\xff\x00\xfe\x89\x50")

    svc = CapriBrainService(config=AppConfig())
    captured_prompts: list[str] = []

    async def _fake_chat(user_message: str, **kwargs: Any):
        captured_prompts.append(user_message)
        from capri.core.agent import AgentEvent
        yield AgentEvent("done", "Вижу, что файл бинарный.")

    monkeypatch.setattr(svc.agent, "chat", _fake_chat)

    sent: list[dict[str, Any]] = []
    await svc._run_chat_turn(
        "test-client",
        "req-bin-1",
        {"text": "", "source": "quick_ask", "attachments": [{"path": str(bad_bin), "kind": "file"}]},
        lambda msg: (sent.append(msg) or True),
    )
    assert len(captured_prompts) == 1
    assert captured_prompts[0].strip() != ""
    assert "mystery.bin" in captured_prompts[0]
