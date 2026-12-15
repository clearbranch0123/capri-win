# ⚡ CAPRI-WIN // Киберпанк AI-компаньон для Windows 11 (v0.2.0-beta)

🇬🇧 **[English](README.md)** · 🇷🇺 **Русский** · 🐧 **[Версия для Linux](https://github.com/clearbranch0123/capri)**

[![Version](https://img.shields.io/badge/version-v0.2.0--beta-e12d53.svg?style=for-the-badge)](https://github.com/clearbranch0123/capri-win/releases/tag/v0.2.0-beta)
[![CI](https://img.shields.io/github/actions/workflow/status/clearbranch0123/capri-win/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/clearbranch0123/capri-win/actions/workflows/ci.yml)
[![Tests](https://img.shields.io/badge/Tests-134%20Py%20%7C%209%20Rust-4dd4a8.svg?style=for-the-badge)](tests/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-5294e2.svg?style=for-the-badge)](packaging/windows/)
[![UI](https://img.shields.io/badge/UI-Rust%20Win32%20%7C%20PySide6-e45c84.svg?style=for-the-badge)](rust/capri-avatar-win/)
[![Code License](https://img.shields.io/badge/Code%20License-MIT-4ed8e8.svg?style=for-the-badge)](LICENSE)
[![Assets Notice](https://img.shields.io/badge/Assets-Noncommercial-e8ad52.svg?style=for-the-badge)](ASSETS_NOTICE.md)

> **Неофициальный фан-проект и лицензии:** Capri для Windows 11 (`capri-win`) — независимый некоммерческий фан-проект, **не связанный с CD PROJEKT RED, Studio TRIGGER или Netflix**. **MIT License** ([`LICENSE`](LICENSE)) распространяется **только на исходный код**; спрайты, визуальные и аудио-ассеты в `capri/assets/` распространяются отдельно по **PolyForm Noncommercial License 1.0.0** — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).

Нативный AI-компаньон для **Windows 11** на **PySide6** и **Win32 API** (DWM, SMTC, Core Audio, Named Pipes) в стиле **Crimson Graphite**: главное окно **Cyberdeck**, плавающая строка **Quick Ask**, панель телеметрии **Relic Construct HUD**, 2D-голограмма на рабочем столе с физикой и посадкой на реальные окна, стриминг голоса, зрение экрана, локальная память в SQLite и жёсткая политика безопасности инструментов.

История чатов (`sessions.db`), долговременная память (`memory.json`, `pending_memory.json`), эмоциональное состояние (`emotion.json`) и API-ключи (`.env`) хранятся **локально** в `%APPDATA%\Capri`. Поддерживаются как облачные провайдеры, так и полностью локальные LLM (**Ollama** / **LM Studio**) и STT (**Whisper** / **Vosk**).

---

## ✨ Возможности

- **🎨 Интерфейс Crimson Graphite (Windows 11):** безрамочный **Cyberdeck** с 8-сторонним ресайзом, системными шрифтами Windows 11 (`Segoe UI Variable`, `Cascadia Mono`), векторными SVG-иконками и переключением языка **RU / EN** в один клик.
- **🦀 Нативный Rust Win32 2D-аватар (по умолчанию в v0.2.0):** отдельный нативный бинарник `~1.05 МБ` (`capri-avatar-win.exe` на `tiny-skia` + `fontdue` + `UpdateLayeredWindow`) с ровными **60 FPS** на высокоточном waitable-таймере, фоновым мультимониторным трекингом окон (`DwmGetWindowAttribute` + `EnumDisplayMonitors`), баллистикой бросков для 1000 Гц мышей, эмоциональной голографической аурой, RGB глитч-полосами, шлейфами в полёте, fail-closed ACL Named Pipe (`PIPE_REJECT_REMOTE_CLIENTS`), **3 режимами слоя окон** и автооткатом на Python Qt6 в Настройках.
- **💎 Relic Construct HUD:** живая телеметрия Windows 11 (**CPU / RAM / текущий трек SMTC**), синхронизация энграммы, режимы поведения (`Normal` / `Focus` / `Playful` / `Quiet`), Game Mode и политика безопасности.
- **⚡ Quick Ask Bar и зрение экрана:** компактная строка быстрого вопроса с изменением размера (`Ctrl+Alt+Space`), скриншот области экрана (`Ctrl+Alt+S`) и вставка изображений из буфера (`Ctrl+V`).
- **🎵 Windows SMTC и Core Audio:** определение играющего трека (Spotify, браузеры, Яндекс Музыка, VLC и др.), музыкальная поза `perch_music`, управление плеером и системной громкостью (`pycaw`).
- **🎮 Нативный Игровой режим (Game Mode):** автоматическое определение полноэкранных D3D-игр (`SHQueryUserNotificationState`) и игр из Steam / Epic / Riot / Battle.net / Xbox с полным скрытием аватара и паузой фоновых задач, плюс ручной переключатель в Cyberdeck, Релике и трее.
- **🎙️ Потоковый голос и прерывание речи:** токенный стриминг ответов с одновременной озвучкой по предложениям (**Fish Audio** / **ElevenLabs** / **Edge TTS** через `sounddevice` + `miniaudio`), мгновенное прерывание речи, Push-to-Talk и голосовой ввод (**Groq** / локальный **Whisper** / **Vosk**).
- **🛡️ Безопасность (`ToolPolicyEngine`):** fail-closed режимы `SAFE` / `ASK` / `TRUSTED` со строгим allowlist команд PowerShell и флагов (блокировка сокращений флагов, wildcard, UNC/SMB-путей, DOS-устройств и NTFS ADS), привязка одобрений к активному чату, SSRF-защита веб-инструментов и изоляция MCP-серверов.

---

## 📦 Установка и первый запуск (Windows 11)

Скачайте файлы последнего релиза со страницы **[GitHub Releases](https://github.com/clearbranch0123/capri-win/releases/latest)**:

### Вариант A — Установщик Windows 11 (рекомендуется)
1. Скачайте **`Capri-Win-v0.2.0-Setup.exe`**.
2. Запустите установщик (ставится в `%LOCALAPPDATA%\Programs\Capri`, **права администратора не требуются**).
3. При желании отметьте **«Запускать Capri при входе в Windows»**, затем запустите **Capri** из меню «Пуск» или с рабочего стола.
4. При удалении Capri корректно убирает автозапуск, но **сохраняет ваш профиль и чаты** в `%APPDATA%\Capri`.

### Вариант B — Портативная версия
1. Скачайте и распакуйте **`Capri-Win-v0.2.0-Portable.zip`** в любую папку.
2. Запустите **`Capri.exe`**.

### Первый запуск (API-ключ или локальная LLM)
1. Откройте **Настройки** в Cyberdeck (или пройдите стартовую настройку) и выберите LLM-провайдера:
   - **Облачные:** DeepSeek, Groq, Gemini, OpenRouter, OpenAI или SambaNova (вставьте свой API-ключ).
   - **Локальные:** Ollama / LM Studio через OpenAI-совместимый адрес.
2. Ключи сохраняются локально в `%APPDATA%\Capri\.env` и никогда не попадают в `config.yaml`.
3. При желании настройте озвучку (**Edge TTS** работает бесплатно без ключа; поддерживаются **Fish Audio** и **ElevenLabs**) и голосовой ввод.

### Проверка хэшей и предупреждение Windows SmartScreen
Бинарники `v0.2.0-beta` (`Capri.exe`, `capri-avatar-win.exe` и `Capri-Win-v0.2.0-Setup.exe`) подписаны **самоподписанным** SHA-256 сертификатом, поэтому **Windows SmartScreen** может показать предупреждение о неизвестном издателе (до подключения доверенного CA-сертификата). Всегда сверяйте скачанный файл с `SHA256SUMS.txt` из того же релиза:

```powershell
Get-FileHash .\Capri-Win-v0.2.0-Setup.exe -Algorithm SHA256
```

---

## ⌨️ Управление, хоткеи и команды

- **Глобальные горячие клавиши (`RegisterHotKey`):**
  - `Ctrl+Alt+Space` *(резерв `Ctrl+Shift+Space`)* — Quick Ask Bar
  - `Ctrl+Alt+C` — открыть / скрыть Cyberdeck
  - `Ctrl+Alt+S` — выделение области экрана (Vision AI)
- **Аватар на рабочем столе:**
  - **ЛКМ — перетаскивание и бросок** (Капри можно поймать в воздухе или закинуть на верхнюю границу открытого окна)
  - **Shift + отпустить ЛКМ** — закрепить на месте
  - **ПКМ** — быстрое меню (**Открыть чат**, **Вопрос**, позы, физика, свободная жизнь, **Слой окон**, фокус-таймер, Game Mode, голос, область экрана, Релик)
- **Команды в чате:** `/setup`, `/doctor`, `/bugreport`, `/policy`, `/lang [ru|en]`, `/new`, `/sessions`, `/recall <запрос>`, `/memory`, `/context`, `/mood`, `/mode [normal|focus|playful|quiet]`, `/pomodoro [25|50|15|off]`, `/gamemode [auto|on|off]`, `/mcp`, `/browser`, `/look`, `/profile export`.

---

## 💻 Запуск из исходников (для разработчиков)

```powershell
git clone https://github.com/clearbranch0123/capri-win.git
cd capri-win
uv venv .venv --python 3.12
uv pip install --python .venv\Scripts\python.exe -e ".[all,test]"
.\run.ps1 deck
```

Тесты и сборка релиза:

```powershell
$env:QT_QPA_PLATFORM = "offscreen"
.\.venv\Scripts\python.exe -m pytest tests -q

# Сборка Capri.exe + Portable ZIP + Setup.exe + SHA256SUMS.txt
.\packaging\windows\build_release.ps1 -Sign -SelfSigned
```

---

## 🩺 Решение частых проблем

| Симптом | Причина и решение |
|---|---|
| `API-ключ отсутствует` | Откройте **Настройки** (или `/setup` в Cyberdeck), укажите ключ провайдера (сохранится в `%APPDATA%\Capri\.env`) и проверьте `Capri.exe --doctor`. |
| Окно Windows SmartScreen на `Setup.exe` | Ожидаемо для self-signed беты `v0.2.0-beta`. Сверьте SHA-256 с `SHA256SUMS.txt`, затем нажмите *Подробнее → Выполнить в любом случае*. |
| Нет озвучки TTS | Выберите **Edge TTS** в Настройках (ключ не нужен) или проверьте устройство вывода в настройках звука Windows. |
| Аватар перекрывает игру или видео | Оставьте **Game Mode** в режиме `AUTO` (по умолчанию) или переключите **Слой окон → Обычный** в ПКМ-меню Капри / системном трее. |
| `Ctrl+Alt+Space` занят другой программой | Капри автоматически использует запасной хоткей `Ctrl+Shift+Space`, либо нажмите **«Вопрос»** по ПКМ на аватаре. |

---

## ⚠️ Известные ограничения беты

- **Подпись бинарников:** `v0.2.0-beta` подписана локальным самоподписанным сертификатом — окно SmartScreen сохранится до получения доверенного сертификата подписи кода.
- **Платформа:** собрано и протестировано под **Windows 11 x64**. Версия для Linux (Wayland / Niri / Hyprland) — [`clearbranch0123/capri`](https://github.com/clearbranch0123/capri).
- **Локальный Wake-Word (Vosk):** офлайн-модель (~44 МБ архив, ~300 МБ ОЗУ в работе) скачивается по кнопке в **Настройки → Голос → Скачать модель** с проверкой SHA-256 (хранится в `%APPDATA%\Capri\models\`).

---

## 🐛 Обратная связь и безопасность

- Баг-репорты и предложения — в **[GitHub Issues](https://github.com/clearbranch0123/capri-win/issues)**.
- Для диагностики приложите вывод `Capri.exe --bugreport` (или `/bugreport` в Cyberdeck) — перед публикацией убедитесь, что в тексте нет секретов.
- Об уязвимостях безопасности сообщайте **приватно** через **GitHub Security Advisories** (**Security → Advisories → Report a vulnerability**) — см. [`SECURITY.md`](SECURITY.md).

---

## 📄 Лицензии, политика подписи кода и атрибуция

### Политика подписи кода (Code Signing Policy)
- **Статус подписи:** Текущие бинарники `v0.2.0-beta` (`Capri.exe`, `capri-avatar-win.exe`, `Capri-Win-*-Setup.exe`) подписаны локальным самоподписанным SHA-256 сертификатом и публикуются с `SHA256SUMS.txt`. Подключение доверенного CA-сертификата (через GitHub Actions / SignPath или аналогичный сервис) запланировано по мере роста проекта.
- **Сборка и роли:** Официальные артефакты (`Capri.exe`, `Capri-Win-*-Setup.exe`) собираются воспроизводимо в GitHub Actions ([`.github/workflows/release.yml`](.github/workflows/release.yml)) из проверенных коммитов `main`. Запускать релизную сборку и подтверждать запросы на подпись имеют право только мейнтейнеры репозитория (`clearbranch0123`).
- **Приватность:** Capri for Windows 11 **не собирает телеметрию и аналитику**. История чатов, память и API-ключи хранятся локально в `%APPDATA%\Capri` и не передаются наружу, если пользователь сам явно не настроил облачного провайдера или web/MCP-инструмент (подробнее см. [`SECURITY.md`](SECURITY.md#code-signing-policy)).

### Лицензии и атрибуция
- **Исходный код:** **MIT License** — см. [`LICENSE`](LICENSE).
- **Спрайты, визуальные ассеты, 3D-модель и аудио (`capri/assets/`):** НЕ покрываются MIT; исключительно для **некоммерческого личного использования** с сохранением атрибуции — см. [`ASSETS_NOTICE.md`](ASSETS_NOTICE.md).
- **Неофициальный фан-проект:** не связан с **CD PROJEKT RED**, **Studio TRIGGER** или **Netflix**.
- Атрибуция оригинального компаньона: [`lachydotmcg/capri-desktop`](https://github.com/lachydotmcg/capri-desktop) (**PolyForm Noncommercial License 1.0.0**).
- Полный список изменений: [`CHANGELOG.md`](CHANGELOG.md).
