using Capri.Desktop.Core.Localization;

namespace Capri.Desktop.Core.QuickActions;

public enum ForegroundContextKind
{
    General,
    CodeTerminal,
    Browser,
    DocumentsFiles,
    GameMedia,
}

public enum QuickActionKind
{
    PromptWithContext,
    PromptWithClipboard,
    SnipAndPrompt,
    SaveClipboardTodo,
    StartFocusTimer25,
    QuickReminder15m,
    ToggleGameMode,
}

public sealed record ForegroundContextSnapshot(
    ForegroundContextKind Kind,
    string ProcessName,
    string WindowTitle,
    bool IsFullscreen = false);

public sealed record QuickActionItem(
    string Id,
    string Badge,
    string Title,
    string Subtitle,
    QuickActionKind ActionKind,
    string PromptTemplate);

public static class ForegroundContextClassifier
{
    private static readonly HashSet<string> CodeTerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "code",
        "code - insiders",
        "devenv",
        "rider64",
        "idea64",
        "pycharm64",
        "webstorm64",
        "clion64",
        "goland64",
        "cursor",
        "windsurf",
        "zed",
        "sublime_text",
        "notepad++",
        "windowsterminal",
        "wt",
        "powershell",
        "pwsh",
        "cmd",
        "alacritty",
        "wezterm-gui",
        "mintty",
        "conhost",
        "git-bash",
    };

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "brave",
        "opera",
        "opera_gx",
        "vivaldi",
        "browser",
        "yandex",
        "arc",
        "zen",
        "waterfox",
        "librewolf",
    };

    private static readonly HashSet<string> DocumentProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "winword",
        "excel",
        "powerpnt",
        "acrobat",
        "acrord32",
        "foxitpdfreader",
        "foxitreader",
        "sumatrapdf",
        "obsidian",
        "notion",
        "onenote",
        "soffice.bin",
        "explorer",
        "notepad",
    };

    private static readonly HashSet<string> GameMediaProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam",
        "steamwebhelper",
        "epicgameslauncher",
        "battlenet",
        "riotclientservices",
        "eaapp",
        "spotify",
        "vlc",
        "mpc-hc64",
        "mpc-be64",
        "mpv",
        "discord",
        "obs64",
        "aimp",
        "foobar2000",
    };

    public static ForegroundContextSnapshot Classify(
        string? rawProcessName,
        string? rawWindowTitle,
        bool isFullscreen = false)
    {
        var proc = NormalizeProcessName(rawProcessName);
        var title = (rawWindowTitle ?? string.Empty).Trim();
        if (title.Length > 120)
        {
            title = title[..117] + "...";
        }

        ForegroundContextKind kind;
        if (CodeTerminalProcesses.Contains(proc))
        {
            kind = ForegroundContextKind.CodeTerminal;
        }
        else if (BrowserProcesses.Contains(proc))
        {
            kind = ForegroundContextKind.Browser;
        }
        else if (DocumentProcesses.Contains(proc))
        {
            kind = ForegroundContextKind.DocumentsFiles;
        }
        else if (GameMediaProcesses.Contains(proc) || isFullscreen)
        {
            kind = ForegroundContextKind.GameMedia;
        }
        else
        {
            kind = ForegroundContextKind.General;
        }

        return new ForegroundContextSnapshot(kind, proc, title, isFullscreen);
    }

    public static string NormalizeProcessName(string? rawProcessName)
    {
        var s = (rawProcessName ?? string.Empty).Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^4];
        }
        return s.ToLowerInvariant();
    }
}

public static class QuickActionCatalog
{
    public const int MaxClipboardPromptChars = 3500;
    public const int MaxTodoTitleChars = 220;

    public static string GetContextLabel(ForegroundContextKind kind, string? lang = null)
    {
        string key = kind switch
        {
            ForegroundContextKind.CodeTerminal => "QA.Ctx.CodeTerminal",
            ForegroundContextKind.Browser => "QA.Ctx.Browser",
            ForegroundContextKind.DocumentsFiles => "QA.Ctx.DocumentsFiles",
            ForegroundContextKind.GameMedia => "QA.Ctx.GameMedia",
            _ => "QA.Ctx.General",
        };
        return UiStrings.T(key, lang ?? UiStrings.CurrentLanguage);
    }

