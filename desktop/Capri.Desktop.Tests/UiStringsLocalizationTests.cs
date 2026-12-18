using System.Globalization;
using System.Text.RegularExpressions;
using Capri.Desktop.Core.Localization;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class UiStringsLocalizationTests
{
    private static readonly Regex CyrillicRegex = new(@"[\u0400-\u04FF]", RegexOptions.Compiled);
    private static readonly Regex DynamicResourceKeyRegex = new(@"DynamicResource\s+Str\.([A-Za-z0-9_.]+)", RegexOptions.Compiled);
    private static readonly Regex CodeStringKeyRegex = new(@"UiStrings\.[TF]\(\s*""([A-Za-z0-9_.]+)""", RegexOptions.Compiled);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "pyproject.toml")) &&
                Directory.Exists(Path.Combine(dir.FullName, "desktop", "Capri.Desktop")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root from test output directory.");
    }

    [Fact]
    public void AllEntries_HaveNonEmptyRuAndEn_AndZeroCyrillicInEnglish()
    {
        Assert.NotEmpty(UiStrings.AllEntries);
        foreach (var (key, (ru, en)) in UiStrings.AllEntries)
        {
            Assert.False(string.IsNullOrWhiteSpace(ru), $"Missing RU translation for '{key}'");
            Assert.False(string.IsNullOrWhiteSpace(en), $"Missing EN translation for '{key}'");
            Assert.False(CyrillicRegex.IsMatch(en), $"English translation for '{key}' contains Cyrillic: '{en}'");
        }
    }

    [Fact]
    public void NormalizeAndDetectLanguage_MapRussianAndEnglishCleanly()
    {
        Assert.Equal("en", UiStrings.NormalizeLanguage("en"));
        Assert.Equal("en", UiStrings.NormalizeLanguage("en-US"));
        Assert.Equal("ru", UiStrings.NormalizeLanguage("ru"));
        Assert.Equal("ru", UiStrings.NormalizeLanguage("ru-RU"));
        Assert.Equal("ru", UiStrings.NormalizeLanguage(null));

        Assert.Equal("ru", UiStrings.DetectSystemLanguage(new CultureInfo("ru-RU")));
        Assert.Equal("en", UiStrings.DetectSystemLanguage(new CultureInfo("en-US")));
        Assert.Equal("en", UiStrings.DetectSystemLanguage(new CultureInfo("de-DE")));
        Assert.Equal("en", UiStrings.DetectSystemLanguage(new CultureInfo("ja-JP")));
    }

    [Fact]
    public void FormatCount_HandlesRussianAndEnglishPluralsAccurately()
    {
        var prev = UiStrings.CurrentLanguage;
        try
        {
            UiStrings.SetLanguage("ru");
            Assert.Equal("1 факт", UiStrings.FormatCount(1, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("2 факта", UiStrings.FormatCount(2, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("4 факта", UiStrings.FormatCount(4, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("5 фактов", UiStrings.FormatCount(5, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("11 фактов", UiStrings.FormatCount(11, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("21 факт", UiStrings.FormatCount(21, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("22 факта", UiStrings.FormatCount(22, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("[2 файла]", UiStrings.FormatCount(2, "QuickAsk.FilesCountOne", "QuickAsk.FilesCountFew", "QuickAsk.FilesCount"));
            Assert.Equal("[5 файлов]", UiStrings.FormatCount(5, "QuickAsk.FilesCountOne", "QuickAsk.FilesCountFew", "QuickAsk.FilesCount"));

            UiStrings.SetLanguage("en");
            Assert.Equal("1 fact", UiStrings.FormatCount(1, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("2 facts", UiStrings.FormatCount(2, "Memory.FactCountOne", "Memory.FactCountFew", "Memory.FactCount"));
            Assert.Equal("[2 files]", UiStrings.FormatCount(2, "QuickAsk.FilesCountOne", "QuickAsk.FilesCountFew", "QuickAsk.FilesCount"));
        }
        finally
        {
            UiStrings.SetLanguage(prev);
        }
    }

    [Fact]
    public void AllWpfDynamicResourceAndCodeKeys_ExistInCatalog_AndWpfHasZeroHardcodedCyrillic()
    {
        var wpfDir = Path.Combine(FindRepoRoot(), "desktop", "Capri.Desktop");
        var xamlFiles = Directory.GetFiles(wpfDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToArray();
        var csFiles = Directory.GetFiles(wpfDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToArray();

        Assert.NotEmpty(xamlFiles);
        Assert.NotEmpty(csFiles);

        var referencedKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in xamlFiles)
        {
            var text = File.ReadAllText(file);
            Assert.False(CyrillicRegex.IsMatch(text), $"Hardcoded Cyrillic found in {Path.GetFileName(file)}");
            foreach (Match m in DynamicResourceKeyRegex.Matches(text))
            {
                var key = m.Groups[1].Value;
                referencedKeys.Add(key);
                Assert.True(UiStrings.AllEntries.ContainsKey(key), $"Missing UiStrings key '{key}' referenced in {Path.GetFileName(file)}");
            }
        }

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file);
            Assert.False(CyrillicRegex.IsMatch(text), $"Hardcoded Cyrillic found in {Path.GetFileName(file)}");
            foreach (Match m in CodeStringKeyRegex.Matches(text))
            {
                var key = m.Groups[1].Value;
                referencedKeys.Add(key);
                Assert.True(UiStrings.AllEntries.ContainsKey(key), $"Missing UiStrings key '{key}' referenced in {Path.GetFileName(file)}");
            }
        }

        Assert.True(referencedKeys.Count >= 100, $"Expected broad UI key coverage, found only {referencedKeys.Count}");
        Assert.True(UiStrings.IsToolStartEcho("Запуск: run_bash", "run_bash"));
        Assert.True(UiStrings.IsToolStartEcho("Запуск run_bash", "run_bash"));
        Assert.True(UiStrings.IsToolStartEcho("Starting: run_bash", "run_bash"));
        Assert.True(UiStrings.IsToolStartEcho("Starting run_bash", "run_bash"));
        Assert.False(UiStrings.IsToolStartEcho("exit code 0", "run_bash"));
    }
}
