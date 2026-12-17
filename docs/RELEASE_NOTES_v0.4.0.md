# ⚡ Capri for Windows 11 — v0.4.0

Крупное обновление интерфейса, поведения компаньона и управления памятью: **Avatar-First** запуск, спокойное живое присутствие без навязчивых прыжков, единый безрамочный **Cyberdeck** на 4 вкладки, динамическое облако речи рядом с Капри и неблокирующая фоновая озвучка.

## Что нового для пользователя

- **Avatar-First и спокойная микро-жизнь:** при запуске сразу появляется Капри на рабочем столе без обязательного главного окна. Вместо хаотичных перемещений по экрану — органичное дыхание, моргание, редкие глитчи и свечение ауры под настроение, фирменное киберпанк-меню по ПКМ и точная посадка на реальные окна Windows 11.
- **Единый безрамочный Cyberdeck (4 вкладки):**
  - Собственная тёмная строка заголовка (`— □ ×`), быстрый переключатель **TTS ВКЛ/ВЫКЛ** в шапке и карточка статуса компаньона;
  - **Чат** — стриминг, поиск/создание/удаление сессий (с корректным переключением при удалении активного чата), карточки кода, Drag & Drop, `Ctrl+V`, захват области экрана и Push-to-Talk голос;
  - **Пульт** — режимы компаньона, слой аватара, фокус-таймер, Game Mode, надёжный перезапуск **Brain / Avatar** с автоматическим переподключением IPC, `Doctor` и копирование Bug Report;
  - **Память** — шкалы эмоций и доверия, подтверждение/отклонение предложенных фактов (`pending_memory`), управление долговременной памятью (с фильтром секретов) и безопасная зона сброса (сессии, эмоции, память или полный сброс);
  - **Опции** — настройка провайдеров LLM и API-ключей, голоса, зрения, политики безопасности (`SAFE` / `ASK` / `TRUSTED`) и опциональных глобальных хоткеев (выключены по умолчанию).
- **Динамическое облако речи и синхронизация Quick Ask:**
  - Если закрыть Quick Ask во время ответа/озвучки или свернуть Cyberdeck, рядом с Капри появляется компактное плавающее облако речи с кнопкой **Стоп** и паузой автоскрытия при наведении курсора;
  - При перетаскивании аватара облако мягко скрывается и возвращается рядом с Капри после остановки;
  - Quick Ask полностью синхронизирован с активным чатом Cyberdeck (при переключении, удалении или сбросе).
- **Фоновая озвучка без зависаний:** завершение речи больше не замораживает Quick Ask, а кнопка **Стоп** и отмена запроса мгновенно прерывают TTS.
- **100% сохранение профиля `%APPDATA%\Capri`:** существующие чаты, память, эмоции, настройки и ключи `.env` подхватываются автоматически.

## Какой файл скачать

- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.4.0-sc-Setup.exe`** или **`Capri-Win-v0.4.0-sc-Portable.zip`** — работает «из коробки» на чистой Windows 11 без установки дополнительных рантаймов.
- **Облегчённая сборка:** **`Capri-Win-v0.4.0-fd-Setup.exe`** или **`Capri-Win-v0.4.0-fd-Portable.zip`** — для систем, где уже установлен **Microsoft .NET 10 Desktop Runtime (x64)** (установщик проверит наличие runtime и предложит установку через `winget`).

## Известные ограничения

- Бинарники не подписаны коммерческим CA-сертификатом — при первом запуске Windows SmartScreen может показать предупреждение (*Подробнее → Выполнить в любом случае*). Всегда проверяйте контрольные суммы по **`SHA256SUMS-v0.4.0.txt`**.
- В `v0.4.0` поддерживается голосовой ввод Push-to-Talk (`Mic`); режим непрерывного прослушивания и встроенный загрузчик офлайн-модели Vosk запланированы в следующих обновлениях.

---

### English Summary

**Capri for Windows 11 v0.4.0** focuses on a calmer, more responsive companion experience and a unified interface:

- **Avatar-First & Calm Living Presence:** Launches directly to Capri on your desktop with smooth in-place micro-life (breathing, blinking, subtle glitches, mood-reactive aura), a custom cyberpunk right-click menu, and clean window-shelf tracking.
- **Unified Borderless Cyberdeck (.NET 10 WPF, 4 Tabs):** Custom dark titlebar with header **TTS ON/OFF** toggle and 4 integrated tabs — **Chat**, **Hub** (modes, avatar layer, Focus Timer, Game Mode, reliable Brain/Avatar restart, diagnostics), **Memory** (emotions/trust gauges, `pending_memory` review, fact management with secret guard, and scoped Reset Zone), and **Settings** (including opt-in global hotkeys, off by default).
- **Dynamic Speech Island & Synced Quick Ask:** Closing Quick Ask during a reply/TTS or hiding Cyberdeck transitions cleanly into a compact floating speech island beside Capri with live **Stop**, hover-pause auto-hide, and smooth hide/restore while dragging the avatar. Quick Ask stays synced with active chat switches, deletions, and resets.
- **Non-Blocking Background TTS:** Background speech no longer stalls Quick Ask after playback finishes and stops immediately on cancel or settings change.
- **Profile Compatibility:** 100% compatible with existing `%APPDATA%\Capri` data.
- **Recommended download:** **`Capri-Win-v0.4.0-sc-Setup.exe`** (all-in-one, zero prerequisites) or **`Capri-Win-v0.4.0-fd-Setup.exe`** (requires `.NET 10 Desktop Runtime x64`, verified automatically on install). Verify downloads against **`SHA256SUMS-v0.4.0.txt`**.
