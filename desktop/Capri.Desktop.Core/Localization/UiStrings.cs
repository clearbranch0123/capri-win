using System.Globalization;

namespace Capri.Desktop.Core.Localization;

/// <summary>
/// Single source of truth for RU/EN localization across the Windows 11 WPF Desktop Host.
/// Both XAML DynamicResources (Str.&lt;Key&gt;) and C# code-behind read from this catalog.
/// </summary>
public static class UiStrings
{
    private static readonly object LangLock = new();
    private static string _currentLanguage = DetectSystemLanguage();

    public static string CurrentLanguage
    {
        get
        {
            lock (LangLock)
            {
                return _currentLanguage;
            }
        }
    }

    public static bool IsEnglish => string.Equals(CurrentLanguage, "en", StringComparison.Ordinal);

    public static bool IsToolStartEcho(string detail, string toolName) =>
        detail.Equals($"Запуск: {toolName}", StringComparison.OrdinalIgnoreCase)
        || detail.Equals($"Запуск {toolName}", StringComparison.OrdinalIgnoreCase)
        || detail.Equals($"Starting: {toolName}", StringComparison.OrdinalIgnoreCase)
        || detail.Equals($"Starting {toolName}", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeLanguage(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang))
        {
            return "ru";
        }
        var lower = lang.Trim().ToLowerInvariant();
        return lower.StartsWith("en", StringComparison.Ordinal) ? "en" : "ru";
    }

    public static string DetectSystemLanguage(CultureInfo? culture = null)
    {
        var iso = (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        return string.Equals(iso, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
    }

    public static bool SetLanguage(string? lang)
    {
        var norm = NormalizeLanguage(lang);
        bool changed;
        lock (LangLock)
        {
            changed = !string.Equals(_currentLanguage, norm, StringComparison.Ordinal);
            _currentLanguage = norm;
        }
        return changed;
    }

    public static string FormatCount(int count, string keyOne, string keyFew, string keyMany)
    {
        if (IsEnglish)
        {
            return count == 1 ? F(keyOne, count) : F(keyMany, count);
        }
        int abs = Math.Abs(count);
        int mod100 = abs % 100;
        int mod10 = abs % 10;
        if (mod100 is >= 11 and <= 14)
        {
            return F(keyMany, count);
        }
        if (mod10 == 1)
        {
            return F(keyOne, count);
        }
        if (mod10 is >= 2 and <= 4)
        {
            return F(keyFew, count);
        }
        return F(keyMany, count);
    }

    public static string T(string key) => T(key, CurrentLanguage);

    public static string T(string key, string? lang)
    {
        if (Catalog.TryGetValue(key, out var pair))
        {
            return NormalizeLanguage(lang) == "en" ? pair.En : pair.Ru;
        }
        return key;
    }

    public static string F(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    public static IReadOnlyDictionary<string, (string Ru, string En)> AllEntries => Catalog;

    private static readonly Dictionary<string, (string Ru, string En)> Catalog = new(StringComparer.Ordinal)
    {
        // Window titles & common controls
        ["Title.Cyberdeck"] = ("Capri Cyberdeck", "Capri Cyberdeck"),
        ["Title.QuickAsk"] = ("Capri Companion", "Capri Companion"),
        ["Title.AvatarMenu"] = ("Меню Капри", "Capri Menu"),
        ["Title.Approval"] = ("Подтверждение действия Capri", "Capri Tool Approval"),
        ["Title.RegionCapture"] = ("Захват области экрана", "Capri Screen Capture"),

        // Header & window chrome
        ["Header.PolicyTip"] = ("Политика инструментов", "Tool policy"),
        ["Header.PolicyTipValue"] = ("Политика инструментов: {0}", "Tool policy: {0}"),
        ["Header.TtsTip"] = ("Быстро включить или выключить озвучку Капри", "Quickly toggle Capri voice playback (TTS)"),
        ["Header.TtsOn"] = ("TTS ВКЛ", "TTS ON"),
        ["Header.TtsOff"] = ("TTS ВЫКЛ", "TTS OFF"),
        ["Header.WakeOn"] = ("WAKE ВКЛ", "WAKE ON"),
        ["Header.WakeOff"] = ("WAKE ВЫКЛ", "WAKE OFF"),
        ["Header.WakeTip"] = ("Непрерывное прослушивание ключевого слова (Wake-Word)", "Continuous Wake-Word listening"),
        ["Header.MicLocalStandby"] = ("МИК · ЛОКАЛ", "MIC · LOCAL"),
        ["Header.MicListening"] = ("СЛУШАЮ · ЛОКАЛ", "LISTENING · LOCAL"),
        ["Header.MicSttLocal"] = ("STT · ЛОКАЛ", "STT · LOCAL"),
        ["Header.MicSttCloud"] = ("STT · ОБЛАКО", "STT · CLOUD"),
        ["Header.MicTipLocal"] = ("Микрофон активен: локальная обработка на ПК", "Microphone active: local on-device processing"),
        ["Header.MicTipCloud"] = ("Микрофон активен: распознавание речи через облачный STT", "Microphone active: transcribing speech via cloud STT"),
        ["Header.LayerLabel"] = ("Слой:", "Layer:"),
        ["Header.MicroBtn"] = ("Micro", "Micro"),
        ["Header.MicroTip"] = ("Свернуть в Micro-HUD", "Collapse to Micro-HUD"),
        ["Header.CloseTip"] = ("Скрыть в трей", "Hide to tray"),
        ["Header.BrainStarting"] = ("Brain: Запуск...", "Brain: Starting..."),
        ["Header.AvatarStarting"] = ("Avatar: Запуск...", "Avatar: Starting..."),

        // Left Navigation Rail
        ["Nav.Chat"] = ("Чат", "Chat"),
        ["Nav.ChatTip"] = ("Чат с Капри", "Chat with Capri"),
        ["Nav.Hub"] = ("Пульт", "Hub"),
        ["Nav.HubTip"] = ("Пульт управления", "Control Hub"),
        ["Nav.Memory"] = ("Память", "Memory"),
        ["Nav.MemoryTip"] = ("Память, эмоции и сброс", "Memory, emotions & reset"),
        ["Nav.Settings"] = ("Опции", "Settings"),
        ["Nav.SettingsTip"] = ("Настройки", "Settings"),
        ["Nav.Tasks"] = ("Задачи", "Tasks"),
        ["Nav.TasksTip"] = ("Задачи и напоминания", "Tasks & reminders"),

        // Chat workspace
        ["Chat.DialogsHeader"] = ("ДИАЛОГИ", "CHATS"),
        ["Chat.NewBtn"] = ("+ Новый", "+ New"),
        ["Chat.NewSessionTitle"] = ("Новый чат", "New Chat"),
        ["Chat.DefaultSessionTitle"] = ("Диалог", "Chat"),
        ["Chat.SearchPlaceholder"] = ("Поиск (Ctrl+K)...", "Search (Ctrl+K)..."),
        ["Chat.CompanionHeader"] = ("КОМПАНЬОН", "COMPANION"),
        ["Chat.ToWindowBtn"] = ("На окно", "To Window"),
        ["Chat.HomeBtn"] = ("На базу", "Home"),
        ["Chat.DeleteSessionTip"] = ("Удалить диалог", "Delete chat"),
        ["Chat.RenameSessionTip"] = ("Переименовать чат", "Rename chat"),
        ["Chat.RenameSessionError"] = ("Не удалось переименовать чат: {0}", "Failed to rename chat: {0}"),
        ["Chat.CopyCode"] = ("Копировать", "Copy"),
        ["Chat.EmptyDesc"] = (
            "Спроси что-нибудь, прикрепи скриншот экрана или используй голос. Также всегда можно кликнуть прямо по Капри на рабочем столе.",
            "Ask anything, attach a screenshot, or use push-to-talk voice. You can also click directly on Capri on your desktop at any time."),
        ["Chat.Starter1Label"] = ("Что у меня на экране?", "What's on my screen?"),
        ["Chat.Starter1Prompt"] = (
            "Посмотри, что у меня сейчас на экране, и коротко прокомментируй.",
            "Look at what's currently on my screen and give a brief comment."),
        ["Chat.Starter2Label"] = ("Помоги разобрать задачу", "Help break down a task"),
        ["Chat.Starter2Prompt"] = (
            "Помоги структурировать задачу: я опишу её следующим сообщением.",
            "Help me structure a task: I'll describe it in my next message."),
        ["Chat.StarterDoctorLabel"] = ("Диагностика Doctor", "Run Doctor"),
        ["Chat.FileBtn"] = ("Файл", "File"),
        ["Chat.SnipBtn"] = ("Snip", "Snip"),
        ["Chat.VoiceBtn"] = ("Голос", "Voice"),
        ["Chat.VoiceListening"] = ("Слушаю...", "Listening..."),
        ["Chat.VoiceStop"] = ("Стоп", "Stop"),
        ["Chat.InputPlaceholder"] = ("Напиши Капри... (Enter)", "Message Capri... (Enter)"),
        ["Chat.SendBtn"] = ("Отпр.", "Send"),
        ["Chat.StopBtn"] = ("Стоп", "Stop"),
        ["Chat.AttachDialogTitle"] = ("Прикрепить файлы или изображения", "Attach files or images"),
        ["Chat.RoleYou"] = ("ВЫ", "YOU"),
        ["Chat.RoleCapri"] = ("CAPRI", "CAPRI"),
        ["Chat.RoleTool"] = ("ИНСТРУМЕНТ", "TOOL"),
        ["Chat.RoleSystem"] = ("СИСТЕМА", "SYSTEM"),
        ["Chat.CancelledTag"] = ("[Отменено]", "[Cancelled]"),
        ["Chat.ErrorTag"] = ("[Ошибка: {0}]", "[Error: {0}]"),
        ["Chat.TtsToggleError"] = ("Не удалось переключить TTS: {0}", "Failed to toggle TTS: {0}"),
        ["Chat.LoadBrainError"] = ("Не удалось загрузить состояние Brain: {0}", "Failed to load Brain state: {0}"),
        ["Chat.LoadSessionError"] = ("Ошибка загрузки диалога: {0}", "Failed to load chat: {0}"),
        ["Chat.DeleteSessionError"] = ("Ошибка удаления диалога: {0}", "Failed to delete chat: {0}"),
        ["Chat.CreateSessionError"] = ("Не удалось создать чат: {0}", "Failed to create chat: {0}"),
        ["Chat.DoctorError"] = ("Ошибка Doctor: {0}", "Doctor error: {0}"),
        ["Chat.VoiceError"] = ("Ошибка голоса: {0}", "Voice error: {0}"),
        ["Chat.WakeNeedModel"] = ("Сначала скачай оффлайн-модель Vosk в Настройках → Голос.", "Download the offline Vosk model first in Settings → Voice."),
        ["Chat.CommandError"] = ("Команда не выполнена: {0}", "Command failed: {0}"),
        ["Chat.StartupError"] = ("Ошибка запуска: {0}", "Startup error: {0}"),
        ["Chat.RestartBrainNoticeError"] = ("Ошибка перезапуска Brain: {0}", "Brain restart failed: {0}"),
        ["Chat.TtsDisabledShort"] = ("TTS выкл", "TTS off"),
        ["Chat.MsgCopy"] = ("Копировать", "Copy"),
        ["Chat.MsgCopied"] = ("Скопировано", "Copied"),
        ["Chat.MsgEdit"] = ("Изменить", "Edit"),
        ["Chat.MsgRegenerate"] = ("Повторить", "Regenerate"),
        ["Chat.MsgRewind"] = ("Откатить до сюда", "Rewind here"),
        ["Chat.MsgDelete"] = ("Удалить", "Delete"),
        ["Chat.MsgSaveSend"] = ("Сохранить и отправить", "Save & Send"),
        ["Chat.MsgCancelEdit"] = ("Отмена", "Cancel"),
        ["Chat.MsgMutateError"] = ("Не удалось изменить историю: {0}", "Failed to update history: {0}"),

        // Control Hub
        ["Hub.Title"] = ("ПУЛЬТ УПРАВЛЕНИЯ", "CONTROL HUB"),
        ["Hub.Subtitle"] = (
            "Режим компаньона, фокус-таймер, игровой режим, управление телом и диагностика.",
            "Companion mode, focus timer, game mode, avatar controls, and diagnostics."),
        ["Hub.TabControls"] = ("Управление", "Controls"),
        ["Hub.TabCapabilities"] = ("Возможности", "Capabilities"),
        ["Hub.TabMcp"] = ("MCP", "MCP"),
        ["Hub.McpEnable"] = ("Включить MCP-серверы (внешние инструменты)", "Enable MCP servers (external tools)"),
        ["Hub.McpNameHint"] = ("Имя (напр. fs)", "Name (e.g. fs)"),
        ["Hub.McpCmdHint"] = ("Команда (npx / uvx)", "Command (npx / uvx)"),
        ["Hub.McpArgsHint"] = ("Аргументы через пробел", "Args (space-separated)"),
        ["Hub.McpAddBtn"] = ("+ Добавить", "+ Add"),
        ["Hub.McpEmpty"] = ("MCP-серверы не настроены. Все внешние MCP-вызовы всегда запрашивают подтверждение.", "No MCP servers configured. All external MCP tool calls always require confirmation."),
        ["Hub.McpSaved"] = ("MCP-конфигурация обновлена.", "MCP configuration updated."),
        ["Hub.McpStatusConnected"] = ("подключён", "connected"),
        ["Hub.McpStatusDisabled"] = ("выключен", "disabled"),
        ["Hub.McpStatusIdle"] = ("ожидание", "idle"),
        ["Hub.UpdateAvailableCached"] = ("Доступна версия {0} — нажмите «Проверить» для установки.", "Update available: {0} — click Check to install."),
        ["Tasks.Title"] = ("ЗАДАЧИ И НАПОМИНАНИЯ", "TASKS & REMINDERS"),
        ["Tasks.Subtitle"] = (
            "Список дел и постоянные напоминания Капри — всё на одном экране.",
            "Your task list and persistent Capri reminders on one clean screen."),
        ["Hub.VoiceAndMode"] = ("ГОЛОС И РЕЖИМ", "VOICE & MODE"),
        ["Hub.Starting"] = ("Запуск...", "Starting..."),
        ["Hub.CompanionMode"] = ("РЕЖИМ КОМПАНЬОНА", "COMPANION MODE"),
        ["Hub.FocusTimer"] = ("ФОКУС-ТАЙМЕР (КОЛЬЦО НА АВАТАРЕ)", "FOCUS TIMER (AVATAR RING)"),
        ["Hub.Min15"] = ("15м", "15m"),
        ["Hub.Min25"] = ("25м", "25m"),
        ["Hub.Min45"] = ("45м", "45m"),
        ["Hub.Stop"] = ("Стоп", "Stop"),
        ["Hub.GameMode"] = ("ИГРОВОЙ РЕЖИМ (СКРЫТИЕ АВАТАРА)", "GAME MODE (HIDE AVATAR)"),
        ["Hub.GmAuto"] = ("Авто", "Auto"),
        ["Hub.GmHide"] = ("Скрыть", "Hide"),
        ["Hub.GmShow"] = ("Показать", "Show"),
        ["Hub.AvatarAndSystem"] = ("ТЕЛО АВАТАРА И СИСТЕМА", "AVATAR & SYSTEM"),
        ["Hub.RestartBrain"] = ("Рестарт Brain", "Restart Brain"),
        ["Hub.RestartAvatar"] = ("Рестарт Avatar", "Restart Avatar"),
        ["Hub.RunDoctor"] = ("Диагностика (Doctor)", "Run Doctor"),
        ["Hub.CopyBugReport"] = ("Скопировать Bug Report", "Copy Bug Report"),
        ["Hub.SetupWizard"] = ("Мастер настройки", "Setup Wizard"),
        ["Hub.CapabilitiesTitle"] = ("КАРТА ВОЗМОЖНОСТЕЙ", "CAPABILITIES OVERVIEW"),
        ["Hub.AddBtn"] = ("+ Добавить", "+ Add"),
        ["Hub.TodoHeader"] = ("ЗАДАЧИ И ЗАМЕТКИ", "TASKS & NOTES"),
        ["Hub.RemindersHeader"] = ("НАПОМИНАНИЯ", "REMINDERS"),
        ["Hub.TodoPlaceholder"] = ("Новая задача или заметка... (Enter)", "New task or note... (Enter)"),
        ["Hub.RemTitlePlaceholder"] = ("О чём напомнить... (Enter)", "What to remind you about... (Enter)"),
        ["Hub.RemPreset.5m"] = ("Через 5 мин", "In 5 min"),
        ["Hub.RemPreset.15m"] = ("Через 15 мин", "In 15 min"),
        ["Hub.RemPreset.30m"] = ("Через 30 мин", "In 30 min"),
        ["Hub.RemPreset.1h"] = ("Через 1 час", "In 1 hour"),
        ["Hub.RemPreset.3h"] = ("Через 3 часа", "In 3 hours"),
        ["Hub.RemPreset.Tom9"] = ("Завтра в 09:00", "Tomorrow 09:00"),
        ["Hub.RemPreset.Custom"] = ("Своё время…", "Custom time…"),
        ["Hub.RemRepeat.None"] = ("Один раз", "Once"),
        ["Hub.RemRepeat.Daily"] = ("Каждый день", "Daily"),
        ["Hub.RemRepeat.Weekly"] = ("Каждую неделю", "Weekly"),
        ["Hub.RemCustomLabel"] = ("Уточни время:", "Custom time:"),
        ["Hub.RemUnit.Min"] = ("Через N минут", "In N minutes"),
        ["Hub.RemUnit.Hour"] = ("Через N часов", "In N hours"),
        ["Hub.RemUnit.Clock"] = ("Точное ЧЧ:ММ", "At HH:MM"),
        ["Hub.RemCustomHintMin"] = ("число минут, напр. 20", "minutes, e.g. 20"),
        ["Hub.RemCustomHintHour"] = ("число часов, напр. 2", "hours, e.g. 2"),
        ["Hub.RemCustomHintClock"] = ("формат 24ч, напр. 18:30", "24h clock, e.g. 18:30"),
        ["Hub.RemDueToday"] = ("Сегодня в {0}", "Today at {0}"),
        ["Hub.RemDueTomorrow"] = ("Завтра в {0}", "Tomorrow at {0}"),
        ["Hub.RemDueDate"] = ("{0} в {1}", "{0} at {1}"),
        ["Hub.RemRecDaily"] = ("каждый день", "daily"),
        ["Hub.RemRecWeekly"] = ("каждую неделю", "weekly"),
        ["Hub.EmptyTodos"] = ("Активных задач пока нет.", "No open tasks yet."),
        ["Hub.EmptyReminders"] = ("Активных напоминаний пока нет.", "No active reminders yet."),
        ["Hub.StatusTodoAdded"] = ("Задача добавлена.", "Task added."),
        ["Hub.StatusReminderAdded"] = ("Напоминание сохранено.", "Reminder saved."),
        ["Hub.StatusTodoInvalid"] = ("Название задачи должно быть от 1 до 240 символов.", "Task title must be 1–240 characters."),
        ["Hub.StatusReminderInvalid"] = ("Укажи текст напоминания и корректное время (например, 20 минут или 18:30).", "Enter a reminder title and a valid time (e.g. 20 minutes or 18:30)."),
        ["Hub.StatusOrganizerError"] = ("Не удалось обновить органайзер.", "Failed to update organizer."),
        ["Hub.StatusBrainOffline"] = ("Brain сейчас не подключён.", "Brain is currently offline."),
        ["Cap.Cat.desktop"] = ("Компьютер и файлы", "PC & Files"),
        ["Cap.Cat.productivity"] = ("Дела и документы", "Tasks & Documents"),
        ["Cap.Cat.companion"] = ("Голос и присутствие", "Voice & Presence"),
        ["Cap.Cat.intelligence"] = ("Интеллект и сеть", "Intelligence & Web"),
        ["Cap.Status.ready"] = ("ГОТОВО", "READY"),
        ["Cap.Status.needs_setup"] = ("НАСТРОЙКА", "SETUP"),
        ["Cap.Status.setup_action"] = ("НАСТРОЙКА →", "SETUP →"),
        ["Cap.Status.disabled"] = ("ВЫКЛ", "OFF"),
        ["Cap.SetupActionTip"] = ("Нажми, чтобы открыть нужный раздел настроек", "Click to open setup"),
        ["Cap.Item.window_app_control"] = ("Приложения и окна", "Apps & Windows"),
        ["Cap.Item.files_recycle_zip"] = ("Файлы, архивы и Корзина", "Files, ZIP & Recycle Bin"),
        ["Cap.Item.audio_brightness_power"] = ("Звук, яркость и сон ПК", "Audio, Brightness & Power"),
        ["Cap.Item.clipboard"] = ("Буфер обмена", "Clipboard"),
        ["Cap.Item.reminders_alarms"] = ("Напоминания и будильники", "Reminders & Alarms"),
        ["Cap.Item.notes_todo"] = ("Заметки и список дел", "Notes & Tasks"),
        ["Cap.Item.doc_readers"] = ("Чтение документов", "Document Reader"),
        ["Cap.Item.event_watchers"] = ("Слежение за загрузками", "Download & Task Watchers"),
        ["Cap.Item.tts_voice"] = ("Голос Капри", "Capri Voice"),
        ["Cap.Item.wake_word"] = ("Вызов по имени", "Wake-Word"),
        ["Cap.Item.speech_island"] = ("Аватар и облачко", "Avatar & Quick Bubble"),
        ["Cap.Item.media_game_mode"] = ("Музыка и игровой режим", "Music & Game Mode"),
        ["Cap.Item.llm_core"] = ("Нейросеть", "AI Model"),
        ["Cap.Item.vision_screen"] = ("Зрение экрана", "Screen Vision"),
        ["Cap.Item.memory_emotions"] = ("Память и характер", "Memory & Mood"),
        ["Cap.Item.web_search"] = ("Поиск в интернете", "Web Search"),
        ["Cap.Policy.safe"] = ("безопасный", "safe"),
        ["Cap.Policy.ask"] = ("с запросом", "ask first"),
        ["Cap.Policy.trusted"] = ("свободный", "full access"),
        ["Cap.Mood.playful"] = ("Игривое", "Playful"),
        ["Cap.Mood.warm"] = ("Тёплое", "Warm"),
        ["Cap.Mood.sarcastic"] = ("Ехидное", "Sarcastic"),
        ["Cap.Mood.annoyed"] = ("Раздражена", "Annoyed"),
        ["Cap.Mood.focused"] = ("Собранное", "Focused"),
        ["Cap.Mood.tired"] = ("Усталое", "Tired"),
        ["Cap.Mood.neutral"] = ("Спокойное", "Calm"),
        ["Cap.Desc.window_app_control"] = ("Доступ: {0}", "Access: {0}"),
        ["Cap.Desc.files_recycle_zip"] = ("Сортировка, архивы и безопасное удаление", "Organize, zip & safe Recycle Bin"),
        ["Cap.Desc.audio_brightness_power"] = ("Наушники, яркость экрана и таймер сна", "Audio output, brightness & sleep timer"),
        ["Cap.Desc.clipboard"] = ("Чтение и копирование текста по запросу", "Read & copy text on request"),
        ["Cap.Desc.reminders_alarms"] = ("Активных: {0}", "Active: {0}"),
        ["Cap.Desc.notes_todo"] = ("Открытых: {0}", "Open: {0}"),
        ["Cap.Desc.doc_readers"] = ("PDF, Word и таблицы Excel", "PDF, Word & Excel files"),
        ["Cap.Desc.event_watchers"] = ("Активных задач: {0}", "Active watchers: {0}"),
        ["Cap.Desc.tts_voice_on"] = ("Озвучка включена ({0})", "Voice enabled ({0})"),
        ["Cap.Desc.tts_voice_off"] = ("Озвучка выключена", "Voice output off"),
        ["Cap.Desc.tts_voice_setup"] = ("Укажите ключ голоса в «Опции → Голос»", "Add voice API key in Settings → Voice"),
        ["Cap.Desc.wake_word_ready"] = ("Готово к работе без интернета", "Ready for offline listening"),
        ["Cap.Desc.wake_word_missing"] = ("Настроить в «Опции → Голос»", "Set up in Settings → Voice"),
        ["Cap.Desc.wake_word_off"] = ("Выключено в настройках", "Turned off in Settings"),
        ["Cap.Desc.speech_island"] = ("Быстрый вопрос и действия под активное окно", "Quick Ask & context actions"),
        ["Cap.Desc.media_game_mode_on"] = ("Реакция на плеер и автоскрытие в играх", "Media reactions & auto-hide in games"),
        ["Cap.Desc.media_game_mode_off"] = ("Реакция на плеер (автоскрытие выкл.)", "Media reactions (auto-hide off)"),
        ["Cap.Desc.llm_core"] = ("{0} · {1}", "{0} · {1}"),
        ["Cap.Desc.llm_core_setup"] = ("Подключите модель в Мастере настройки", "Connect a model in Setup Wizard"),
        ["Cap.Desc.vision_screen_on"] = ("Анализ скриншотов и области экрана", "Screen & region understanding"),
        ["Cap.Desc.vision_screen_off"] = ("Выключено в настройках", "Turned off in Settings"),
        ["Cap.Desc.vision_screen_setup"] = ("Укажите ключ в «Опции → Зрение»", "Add key in Settings → Vision"),
        ["Cap.Desc.memory_emotions"] = ("Настроение: {0}", "Mood: {0}"),
        ["Cap.Desc.web_search"] = ("Веб-поиск и чтение страниц", "Web search & page reading"),

        // First-Run Onboarding Wizard
        ["Wizard.Title"] = ("БЫСТРАЯ НАСТРОЙКА CAPRI", "CAPRI QUICK SETUP"),
        ["Wizard.Subtitle"] = ("Подключи локальную модель (Ollama / LM Studio) или облачный API-ключ за 30 секунд.", "Connect a local model (Ollama / LM Studio) or a cloud API key in 30 seconds."),
        ["Wizard.LocalTitle"] = ("АВТОПОИСК ЛОКАЛЬНЫХ МОДЕЛЕЙ (OLLAMA / LM STUDIO)", "LOCAL MODEL AUTO-DETECT (OLLAMA / LM STUDIO)"),
        ["Wizard.Rescan"] = ("Сканировать", "Rescan"),
        ["Wizard.Scanning"] = ("Проверяю локальные порты 11434 (Ollama) и 1234 (LM Studio)...", "Scanning local ports 11434 (Ollama) and 1234 (LM Studio)..."),
        ["Wizard.LocalFound"] = ("Локальный сервер обнаружен — выбери в 1 клик (API-ключ не требуется):", "Local server detected — select in one click (no API key required):"),
        ["Wizard.NoLocalFound"] = ("Локальные Ollama / LM Studio не запущены. Выбери облачного провайдера ниже или запусти локальный сервер и нажми «Сканировать».", "No local Ollama / LM Studio detected. Pick a cloud provider below or start a local server and click Rescan."),
        ["Wizard.LocalSelected"] = ("Локальный провайдер выбран — нажми «Проверить» или сразу «Сохранить».", "Local provider selected — click Verify or Save & Launch."),
        ["Wizard.ProviderSection"] = ("ПРОВАЙДЕР, МОДЕЛЬ И КЛЮЧ", "PROVIDER, MODEL & API KEY"),
        ["Wizard.ProviderLabel"] = ("Провайдер", "Provider"),
        ["Wizard.ModelLabel"] = ("Модель", "Model"),
        ["Wizard.ApiKeyLabel"] = ("API-ключ (сохраняется локально в .env)", "API Key (stored locally in .env)"),
        ["Wizard.ApiKeyPlaceholder"] = ("Вставь API-ключ сюда...", "Paste your API key here..."),
        ["Wizard.VerifyBtn"] = ("Проверить подключение", "Verify Connection"),
        ["Wizard.Verifying"] = ("Проверяю соединение...", "Verifying connection..."),
        ["Wizard.VerifyConnected"] = ("Подключено к {0} ({1} мс).", "Connected to {0} ({1} ms)."),
        ["Wizard.VerifyChatOk"] = ("Проверено: {0} / {1} ({2} мс).", "Verified {0} / {1} ({2} ms)."),
        ["Wizard.VerifyAuthFailed"] = ("Ошибка авторизации (HTTP {0}). Проверь API-ключ.", "Authentication failed (HTTP {0}). Check your API key."),
        ["Wizard.VerifyHttpError"] = ("Сервер вернул HTTP {0}.", "Provider returned HTTP {0}."),
        ["Wizard.VerifyTimeout"] = ("Превышено время ожидания ответа.", "Connection timed out."),
        ["Wizard.VerifyConnectError"] = ("Не удалось подключиться к серверу.", "Could not connect to server."),
        ["Wizard.VerifyDnsError"] = ("Не удалось разрешить адрес сервера.", "Could not resolve server hostname."),
        ["Wizard.VerifyInvalidUrl"] = ("Недопустимый URL сервера.", "Invalid server Base URL."),
        ["Wizard.VerifyFailed"] = ("Не удалось выполнить проверку.", "Verification failed."),
        ["Wizard.SaveFailed"] = ("Не удалось сохранить настройки.", "Failed to save settings."),
        ["Wizard.SkipBtn"] = ("Пропустить", "Skip for now"),
        ["Wizard.FinishBtn"] = ("Сохранить и запустить", "Save & Launch Capri"),
        ["Hub.StatusReady"] = ("Готово к управлению.", "Ready."),
        ["Hub.StatusModeSwitched"] = ("Режим компаньона переключён на «{0}».", "Companion mode switched to \"{0}\"."),
        ["Hub.StatusModeError"] = ("Ошибка смены режима: {0}", "Failed to change mode: {0}"),
        ["Hub.StatusFocusStarted"] = ("Фокус-таймер запущен на {0} мин.", "Focus timer started for {0} min."),
        ["Hub.StatusFocusStopped"] = ("Фокус-таймер остановлен.", "Focus timer stopped."),
        ["Hub.StatusAvatarOffline"] = ("Аватар сейчас не запущен.", "Avatar is not running."),
        ["Hub.StatusGameMode"] = ("Игровой режим: {0}.", "Game mode: {0}."),
        ["Hub.StatusTeleportSent"] = ("Команда телепортации на окно отправлена.", "Teleport-to-window command sent."),
        ["Hub.StatusReturningHome"] = ("Капри возвращается на базу.", "Capri is returning home."),
        ["Hub.StatusAvatarNoResponse"] = ("Аватар не отвечает.", "Avatar is not responding."),
        ["Hub.StatusRestartingBrain"] = ("Перезапускаю Brain и восстанавливаю соединение...", "Restarting Brain and reconnecting..."),
        ["Hub.StatusBrainRestarted"] = ("Brain перезапущен и подключён.", "Brain restarted and connected."),
        ["Hub.StatusBrainRestartError"] = ("Ошибка перезапуска Brain: {0}", "Brain restart failed: {0}"),
        ["Hub.StatusAvatarRestartRequested"] = ("Перезапуск Rust-аватара запрошен.", "Rust avatar restart requested."),
        ["Hub.StatusDoctorDone"] = ("Диагностика завершена (отчёт скопирован в буфер).", "Diagnostics complete (report copied to clipboard)."),
        ["Hub.StatusBugCopied"] = ("Bug report скопирован в буфер обмена.", "Bug report copied to clipboard."),
        ["Hub.StatusBugCopiedSaved"] = ("Bug report скопирован и сохранён в {0}", "Bug report copied and saved to {0}"),
        ["Hub.StatusBugError"] = ("Ошибка Bug Report: {0}", "Bug Report error: {0}"),
        ["Hub.UpdateHeader"] = ("ОБНОВЛЕНИЯ", "UPDATES"),
        ["Hub.UpdateCheckBtn"] = ("Проверить", "Check"),
        ["Hub.UpdateInstallBtn"] = ("Обновить", "Update"),
        ["Hub.UpdateChecking"] = ("Проверяю GitHub Releases...", "Checking GitHub Releases..."),
        ["Hub.UpdateUpToDate"] = ("Установлена последняя версия ({0}).", "You're up to date ({0})."),
        ["Hub.UpdateAvailable"] = ("Доступна новая версия {0} (текущая {1}).", "Update available: {0} (current {1})."),
        ["Hub.UpdateDownloading"] = ("Загрузка и проверка SHA-256... {0}%", "Downloading & verifying SHA-256... {0}%"),
        ["Hub.UpdateVerifiedPortable"] = ("Архив проверен (SHA-256) и сохранён в папке загрузок.", "Archive verified (SHA-256) and opened in Explorer."),
        ["Hub.UpdateErr"] = ("Ошибка обновления: {0}", "Update failed: {0}"),

        // Memory, Emotions & Reset
        ["Memory.Title"] = ("ПАМЯТЬ И ЛИЧНОСТЬ", "MEMORY & PERSONALITY"),
        ["Memory.Subtitle"] = (
            "Эмоциональная связь, сохранённые факты, рабочий контекст и безопасный сброс Капри.",
            "Emotional bond, stored facts, working context, and safe companion reset."),
        ["Memory.Refresh"] = ("Обновить", "Refresh"),
        ["Memory.Mood"] = ("НАСТРОЕНИЕ", "MOOD"),
        ["Memory.Interactions"] = ("Взаимодействий: {0}", "Interactions: {0}"),
        ["Memory.Trust"] = ("ДОВЕРИЕ", "TRUST"),
        ["Memory.DefaultStage"] = ("Партнёр", "Partner"),
        ["Memory.Irritation"] = ("РАЗДРАЖЕНИЕ", "IRRITATION"),
        ["Memory.IrritationHint"] = ("Остывает со временем", "Cools down over time"),
        ["Memory.PendingHeader"] = ("ПРЕДЛОЖЕНО К ЗАПОМИНАНИЮ", "PROPOSED MEMORY FACTS"),
        ["Memory.Approve"] = ("Принять", "Approve"),
        ["Memory.Reject"] = ("Отклонить", "Reject"),
        ["Memory.LongTermHeader"] = ("ДОЛГОВРЕМЕННАЯ ПАМЯТЬ", "LONG-TERM MEMORY"),
        ["Memory.FactCount"] = ("{0} фактов", "{0} facts"),
        ["Memory.FactCountFew"] = ("{0} факта", "{0} facts"),
        ["Memory.FactCountOne"] = ("{0} факт", "{0} fact"),
        ["Memory.AddPlaceholder"] = ("Запомнить факт о тебе...", "Remember a fact about you..."),
        ["Memory.AddBtn"] = ("+ Добавить", "+ Add"),
        ["Memory.EmptyHint"] = (
            "Память пока пуста — добавь важный факт вручную или просто общайся с Капри.",
            "Memory is empty — add an important fact manually or just chat with Capri."),
        ["Memory.DeleteFactTip"] = ("Удалить факт", "Delete fact"),
        ["Memory.ResetHeader"] = (
            "СБРОС КАПРИ (НАСТРОЙКИ И API-КЛЮЧИ НЕ ТРОГАЮТСЯ)",
            "RESET CAPRI (SETTINGS & API KEYS ARE PRESERVED)"),
        ["Memory.ResetEmotionsBtn"] = ("Сбросить эмоции", "Reset Emotions"),
        ["Memory.ResetMemoryBtn"] = ("Очистить память", "Clear Memory"),
        ["Memory.ResetSessionsBtn"] = ("Удалить чаты", "Delete Chats"),
        ["Memory.ResetFullBtn"] = ("Полный сброс", "Full Reset"),
        ["Memory.ResetEmotionsTitle"] = ("Сброс эмоций", "Reset Emotions"),
        ["Memory.ResetEmotionsPrompt"] = (
            "Сбросить настроение и шкалу отношений Капри к стартовым? Память и чаты останутся.",
            "Reset Capri's mood and relationship scale to defaults? Memory and chats will be kept."),
        ["Memory.ResetMemoryTitle"] = ("Очистка памяти", "Clear Memory"),
        ["Memory.ResetMemoryPrompt"] = (
            "Удалить все сохранённые факты и рабочий контекст Капри? Чаты и настройки останутся.",
            "Delete all stored long-term facts and working context? Chats and settings will be kept."),
        ["Memory.ResetSessionsTitle"] = ("Удаление всех чатов", "Delete All Chats"),
        ["Memory.ResetSessionsPrompt"] = (
            "Удалить всю историю диалогов? Память и настройки останутся.",
            "Delete all chat history? Memory and settings will be kept."),
        ["Memory.ResetFullTitle"] = ("Полный сброс Капри", "Full Companion Reset"),
        ["Memory.ResetFullPrompt"] = (
            "Сбросить память, эмоции, контекст и все диалоги Капри? Настройки и API-ключи в .env сохранятся.",
            "Reset Capri's memory, emotions, working context, and all chats? Settings and .env API keys will be preserved."),
        ["Memory.StatusLoadError"] = ("Не удалось загрузить память: {0}", "Failed to load memory: {0}"),
        ["Memory.StatusFactSaved"] = ("Факт сохранён в долговременную память.", "Fact saved to long-term memory."),
        ["Memory.StatusFactSaveError"] = ("Ошибка сохранения факта: {0}", "Failed to save fact: {0}"),
        ["Memory.StatusFactDeleted"] = ("Факт удалён.", "Fact deleted."),
        ["Memory.StatusFactDeleteError"] = ("Ошибка удаления факта: {0}", "Failed to delete fact: {0}"),
        ["Memory.StatusApproved"] = ("Факт принят в память.", "Fact approved and saved."),
        ["Memory.StatusApproveError"] = ("Ошибка подтверждения: {0}", "Approval failed: {0}"),
        ["Memory.StatusRejected"] = ("Кандидат отклонён.", "Candidate rejected."),
        ["Memory.StatusRejectError"] = ("Ошибка отклонения: {0}", "Rejection failed: {0}"),
        ["Memory.StatusResetEmotions"] = ("Эмоции и отношения сброшены.", "Emotions and relationship state reset."),
        ["Memory.StatusResetMemory"] = ("Долговременная память и контекст очищены.", "Long-term memory and context cleared."),
        ["Memory.StatusResetSessions"] = ("Все диалоги удалены.", "All chats deleted."),
        ["Memory.StatusResetFull"] = ("Полный сброс Капри выполнен (настройки сохранены).", "Full companion reset completed (settings preserved)."),
        ["Memory.StatusResetError"] = ("Ошибка сброса: {0}", "Reset failed: {0}"),
        ["Memory.BackupHeader"] = ("БЭКАП И ВОССТАНОВЛЕНИЕ ПРОФИЛЯ", "PROFILE BACKUP & RESTORE"),
        ["Memory.BackupIncludeSecrets"] = ("Включить API-ключи (.env)", "Include API keys (.env)"),
        ["Memory.BackupExportBtn"] = ("Экспорт (.zip)", "Export (.zip)"),
        ["Memory.BackupImportBtn"] = ("Восстановить...", "Restore..."),
        ["Memory.BackupExportOk"] = ("Бэкап сохранён: {0}", "Backup saved: {0}"),
        ["Memory.BackupExportErr"] = ("Ошибка экспорта: {0}", "Export failed: {0}"),
        ["Memory.BackupImportTitle"] = ("Восстановление профиля", "Restore Profile"),
        ["Memory.BackupImportPrompt"] = (
            "Восстановить профиль из архива? Текущие данные автоматически сохранятся в резервную копию перед заменой.",
            "Restore profile from archive? Current data will be automatically backed up before overwriting."),
        ["Memory.BackupImportOk"] = ("Профиль восстановлен ({0} файлов).", "Profile restored ({0} files)."),
        ["Memory.BackupImportErr"] = ("Ошибка восстановления: {0}", "Restore failed: {0}"),

        // Settings Workspace
        ["Settings.Title"] = ("НАСТРОЙКИ CAPRI", "CAPRI SETTINGS"),
        ["Settings.Subtitle"] = (
            "Модель, голос, зрение, поведение и параметры хоста.",
            "Model, voice, vision, behavior, and host preferences."),
        ["Settings.TabLlm"] = ("LLM Ядро", "LLM Core"),
        ["Settings.TabVoice"] = ("Голос и Аудио", "Voice & Audio"),
        ["Settings.TabVision"] = ("Зрение и Компаньон", "Vision & Companion"),
        ["Settings.TabHost"] = ("Интерфейс и Хост", "Interface & Host"),
        ["Settings.Provider"] = ("Провайдер", "Provider"),
        ["Settings.Model"] = ("Модель", "Model"),
        ["Settings.RefreshModelsTip"] = ("Загрузить актуальный список моделей с сервера", "Fetch live model list from provider"),
        ["Settings.ModelsRefreshed"] = ("Загружено моделей: {0}", "Loaded {0} models."),
        ["Settings.ModelsNeedKey"] = ("Сначала задай API-ключ для этого провайдера.", "Set an API key for this provider first."),
        ["Settings.ModelsRefreshErr"] = ("Не удалось загрузить модели: {0}", "Failed to load models: {0}"),
        ["Settings.BaseUrl"] = ("Base URL", "Base URL"),
        ["Settings.Temperature"] = ("Temperature (0.0 - 2.0)", "Temperature (0.0 - 2.0)"),
        ["Settings.MaxTokens"] = ("Max Tokens", "Max Tokens"),
        ["Settings.ProviderApiKey"] = (
            "API-ключ провайдера (хранится в .env, оставь пустым чтобы не менять)",
            "Provider API Key (stored in .env, leave blank to keep current)"),
        ["Settings.KeyClearBtn"] = ("Удалить", "Clear"),
        ["Settings.KeyClearTip"] = ("Удалить сохранённый ключ из .env", "Delete saved API key from .env"),
        ["Settings.KeyCleared"] = ("API-ключ удалён.", "API key removed."),
        ["Settings.KeyClearErr"] = ("Не удалось удалить ключ: {0}", "Failed to delete API key: {0}"),
        ["Settings.ManageKeysBtn"] = ("Ключи API", "API Keys"),
        ["Settings.ManageKeysCount"] = ("Ключи API ({0})", "API Keys ({0})"),
        ["Settings.VoiceKeysHint"] = ("Ключи голоса (Groq / Fish / ElevenLabs) управляются в Менеджере ключей API.", "Voice keys (Groq / Fish / ElevenLabs) are managed in API Keys Manager."),
        ["Settings.VisionKeysHint"] = ("Ключ Gemini Vision (GEMINI_API_KEY) управляется в Менеджере ключей API.", "Gemini Vision key (GEMINI_API_KEY) is managed in API Keys Manager."),
        ["Settings.OpenKeysShort"] = ("Ключи API →", "API Keys →"),
        ["Settings.RefreshVisionTip"] = ("Загрузить актуальные Vision-модели Gemini (без мусора)", "Fetch filtered Gemini Vision models"),
        ["Settings.HostAdvancedHeader"] = ("РАСШИРЕННЫЕ (ХОСТ И СИСТЕМА)", "ADVANCED (HOST & SYSTEM)"),
        ["Keys.Title"] = ("МЕНЕДЖЕР КЛЮЧЕЙ API", "API KEYS MANAGER"),
        ["Keys.Subtitle"] = ("Все сохранённые ключи в .env. Можно заменить или удалить любой ключ без открытия файлов.", "All keys stored in .env. Replace or delete any key without editing files."),
        ["Keys.SectionActive"] = ("СОХРАНЁННЫЕ КЛЮЧИ", "SAVED KEYS"),
        ["Keys.SectionAvailable"] = ("ДОСТУПНЫЕ ПРОВАЙДЕРЫ", "AVAILABLE PROVIDERS"),
        ["Keys.NotSet"] = ("НЕ ЗАДАН", "NOT SET"),
        ["Keys.AddBtn"] = ("+ Задать", "+ Add"),
        ["Keys.EditBtn"] = ("Изменить", "Edit"),
        ["Keys.GetKeyBtn"] = ("Получить ключ ↗", "Get key ↗"),
        ["Keys.CancelBtn"] = ("Отмена", "Cancel"),
        ["Keys.SaveBtn"] = ("Сохранить", "Save"),
        ["Keys.DeleteBtn"] = ("Удалить", "Delete"),
        ["Keys.SavedMsg"] = ("Ключ {0} сохранён.", "Saved {0}."),
        ["Keys.DeletedMsg"] = ("Ключ {0} удалён.", "Deleted {0}."),
        ["Keys.EmptyInput"] = ("Вставь новый ключ перед сохранением.", "Paste a new key before saving."),
        ["Keys.CloseBtn"] = ("Закрыть", "Close"),
        ["Keys.Slot.GEMINI_API_KEY"] = ("Gemini (LLM / Vision)", "Gemini (LLM / Vision)"),
        ["Keys.Slot.GROQ_API_KEY"] = ("Groq (LLM / STT микрофон)", "Groq (LLM / STT Microphone)"),
        ["Keys.Slot.DEEPSEEK_API_KEY"] = ("DeepSeek (LLM)", "DeepSeek (LLM)"),
        ["Keys.Slot.OPENROUTER_API_KEY"] = ("OpenRouter (LLM)", "OpenRouter (LLM)"),
        ["Keys.Slot.OPENAI_API_KEY"] = ("OpenAI (LLM)", "OpenAI (LLM)"),
        ["Keys.Slot.SAMBANOVA_API_KEY"] = ("SambaNova (LLM)", "SambaNova (LLM)"),
        ["Keys.Slot.FISH_AUDIO_API_KEY"] = ("Fish Audio (TTS голос)", "Fish Audio (TTS Voice)"),
        ["Keys.Slot.ELEVENLABS_API_KEY"] = ("ElevenLabs (TTS голос)", "ElevenLabs (TTS Voice)"),
        ["Keys.Slot.CAPRI_API_KEY"] = ("Custom LLM (свой endpoint)", "Custom LLM (custom endpoint)"),
        ["Settings.TtsEnabled"] = ("Озвучка (TTS)", "Voice (TTS)"),
        ["Settings.TtsEngine"] = ("Движок TTS", "TTS Engine"),
        ["Settings.SttMode"] = ("Режим STT (микрофон)", "STT Mode (Microphone)"),
        ["Settings.SttLang"] = ("Язык STT", "STT Language"),
        ["Settings.WakeWord"] = ("Wake-Word", "Wake-Word"),
        ["Settings.VoskReady"] = ("Оффлайн-модель Vosk: установлена", "Offline Vosk model: installed"),
        ["Settings.VoskMissing"] = ("Оффлайн-модель Vosk: не установлена (~44 МБ)", "Offline Vosk model: not installed (~44 MB)"),
        ["Settings.VoskDownloadBtn"] = ("Скачать модель Vosk", "Download Vosk Model"),
        ["Settings.VoskDownloading"] = ("Загрузка Vosk... {0}%", "Downloading Vosk... {0}%"),
        ["Settings.VoskDownloadOk"] = ("Оффлайн-модель Vosk загружена и проверена (SHA-256).", "Offline Vosk model downloaded and verified (SHA-256)."),
        ["Settings.VoskDownloadErr"] = ("Ошибка загрузки Vosk: {0}", "Vosk download failed: {0}"),
        ["Settings.PiperReady"] = ("Офлайн-голос Piper TTS: установлен", "Offline Piper TTS: ready"),
        ["Settings.PiperMissing"] = ("Офлайн-голос Piper TTS: не установлен (~80 МБ)", "Offline Piper TTS: not installed (~80 MB)"),
        ["Settings.PiperDownloadBtn"] = ("Скачать Piper", "Download Piper"),
        ["Settings.PiperDownloading"] = ("Загрузка Piper TTS: {0}%...", "Downloading Piper TTS: {0}%..."),
        ["Settings.PiperDownloadOk"] = ("Офлайн-голос Piper TTS установлен!", "Offline Piper TTS installed!"),
        ["Settings.PiperDownloadErr"] = ("Ошибка загрузки Piper: {0}", "Piper download failed: {0}"),
        ["Settings.BargeIn"] = ("Перебивание", "Barge-In"),
        ["Settings.GroqApiKey"] = (
            "Groq API Key (.env — нужен для STT в режиме groq)",
            "Groq API Key (.env — required for groq STT mode)"),
        ["Settings.FishApiKey"] = ("Fish Audio API Key (.env)", "Fish Audio API Key (.env)"),
        ["Settings.ElevenApiKey"] = ("ElevenLabs API Key (.env)", "ElevenLabs API Key (.env)"),
        ["Settings.VisionEnabled"] = ("Анализ скриншотов (Vision)", "Screen & image Vision"),
        ["Settings.VisionProvider"] = ("Vision провайдер", "Vision Provider"),
        ["Settings.VisionModel"] = ("Vision модель", "Vision Model"),
        ["Settings.GeminiApiKey"] = ("Gemini API Key (.env, опционально)", "Gemini API Key (.env, optional)"),
        ["Settings.CompanionName"] = ("Имя компаньона", "Companion Name"),
        ["Settings.UserName"] = ("Твоё имя", "Your Name"),
        ["Settings.CompanionMode"] = ("Режим компаньона", "Companion Mode"),
        ["Settings.Proactive"] = ("Проактивные реплики", "Proactive check-ins"),
        ["Settings.CareCheckIns"] = ("Чек-ины заботы (вода / глаза / разминка)", "Care check-ins (water / eyes / stretch)"),
        ["Settings.EditCareCheckIns"] = ("Открыть check_ins.md", "Edit check_ins.md"),
        ["Settings.CareCheckInsTemplate"] = (
            "# Чек-ины заботы Капри\n\nРедактируй строки со знаком `-` под любым заголовком, чтобы менять реплики Капри.\nУдали все строки под заголовком, чтобы полностью отключить этот тип напоминаний.\nФайл хранится локально на твоём ПК.\n\n## Water\n- Сделай пару глотков воды. Я пока присмотрю за рабочим столом.\n- Водный пит-стоп — мозг на сухую работает хуже.\n\n## Eyes\n- Отведи взгляд от монитора на 20 секунд вдаль. Глаза скажут спасибо.\n- Мини-пауза для глаз — посмотри куда-нибудь подальше экрана.\n\n## Stretch\n- Разомни спину и плечи — сидишь уже прилично.\n- Потянись на полминутки, я никуда не убегу.\n\n## Late Night\n- Уже глубокая ночь. Может, пора закругляться и спать?\n",
            "# Capri Care Check-Ins\n\nEdit the `-` bullet lines under any heading to customize what Capri says.\nRemove all bullets under a heading to silence that check-in category.\nThis file stays strictly local on your PC.\n\n## Water\n- Take a quick sip of water. I'll guard your desktop.\n- Hydration check — don't run that brain on empty.\n\n## Eyes\n- Give your eyes 20 seconds looking at something far away.\n- Quick 20-second eye break — I'll still be right here when you look back.\n\n## Stretch\n- Unfold your shoulders and stretch for a moment.\n- Quick stretch break — your back will thank you later.\n\n## Late Night\n- It's getting really late. Might be time to call it a night.\n"),
        ["MicroHud.ExportMdTip"] = ("Экспорт чата в Markdown (.md)", "Export chat to Markdown (.md)"),
        ["MicroHud.ExportMdTitle"] = ("Сохранить чат в Markdown", "Export Chat to Markdown"),
        ["MicroHud.ExportMdSaved"] = ("Чат сохранён: {0}", "Chat exported: {0}"),
        ["MicroHud.ExportMdEmpty"] = ("В чате пока нет сообщений для экспорта.", "No messages in this chat to export."),
        ["Settings.UiLanguage"] = ("Язык интерфейса", "UI Language"),
        ["Settings.ToolPolicy"] = ("Политика инструментов", "Tool Policy"),
        ["Settings.AvatarLayer"] = ("Слой аватара", "Avatar Layer"),
        ["Settings.AvatarSize"] = ("Размер аватара", "Avatar Size"),
        ["Settings.AvatarSkin"] = ("Скин аватара", "Avatar Skin"),
        ["Settings.ImportSkin"] = ("Импорт .zip", "Import .zip"),
        ["Settings.SkinTemplate"] = ("Шаблон", "Template"),
        ["Settings.SkinImportTitle"] = ("Импорт скина Капри (.zip)", "Import Capri Skin (.zip)"),
        ["Settings.SkinImported"] = ("Скин установлен: {0} (нажми «Сохранить»)", "Skin imported: {0} (click Save)"),
        ["Settings.SkinTemplateTitle"] = ("Сохранить шаблон скина (.zip)", "Save Skin Template (.zip)"),
        ["Settings.SkinTemplateSaved"] = ("Шаблон скина сохранён: {0}", "Skin template saved: {0}"),
        ["Settings.AllowReadShell"] = ("Read-Only Shell в Safe", "Read-Only Shell in Safe"),
        ["Settings.Physics"] = ("2D-физика аватара", "2D avatar physics"),
        ["Settings.GameMode"] = ("Скрывать в играх", "Auto-hide in games"),
        ["Settings.ReducedMotion"] = ("Уменьшить анимации", "Reduced Motion"),
        ["Settings.AutoPoses"] = ("Авто-позы аватара", "Auto avatar poses"),
        ["Settings.Autonomous"] = ("Живое присутствие", "Living presence"),
        ["Settings.HostHeader"] = ("ДЕСКТОП-ХОСТ (desktop_v03.json)", "DESKTOP HOST (desktop_v03.json)"),
        ["Settings.Backdrop"] = ("Фон окна (Backdrop)", "Window Backdrop"),
        ["Settings.Heartbeat"] = ("Интервал проверки (ms)", "Heartbeat interval (ms)"),
        ["Settings.OpenDeckOnStartup"] = ("Открывать Deck на старте", "Open Deck on startup"),
        ["Settings.GlobalHotkeys"] = ("Глобальные хоткеи", "Global hotkeys"),
        ["Settings.AutoAvatar"] = ("Автозапуск аватара", "Auto-start avatar"),
        ["Settings.UiSounds"] = ("Звуки интерфейса", "UI hover & voice SFX"),
        ["Settings.ReloadBtn"] = ("Обновить", "Reload"),
        ["Settings.SaveBtn"] = ("Сохранить настройки", "Save Settings"),
        ["Settings.StatusLoading"] = ("Загрузка...", "Loading..."),
        ["Settings.StatusReloaded"] = ("Настройки обновлены из конфига.", "Settings reloaded from config."),
        ["Settings.StatusLoadError"] = ("Ошибка загрузки настроек: {0}", "Failed to load settings: {0}"),
        ["Settings.StatusSaving"] = ("Сохраняю...", "Saving..."),
        ["Settings.StatusSaved"] = ("Настройки сохранены и применены.", "Settings saved and applied."),
        ["Settings.StatusUnsaved"] = ("Есть несохранённые изменения.", "You have unsaved changes."),
        ["Settings.StatusSaveError"] = ("Ошибка сохранения: {0}", "Failed to save settings: {0}"),

        // Quick Ask & Speech Island
        ["QuickAsk.DefaultPrompt"] = ("Напиши или скажи что-нибудь...", "Type or say something..."),
        ["QuickAsk.InputPlaceholder"] = ("Напиши Капри...", "Ask Capri..."),
        ["QuickAsk.SendBtn"] = ("Отпр.", "Send"),
        ["QuickAsk.StopBtn"] = ("Стоп", "Stop"),
        ["QuickAsk.Thinking"] = ("Думаю...", "Thinking..."),
        ["QuickAsk.Listening"] = ("Слушаю... говори", "Listening... speak now"),
        ["QuickAsk.Transcribing"] = ("Распознаю речь...", "Transcribing speech..."),
        ["QuickAsk.VoiceRecognized"] = ("Текст распознан. Нажми Enter или Отпр.", "Speech recognized. Press Enter or Send."),
        ["QuickAsk.VoiceEmpty"] = ("Ничего не расслышала — попробуй ещё раз.", "Didn't catch anything — try again."),
        ["QuickAsk.FilesCount"] = ("[{0} файлов]", "[{0} files]"),
        ["QuickAsk.FilesCountFew"] = ("[{0} файла]", "[{0} files]"),
        ["QuickAsk.FilesCountOne"] = ("[{0} файл]", "[{0} file]"),

        // Avatar Right-Click Menu
        ["Menu.Write"] = ("Написать Капри", "Ask Capri"),
        ["Menu.Voice"] = ("Голос (Микрофон)", "Voice (Microphone)"),
        ["Menu.Snip"] = ("Область экрана (Snip)", "Capture Screen Region (Snip)"),
        ["Menu.OpenDeck"] = ("Открыть Cyberdeck", "Open Cyberdeck"),
        ["Menu.TeleportWindow"] = ("Телепорт на окно", "Teleport to Window"),
        ["Menu.PeekEnter"] = ("Спрятаться у края (Peek)", "Hide at Edge (Peek)"),
        ["Menu.PeekExit"] = ("Выйти из Peek", "Exit Peek"),
        ["Menu.Home"] = ("На базу", "Return Home"),
        ["Menu.Pin"] = ("Закрепить тут", "Pin Here"),
        ["Menu.LayerHeader"] = ("СЛОЙ ОКОН", "WINDOW LAYER"),
        ["Menu.LayerTop"] = ("Поверх", "Topmost"),
        ["Menu.LayerNormal"] = ("Обычный", "Normal"),
        ["Menu.LayerDesk"] = ("Стол", "Desktop"),
        ["Menu.Physics"] = ("Физика и гравитация", "Physics & Gravity"),
        ["Menu.LivingPresence"] = ("Живое присутствие", "Living Presence"),
        ["Menu.GameMode"] = ("Скрыть (Игровой режим)", "Hide (Game Mode)"),
        ["Menu.Hub"] = ("Пульт управления", "Control Hub"),
        ["Menu.Settings"] = ("Настройки", "Settings"),
        ["Menu.Quit"] = ("Выход", "Quit"),

        // System Tray & Balloons
        ["Tray.OpenDeck"] = ("Открыть Cyberdeck", "Open Cyberdeck"),
        ["Tray.QuickAsk"] = ("Открыть Micro-HUD", "Open Micro-HUD"),
        ["Tray.Snip"] = ("Область экрана (Snip)", "Capture Screen Region (Snip)"),
        ["Tray.Hub"] = ("Пульт управления", "Control Hub"),
        ["Tray.Settings"] = ("Настройки", "Settings"),
        ["Tray.GameModeHide"] = ("Скрыть Капри (Игровой режим)", "Hide Capri (Game Mode)"),
        ["Tray.GameModeShow"] = ("Вернуть Капри (Выйти из Игрового режима)", "Show Capri (Exit Game Mode)"),
        ["Tray.LayerMenu"] = ("Слой окон", "Window Layer"),
        ["Tray.LayerTopmost"] = ("Поверх всех окон", "Always on Top"),
        ["Tray.LayerNormal"] = ("Обычный", "Normal"),
        ["Tray.LayerDesktop"] = ("На рабочем столе", "Desktop Level"),
        ["Tray.Doctor"] = ("Диагностика Doctor", "Run Doctor Diagnostics"),
        ["Tray.RestartBrain"] = ("Перезапустить Brain", "Restart Brain"),
        ["Tray.Quit"] = ("Выход", "Quit"),
        ["Tray.GameModeBalloonTitle"] = ("Капри скрыта (Игровой режим)", "Capri is hidden (Game Mode)"),
        ["Tray.GameModeBalloonBody"] = (
            "Чтобы вернуть Капри, нажми ПКМ по её иконке в трее -> «Вернуть Капри» или открой Cyberdeck -> Пульт.",
            "Right-click Capri's tray icon -> \"Show Capri\" or open Cyberdeck -> Hub to bring her back."),

        // Approval Dialog & Region Capture
        ["Chat.ToolRunning"] = ("выполняется…", "running…"),
        ["Chat.ToolDone"] = ("готово", "done"),
        ["Approval.HeaderTitle"] = ("ЗАПРОС РАЗРЕШЕНИЯ", "ACTION APPROVAL"),
        ["Approval.CommandLabel"] = ("КОМАНДА / ПАРАМЕТРЫ", "COMMAND / ARGUMENTS"),
        ["Approval.CopyBtn"] = ("Копировать", "Copy"),
        ["Approval.CopiedBtn"] = ("Скопировано", "Copied"),
        ["Approval.TrustedNote"] = (
            "В режиме TRUSTED потенциально опасные, системные и рекурсивные команды всё равно требуют подтверждения.",
            "Even in TRUSTED mode, sensitive, system, or recursive commands still require confirmation."),
        ["Approval.HotkeyHint"] = ("Enter — кнопка в фокусе · Esc — отклонить", "Enter — focused button · Esc — deny"),
        ["Approval.Deny"] = ("Отклонить", "Deny"),
        ["Approval.AllowSession"] = ("Разрешить на чат", "Allow Session"),
        ["Approval.AllowOnce"] = ("Разрешить раз", "Allow Once"),
        ["Approval.UnknownTool"] = ("(неизвестный инструмент)", "(unknown tool)"),
        ["Region.Hint"] = (
            "Выдели область экрана · Esc или ПКМ для отмены",
            "Drag to capture screen region · Esc or Right-Click to cancel"),

        // Avatar-First Micro-HUD (v0.7.0)
        ["MicroHud.TabChat"] = ("Чат", "Chat"),
        ["MicroHud.TabTasks"] = ("Задачи", "Tasks"),
        ["MicroHud.TabControls"] = ("Пульт", "Controls"),
        ["MicroHud.TabTipChat"] = ("Чат с Капри (Ctrl+1)", "Chat with Capri (Ctrl+1)"),
        ["MicroHud.TabTipTasks"] = ("Задачи и напоминания (Ctrl+2)", "Tasks & reminders (Ctrl+2)"),
        ["MicroHud.TabTipControls"] = ("Пульт компаньона (Ctrl+3)", "Companion controls (Ctrl+3)"),
        ["MicroHud.OpenTasksBtn"] = ("Все задачи →", "All Tasks →"),
        ["MicroHud.FullDeckBtn"] = ("Полная консоль →", "Full Cyberdeck →"),
        ["MicroHud.ExpandDeckTip"] = ("Развернуть полный Cyberdeck", "Expand to Full Cyberdeck"),
        ["MicroHud.TodoPlaceholder"] = ("Новая задача... (Enter)", "New task... (Enter)"),
        ["MicroHud.RemPlaceholder"] = ("Напомнить о... (Enter)", "Remind me... (Enter)"),
        ["MicroHud.NoTasks"] = ("Открытых задач нет.", "No open tasks."),
        ["MicroHud.NoReminders"] = ("Активных напоминаний нет.", "No active reminders."),
        ["MicroHud.ModeHeader"] = ("РЕЖИМ КОМПАНЬОНА", "COMPANION MODE"),
        ["MicroHud.FocusHeader"] = ("ФОКУС-ТАЙМЕР", "FOCUS TIMER"),
        ["MicroHud.TogglesHeader"] = ("ГОЛОС И ИГРОВОЙ РЕЖИМ", "VOICE & GAME MODE"),
        ["MicroHud.GameModeOn"] = ("Игры: СКРЫТА", "Game: HIDDEN"),
        ["MicroHud.GameModeOff"] = ("Игры: АВТО", "Game: AUTO"),
        ["MicroHud.RoleYou"] = ("ВЫ", "YOU"),
        ["MicroHud.RoleCapri"] = ("CAPRI", "CAPRI"),
        ["QA.BusyNotice"] = ("Капри уже отвечает — дождись ответа или нажми Стоп.", "Capri is currently answering — wait or click Stop."),
    };
}
