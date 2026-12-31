# ⚡ CAPRI-WIN // AI-компаньон для Windows 11 (v1.0.0)

🇬🇧 **[English](README.md)** · 🇷🇺 **Русский** · 🐧 **[Версия для Linux](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v1.0.0-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v1.0.0)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-239%20Py%20%7C%2058%20C%23%20%7C%2018%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)
[![Telegram](https://img.shields.io/badge/Telegram-@capri__win-26A5E4.svg?style=for-the-badge&logo=telegram&logoColor=white)](https://t.me/capri_win)

**Capri** — бесплатный нативный **AI-компаньон для Windows 11** с живым 2D-голограмма аватаром (60 FPS), голосом, зрением экрана, повседневными инструментами и тёмной консолью **Cyberdeck**.

**Локальное хранение и ноль телеметрии:** ваши чаты, память, настроение, задачи, превью скриншотов, скины и API-ключи хранятся только на вашем ПК (`%APPDATA%\Capri`) — у Capri нет своих серверов, аккаунтов и аналитики. С **локальными Ollama / LM Studio** и офлайн-голосом (**Piper TTS** + **Vosk**) обработка остаётся на 100% на устройстве; если вы подключаете свой облачный ключ (**DeepSeek, Groq, Gemini, OpenRouter, OpenAI, SambaNova**, облачный TTS/STT) или запускаете поиск/чтение веб-страниц, активный запрос отправляется напрямую выбранному вами провайдеру (подробнее — [`SECURITY.md`](SECURITY.md#4-cloud-provider-data-boundary)).

![Capri для Windows 11 — Avatar-First Micro-HUD и привязанный Cyberdeck](docs/screenshots/capri-demo.ru.webp)

---

## ✨ Что умеет Капри

- **🎨 Интерфейс Stitch Terminal, Скины и Avatar-First Micro-HUD (`v1.0.0`):** центр всего — 2D-Капри с живым размером (`75% / 100% / 125%`) без мыла, **импортом кастомных `.zip`-скинов** (включая статичные PNG) и **Drag & Drop файлов прямо на неё**. Клик открывает компактный 3-вкладочный **Micro-HUD** (**Чат · Задачи · Пульт**), а кнопка `DECK` разворачивает 4-вкладочный **Cyberdeck** (**Задачи · Пульт · Память · Опции**) с **визуальным MCP-менеджером**, **менеджером API-ключей**, **офлайн Piper TTS**, **автообновлениями**, **бэкапом профиля**, **чек-инами заботы** и **мгновенными командами без LLM**.
- **🚀 Запуск за 30 секунд (локально или облако):** Мастер настройки сам находит **Ollama** и **LM Studio** в 1 клик или подключает ваш API-ключ с живой проверкой. Полная поддержка **русского и английского** языков.
- **✅ Задачи и напоминания:** постоянный список дел и разовые/повторяющиеся напоминания прямо в Micro-HUD и Cyberdeck — со своим голографическим перезвоном и голосовой озвучкой.
- **🛠️ Повседневная помощь в Windows 11 и чтение документов:** сортировка файлов, ZIP-архивы, безопасное удаление строго в Корзину, прикрепление и чтение `.pdf` / `.docx` / `.xlsx` прямо в чате, переключение аудиовыхода, яркость экрана, таймер сна и поиск в сети — под гибким контролем прав (`SAFE` / `ASK` / `TRUSTED`).
- **🎙️ Голос, вызов по имени и зрение экрана:** общение по кнопке или офлайн-вызов голосом (Vosk), озвучка ответов с синхронизацией губ и отправка скриншотов (`Snip` / `Ctrl+V`) прямо картинкой в сообщение без лишних шаблонов.
- **🧠 Локальная память и живой характер:** запоминает одобренные вами факты, меняет настроение и доверие со временем и общается живо и остроумно — без шаблонной «корпоративной вежливости».

---

## 📦 Установка и старт за 30 секунд

Скачайте актуальную версию в **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

1. **Рекомендуется (всё включено):** скачайте **`Capri-Win-v1.0.0-sc-Setup.exe`** (уже содержит `.NET 10`, ставится без прав администратора).
   - *Лёгкая версия:* **`Capri-Win-v1.0.0-fd-Setup.exe`** (меньше весит, если `.NET 10 Desktop Runtime` уже установлен). Также доступны портативные `.zip`-архивы.
2. **Запустите Capri** — при первом запуске откроется **Мастер быстрой настройки**, который сам найдёт локальные модели **Ollama / LM Studio** или подключит ваш облачный ключ.
3. **Кликните по Капри на рабочем столе** (или перетащите прямо на неё файл!), чтобы открыть её 3-вкладочный **Micro-HUD**, или нажмите **Deck** (либо иконку в трее) для полного **Cyberdeck**.

> **Про Windows SmartScreen и Build Provenance:** сборка `v1.0.0` собирается на серверах GitHub Actions с **Sigstore Build Provenance Attestations** (`gh attestation verify Capri-Win-v1.0.0-sc-Setup.exe -R clearbranch0123/capri-win`) и `SHA256SUMS-v1.0.0.txt`, но пока без платного CA-сертификата Authenticode — поэтому Windows может показать *«Неизвестный издатель»* (*Подробнее → Выполнить в любом случае*). При обновлении с `v0.9.x` / `v0.8.x` / `v0.7.x` / `v0.6.x` / `v0.5.x` все чаты, память и ключи сохраняются.

---

## ⌨️ Основное управление

- **ЛКМ по Капри** — открыть / скрыть её 3-вкладочный **Micro-HUD** (`Ctrl+1..3`: **Чат · Задачи · Пульт**, плюс `Snip`, `Mic`, `Deck`).
- **Перетаскивание Капри** — переместить по экрану или посадить на заголовок любого окна (`Shift + клик` — закрепить); открытый Micro-HUD или привязанный Cyberdeck перелетают вместе с ней.
- **Перетаскивание файлов на Капри** — кинь любую картинку или документ (`.png`, `.pdf`, `.docx`, `.xlsx`, `.txt`) прямо на фигурку Капри, чтобы сразу открыть Micro-HUD с прикреплённым файлом.
- **ПКМ по Капри** — минималистичное меню (**Cyberdeck**, **Закрепить тут**, **Выход**).
- **Иконка в трее** — ЛКМ открывает **Cyberdeck**; ПКМ открывает полное меню управления.
- **Горячие клавиши** — `Esc` аккуратно скрывает Micro-HUD / Cyberdeck; `Ctrl+N` новый чат; `Ctrl+K` поиск по чатам; `Ctrl+V` вставить скриншот. Глобальные хоткеи (`Ctrl+Alt+Space / C / S`) можно включить в **Опции → Интерфейс и Хост**.

---

<details>
<summary>📸 <strong>Все скриншоты (3 Micro-HUD + 5 Cyberdeck)</strong></summary>

<br>

| Micro-HUD — Чат | Micro-HUD — Задачи | Micro-HUD — Пульт |
| :---: | :---: | :---: |
| ![Micro-HUD — Чат](docs/screenshots/microhud-chat.ru.webp) | ![Micro-HUD — Задачи](docs/screenshots/microhud-tasks.ru.webp) | ![Micro-HUD — Пульт](docs/screenshots/microhud-controls.ru.webp) |

| Задачи и напоминания | Пульт управления |
| :---: | :---: |
| ![Cyberdeck — Задачи и напоминания](docs/screenshots/cyberdeck-tasks.ru.webp) | ![Cyberdeck — Пульт](docs/screenshots/cyberdeck-hub.ru.webp) |

| Карта возможностей | Память и бэкап | Настройки |
| :---: | :---: | :---: |
| ![Cyberdeck — Карта возможностей](docs/screenshots/cyberdeck-capabilities.ru.webp) | ![Cyberdeck — Память](docs/screenshots/cyberdeck-memory.ru.webp) | ![Cyberdeck — Настройки](docs/screenshots/cyberdeck-settings.ru.webp) |

</details>

<details>
<summary>💻 <strong>Архитектура и сборка из исходников (для разработчиков)</strong></summary>

<br>

Capri работает на 3 изолированных нативных процессах поверх защищённых локальных Windows Named Pipes (`v1`):
- **`.NET 10 WPF` хост (`Capri.Desktop.exe`)** — 3-вкладочный Micro-HUD, привязанный Cyberdeck, трей и надзор за процессами (`Win32JobObject`).
- **Zero-Qt Python Brain (`capri-brain.exe`)** — LLM-роутинг, SQLite чаты/органайзер, память, эмоции, голос и инструменты.
- **Нативный Rust Win32 аватар (`capri-avatar-win.exe`)** — 60 FPS 2D-голограмма, физика и посадка на окна.

**Требования:** Python 3.12, `.NET 10 SDK` ([`global.json`](global.json)), Rust (`cargo`) и `uv`.

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv sync --locked --extra all --extra test --group build
cargo build --locked --release --manifest-path rust\capri-avatar-win\Cargo.toml
.\run.ps1 desktop
```

**Тесты и сборка релиза:**
```powershell
dotnet test desktop\Capri.Desktop.sln -c Release
.\.venv\Scripts\python.exe -m pytest tests -q
cargo test --locked --manifest-path rust\capri-avatar-win\Cargo.toml

# Сборка Setup.exe + Portable.zip + SHA256SUMS-v1.0.0.txt
.\packaging\windows\build_v03_release.ps1 -PublishMode both -LockedSync
```

</details>

---

## 📄 Ссылки, безопасность и лицензии

- **История изменений и планы:** [`CHANGELOG.ru.md`](CHANGELOG.ru.md) · [`Заметки о релизе v1.0.0`](docs/RELEASE_NOTES_v1.0.0.md) · [`ROADMAP.md`](ROADMAP.md) *(следующий шаг: `v1.1.0` WinGet и экосистема)*
- **Баги и безопасность:** баг-репорты в **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)** (кнопка **Скопировать Bug Report** в Пульте) · уязвимости сообщайте приватно через [`SECURITY.md`](SECURITY.md).
- **Лицензия и статус фан-проекта:** Capri for Windows 11 — независимый некоммерческий фан-проект, **не аффилированный с CD PROJEKT RED, Studio TRIGGER или Netflix**. Исходный код распространяется под **MIT** ([`LICENSE`](LICENSE)); визуальные и аудио-ассеты в `capri/assets/` подчиняются отдельным некоммерческим условиям — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
