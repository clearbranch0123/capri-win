# ⚡ Capri for Windows 11 — v0.5.1

**Native RU/EN persona prompt overhaul**, **smart topic auto-titling & inline chat renaming**, **pinned & animated `ApprovalDialog`**, and clean **keyboard focus rings** across Cyberdeck.

## What's New (English)

### Native Bilingual Persona & Prompt Overhaul
- **Lean native RU & EN prompts (`~1430–1460` tokens each):** sharper Project Capricorn personality with Bad→Good tone contrasts, strict bans on productivity-coach templates and customer-support clichés, and a morphological Russian feminine gender lock (`-ла` verbs + recency anchor) eliminating masculine drift.
- **Per-turn native language selection:** English messages automatically use the native English prompt even in Russian UI (and vice versa), while `<situational_context>` no longer invents tasks from background window titles on simple greetings.

### Smart Chat Titles, Inline Rename & Full Reset Hygiene
- **Smart topic auto-titling:** extracts `chat_title` from `<appraisal>` on both direct and tool-calling turns, with a clean greeting-stripping fallback preserving localized placeholders.
- **Inline sidebar chat renaming (`session.rename`):** added to `brain_ipc.v1.schema.json`, `protocol.py`, `service.py`, `BrainIpcClient`, and Cyberdeck's sidebar (pencil icon + double-click inline dark editor with `Enter`/`Esc` and concurrency guards).
- **Complete Full Reset:** `companion.reset(scope="full")` now also clears `initiative_engine` (`history`, `pending_proposals`, `last_initiative_time`) on disk.

### ApprovalDialog & Cyberdeck UI Polish
- **Native WPF inline Markdown rendering:** renders `**bold**`, `*italic*`, `` `inline code` ``, `~~strikethrough~~`, and `•` bullets natively inside Cyberdeck chat bubbles with zero raw asterisks.
- **Pinned `ApprovalDialog` footer:** flexible `Height="*"` command card, bounded `ScrollViewer` on `ReasonText`, and shell command deduplication keep `Deny` / `Allow Once` always visible even for long PowerShell scripts.
- **Rounded keyboard focus rings & 60 FPS animations:** replaced WPF's default dashed focus rectangle with rounded `IsKeyboardFocused` borders across `App.xaml` and `ApprovalDialog.xaml`, plus smooth hover/press scaling and modal fade-in.

## Downloads

- **Recommended (all-in-one, zero prerequisites):** **`Capri-Win-v0.5.1-sc-Setup.exe`** or **`Capri-Win-v0.5.1-sc-Portable.zip`**
- **Lightweight (requires `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.5.1-fd-Setup.exe`** or **`Capri-Win-v0.5.1-fd-Portable.zip`**
- Verify SHA-256 checksums against **`SHA256SUMS-v0.5.1.txt`**.

---

## Что нового (Русский)

### Переработка характера и нативных RU/EN промптов
- **Две компактные нативные версии промпта (`~1430–1460` токенов):** живой и острый характер в духе Project Capricorn, контрасты «Плохо → Хорошо», жёсткий запрет на коуч-методички и канцелярит, а также морфологический замок женского рода в русском (`-ла` + финальный чек) против маскулинного дрейфа.
- **Автовыбор нативного промпта по языку сообщения:** английские сообщения автоматически идут через нативный EN-промпт даже при русском UI (и наоборот), а `<situational_context>` больше не навязывает задачи по заголовку фонового окна при обычном приветствии.

### Умные названия чатов, inline-переименование и полный сброс
- **Умное автоназвание темы:** захват `chat_title` из `<appraisal>` на обычных и tool-ходах + аккуратный fallback с очисткой приветствий и сохранением локализованных плейсхолдеров.
- **Inline-переименование чатов (`session.rename`):** добавлено в `brain_ipc.v1.schema.json`, `protocol.py`, `service.py`, `BrainIpcClient` и боковую панель Cyberdeck (кнопка-карандаш + двойной клик, тёмное поле `CapriDarkTextBox`, `Enter`/`Esc` и гарды реентерабельности).
- **Чистый Полный сброс:** `companion.reset(scope="full")` теперь очищает и `initiative_engine` (`history`, `pending_proposals`, `last_initiative_time`) на диске.

### ApprovalDialog и полировка интерфейса Cyberdeck
- **Нативный рендер inline-Markdown в WPF:** `**жирный**`, `*курсив*`, `` `код` ``, `~~зачёркнутый~~` и списки `•` рендерятся прямо в пузырях чата без сырых звёздочек.
- **Прибитый к низу футер `ApprovalDialog`:** гибкая строка `Height="*"` для команды, ограниченный `ScrollViewer` для описания и дедупликация `run_bash` — кнопки `Deny` / `Allow Once` всегда видны даже на длинных скриптах.
- **Скруглённые рамки фокуса и 60 FPS анимации:** стандартный пунктир WPF заменён на скруглённые `IsKeyboardFocused`-рамки на всех кнопках `App.xaml` и `ApprovalDialog.xaml`, добавлены плавные анимации наведения/нажатия и появления модалки.

### Какой файл скачать
- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.5.1-sc-Setup.exe`** или **`Capri-Win-v0.5.1-sc-Portable.zip`**.
- **Облегчённая сборка (требуется `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.5.1-fd-Setup.exe`** или **`Capri-Win-v0.5.1-fd-Portable.zip`**.
- Контрольные суммы — в **`SHA256SUMS-v0.5.1.txt`**.
