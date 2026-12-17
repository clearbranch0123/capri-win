# ⚡ CAPRI-WIN // Киберпанк AI-компаньон для Windows 11 (v0.3.0-beta)

🇬🇧 **[English](README.md)** · 🇷🇺 **Русский** · 🐧 **[Версия для Linux](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.3.0--beta-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.3.0-beta)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-154%20Py%20%7C%2017%20C%23%20%7C%209%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-.NET%2010%20WPF%20%7C%20Rust%20Win32-e45c84.svg?style=for-the-badge)](desktop/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Неофициальный фан-проект и лицензии:** Capri для Windows 11 (`capri-win`) — независимый некоммерческий фан-проект, **не связанный с CD PROJEKT RED, Studio TRIGGER или Netflix**. **MIT License** ([`LICENSE`](LICENSE)) распространяется **только на исходный код**; спрайты, визуальные и аудио-ассеты в `capri/assets/` распространяются отдельно по **PolyForm Noncommercial License 1.0.0** — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

Нативный AI-компаньон для **Windows 11** на разделённой 3-процессной архитектуре: оболочка на **.NET 10 WPF** с поддержкой Windows 11 Mica (`Capri.Desktop.exe`), безголовый сервис логики и памяти **Python Brain** без Qt (`capri-brain.exe`) и нативный **Rust Win32 2D-аватар** (`capri-avatar-win.exe`), общающиеся по защищённым локальным каналам Windows Named Pipes (`v1`).

История чатов (`sessions.db`), долговременная память (`memory.json`, `pending_memory.json`), эмоциональное состояние (`emotion.json`) и API-ключи (`.env`) хранятся **локально** в `%APPDATA%\Capri`. Новые настройки хоста `v0.3` изолированы в `%APPDATA%\Capri\desktop_v03.json`, поэтому профиль остаётся **на 100% совместим при обновлении и откате** на `v0.2.0-beta`.

---

## ✨ Возможности

- **🖥️ Нативный .NET 10 WPF Cyberdeck (новое в v0.3):** тёмный интерфейс в стиле Windows 11 Mica с быстрым стартом (`~140 мс`), треем и глобальными горячими клавишами (`Ctrl+Alt+C`, `Ctrl+Alt+Space`, `Ctrl+Alt+S`), поиском и удалением сессий, карточками кода с кнопкой копирования, захватом области экрана на всех мониторах, Drag & Drop и вставкой скриншотов через `Ctrl+V` (с автоочисткой временных файлов), Настройками на 4 вкладки, панелью управления **Dashboard** и компактной строкой **Quick Ask**.
- **🧠 Безголовый Python Brain без Qt (`capri-brain.exe`):** выделенный бэкенд полностью без `PySide6`/`shiboken6`, обеспечивающий потоковый LLM-вывод, работу с вложениями, Push-to-Talk голосовой ввод, SQLite-сессии, долговременную память, slash-команды, самодиагностику (`--doctor` / `--bugreport`), MCP и политику безопасности инструментов (`ToolPolicyEngine`: `SAFE` / `ASK` / `TRUSTED`).
- **🦀 Нативный Rust Win32 2D-аватар (`capri-avatar-win.exe`):** аппаратно-композитная голограмма (`UpdateLayeredWindow`) с залоченными **60 FPS**, посадкой на реальные открытые окна, физикой бросков 1000 Гц, **3 режимами слоя окон** (`topmost` / `normal` / `desktop`), фокус-таймером и автопаузой в полноэкранных играх (Game Mode).
- **🔒 Единый владелец процессов и fail-closed защита:** `Capri.Desktop.exe` управляет дочерними процессами через Win32 Job Object (`KILL_ON_JOB_CLOSE`) — при выходе или сбое не остаётся процессов-сирот, а все каналы Named Pipe защищены строгим ACL (`D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)` + `PIPE_REJECT_REMOTE_CLIENTS`).

---

## 📦 Установка и первый запуск (Windows 11)

Скачайте файлы релиза со страницы **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Вариант A — Полный установщик (рекомендуется, ничего доставлять не нужно)
1. Скачайте **`Capri-Win-v0.3.0-sc-Setup.exe`** (`~98.6 МБ`, уже включает `.NET 10 Desktop Runtime`).
2. Запустите установщик (ставится в `%LOCALAPPDATA%\Programs\Capri`, **права администратора не требуются**).
3. Запустите **Capri** из меню «Пуск» или с рабочего стола (для распаковки без установки доступен **`Capri-Win-v0.3.0-sc-Portable.zip`**).

### Вариант B — Лёгкий установщик (требуется `.NET 10 Desktop Runtime x64`)
1. Скачайте **`Capri-Win-v0.3.0-fd-Setup.exe`** (`~49.6 МБ`) или **`Capri-Win-v0.3.0-fd-Portable.zip`** (`~59.6 МБ`).
2. Установщик автоматически проверит наличие **Microsoft .NET 10 Desktop Runtime (`x64`)** и при отсутствии предложит установить его через `winget`.

> **Обновление с v0.2.0-beta:** ваши чаты, память, `config.yaml` и ключи `.env` в `%APPDATA%\Capri` сохраняются полностью. Настройки новой оболочки хранятся отдельно в `desktop_v03.json`, поэтому откат на `v0.2.0-beta` полностью безопасен.

### Первый запуск (API-ключ или локальная LLM)
1. Откройте **Settings** в шапке Cyberdeck (или команду `/setup`) и выберите провайдера:
   - **Облачные:** DeepSeek, Groq, Gemini, OpenRouter, OpenAI или SambaNova (вставьте свой API-ключ).
   - **Локальные:** Ollama / LM Studio через OpenAI-совместимый адрес.
2. Ключи сохраняются строго в `%APPDATA%\Capri\.env` и никогда не записываются в `config.yaml`.

### Проверка контрольных сумм и Windows SmartScreen
Бета-сборка `v0.3.0-beta` пока не подписана доверенным коммерческим CA-сертификатом, поэтому **Windows SmartScreen** может показать предупреждение о неизвестном издателе. Перед запуском сверьте хэш файла с `SHA256SUMS-v0.3.0.txt`:

```powershell
Get-FileHash .\Capri-Win-v0.3.0-sc-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Управление, хоткеи и команды

- **Глобальные горячие клавиши (`RegisterHotKey`):**
  - `Ctrl+Alt+Space` — строка быстрого вопроса **Quick Ask**
  - `Ctrl+Alt+C` — открыть / скрыть главное окно Cyberdeck
  - `Ctrl+Alt+S` — выделить область экрана (`RegionCaptureWindow`)
- **Горячие клавиши в окне:** `Ctrl+N` (новый чат), `Ctrl+K` (поиск по сессиям), `Ctrl+V` (вставка скриншота из буфера).
- **Аватар на рабочем столе:**
  - **ЛКМ — перетаскивание и бросок** (можно ловить в воздухе или посадить на заголовок окна)
  - **Shift + отпустить ЛКМ** — закрепить на месте
  - **ПКМ** — быстрое меню (**Открыть чат**, **Вопрос**, позы, физика, **Слой окон**, фокус-таймер, Game Mode, голос, область экрана)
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
.\run.ps1 v03
```

Запуск всех тестов и воспроизводимая сборка инсталляторов (`fd` + `sc`):

```powershell
dotnet test desktop\Capri.Desktop.sln -c Release --verbosity normal
$env:QT_QPA_PLATFORM = "offscreen"
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Сборка Capri-Win-v0.3.0-sc-Setup.exe, fd-Setup.exe, Portable.zip и SHA256SUMS-v0.3.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

---

## ⚠️ Известные ограничения беты

- **Подпись бинарников:** до получения публичного CA-сертификата Windows SmartScreen может требовать нажатия *Подробнее → Выполнить в любом случае* (сверьте `SHA256SUMS-v0.3.0.txt`).
- **Голосовые функции:** в v0.3.0 реализован Push-to-Talk ввод (`Mic`); режим непрерывного прослушивания (`voice.start` с `mode="continuous"`) и встроенный загрузчик офлайн-модели Vosk сейчас возвращают `not_implemented` и запланированы в следующих обновлениях.
- **Облегчённый `fd`-установщик:** включает проверку `.NET 10 Desktop Runtime`, но пока не тестировался на абсолютно чистой Windows 11 без `.NET 10` — если не уверены в наличии runtime, скачивайте автономный `sc`-установщик.
- **Платформа:** собрано и протестировано для **Windows 11 x64**. Версия для Linux — [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).

---

## 🐛 Обратная связь, безопасность и лицензии

- **Баги и предложения:** **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (диагностику можно скопировать кнопкой **Copy Bug Report** в Dashboard или командой `/bugreport` — проверьте текст перед отправкой).
- **Уязвимости безопасности:** сообщайте **приватно** через **GitHub Security Advisories** — см. [`SECURITY.md`](SECURITY.md).
- **Исходный код:** **MIT License** ([`LICENSE`](LICENSE)).
- **Визуальные и аудио-ассеты (`capri/assets/`):** только **некоммерческое личное использование** с атрибуцией [`lachydotmcg/capri-desktop`](https://github.com/lachydotmcg/capri-desktop) (**PolyForm Noncommercial 1.0.0**) — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
- **История изменений и замеры:** [`CHANGELOG.md`](CHANGELOG.md) · [`docs/V03_BENCHMARKS.md`](docs/V03_BENCHMARKS.md).
