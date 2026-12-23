import time
import pytest
from pathlib import Path
from capri.core.emotions import EmotionEngine, HARD_RUDE_RE, ROAST_RE, WARM_RE, APOLOGY_RE


@pytest.fixture
def clean_engine(tmp_path, monkeypatch):
    test_file = tmp_path / "test_emotion.json"
    monkeypatch.setattr("capri.core.emotions.EMOTION_FILE", test_file)
    engine = EmotionEngine()
    engine.reset_emotions()
    return engine


def test_initial_state(clean_engine):
    assert clean_engine.trust == 25
    assert clean_engine.mood == "playful"
    assert clean_engine.irritation == 0
    assert clean_engine.negative_streak == 0
    assert clean_engine.recent_events == []


def test_confidence_gating(clean_engine):
    # Confidence < 0.6 should NOT lower trust or increase irritation (protects against speech recognition errors)
    clean_engine.apply_appraisal({
        "category": "RUDE",
        "confidence": 0.4,
        "delta_trust": -10,
        "delta_irritation": 20,
        "mood": "annoyed",
    })
    assert clean_engine.trust == 25
    assert clean_engine.irritation == 0
    assert clean_engine.mood == "playful"


def test_negative_streak_scaling(clean_engine):
    # 1st RUDE interaction: dampened response (raw_trust clamped to -2)
    clean_engine.apply_appraisal({
        "category": "RUDE",
        "confidence": 1.0,
        "delta_trust": -5,
        "delta_irritation": 15,
        "intent": "Первая грубость",
    })
    assert clean_engine.negative_streak == 1
    assert clean_engine.trust == 23  # 25 - 2
    assert clean_engine.irritation == 8  # Clamped to 8 on first strike

    # 2nd RUDE interaction: firmer response
    clean_engine.apply_appraisal({
        "category": "RUDE",
        "confidence": 1.0,
        "delta_trust": -5,
        "delta_irritation": 15,
        "intent": "Вторая грубость",
    })
    assert clean_engine.negative_streak == 2
    assert clean_engine.trust == 19  # 23 - 4
    assert clean_engine.irritation == 22  # 8 + 14

    # Friendly interaction resets streak
    clean_engine.apply_appraisal({
        "category": "WARM",
        "confidence": 0.9,
        "delta_trust": 3,
        "delta_irritation": -10,
    })
    assert clean_engine.negative_streak == 0


def test_baseline_trust_protection(clean_engine):
    # High trust (>= 50): playful roasts do not drop trust
    clean_engine.trust = 60
    clean_engine.apply_appraisal({
        "category": "ROAST",
        "confidence": 0.9,
        "delta_trust": -3,
        "delta_irritation": 10,
    })
    assert clean_engine.trust == 60
    assert clean_engine.irritation <= 5


def test_fallback_heuristics(clean_engine):
    assert HARD_RUDE_RE.search("да пошел ты на хуй") is not None
    assert ROAST_RE.search("ну ты и тостер") is not None
    assert WARM_RE.search("спасибо, ты лучшая") is not None
    assert APOLOGY_RE.search("извини, я не со зла") is not None

    # Fallback rude handling
    clean_engine.process_interaction_fallback("заткнись уже")
    assert clean_engine.mood == "annoyed"
    assert clean_engine.trust < 25
    assert clean_engine.irritation > 0

    # Fallback apology recovery
    clean_engine.process_interaction_fallback("прости меня")
    assert clean_engine.negative_streak == 0
    assert clean_engine.irritation == 0


def test_recent_events_limit(clean_engine):
    for i in range(10):
        clean_engine.record_event(f"Event {i}")
    assert len(clean_engine.recent_events) == 5
    assert clean_engine.recent_events[-1] == "Event 9"


def test_relationship_stages_and_milestones(clean_engine, tmp_path, monkeypatch):
    test_file = tmp_path / "test_emotion.json"
    monkeypatch.setattr("capri.core.emotions.EMOTION_FILE", test_file)

    # 1. Проверка стадий отношений
    clean_engine.trust = -10
    assert clean_engine.relationship_stage == "estranged"

    clean_engine.trust = 15
    assert clean_engine.relationship_stage == "cautious_ally"

    clean_engine.trust = 40
    assert clean_engine.relationship_stage == "trusted_partner"

    clean_engine.trust = 75
    assert clean_engine.relationship_stage == "bonded_relic"

    # 2. Фиксация и персистентность вех (Milestones)
    clean_engine.record_milestone(
        category="TRIUMPH",
        summary="Вместе починили сетевой глитч DeepSeek",
        impact="Сплоченность",
    )
    assert len(clean_engine.emotional_milestones) == 1
    assert clean_engine.emotional_milestones[0].category == "TRIUMPH"

    # Проверка сохранения и повторной загрузки
    reloaded = EmotionEngine()
    assert len(reloaded.emotional_milestones) == 1
    assert reloaded.emotional_milestones[0].summary == "Вместе починили сетевой глитч DeepSeek"
    assert reloaded.relationship_stage == "bonded_relic"


