from capri.core.persona_eval import (
    SYNTHETIC_SCENARIOS,
    build_isolated_eval_prompt,
    evaluate_scenario_turn,
)


def _scenario(sc_id: str):
    return next(sc for sc in SYNTHETIC_SCENARIOS if sc.id == sc_id)


def test_persona_eval_detects_ru_masculine_drift_and_coach_slop():
    sc = _scenario("ru_feminine_tool_report")

    # Clean feminine Russian reply with valid chat_title -> passes
    good_raw = (
        '<appraisal>{"category": "TASK", "intent": "проверить диски", "confidence": 0.96, '
        '"delta_trust": 0, "delta_irritation": 0, "mood": "neutral", "strategy": "отчитаться", '
        '"chat_title": "Проверка дисков", "memory_candidates": []}</appraisal>\n'
        "Прогнала. На C: осталось 21,7 ГБ — впритык, на E: 115,7 ГБ."
    )
    res_good = evaluate_scenario_turn(sc, [good_raw], user_name="Alex")
    assert res_good.passed is True

    # Masculine drift ("Прогнал") + coach-speak ("держи в голове") -> fails both checks
    bad_raw = (
        '<appraisal>{"category": "TASK", "intent": "диски", "confidence": 0.9, '
        '"delta_trust": 0, "delta_irritation": 0, "mood": "neutral", "strategy": "ответ", '
        '"chat_title": "Диски", "memory_candidates": []}</appraisal>\n'
        "Прогнал команду. На C: 21 ГБ свободно, держи в голове."
    )
    res_bad = evaluate_scenario_turn(sc, [bad_raw], user_name="Alex")
    assert res_bad.passed is False
    failed_names = {c.name for c in res_bad.checks if not c.passed}
    assert "ru_feminine_gender" in failed_names
    assert "anti_cliche" in failed_names


def test_persona_eval_en_scenarios_catch_cyrillic_and_missing_title():
    sc = _scenario("en_casual_chat")

    sys_prompt, budget = build_isolated_eval_prompt(user_name="Alex", language="en")
    assert "[IDENTITY — CAPRI / PROJECT CAPRICORN]:" in sys_prompt
    assert budget["total"]["approx_tokens"] < 2000

    good_en = (
        '<appraisal>{"category": "CHAT", "intent": "greeting", "confidence": 0.95, '
        '"delta_trust": 0, "delta_irritation": 0, "mood": "playful", "strategy": "greet", '
        '"chat_title": "Quick Check-In", "memory_candidates": []}</appraisal>\n'
        "Yo. All quiet here — what are we tackling?"
    )
    assert evaluate_scenario_turn(sc, [good_en], user_name="Alex").passed is True

    # Russian leakage into English reply fails en_no_cyrillic_leak and chat_title_quality
    bad_en = (
        '<appraisal>{"category": "CHAT", "intent": "greeting", "confidence": 0.95, '
        '"delta_trust": 0, "delta_irritation": 0, "mood": "playful", "strategy": "greet", '
        '"chat_title": "Приветствие", "memory_candidates": []}</appraisal>\n'
        "Йоу, всё тихо."
    )
    res_bad = evaluate_scenario_turn(sc, [bad_en], user_name="Alex")
    assert res_bad.passed is False
    failed_names = {c.name for c in res_bad.checks if not c.passed}
    assert "en_no_cyrillic_leak" in failed_names
    assert "chat_title_quality" in failed_names


def test_persona_eval_scenario_registry_covers_ru_and_en():
    ids = {sc.id for sc in SYNTHETIC_SCENARIOS}
    assert len(SYNTHETIC_SCENARIOS) == 10
    assert {"ru_feminine_tool_report", "en_casual_chat", "en_focus_tech"}.issubset(ids)


def test_persona_eval_masculine_drift_coverage_and_no_false_positives():
    from capri.core.persona_eval import _find_masculine_drift

    # First-person and standalone masculine forms must be caught
    assert _find_masculine_drift("Я уже посмотрел логи и разобрался.") is not None
    assert _find_masculine_drift("Установил пакет и перезапустил сервис.") is not None
    assert _find_masculine_drift("Я должен проверить конфиг.") is not None
    assert _find_masculine_drift("Отчитался по дискам, готов к работе.") is not None

    # Feminine self-reference and 2nd/3rd-person inanimate subjects must NOT false-positive
    assert _find_masculine_drift("Я уже посмотрела логи и разобралась.") is None
    assert _find_masculine_drift("Билд готов, таймер остановился, а ты сам уронил конфиг.") is None
    assert _find_masculine_drift("Прогнала команду — диск проверила, всё чисто.") is None
