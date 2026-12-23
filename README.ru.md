# ⚡ CAPRI-WIN // Киберпанк AI-компаньон для Windows 11 (v0.5.0)

🇬🇧 **[English](README.md)** · 🇷🇺 **Русский** · 🐧 **[Версия для Linux](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.5.0-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.5.0)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-130%20Py%20%7C%2025%20C%23%20%7C%2017%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-.NET%2010%20WPF%20%7C%20Rust%20Win32-e45c84.svg?style=for-the-badge)](desktop/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Неофициальный фан-проект и лицензии:** Capri для Windows 11 (`capri-win`) — независимый некоммерческий фан-проект, **не связанный с CD PROJEKT RED, Studio TRIGGER или Netflix**. **MIT License** ([`LICENSE`](LICENSE)) распространяется **только на исходный код**; визуальные и аудио-ассеты в `capri/assets/` (оригинальный некоммерческий фан-арт `sprites_v2/*`, `capri.ico` и аудио-ассеты) распространяются отдельно на некоммерческих условиях — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

Нативный AI-компаньон для **Windows 11** на 3-процессной архитектуре: оболочка на **.NET 10 WPF** (`Capri.Desktop.exe`), безголовый сервис логики и памяти **Python Brain** без Qt (`capri-brain.exe`) и нативный **Rust Win32 2D-аватар** (`capri-avatar-win.exe`), общающиеся по защищённым локальным каналам Windows Named Pipes (`v1`).

История чатов (`sessions.db`), долговременная память (`memory.json`, `pending_memory.json`), эмоциональное состояние (`emotion.json`) и API-ключи (`.env`) хранятся **строго локально** в `%APPDATA%\Capri`.

![Демонстрация Capri для Windows 11](docs/screenshots/capri-demo.ru.webp)

### Интерфейс Cyberdeck (`.NET 10 WPF`)

| Чат | Пульт управления |
| :---: | :---: |
| ![Cyberdeck — Чат](docs/screenshots/cyberdeck-chat.ru.webp) | ![Cyberdeck — Пульт](docs/screenshots/cyberdeck-hub.ru.webp) |

| Память и личность | Голос и Wake-Word |
| :---: | :---: |
| ![Cyberdeck — Память](docs/screenshots/cyberdeck-memory.ru.webp) | ![Cyberdeck — Голос и Wake-Word](docs/screenshots/cyberdeck-settings.ru.webp) |

---

## ✨ Главное в v0.5.0

- **💬 Управление сообщениями и полировка Cyberdeck:** векторные иконки действий при наведении на пузырь — **Копировать** (с зелёной галочкой подтверждения), inline-редактирование и переотправка (`Enter` / `Shift+Enter` / `Esc`), **Повторить** ответ, **Откатить до сюда** и **Удалить** ход с локализованными подсказками, а также **умное автоназвание тем чатов** и **inline-переименование** в левой панели — синхронизированы с SQLite `sessions.db`, защищены гардами `chat_busy`, дополнены тёмным стилем disabled-контролов, переиспользованием пустого «Нового чата» и плавными 60 FPS микроанимациями Cyberdeck.
- **🎙️ Непрерывный Wake-Word и живой индикатор микрофона:** кнопка **`WAKE ВКЛ/ВЫКЛ`** в шапке Cyberdeck, защищённый загрузчик офлайн-модели Vosk в Опциях → Голос (HTTPS-only по каждому редиректу, обязательный SHA-256, защита от Zip Slip, прогресс-бар строго в `%APPDATA%\Capri\models\`) и живой индикатор **ЛОКАЛ** vs **ОБЛАКО** для STT.
- **🧹 100% Zero-Qt ядро Python, эмоции и облако реплик:** удалены `PySide6`, 20 старых модулей `capri/ui/*` и неиспользуемые паки спрайтов/3D/иконок (`-24 429` строк); исправлено залипание прищуренных век после реплик `sarcastic`, объединён векторный рот при речи для `idle` и `perch` с естественными паузами при тишине, облако реплик очищается от битых глифов и не вылезает за экран, а телепортация на верхние окна выровнена.

- **🎨 Оригинальная 2D-модель Капри и живые анимации:** собственный дизайн цифрового конструкта (`sprites_v2`, `230×368` с электро-фиолетовым графическим контуром, мерцанием волос и левитирующими осколками) с 2D-риггингом конечностей в стиле Live2D для `idle`, отдельного 16-кадрового `drag`, `perch` / `perch_music`, `dance`, `sleep` и глитча прямо сидя на окне.
- **👁️ Живые глаза визора с трекингом курсора:** светящиеся циановые зрачки в нативном Rust Win32-рендерере плавно следят за мышью, делают естественные микровзгляды и моргают, остаются чёткими и открытыми во время речи и работают на монотонном таймере без рывков дыхания.
- **🛡️ Обновлённые плашки инструментов и окно подтверждений Cyberdeck:** старт и результат инструмента объединены в одну компактную сворачиваемую плашку строго *перед* ответом Капри, левый список чатов аккуратно обрезает длинные названия без вылезания за границу, а безрамочное окно `ApprovalDialog` в стиле Crimson Graphite поддерживает `Enter`/`Esc` и понятно объясняет подтверждения в режиме `TRUSTED`.
- **🌐 Полный RU/EN паритет интерфейса и установщика:** все окна .NET 10 WPF (Cyberdeck, Quick Ask, облако речи, ПКМ-меню аватара, трей, диалог подтверждения `ASK` и захват области экрана) и установщик Inno Setup поддерживают русский и английский с мгновенным переключением без перезапуска (`Опции → Интерфейс и Хост` или `/lang en` / `/lang ru`) и автоопределением английской Windows 11 при чистой установке.

- **✨ Avatar-First запуск и спокойное живое присутствие:** при старте на рабочем столе сразу появляется Капри без навязчивого главного окна. Вместо хаотичных прыжков по экрану — органичная микро-жизнь на месте (дыхание, моргание, редкие глитчи, мягкое свечение ауры под настроение), фирменное киберпанк-меню по ПКМ и точная посадка на реальные окна без «фантомных полок».
- **💬 Динамическое облако речи и синхронизированный Quick Ask:** плавающее окно **Quick Ask** аккуратно привязывается рядом с Капри и полностью синхронизируется с активным чатом Cyberdeck (включая переключение, удаление и сброс чатов). Если закрыть Quick Ask или свернуть Cyberdeck во время ответа/озвучки, рядом с Капри автоматически появляется компактное облако речи с кнопкой **Стоп** и паузой автоскрытия при наведении мыши.
- **🖥️ Единый безрамочный Cyberdeck (.NET 10 WPF):** полностью переработанное окно с собственной строкой заголовка (`— □ ×`), быстрым тумблером **TTS ВКЛ/ВЫКЛ** в шапке, карточкой состояния компаньона и навигацией по 4 вкладкам:
  - **Чат** — стриминг ответов, поиск/создание/удаление сессий, карточки кода с копированием, вложения (выбор файлов, Drag & Drop, `Ctrl+V`, мультимониторный захват области экрана), Push-to-Talk голосовой ввод и slash-команды;
  - **Пульт** — режимы компаньона (`normal` / `focus` / `playful` / `quiet`), слой аватара (`topmost` / `normal` / `desktop`), фокус-таймер, Game Mode, надёжный перезапуск **Brain / Avatar**, `Doctor` и копирование Bug Report в один клик;
  - **Память** — шкалы эмоций и доверия, очередь подтверждения/отклонения предложенных фактов (`pending_memory`), управление долговременной памятью (с фильтром секретов и паролей) и безопасная зона сброса (сессии, эмоции, память или полный сброс);
  - **Опции** — LLM-провайдеры и API-ключи, голос (TTS/STT), зрение, политика безопасности (`SAFE` / `ASK` / `TRUSTED`) и опциональные глобальные хоткеи.
- **🔊 Неблокирующая фоновая озвучка и мгновенный Стоп:** фоновый TTS не замораживает интерфейс после реплики; нажатие **Стоп**, отмена ответа или смена настроек голоса мгновенно останавливают воспроизведение.
- **🔒 Единый владелец процессов и fail-closed защита:** `Capri.Desktop.exe` управляет дочерними процессами через `Win32JobObject` (`KILL_ON_JOB_CLOSE`) — при выходе не остаётся процессов-сирот, а все Named Pipes защищены строгим ACL (`OW`/`BA`/`SY` + `PIPE_REJECT_REMOTE_CLIENTS`) и диалогом подтверждения `ASK`.

---

## 📦 Установка и первый запуск (Windows 11)

Скачайте файлы релиза со страницы **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Вариант A — Полный установщик (рекомендуется, ничего доставлять не нужно)
1. Скачайте **`Capri-Win-v0.5.0-sc-Setup.exe`** (уже включает `.NET 10 Desktop Runtime`).
2. Запустите установщик (ставится в `%LOCALAPPDATA%\Programs\Capri`, **права администратора не требуются**).
3. Запустите **Capri** из меню «Пуск» или с рабочего стола (для распаковки без установки доступен **`Capri-Win-v0.5.0-sc-Portable.zip`**).

### Вариант B — Лёгкий установщик (требуется `.NET 10 Desktop Runtime x64`)
1. Скачайте **`Capri-Win-v0.5.0-fd-Setup.exe`** или **`Capri-Win-v0.5.0-fd-Portable.zip`**.
2. Установщик автоматически проверит наличие **Microsoft .NET 10 Desktop Runtime (`x64`)** и при отсутствии предложит установить его через `winget`.

> **Обновление с v0.3.x / v0.2.x:** ваши чаты, память, эмоции, `config.yaml`, `desktop_v03.json` и ключи `.env` в `%APPDATA%\Capri` сохраняются полностью.

### Первый запуск (API-ключ или локальная LLM)
1. Нажмите ПКМ по Капри → **Открыть Cyberdeck** → **Опции** (или введите `/setup`) и выберите провайдера:
   - **Облачные:** DeepSeek, Groq, Gemini, OpenRouter, OpenAI или SambaNova (вставьте свой API-ключ).
   - **Локальные:** Ollama / LM Studio через OpenAI-совместимый адрес.
2. Ключи сохраняются строго в `%APPDATA%\Capri\.env` и никогда не записываются в `config.yaml`.

### Проверка контрольных сумм и Windows SmartScreen
Сборка `v0.5.0` пока не подписана коммерческим CA-сертификатом, поэтому **Windows SmartScreen** может показать предупреждение о неизвестном издателе. Перед запуском сверьте хэш файла с `SHA256SUMS-v0.5.0.txt`:

```powershell
Get-FileHash .\Capri-Win-v0.5.0-sc-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Управление, хоткеи и команды

- **Аватар на рабочем столе:**
  - **ЛКМ — перетаскивание и бросок** (можно ловить в воздухе или посадить на заголовок открытого окна)
  - **Shift + отпустить ЛКМ** — закрепить на месте
  - **ПКМ** — киберпанк-меню (**Спросить**, **Cyberdeck**, **Пульт / Память / Опции**, физика, **Слой окон**, фокус-таймер, Game Mode, голос, захват области экрана)
- **Системный трей:** быстрый доступ к Cyberdeck, Quick Ask, переключению Game Mode (удобно выходить из него, когда аватар скрыт) и корректному завершению работы.
- **Горячие клавиши в окне:** `Ctrl+N` (новый чат), `Ctrl+K` (поиск по сессиям), `Ctrl+V` (вставка скриншота из буфера), `Esc` (скрыть Quick Ask / облако речи).
- **Опциональные глобальные хоткеи (выключены по умолчанию, чтобы не мешать играм и программам; включаются в Опции → Хост):**
  - `Ctrl+Alt+Space` — плавающий **Quick Ask**
  - `Ctrl+Alt+C` — открыть / скрыть окно Cyberdeck
  - `Ctrl+Alt+S` — выделить область экрана
- **Команды в чате:** `/setup`, `/doctor`, `/bugreport`, `/policy`, `/lang [ru|en]`, `/new`, `/sessions`, `/recall <запрос>`, `/memory`, `/context`, `/mood`, `/mode [normal|focus|playful|quiet]`, `/pomodoro [25|50|15|off]`, `/gamemode [auto|on|off]`, `/mcp`, `/browser`, `/look`.

---

## 💻 Сборка и запуск из исходников

Требуются **Python 3.12**, **`.NET 10 SDK`** (зафиксирован в [`global.json`](global.json)), **Rust** (`cargo`) и **`uv`**:

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv sync --locked --extra all --extra test --group build
cargo build --locked --release --manifest-path rust\capri-avatar-win\Cargo.toml
.\run.ps1 desktop
```

Запуск всех тестов и воспроизводимая сборка инсталляторов (`fd` + `sc`):

```powershell
dotnet test desktop\Capri.Desktop.sln -c Release --verbosity normal
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Сборка Capri-Win-v0.5.0-sc-Setup.exe, fd-Setup.exe, Portable.zip и SHA256SUMS-v0.5.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

---

## ⚠️ Известные ограничения

- **Подпись бинарников:** до получения публичного CA-сертификата Windows SmartScreen может требовать нажатия *Подробнее → Выполнить в любом случае* (сверьте `SHA256SUMS-v0.5.0.txt`).
- **Голосовые функции:** доступны Push-to-Talk (`Mic`), непрерывный Wake-Word (`WAKE ВКЛ/ВЫКЛ`) и защищённый загрузчик офлайн-модели Vosk (~44 МБ); облачный STT (`groq`) требует ключ Groq, а `local` обрабатывает речь полностью на ПК.
- **Платформа:** собрано и протестировано для **Windows 11 x64**. Версия для Linux — [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).

---

## 🐛 Обратная связь, безопасность и лицензии

- **Баги и предложения:** **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (диагностику можно скопировать кнопкой **Скопировать Bug Report** в **Cyberdeck → Пульт** или командой `/bugreport` — проверьте текст перед отправкой).
- **Уязвимости безопасности:** сообщайте **приватно** через **GitHub Security Advisories** — см. [`SECURITY.md`](SECURITY.md).
- **Исходный код:** **MIT License** ([`LICENSE`](LICENSE)).
- **Визуальные и аудио-ассеты (`capri/assets/`):** основные спрайты и анимации `sprites_v2/*` являются оригинальными для `capri-win` (некоммерческий фан-проект); полные условия по ассетам и унаследованные уведомления — в [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
- **История изменений и заметки о релизе:** [`CHANGELOG.ru.md`](CHANGELOG.ru.md) · [`CHANGELOG.md` (EN)](CHANGELOG.md) · [`docs/RELEASE_NOTES_v0.5.0.md`](docs/RELEASE_NOTES_v0.5.0.md) · [`ROADMAP.md`](ROADMAP.md) · [`docs/V03_BENCHMARKS.md`](docs/V03_BENCHMARKS.md).
