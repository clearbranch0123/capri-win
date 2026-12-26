using Capri.Desktop.Core.QuickActions;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class QuickActionsCatalogTests
{
    [Theory]
    [InlineData("Code.exe", "Program.cs - capri-win - Visual Studio Code", false, ForegroundContextKind.CodeTerminal)]
    [InlineData("WindowsTerminal.exe", "PowerShell", false, ForegroundContextKind.CodeTerminal)]
    [InlineData("chrome.exe", "GitHub - Pull Requests", false, ForegroundContextKind.Browser)]
    [InlineData("msedge", "Documentation", false, ForegroundContextKind.Browser)]
    [InlineData("WINWORD.EXE", "Report.docx - Word", false, ForegroundContextKind.DocumentsFiles)]
    [InlineData("Obsidian.exe", "Daily Notes", false, ForegroundContextKind.DocumentsFiles)]
    [InlineData("spotify.exe", "Cyberpunk OST", false, ForegroundContextKind.GameMedia)]
    [InlineData("CyberGame.exe", "Main Menu", true, ForegroundContextKind.GameMedia)]
    [InlineData("calc.exe", "Calculator", false, ForegroundContextKind.General)]
    [InlineData("", "", false, ForegroundContextKind.General)]
    public void Classifier_Identifies_All_Five_Contexts(
        string proc,
        string title,
        bool fullscreen,
        ForegroundContextKind expected)
    {
        var snap = ForegroundContextClassifier.Classify(proc, title, fullscreen);
        Assert.Equal(expected, snap.Kind);
        Assert.DoesNotContain(".exe", snap.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Classifier_Truncates_Overlong_Window_Titles()
    {
        var snap = ForegroundContextClassifier.Classify("chrome.exe", new string('A', 200));
        Assert.True(snap.WindowTitle.Length <= 120);
        Assert.EndsWith("...", snap.WindowTitle, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public void Catalog_Produces_Five_Localized_Actions_Per_Context(string lang)
    {
        foreach (ForegroundContextKind kind in Enum.GetValues<ForegroundContextKind>())
        {
            var ctx = new ForegroundContextSnapshot(kind, "demo", "Demo Window");
            var label = QuickActionCatalog.GetContextLabel(kind, lang);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.DoesNotContain("QA.Ctx.", label, StringComparison.Ordinal);

            var actions = QuickActionCatalog.BuildActions(ctx, lang);
            Assert.Equal(5, actions.Count);
            foreach (var act in actions)
            {
                Assert.False(string.IsNullOrWhiteSpace(act.Id));
                Assert.False(string.IsNullOrWhiteSpace(act.Badge));
                Assert.False(string.IsNullOrWhiteSpace(act.Title));
                Assert.False(string.IsNullOrWhiteSpace(act.Subtitle));
                Assert.DoesNotContain("QA.Act.", act.Title, StringComparison.Ordinal);
                Assert.DoesNotContain("QA.Act.", act.Subtitle, StringComparison.Ordinal);
                if (act.ActionKind is QuickActionKind.PromptWithClipboard or QuickActionKind.PromptWithContext or QuickActionKind.SnipAndPrompt)
                {
                    Assert.False(string.IsNullOrWhiteSpace(act.PromptTemplate));
                }
            }
        }
    }

    [Fact]
    public void BuildClipboardPrompt_Handles_Empty_And_Oversized_Text()
    {
        Assert.Null(QuickActionCatalog.BuildClipboardPrompt("Explain:\n\n{clipboard}", ""));
        Assert.Null(QuickActionCatalog.BuildClipboardPrompt("Explain:\n\n{clipboard}", "   \r\n  "));

        var normal = QuickActionCatalog.BuildClipboardPrompt("Explain:\n\n{clipboard}", "NullReferenceException");
        Assert.Equal("Explain:\n\nNullReferenceException", normal);

        var huge = new string('X', 8000);
        var capped = QuickActionCatalog.BuildClipboardPrompt("Sum:\n\n{clipboard}", huge, maxChars: 200);
        Assert.NotNull(capped);
        Assert.True(capped!.Length < 230);
        Assert.EndsWith("…", capped, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildTodoTitle_And_ReminderTitle_Stay_Bounded_And_Clean()
    {
        Assert.Null(QuickActionCatalog.BuildTodoTitleFromClipboard("  \n\t "));

        var todo = QuickActionCatalog.BuildTodoTitleFromClipboard("Line 1\r\n   Line 2\tLine 3");
        Assert.Equal("Line 1 Line 2 Line 3", todo);

        var longTodo = QuickActionCatalog.BuildTodoTitleFromClipboard(new string('Z', 500));
        Assert.NotNull(longTodo);
        Assert.True(longTodo!.Length <= QuickActionCatalog.MaxTodoTitleChars);

        var gameRem = QuickActionCatalog.BuildReminderTitle(
            new ForegroundContextSnapshot(ForegroundContextKind.GameMedia, "steam", "Game"), "en");
        Assert.Contains("break", gameRem, StringComparison.OrdinalIgnoreCase);

        var codeRem = QuickActionCatalog.BuildReminderTitle(
            new ForegroundContextSnapshot(ForegroundContextKind.CodeTerminal, "code", "MainWindow.xaml.cs"), "ru");
        Assert.Equal("MainWindow.xaml.cs", codeRem);
    }
}
