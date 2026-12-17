# ⚡ Capri for Windows 11 — v0.4.1

**Full English & Russian UI parity** across the entire native Windows 11 desktop experience, installer, and changelog.

## What's New (English)

- **Full RU/EN Localization Across the Entire .NET 10 WPF Host:**
  - Unified localization catalog (`UiStrings`) with instant live `DynamicResource` switching (zero restart) across **Cyberdeck** (Chat, Hub, Memory & Reset, all 4 Settings tabs, role labels, starter prompts), **Quick Ask & Speech Island**, **Avatar right-click menu**, **System Tray & notifications**, **`ASK` Tool Approval dialog**, and **Screen Region Capture**.
  - Switch language anytime in **Settings → Interface & Host → UI Language** (`en` / `ru`) or via `/lang en` / `/lang ru` in chat.
- **Automatic First-Run Language Detection:** Fresh installations on non-Russian Windows 11 automatically launch in English (syncing `ui.language = "en"` and `voice.stt_language = "en"` without touching existing `%APPDATA%\Capri\config.yaml` profiles).
- **Bilingual Windows Installer (Inno Setup):** Localized all custom tasks (autostart), Start Menu uninstall shortcut, launch prompt, and `.NET 10 Desktop Runtime` preflight dialogs in English and Russian.
- **English & Russian Changelogs:** [`CHANGELOG.md`](../CHANGELOG.md) is now in English by default, paired with [`CHANGELOG.ru.md`](../CHANGELOG.ru.md).
- **Stability & Polish:** Prevented a settings Save/Load race condition, guarded first-run language fallback on transient RPC errors, refreshed relationship stage labels live on language switch, and added accurate Russian/English pluralization.

## Downloads

- **Recommended (all-in-one, zero prerequisites):** **`Capri-Win-v0.4.1-sc-Setup.exe`** or **`Capri-Win-v0.4.1-sc-Portable.zip`**
- **Lightweight (requires `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.4.1-fd-Setup.exe`** or **`Capri-Win-v0.4.1-fd-Portable.zip`**
- Verify SHA-256 checksums against **`SHA256SUMS-v0.4.1.txt`**.

---

## Что нового (Русский)

- **Полный RU/EN паритет всего интерфейса .NET 10 WPF:**
  - Единый словарь локализации (`UiStrings`) с мгновенным живым переключением языка без перезапуска во всех окнах: **Cyberdeck** (Чат, Пульт, Память и Сброс, все 4 вкладки Опций), **Quick Ask и облако речи**, **ПКМ-меню аватара**, **системный трей и уведомления**, **диалог подтверждения `ASK`** и **захват области экрана**.
  - Переключение в любой момент: **Опции → Интерфейс и Хост → Язык интерфейса** или `/lang en` / `/lang ru` в чате.
- **Автоопределение языка Windows при чистом первом запуске:** на нерусскоязычной Windows 11 приложение автоматически стартует на английском (существующие профили `%APPDATA%\Capri\config.yaml` не затрагиваются).
- **Двуязычный установщик Inno Setup:** переведены задачи автозапуска, ярлык удаления, финальный запуск и диалоги проверки `.NET 10 Desktop Runtime`.
- **Двуязычная история изменений:** английский [`CHANGELOG.md`](../CHANGELOG.md) и русский [`CHANGELOG.ru.md`](../CHANGELOG.ru.md).
- **Стабильность и мелочи:** устранена гонка сохранения/перезагрузки настроек, добавлена защита от отката языка при сбое первого RPC и корректная русская плюрализация (`1 факт / 2 факта / 5 фактов`).

### Какой файл скачать
- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.4.1-sc-Setup.exe`** или **`Capri-Win-v0.4.1-sc-Portable.zip`**.
- **Облегчённая сборка (требуется `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.4.1-fd-Setup.exe`** или **`Capri-Win-v0.4.1-fd-Portable.zip`**.
- Контрольные суммы — в **`SHA256SUMS-v0.4.1.txt`**.
