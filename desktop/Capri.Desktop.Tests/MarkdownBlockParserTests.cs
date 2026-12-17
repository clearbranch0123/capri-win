using Capri.Desktop.Core.Formatting;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class MarkdownBlockParserTests
{
    [Fact]
    public void Parse_Splits_Headings_Paragraphs_And_Fenced_Code_Blocks()
    {
        var md = """
        # Summary

        Here is some text
        across two lines.

        ```python
        def greet(name):
            return f"hi {name}"
        ```

        Final note.

        ```csharp
        Console.WriteLine("unclosed");
        """;

        var blocks = MarkdownBlockParser.Parse(md);

        Assert.Equal(5, blocks.Count);
        Assert.Equal((MarkdownBlockKind.Heading, "Summary"), (blocks[0].Kind, blocks[0].Content));
        Assert.Equal(MarkdownBlockKind.Paragraph, blocks[1].Kind);
        Assert.Contains("across two lines.", blocks[1].Content);
        Assert.Equal((MarkdownBlockKind.CodeBlock, "python"), (blocks[2].Kind, blocks[2].Language));
        Assert.Contains("def greet(name):", blocks[2].Content);
        Assert.Equal((MarkdownBlockKind.Paragraph, "Final note."), (blocks[3].Kind, blocks[3].Content));
        Assert.Equal((MarkdownBlockKind.CodeBlock, "csharp"), (blocks[4].Kind, blocks[4].Language));
        Assert.Contains("Console.WriteLine", blocks[4].Content);
    }

    [Fact]
    public void Parse_Empty_Returns_Empty_List()
    {
        Assert.Empty(MarkdownBlockParser.Parse(null));
        Assert.Empty(MarkdownBlockParser.Parse("   \r\n  "));
    }
}
