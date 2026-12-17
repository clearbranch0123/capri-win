# ⚡ Capri for Windows 11 — v0.3.0-beta

Крупный архитектурный релиз: интерфейс **Cyberdeck** переписан на нативный **.NET 10 WPF**, агентная логика **Capri Brain** вынесена в отдельный безголовый процесс без Qt, а за 2D-голограмму отвечает нативный **Rust Win32** оверлей.

## Что нового для пользователя
- **Новый нативный интерфейс Windows 11 (`.NET 10 WPF` + Mica):** быстрый запуск оболочки (`~140 мс`), иконка в системном трее и глобальные горячие клавиши (`Ctrl+Alt+C`, `Ctrl+Alt+Space`, `Ctrl+Alt+S`).
- **Обновлённый Cyberdeck и Quick Ask:**
  - Поиск по сессиям (`Ctrl+K`), быстрое создание (`Ctrl+N`) и удаление чатов;
  - Выделяемые карточки кода с кнопкой **Copy**;
  - Вложения через выбор файлов, Drag & Drop, скриншоты из буфера (`Ctrl+V`) и встроенный захват области экрана по всему мультимониторному пространству (`Snip` / `Ctrl+Alt+S`) — временные снимки автоматически удаляются после отправки или выхода;
  - Голосовой ввод Push-to-Talk (`Mic`) и все slash-команды (`/policy`, `/mode`, `/doctor`, `/setup` и др.).
- **Окно настроек (4 вкладки) и Dashboard:** удобное управление провайдерами LLM, голосом, зрением, режимами компаньона, Focus-таймером, Game Mode, диагностикой и копированием Bug Report в один клик.
- **Прозрачный диалог подтверждения `ASK`:** чётко показывает имя инструмента, риск, причину и аргументы перед выполнением потенциально опасного действия.
- **Надёжная изоляция процессов и защита:** все три процесса связаны через `Win32JobObject` (никаких «зависших» фоновых процессов после закрытия) и защищены fail-closed Named Pipes (`OW`/`BA`/`SY`, без доступа по сети).
- **100% сохранение профиля `%APPDATA%\Capri`:** существующие чаты, память и ключи `.env` подхватываются автоматически; новые настройки хоста хранятся отдельно в `desktop_v03.json` для безопасного отката на `v0.2.0-beta`.

## Какой файл скачать
- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.3.0-sc-Setup.exe`** (~98.6 МиБ) или **`Capri-Win-v0.3.0-sc-Portable.zip`** — работает «из коробки» на чистой Windows 11 без установки дополнительных рантаймов.
- **Облегчённая сборка:** **`Capri-Win-v0.3.0-fd-Setup.exe`** (~49.6 МиБ) или **`Capri-Win-v0.3.0-fd-Portable.zip`** (~59.6 МиБ) — для систем, где уже установлен **Microsoft .NET 10 Desktop Runtime (x64)** (установщик автоматически проверит наличие runtime и предложит установку через `winget`).

## Известные ограничения беты
- Бинарники не подписаны коммерческим CA-сертификатом — при первом запуске Windows SmartScreen может показать предупреждение (*Подробнее → Выполнить в любом случае*). Всегда проверяйте контрольные суммы по **`SHA256SUMS-v0.3.0.txt`**.
- В `v0.3.0-beta` поддерживается Push-to-Talk (`Mic`); режим непрерывного прослушивания и встроенный загрузчик офлайн-модели Vosk запланированы в следующих обновлениях.

---

### English Summary
**Capri for Windows 11 v0.3.0-beta** introduces the new 3-process architecture:
- **Native .NET 10 WPF Desktop Host (`Capri.Desktop.exe`)** with Windows 11 Mica UI, tray integration, global hotkeys (`Ctrl+Alt+C` / `Ctrl+Alt+Space` / `Ctrl+Alt+S`), session search/delete, copyable code cards, screen region snipping, drag-and-drop & `Ctrl+V` attachments with automatic temp cleanup, 4-tab Settings, Control Dashboard, Quick Ask, and fail-closed `ASK` approval prompts.
- **Zero-Qt Headless Python Brain (`capri-brain.exe`)** + **Native Rust Win32 2D Avatar (`capri-avatar-win.exe`)** supervised under a shared `Win32JobObject` (`KILL_ON_JOB_CLOSE`) over owner-only Named Pipes (`v1`).
- **Profile Compatibility:** 100% compatible with existing `%APPDATA%\Capri` data (`v0.3` host settings isolated in `desktop_v03.json`).
- **Recommended download:** **`Capri-Win-v0.3.0-sc-Setup.exe`** (all-in-one, zero prerequisites) or **`Capri-Win-v0.3.0-fd-Setup.exe`** (requires `.NET 10 Desktop Runtime x64`, verified automatically on install). Verify downloads against `SHA256SUMS-v0.3.0.txt`.
