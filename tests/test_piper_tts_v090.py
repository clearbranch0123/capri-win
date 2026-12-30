"""Tests for v0.9.0 Offline Piper TTS engine & verified downloader."""

from __future__ import annotations

import zipfile
from pathlib import Path
from unittest.mock import patch

import pytest

from capri.voice import piper_tts


def test_piper_url_allowlist_and_zip_traversal_rejection(tmp_path: Path):
    assert piper_tts._is_trusted_https_url(piper_tts.PIPER_BINARY_URL)
    assert piper_tts._is_trusted_https_url(piper_tts.SUPPORTED_PIPER_MODELS["piper-ru"]["onnx_url"])
    assert not piper_tts._is_trusted_https_url("http://github.com/rhasspy/piper/a.zip")
    assert not piper_tts._is_trusted_https_url("https://evil.example.com/piper.zip")

    bad_zip = tmp_path / "evil.zip"
    with zipfile.ZipFile(bad_zip, "w") as zf:
        zf.writestr("../escape.exe", b"bad")
    with pytest.raises(ValueError):
        piper_tts.safe_extract_piper_zip(bad_zip, tmp_path / "out")

    good_zip = tmp_path / "good.zip"
    with zipfile.ZipFile(good_zip, "w") as zf:
        zf.writestr("piper/piper.exe", b"MZ-fake-binary")
        zf.writestr("piper/espeak-ng-data/phontab", b"data")
    assert piper_tts.safe_extract_piper_zip(good_zip, tmp_path / "ok") is True
    assert (tmp_path / "ok" / "piper.exe").is_file()


def test_piper_voice_resolution_and_synthesis_mock(tmp_path: Path):
    models_root = tmp_path / "models"
    pdir = piper_tts.get_piper_dir(models_root)
    pdir.mkdir(parents=True)
    (pdir / "piper.exe").write_bytes(b"MZ" + b"\x00" * 64)
    (pdir / "ru_RU-irina-medium.onnx").write_bytes(b"\x01" * 120_000)
    (pdir / "ru_RU-irina-medium.onnx.json").write_text("{}", encoding="utf-8")
    (pdir / "en_US-lessac-medium.onnx").write_bytes(b"\x01" * 120_000)
    (pdir / "en_US-lessac-medium.onnx.json").write_text("{}", encoding="utf-8")

    st = piper_tts.get_piper_status(models_root)
    assert st == {"piper_ready": True, "piper_ru_ready": True, "piper_en_ready": True}

    ru_voice = piper_tts.resolve_piper_voice_for_text("Привет, Капри!", models_root)
    en_voice = piper_tts.resolve_piper_voice_for_text("Hello Capri!", models_root)
    assert ru_voice is not None and ru_voice.name == "ru_RU-irina-medium.onnx"
    assert en_voice is not None and en_voice.name == "en_US-lessac-medium.onnx"

    out_wav = tmp_path / "out.wav"

    def _fake_run(cmd, **kwargs):
        out_wav.write_bytes(b"RIFF" + b"\x00" * 200)
        class _R:
            returncode = 0
        return _R()

    with patch("capri.voice.piper_tts.subprocess.run", side_effect=_fake_run):
        assert piper_tts.synthesize_piper_wav("Привет", out_wav, models_root=models_root) is True


def test_voice_synthesizer_speak_routes_piper_without_cloud_fallback():
    import asyncio
    from unittest.mock import AsyncMock
    from capri.core.config import VoiceConfig
    from capri.voice.tts import VoiceSynthesizer

    cfg = VoiceConfig(tts_enabled=True, tts_engine="piper")
    synth = VoiceSynthesizer(cfg)
    synth._speak_piper = AsyncMock(return_value=None)
    synth._speak_edge = AsyncMock(return_value=None)

    asyncio.run(synth.speak("Привет мир"))

    synth._speak_piper.assert_awaited_once()
    synth._speak_edge.assert_not_awaited()
