using System.Windows;
using Capri.Desktop.Core.Localization;

namespace Capri.Desktop.Localization;

/// <summary>
/// Bridges Capri.Desktop.Core.Localization.UiStrings to live WPF DynamicResources (Str.&lt;Key&gt;)
/// so switching between RU and EN updates every open/hidden window and DataTemplate immediately.
/// </summary>
public static class WpfLocalization
{
    private const string SentinelKey = "__CapriUiStringsDictionary";

    public static void ApplyToApplication(string? lang)
    {
        var norm = UiStrings.NormalizeLanguage(lang);
        UiStrings.SetLanguage(norm);

        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var next = new ResourceDictionary
        {
            [SentinelKey] = norm,
        };
        foreach (var (key, pair) in UiStrings.AllEntries)
        {
            next[$"Str.{key}"] = norm == "en" ? pair.En : pair.Ru;
        }

        var merged = app.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i].Contains(SentinelKey))
            {
                merged.RemoveAt(i);
            }
        }
        merged.Add(next);
    }
}
