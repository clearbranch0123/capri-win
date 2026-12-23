using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Capri.Desktop.Core.Formatting;

namespace Capri.Desktop;

/// <summary>
/// Attached property rendering inline Markdown spans (**bold**, *italic*, `code`, ~~strike~~, • bullets)
/// directly into a WPF TextBlock's Inlines collection with zero WebView overhead.
/// </summary>
public static class MarkdownText
{
    private static readonly SolidColorBrush BoldFg = new(System.Windows.Media.Color.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly SolidColorBrush CodeFg = new(System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush CodeBg = new(System.Windows.Media.Color.FromArgb(0xCC, 0x11, 0x18, 0x2A));
    private static readonly SolidColorBrush StrikeFg = new(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly System.Windows.Media.FontFamily MonoFont = new("Cascadia Mono, Consolas");

    static MarkdownText()
    {
        BoldFg.Freeze();
        CodeFg.Freeze();
        CodeBg.Freeze();
        StrikeFg.Freeze();
    }

    public static readonly DependencyProperty FormattedTextProperty =
        DependencyProperty.RegisterAttached(
            "FormattedText",
            typeof(string),
            typeof(MarkdownText),
            new PropertyMetadata(string.Empty, OnFormattedTextChanged));

    public static string GetFormattedText(DependencyObject obj) =>
        (string)obj.GetValue(FormattedTextProperty);

    public static void SetFormattedText(DependencyObject obj, string value) =>
        obj.SetValue(FormattedTextProperty, value);

    private static void OnFormattedTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();

        var raw = e.NewValue as string;
        if (string.IsNullOrEmpty(raw)) return;

        foreach (var span in MarkdownInlineParser.Parse(raw))
        {
            var run = new Run(span.Text);
            switch (span.Kind)
            {
                case MarkdownInlineKind.Bold:
                    run.FontWeight = FontWeights.SemiBold;
                    run.Foreground = BoldFg;
                    break;
                case MarkdownInlineKind.Italic:
                    run.FontStyle = FontStyles.Italic;
                    break;
                case MarkdownInlineKind.InlineCode:
                    run.FontFamily = MonoFont;
                    run.FontSize = Math.Max(11.0, tb.FontSize - 0.5);
                    run.Foreground = CodeFg;
                    run.Background = CodeBg;
                    run.Text = $" {span.Text} ";
                    break;
                case MarkdownInlineKind.Strikethrough:
                    run.TextDecorations = TextDecorations.Strikethrough;
                    run.Foreground = StrikeFg;
                    break;
            }
            tb.Inlines.Add(run);
        }
    }
}
