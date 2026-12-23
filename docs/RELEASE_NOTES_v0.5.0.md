# ⚡ Capri for Windows 11 — v0.5.0

**100% Zero-Qt Python core**, full **chat message management**, **continuous Wake-Word voice** with a hardened on-demand **Vosk** downloader and live **local vs. cloud** microphone indicator, plus Cyberdeck UI animations and avatar lip-sync / speech-bubble polish.

## What's New (English)

### Chat Message Management & Cyberdeck Polish
- **Vector icon hover actions & smart chat titles:** **Copy** (with green checkmark feedback), inline **Edit & Resend** (`Enter` / `Shift+Enter` / `Esc`), **Regenerate** reply, **Rewind** to a turn (non-inclusive), and **Delete** turn directly from the chat feed with localized tooltips, plus smart topic auto-titling on the first turn and inline chat renaming (`session.rename`) in the sidebar.
- **Atomic SQLite & IPC `v1` sync:** `session.delete_turn` and `session.rewind` with cross-session/soft-delete guards, FTS5 and compaction integrity, `agent.resume_session` reload, and unified `chat_busy` concurrency protection across session create/load/delete/mutate operations.
- **Fail-safe & responsive UI:** pinned `turn_session_id` during streaming, `_isHistoryMutationInFlight` reentrancy guard, dark disabled controls during active turns, empty draft chat reuse (no duplicate blank chats), smooth 60 FPS button/list/section micro-animations, prompt restoration into `InputBox` on failed resend, and `turn_id` stamping for cancelled turns.

### Continuous Wake-Word Voice, Verified Vosk Downloader & Mic Indicator
- **Continuous listening (`WAKE ON/OFF`):** offline Wake-Word via `voice.start(mode="continuous")` with `vosk_model_missing` / `wake_disabled` guards, `cancel_event`-safe start/stop locking, multi-reason pause tracking (`tts` / `ptt` / `stopped`), and automatic shutdown when disabled in Settings.
- **Hardened Vosk model downloader (`voice.model_download`):** allowlisted `SUPPORTED_VOSK_MODELS`, strict per-hop HTTPS-only redirect handler, mandatory SHA-256 verification (fail-closed), archive size cap, Zip Slip protection, single-flight progress strictly inside `%APPDATA%\Capri\models\`, and clean cancellation on disconnect/shutdown.
- **Live microphone indicator:** shows active state and processing origin (`MIC · LOCAL`, `LISTENING · LOCAL`, `STT · LOCAL` / `STT · CLOUD`, `VOSK N%`); if chat is busy, recognized `wake_ready` text is preserved in `InputBox`.

### Zero-Qt Core, Avatar Emotions, Lip-Sync & Speech Bubble
- **Clean Zero-Qt codebase:** removed `PySide6`, 20 legacy `capri/ui/*` modules, unused sprite/3D/icon packs, and old build scripts (`-24,429` lines net).
- **Visor, mouth & speech-bubble polish:** fixed furrowed upper eyelids staying active in `sarcastic` mood after replies end, unified vector speaking mouth across `idle` and `perch` with natural silent pauses, sanitized/clamped avatar speech bubbles inside visible screen bounds, and aligned upper-screen perch teleports.

## Downloads

- **Recommended (all-in-one, zero prerequisites):** **`Capri-Win-v0.5.0-sc-Setup.exe`** or **`Capri-Win-v0.5.0-sc-Portable.zip`**
- **Lightweight (requires `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.5.0-fd-Setup.exe`** or **`Capri-Win-v0.5.0-fd-Portable.zip`**
- Verify SHA-256 checksums against **`SHA256SUMS-v0.5.0.txt`**.

---

## Что нового (Русский)

### Управление сообщениями и полировка Cyberdeck
- **Векторные иконки действий и умные названия чатов:** **Копировать** (с зелёной галочкой подтверждения), inline-редактирование и переотправка (`Enter` / `Shift+Enter` / `Esc`), **Повторить** ответ, **Откатить до сюда** и **Удалить** ход с локализованными подсказками, а также умное автоназвание темы чата и inline-переименование (`session.rename`) в боковой панели.
- **Атомарная синхронизация SQLite и IPC `v1`:** методы `session.delete_turn` и `session.rewind` с защитой от чужой/удалённой сессии, целостностью FTS5 и компактификации, перезагрузкой `agent.resume_session` и единым гардом `chat_busy`.
- **Надёжный и живой UI:** фиксация `turn_session_id` на время стрима, блокировка реентерабельности `_isHistoryMutationInFlight`, тёмный стиль неактивных контролов во время генерации, переиспользование пустого «Нового чата» без спама дублями, плавные 60 FPS микроанимации кнопок, списков и вкладок, возврат текста в `InputBox` при сбое переотправки и `turn_id` на отменённых ходах.

### Непрерывный Wake-Word, защищённый загрузчик Vosk и индикатор микрофона
- **Непрерывное прослушивание (`WAKE ВКЛ/ВЫКЛ`):** офлайн Wake-Word через `voice.start(mode="continuous")` с проверками `vosk_model_missing` / `wake_disabled`, защитой от гонок старта/остановки, раздельными причинами паузы (`tts` / `ptt` / `stopped`) и автоостановкой при выключении в настройках.
- **Защищённый загрузчик Vosk (`voice.model_download`):** белый список моделей, строгий HTTPS-only обработчик каждого редиректа, обязательный SHA-256 (fail-closed), лимит размера архива, защита от Zip Slip, прогресс-бар строго в `%APPDATA%\Capri\models\` и чистая отмена.
- **Живой индикатор микрофона:** отображает статус и место обработки (`МИК · ЛОКАЛ`, `СЛУШАЮ · ЛОКАЛ`, `STT · ЛОКАЛ` / `STT · ОБЛАКО`, `VOSK N%`); при занятом чате распознанная команда попадает в поле ввода.

### Zero-Qt ядро, эмоции визора, липсинк и облако реплик
- **Чистое Zero-Qt ядро:** удалены `PySide6`, 20 старых модулей `capri/ui/*` и неиспользуемые наборы спрайтов/3D/иконок (`-24 429` строк).
- **Эмоции, рот и облако реплик:** исправлено залипание прищуренных век после `sarcastic`-реплик, объединён векторный рот при речи для `idle` и `perch` с естественными паузами при тишине, облако реплик очищается от битых глифов и не вылезает за экран, а телепортация на верхние окна выровнена.

### Какой файл скачать
- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.5.0-sc-Setup.exe`** или **`Capri-Win-v0.5.0-sc-Portable.zip`**.
- **Облегчённая сборка (требуется `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.5.0-fd-Setup.exe`** или **`Capri-Win-v0.5.0-fd-Portable.zip`**.
- Контрольные суммы — в **`SHA256SUMS-v0.5.0.txt`**.
