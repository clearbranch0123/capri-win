import os
from unittest.mock import patch

from capri.core.config import AppConfig
from capri.core.emotions import EmotionEngine
from capri.ui.i18n import format_active_tools, format_facts, format_rounds, resolve_ui_lang, tr_ui


def test_i18n_defaults_to_ru_and_honors_en():
    cfg = AppConfig()
    with patch.dict(os.environ, {}, clear=False):
        os.environ.pop("CAPRI_UI_LANG", None)
        assert resolve_ui_lang(cfg) == "ru"
        assert tr_ui("Память", "Memory", cfg) == "Память"
        assert format_rounds(1, config=cfg) == "1 раунд"
        assert format_facts(0, config=cfg) == "0 фактов"
        assert format_facts(1, config=cfg) == "1 факт"
        assert format_facts(2, 1, config=cfg) == "2 факта (+1)"
        assert format_facts(5, config=cfg) == "5 фактов"
        assert format_facts(11, config=cfg) == "11 фактов"

        cfg.ui.language = "en"
        assert resolve_ui_lang(cfg) == "en"
        assert tr_ui("Память", "Memory", cfg) == "Memory"
        assert format_rounds(1, config=cfg) == "1 turn"
        assert format_rounds(3, config=cfg) == "3 turns"
        assert format_facts(2, 1, config=cfg) == "2 facts (+1)"
        assert format_active_tools(47, config=cfg) == "47 active"


def test_emotion_relationship_stage_labels_bilingual(tmp_path):
    emo = EmotionEngine(file_path=tmp_path / "emotion.json")
    emo.trust = 48
    assert emo.get_relationship_stage_label("en") == "Trusted Partner ⚡"
    assert emo.get_relationship_stage_label("ru") == "Проверенный напарник ⚡"
