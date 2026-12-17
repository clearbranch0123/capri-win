namespace Capri.Desktop.Core.Formatting;

public enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    CodeBlock,
}

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    string Content,
    string? Language = null);

/// <summary>
/// Splits assistant markdown replies into paragraphs, headings, and fenced code blocks so the
/// WPF feed can render selectable copyable code cards without WebView overhead.
/// </summary>
public static class MarkdownBlockParser
{
    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        var blocks = new List<MarkdownBlock>();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return blocks;
        }

        var normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');

        var textAcc = new List<string>();
        var codeAcc = new List<string>();
        bool inCode = false;
        string? codeLang = null;

        void FlushParagraph()
        {
            if (textAcc.Count == 0)
            {
                return;
            }
            var joined = string.Join("\n", textAcc).Trim();
            textAcc.Clear();
            if (!string.IsNullOrEmpty(joined))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, joined));
            }
        }

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.TrimStart();
            if (!inCode && trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                inCode = true;
                var fenceInfo = trimmed[3..].Trim();
                codeLang = string.IsNullOrEmpty(fenceInfo) ? null : fenceInfo;
                codeAcc.Clear();
                continue;
            }

            if (inCode)
            {
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    blocks.Add(new MarkdownBlock(
                        MarkdownBlockKind.CodeBlock,
                        string.Join("\n", codeAcc),
                        codeLang));
                    inCode = false;
                    codeLang = null;
                    codeAcc.Clear();
                }
                else
                {
                    codeAcc.Add(rawLine);
                }
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal) ||
                trimmed.StartsWith("## ", StringComparison.Ordinal) ||
                trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, trimmed.TrimStart('#', ' ')));
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawLine))
            {
                FlushParagraph();
            }
            else
            {
                textAcc.Add(rawLine);
            }
        }

        if (inCode)
        {
            blocks.Add(new MarkdownBlock(
                MarkdownBlockKind.CodeBlock,
                string.Join("\n", codeAcc),
                codeLang));
        }
        else
        {
            FlushParagraph();
        }

        return blocks;
    }
}