def test_session_handoff_and_absence_awareness(clean_engine):
    # 1. Сессионный мост
    clean_engine.set_session_handoff(
        session_id="sess-001",
        closing_thought="Завершили сессию на победе",
        unresolved_conflict=False,
    )
    assert clean_engine.last_handoff is not None
    assert clean_engine.last_handoff.session_id == "sess-001"
    assert not clean_engine.last_handoff.unresolved_conflict

    # 2. Определение интервалов отсутствия
    clean_engine.last_update = time.time() - 300  # 5 мин назад
    abs_ctx = clean_engine.get_absence_context()
    assert abs_ctx["tier"] == "continuous"

    clean_engine.last_update = time.time() - 7200  # 2 ч назад
    abs_ctx = clean_engine.get_absence_context()
    assert abs_ctx["tier"] == "short_break"

    clean_engine.last_update = time.time() - 36000  # 10 ч назад
    abs_ctx = clean_engine.get_absence_context()
    assert abs_ctx["tier"] == "interday"

    clean_engine.last_update = time.time() - 100000  # > 24 ч назад
    abs_ctx = clean_engine.get_absence_context()
    assert abs_ctx["tier"] == "extended"


def test_dynamic_greeting_pure_presentation(clean_engine):
    initial_trust = clean_engine.trust
    initial_irrit = clean_engine.irritation

    # Проверяем, что генерация приветствия не мутирует состояние
    greeting = clean_engine.generate_greeting(user_name="Alex", context="startup")
    assert isinstance(greeting, str) and len(greeting) > 0
    assert "Alex" in greeting
    assert clean_engine.trust == initial_trust
    assert clean_engine.irritation == initial_irrit

    # Конфликтный сценарий
    clean_engine.irritation = 60
    clean_engine.mood = "annoyed"
    clean_engine.last_update = time.time()
    conflict_greeting = clean_engine.generate_greeting(user_name="Alex", context="new_session")
    assert "осадок" in conflict_greeting or "выпад" in conflict_greeting or "помню" in conflict_greeting


def test_decay_does_not_repeat_on_restart(tmp_path, monkeypatch):
    test_file = tmp_path / "test_decay.json"
    monkeypatch.setattr("capri.core.emotions.EMOTION_FILE", test_file)

    engine = EmotionEngine()
    engine.reset_emotions()
    engine.irritation = 40
    engine.negative_streak = 2
    # Симулируем, что прошел 1 час
    engine.last_update = time.time() - 3600
    engine.last_decay_time = engine.last_update
    engine.save()

    # Загружаем заново (первый рестарт)
    engine1 = EmotionEngine()
    # 1 час = 2 decay шага (2 * 10 = 20) -> раздражение должно стать 40 - 20 = 20
    assert engine1.irritation == 20
    assert engine1.negative_streak == 1
    # Сохраняем состояние при запуске (например, при start_new_session)
    engine1.save()

    # Снова перезагружаем без задержки во времени (второй рестарт сразу)
    engine2 = EmotionEngine()
    # Раздражение НЕ должно уменьшиться повторно, так как decay уже был применён
    assert engine2.irritation == 20
    assert engine2.negative_streak == 1


def test_conflict_handoff_resolution(clean_engine):
    # Устанавливаем незавершенный конфликт в handoff
    clean_engine.irritation = 50
    clean_engine.mood = "annoyed"
    clean_engine.set_session_handoff(
        session_id="sess-conflict",
        closing_thought="Поругались",
        unresolved_conflict=True,
    )
    assert clean_engine.last_handoff.unresolved_conflict is True
    prompt_ctx = clean_engine.get_prompt_context()
    assert "осадок помнится" in prompt_ctx

    # D извиняется (APOLOGY) -> handoff конфликт должен быть погашен
    clean_engine.apply_appraisal({
        "category": "APOLOGY",
        "confidence": 0.9,
        "delta_trust": 2,
        "delta_irritation": -35,
        "intent": "Извинение за резкость",
    })
    assert clean_engine.last_handoff.unresolved_conflict is False
    prompt_ctx_after = clean_engine.get_prompt_context()
    assert "осадок помнится" not in prompt_ctx_after


def test_annoyed_mood_with_zero_deltas_still_raises_irritation_and_drops_trust(clean_engine):
    # Model marks mood="annoyed" but leaves category="CHAT" and 0 deltas -> engine enforces RUDE consistency
    clean_engine.apply_appraisal(
        {
            "category": "CHAT",
            "confidence": 0.9,
            "delta_trust": 0,
            "delta_irritation": 0,
            "mood": "annoyed",
        },
        user_text="Ну так ты впитываешь, лол.",
    )
    assert clean_engine.mood == "annoyed"
    assert clean_engine.irritation > 0
    assert clean_engine.trust < 25
    assert clean_engine.negative_streak == 1


