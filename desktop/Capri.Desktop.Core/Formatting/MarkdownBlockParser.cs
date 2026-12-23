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

public enum MarkdownInlineKind
{
    Plain,
    Bold,
    Italic,
    InlineCode,
    Strikethrough,
}

public sealed record MarkdownInlineSpan(MarkdownInlineKind Kind, string Text);

/// <summary>
/// Lightweight, zero-WebView inline Markdown tokenizer for Cyberdeck chat bubbles.
/// Parses `inline code`, **bold**, __bold__, *italic*, ~~strike~~, and normalizes
/// leading "- " / "* " list items into crisp "• " bullets while preserving literal
/// math/wildcard asterisks and unclosed delimiters.
/// </summary>
public static class MarkdownInlineParser
{
    public static IReadOnlyList<MarkdownInlineSpan> Parse(string? text)
    {
        var spans = new List<MarkdownInlineSpan>();
        if (string.IsNullOrEmpty(text))
        {
            return spans;
        }

        var normalized = NormalizeListBullets(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        var plainBuf = new System.Text.StringBuilder();

        void FlushPlain()
        {
            if (plainBuf.Length > 0)
            {
                spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Plain, plainBuf.ToString()));
                plainBuf.Clear();
            }
        }

        int i = 0;
        int n = normalized.Length;
        while (i < n)
        {
            char c = normalized[i];

            // 1. Inline code: `code` (no newlines)
            if (c == '`')
            {
                int close = normalized.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    var inner = normalized.Substring(i + 1, close - i - 1);
                    if (!inner.Contains('\n'))
                    {
                        FlushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.InlineCode, inner));
                        i = close + 1;
                        continue;
                    }
                }
            }

            // 2. Bold: **text** or __text__
            if ((c == '*' || c == '_') && i + 1 < n && normalized[i + 1] == c)
            {
                string delim = c == '*' ? "**" : "__";
                if (i + 2 < n && !char.IsWhiteSpace(normalized[i + 2]))
                {
                    int close = FindClosingDelimOutsideCode(normalized, i + 2, delim);
                    if (close > i + 2 && !char.IsWhiteSpace(normalized[close - 1]))
                    {
                        var inner = normalized.Substring(i + 2, close - i - 2);
                        FlushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Bold, inner));
                        i = close + 2;
                        continue;
                    }
                }
            }

            // 3. Strikethrough: ~~text~~
            if (c == '~' && i + 1 < n && normalized[i + 1] == '~')
            {
                if (i + 2 < n && !char.IsWhiteSpace(normalized[i + 2]))
                {
                    int close = FindClosingDelimOutsideCode(normalized, i + 2, "~~");
                    if (close > i + 2 && !char.IsWhiteSpace(normalized[close - 1]))
                    {
                        var inner = normalized.Substring(i + 2, close - i - 2);
                        FlushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Strikethrough, inner));
                        i = close + 2;
                        continue;
                    }
                }
            }

            // 4. Italic: *text* (only when non-whitespace inside and not part of **)
            if (c == '*' && (i + 1 < n && normalized[i + 1] != '*' && !char.IsWhiteSpace(normalized[i + 1])))
            {
                int close = FindSingleClosingAsterisk(normalized, i + 1);
                if (close > i + 1 && !char.IsWhiteSpace(normalized[close - 1]))
                {
                    var inner = normalized.Substring(i + 1, close - i - 1);
                    FlushPlain();
                    spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Italic, inner));
                    i = close + 1;
                    continue;
                }
            }

            plainBuf.Append(c);
            i++;
        }

        FlushPlain();
        return spans;
    }

    private static int FindClosingDelimOutsideCode(string text, int start, string delim)
    {
        int dLen = delim.Length;
        for (int idx = start; idx + dLen <= text.Length; idx++)
        {
            char ch = text[idx];
            if (ch == '\n') return -1;
            if (ch == '`')
            {
                int closeTick = text.IndexOf('`', idx + 1);
                if (closeTick > idx && !text.AsSpan(idx + 1, closeTick - idx - 1).Contains('\n'))
                {
                    idx = closeTick;
                    continue;
                }
            }
            if (string.CompareOrdinal(text, idx, delim, 0, dLen) == 0)
            {
                return idx;
            }
        }
        return -1;
    }

    private static int FindSingleClosingAsterisk(string text, int start)
    {
        for (int idx = start; idx < text.Length; idx++)
        {
            char ch = text[idx];
            if (ch == '\n') return -1;
            if (ch == '`')
            {
                int closeTick = text.IndexOf('`', idx + 1);
                if (closeTick > idx && !text.AsSpan(idx + 1, closeTick - idx - 1).Contains('\n'))
                {
                    idx = closeTick;
                    continue;
                }
            }
            if (ch == '*')
            {
                // Skip ** delimiters
                if (idx + 1 < text.Length && text[idx + 1] == '*')
                {
                    idx++;
                    continue;
                }
                return idx;
            }
        }
        return -1;
    }

    private static string NormalizeListBullets(string text)
    {
        var lines = text.Split('\n');
        for (int idx = 0; idx < lines.Length; idx++)
        {
            var line = lines[idx];
            int indent = 0;
            while (indent < line.Length && line[indent] == ' ') indent++;
            if (indent + 2 <= line.Length && (line[indent] == '-' || line[indent] == '*') && line[indent + 1] == ' ')
            {
                lines[idx] = line[..indent] + "• " + line[(indent + 2)..];
            }
        }
        return string.Join("\n", lines);
    }
}