    public static IReadOnlyList<QuickActionItem> BuildActions(ForegroundContextSnapshot ctx, string? lang = null)
    {
        var effLang = UiStrings.NormalizeLanguage(lang ?? UiStrings.CurrentLanguage);
        bool isEn = string.Equals(effLang, "en", StringComparison.Ordinal);
        string T(string key) => UiStrings.T(key, effLang);

        return ctx.Kind switch
        {
            ForegroundContextKind.CodeTerminal => new[]
            {
                new QuickActionItem(
                    "code.explain_clip",
                    "CLIP",
                    T("QA.Act.CodeExplain.Title"),
                    T("QA.Act.CodeExplain.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Explain this code or error concisely and give the exact fix:\n\n{clipboard}"
                        : "Разбери этот код или ошибку коротко и по делу, дай точный фикс:\n\n{clipboard}"),
                new QuickActionItem(
                    "code.snip_error",
                    "SNIP",
                    T("QA.Act.CodeSnip.Title"),
                    T("QA.Act.CodeSnip.Sub"),
                    QuickActionKind.SnipAndPrompt,
                    isEn
                        ? "Look at this code/terminal screenshot, diagnose the issue, and suggest a concise fix."
                        : "Посмотри на этот скрин IDE/терминала, объясни причину проблемы и предложи конкретный фикс."),
                new QuickActionItem(
                    "common.save_todo",
                    "TODO",
                    T("QA.Act.SaveTodo.Title"),
                    T("QA.Act.SaveTodo.Sub"),
                    QuickActionKind.SaveClipboardTodo,
                    string.Empty),
                new QuickActionItem(
                    "common.focus25",
                    "25M",
                    T("QA.Act.Focus25.Title"),
                    T("QA.Act.Focus25.Sub"),
                    QuickActionKind.StartFocusTimer25,
                    string.Empty),
                new QuickActionItem(
                    "common.remind15",
                    "15M",
                    T("QA.Act.Remind15.Title"),
                    T("QA.Act.Remind15.Sub"),
                    QuickActionKind.QuickReminder15m,
                    string.Empty),
            },

            ForegroundContextKind.Browser => new[]
            {
                new QuickActionItem(
                    "browser.summarize_clip",
                    "SUM",
                    T("QA.Act.BrowserSum.Title"),
                    T("QA.Act.BrowserSum.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Summarize this text in 3-5 crisp bullet points:\n\n{clipboard}"
                        : "Сделай краткую выжимку этого текста в 3–5 тезисов без воды:\n\n{clipboard}"),
                new QuickActionItem(
                    "browser.translate_clip",
                    "RU/EN",
                    T("QA.Act.BrowserTrans.Title"),
                    T("QA.Act.BrowserTrans.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Translate this text naturally (into Russian if it's in English, or into English if it's in Russian):\n\n{clipboard}"
                        : "Переведи этот текст естественно (на русский, если он на английском, или на английский, если он на русском):\n\n{clipboard}"),
                new QuickActionItem(
                    "browser.snip_explain",
                    "SNIP",
                    T("QA.Act.BrowserSnip.Title"),
                    T("QA.Act.BrowserSnip.Sub"),
                    QuickActionKind.SnipAndPrompt,
                    isEn
                        ? "Explain what is shown on this browser screenshot concisely."
                        : "Кратко объясни, что изображено на этом фрагменте страницы."),
                new QuickActionItem(
                    "common.save_todo",
                    "TODO",
                    T("QA.Act.SaveTodo.Title"),
                    T("QA.Act.SaveTodo.Sub"),
                    QuickActionKind.SaveClipboardTodo,
                    string.Empty),
                new QuickActionItem(
                    "common.remind15",
                    "15M",
                    T("QA.Act.Remind15.Title"),
                    T("QA.Act.Remind15.Sub"),
                    QuickActionKind.QuickReminder15m,
                    string.Empty),
            },

            ForegroundContextKind.DocumentsFiles => new[]
            {
                new QuickActionItem(
                    "docs.summarize_clip",
                    "SUM",
                    T("QA.Act.DocsSum.Title"),
                    T("QA.Act.DocsSum.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Extract the key takeaways and action items from this document excerpt:\n\n{clipboard}"
                        : "Выдели главные тезисы и действия из этого фрагмента документа:\n\n{clipboard}"),
                new QuickActionItem(
                    "docs.polish_clip",
                    "EDIT",
                    T("QA.Act.DocsPolish.Title"),
                    T("QA.Act.DocsPolish.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Proofread and polish this text for clarity while preserving its meaning:\n\n{clipboard}"
                        : "Отредактируй этот текст для ясности и грамотности, сохранив смысл и тон:\n\n{clipboard}"),
                new QuickActionItem(
                    "docs.snip_read",
                    "SNIP",
                    T("QA.Act.DocsSnip.Title"),
                    T("QA.Act.DocsSnip.Sub"),
                    QuickActionKind.SnipAndPrompt,
                    isEn
                        ? "Read and summarize the key information from this document/table screenshot."
                        : "Прочитай и кратко расшифруй ключевую информацию с этого скрина документа или таблицы."),
                new QuickActionItem(
                    "common.save_todo",
                    "TODO",
                    T("QA.Act.SaveTodo.Title"),
                    T("QA.Act.SaveTodo.Sub"),
                    QuickActionKind.SaveClipboardTodo,
                    string.Empty),
                new QuickActionItem(
                    "common.focus25",
                    "25M",
                    T("QA.Act.Focus25.Title"),
                    T("QA.Act.Focus25.Sub"),
                    QuickActionKind.StartFocusTimer25,
                    string.Empty),
            },

            ForegroundContextKind.GameMedia => new[]
            {
                new QuickActionItem(
                    "game.toggle_mode",
                    "GAME",
                    T("QA.Act.GameToggle.Title"),
                    T("QA.Act.GameToggle.Sub"),
                    QuickActionKind.ToggleGameMode,
                    string.Empty),
                new QuickActionItem(
                    "game.snip_hint",
                    "SNIP",
                    T("QA.Act.GameSnip.Title"),
                    T("QA.Act.GameSnip.Sub"),
                    QuickActionKind.SnipAndPrompt,
                    isEn
                        ? "Look at this game/media screenshot and give a concise translation, explanation, or hint."
                        : "Посмотри на этот скрин игры/медиа и дай короткий перевод, пояснение или подсказку."),
                new QuickActionItem(
                    "game.remind15",
                    "15M",
                    T("QA.Act.GameBreak.Title"),
                    T("QA.Act.GameBreak.Sub"),
                    QuickActionKind.QuickReminder15m,
                    string.Empty),
                new QuickActionItem(
                    "game.whats_playing",
                    "VIBE",
                    T("QA.Act.GameMediaInfo.Title"),
                    T("QA.Act.GameMediaInfo.Sub"),
                    QuickActionKind.PromptWithContext,
                    isEn
                        ? "Check what media is currently playing on my PC and drop a short comment."
                        : "Посмотри, что сейчас играет на компе, и кинь короткий комментарий."),
                new QuickActionItem(
                    "common.focus25",
                    "25M",
                    T("QA.Act.Focus25.Title"),
                    T("QA.Act.Focus25.Sub"),
                    QuickActionKind.StartFocusTimer25,
                    string.Empty),
            },

            _ => new[]
            {
                new QuickActionItem(
                    "gen.snip_ask",
                    "SNIP",
                    T("QA.Act.GenSnip.Title"),
                    T("QA.Act.GenSnip.Sub"),
                    QuickActionKind.SnipAndPrompt,
                    isEn
                        ? "Explain what is shown on this screenshot concisely."
                        : "Кратко объясни, что изображено на этом скриншоте."),
                new QuickActionItem(
                    "gen.explain_clip",
                    "CLIP",
                    T("QA.Act.GenExplain.Title"),
                    T("QA.Act.GenExplain.Sub"),
                    QuickActionKind.PromptWithClipboard,
                    isEn
                        ? "Analyze or answer this clipboard text concisely:\n\n{clipboard}"
                        : "Коротко разбери или ответь по этому тексту из буфера:\n\n{clipboard}"),
                new QuickActionItem(
                    "common.save_todo",
                    "TODO",
                    T("QA.Act.SaveTodo.Title"),
                    T("QA.Act.SaveTodo.Sub"),
                    QuickActionKind.SaveClipboardTodo,
                    string.Empty),
                new QuickActionItem(
                    "common.focus25",
                    "25M",
                    T("QA.Act.Focus25.Title"),
                    T("QA.Act.Focus25.Sub"),
                    QuickActionKind.StartFocusTimer25,
                    string.Empty),
                new QuickActionItem(
                    "common.remind15",
                    "15M",
                    T("QA.Act.Remind15.Title"),
                    T("QA.Act.Remind15.Sub"),
                    QuickActionKind.QuickReminder15m,
                    string.Empty),
            },
        };
    }

    public static string? BuildClipboardPrompt(string template, string? clipboardText, int maxChars = MaxClipboardPromptChars)
    {
        var clean = (clipboardText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean))
        {
            return null;
        }
        int cap = Math.Clamp(maxChars, 100, 12_000);
        if (clean.Length > cap)
        {
            clean = clean[..cap].TrimEnd() + "\n…";
        }
        return template.Contains("{clipboard}", StringComparison.Ordinal)
            ? template.Replace("{clipboard}", clean, StringComparison.Ordinal)
            : $"{template}\n\n{clean}";
    }

    public static string? BuildTodoTitleFromClipboard(string? clipboardText)
    {
        var raw = (clipboardText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        // Collapse multi-line clipboard content into a clean single-line To-Do title
        var collapsed = string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(collapsed))
        {
            return null;
        }
        return collapsed.Length <= MaxTodoTitleChars
            ? collapsed
            : collapsed[..(MaxTodoTitleChars - 1)].TrimEnd() + "…";
    }

    public static string BuildReminderTitle(ForegroundContextSnapshot ctx, string? lang = null)
    {
        var effLang = UiStrings.NormalizeLanguage(lang ?? UiStrings.CurrentLanguage);
        if (ctx.Kind == ForegroundContextKind.GameMedia)
        {
            return UiStrings.T("QA.ReminderBreakTitle", effLang);
        }
        if (!string.IsNullOrWhiteSpace(ctx.WindowTitle))
        {
            var t = ctx.WindowTitle.Trim();
            return t.Length <= 80 ? t : t[..77].TrimEnd() + "...";
        }
        return UiStrings.T("QA.ReminderDefaultTitle", effLang);
    }
}