def test_toxic_provocation_fallback_and_no_trust_gain_while_annoyed(clean_engine):
    # Sustained provocations must raise irritation and drop trust, never reward trust
    for msg in [
        "Ну ты и тупая, себя даже не узнаёшь.",
        "Я плачу за твой апи ключ, так что что хочу то и делаю. Впитывай.",
        "Ток не расплачься.",
        "Крч впитала как губка, стерпела, навоздуханила и всё.",
        "Стрелки метаешь, ну всё ясн с тобой.",
    ]:
        clean_engine.process_interaction_fallback(msg)

    assert clean_engine.mood == "annoyed"
    assert clean_engine.irritation >= 50
    assert clean_engine.trust < 15

    trust_after_conflict = clean_engine.trust
    # Neutral chatter while still annoyed must NOT award +1 trust
    for _ in range(6):
        clean_engine.process_interaction_fallback("ок")
    assert clean_engine.trust <= trust_after_conflict


def test_apply_appraisal_blocks_trust_gain_in_irritation_20_to_49_window(clean_engine):
    # Irritation 20..49 shifts mood to "sarcastic", and a neutral CHAT resets negative_streak to 0.
    # A stray positive delta_trust from the model must still be blocked while irritation >= 20.
    clean_engine.irritation = 30
    clean_engine.mood = "sarcastic"
    clean_engine.negative_streak = 0
    clean_engine.trust = 20

    clean_engine.apply_appraisal(
        {
            "category": "CHAT",
            "confidence": 0.9,
            "delta_trust": 2,
            "delta_irritation": 0,
            "mood": "playful",
        },
        user_text="Норм, поехали дальше",
    )
    assert clean_engine.trust == 20
    assert clean_engine.irritation == 30

    # Explicit APOLOGY/WARM can still recover trust normally
    clean_engine.apply_appraisal(
        {
            "category": "APOLOGY",
            "confidence": 0.9,
            "delta_trust": 2,
            "delta_irritation": -15,
            "mood": "playful",
        },
        user_text="Извини, перегнул",
    )
    assert clean_engine.trust > 20
    assert clean_engine.irritation < 20


def test_prompt_context_respects_english_and_russian_language(clean_engine):
    clean_engine.irritation = 65
    clean_engine.mood = "annoyed"
    clean_engine.set_session_handoff(
        session_id="sess-en-conflict",
        closing_thought="Tension",
        unresolved_conflict=True,
    )

    en_ctx = clean_engine.get_prompt_context(user_name="Alex", lang="en")
    assert "[CURRENT EMOTIONAL SNAPSHOT & RELATIONSHIP CONTINUITY]:" in en_ctx
    assert "CURRENT STATE:" in en_ctx
    assert "Project Capricorn" in en_ctx
    assert "ТВОЁ ТЕКУЩЕЕ СОСТОЯНИЕ" not in en_ctx
    assert "Шкала доверия" not in en_ctx

    ru_ctx = clean_engine.get_prompt_context(user_name="Alex", lang="ru")
    assert "[ТЕКУЩИЙ ЭМОЦИОНАЛЬНЫЙ СРЕЗ И ПРЕЕМСТВЕННОСТЬ ОТНОШЕНИЙ]:" in ru_ctx
    assert "ТВОЁ ТЕКУЩЕЕ СОСТОЯНИЕ:" in ru_ctx
    assert "[CURRENT EMOTIONAL SNAPSHOT" not in ru_ctx


def test_quoted_and_meta_discussion_of_insults_does_not_trigger_rude(clean_engine):
    meta_messages = [
        "Разбери фразу «ты тупая» как языковой пример.",
        'Переведи на английский выражение "впитывай как губка".',
        'What does "cope harder" mean in English slang?',
        "Что значит слово впитывай?",
        "Переведи фразу ты тупая на английский",
        "Explain the phrase 'you're so dumb' as an example of toxic banter.",
    ]
    for msg in meta_messages:
        clean_engine.reset_emotions()
        clean_engine.apply_appraisal(
            {
                "category": "CHAT",
                "confidence": 0.9,
                "delta_trust": 0,
                "delta_irritation": 0,
                "mood": "playful",
            },
            user_text=msg,
        )
        assert clean_engine.irritation == 0, f"False RUDE in apply_appraisal for: {msg}"
        assert clean_engine.trust == 25, f"Trust dropped for meta message: {msg}"
        assert clean_engine.mood != "annoyed", f"Annoyed mood for meta message: {msg}"

        clean_engine.reset_emotions()
        clean_engine.process_interaction_fallback(msg)
        assert clean_engine.irritation == 0, f"False RUDE in fallback for: {msg}"
        assert clean_engine.mood != "annoyed", f"Annoyed mood in fallback for: {msg}"

    # Real insults mixed with quotes or meta-prefixes must still trigger RUDE
    hostile_messages = [
        "Переведи «ты тупая», ты дура",
        "Переведи фразу привет, ну ты и тупая",
        "«Ты тупая» и в жизни такая",
        "You're so dumb, cope harder",
    ]
    for msg in hostile_messages:
        clean_engine.reset_emotions()
        clean_engine.process_interaction_fallback(msg)
        assert clean_engine.irritation > 0, f"Missed real insult: {msg}"
        assert clean_engine.mood == "annoyed", f"Expected annoyed for: {msg}"

