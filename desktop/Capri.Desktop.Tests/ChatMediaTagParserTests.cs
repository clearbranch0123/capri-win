using Capri.Desktop.Core.Formatting;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class ChatMediaTagParserTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _mediaDir;

    public ChatMediaTagParserTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"capri_media_test_{Guid.NewGuid():N}");
        _mediaDir = Path.Combine(_tempRoot, "media");
        Directory.CreateDirectory(_mediaDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Hello Capri!", "Hello Capri!")]
    [InlineData("[FILE: notes.txt]", "[FILE: notes.txt]")]
    public void ExtractExistingImages_Leaves_Plain_Or_FileOnly_Text_Untouched(string? input, string expected)
    {
        var (cleaned, imgs) = ChatMediaTagParser.ExtractExistingImages(input, _mediaDir);
        Assert.Equal(expected, cleaned);
        Assert.Empty(imgs);
    }

    [Fact]
    public void ExtractExistingImages_Strips_Bare_Image_Tag_To_Empty_Text_And_Returns_Path()
    {
        var img1 = Path.Combine(_mediaDir, "capri_region_111.png");
        File.WriteAllBytes(img1, new byte[] { 1, 2, 3, 4 });

        var (cleaned, imgs) = ChatMediaTagParser.ExtractExistingImages("[IMG: capri_region_111.png]", _mediaDir);
        Assert.Equal(string.Empty, cleaned);
        Assert.Single(imgs);
        Assert.Equal(img1, imgs[0]);
    }

    [Fact]
    public void ExtractExistingImages_Preserves_Caption_And_Mixed_File_Tags()
    {
        var img1 = Path.Combine(_mediaDir, "a.png");
        var img2 = Path.Combine(_mediaDir, "b.png");
        File.WriteAllBytes(img1, new byte[] { 1 });
        File.WriteAllBytes(img2, new byte[] { 2 });

        var raw = "Check this layout:\n\n[IMG: a.png] · [FILE: log.txt] · [IMG: b.png]";
        var (cleaned, imgs) = ChatMediaTagParser.ExtractExistingImages(raw, _mediaDir);

        Assert.Equal("Check this layout:\n[FILE: log.txt]", cleaned);
        Assert.Equal(new[] { img1, img2 }, imgs);
    }

    [Fact]
    public void ExtractExistingImages_Preserves_Unresolved_Tag_When_File_Missing()
    {
        var (cleaned, imgs) = ChatMediaTagParser.ExtractExistingImages("Caption\n\n[IMG: missing.png]", _mediaDir);
        Assert.Equal("Caption\n\n[IMG: missing.png]", cleaned);
        Assert.Empty(imgs);
    }

    [Fact]
    public void ExtractExistingImages_Neutralizes_PathTraversal_In_Tag()
    {
        var outsideSecret = Path.Combine(_tempRoot, "secret.png");
        File.WriteAllBytes(outsideSecret, new byte[] { 9, 9, 9 });

        // Must NOT resolve ..\secret.png outside _mediaDir
        var (cleaned, imgs) = ChatMediaTagParser.ExtractExistingImages(@"[IMG: ..\secret.png]", _mediaDir);
        Assert.Empty(imgs);
        Assert.Equal(@"[IMG: ..\secret.png]", cleaned);
    }

    [Theory]
    [InlineData("[IMG: snip.png]", "", 1)]
    [InlineData("What is this error?\n\n[IMG: snip.png]", "What is this error?", 1)]
    [InlineData("Plain prompt without images", "Plain prompt without images", 0)]
    public void SplitUserTextAndMediaAttachments_Reconstructs_Attachments_For_Regenerate_And_Edit(
        string raw,
        string expectedPrompt,
        int expectedAttCount)
    {
        File.WriteAllBytes(Path.Combine(_mediaDir, "snip.png"), new byte[] { 1, 2, 3 });
        var (prompt, atts) = ChatMediaTagParser.SplitUserTextAndMediaAttachments(raw, _mediaDir);

        Assert.Equal(expectedPrompt, prompt);
        Assert.Equal(expectedAttCount, atts.Count);
        if (expectedAttCount > 0)
        {
            Assert.Equal("image", atts[0].Kind);
            Assert.EndsWith("snip.png", atts[0].Path, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PurgeMediaDirectory_Removes_All_Cached_Files_Safely()
    {
        var f1 = Path.Combine(_mediaDir, "one.png");
        var f2 = Path.Combine(_mediaDir, "two.png");
        File.WriteAllBytes(f1, new byte[] { 1 });
        File.WriteAllBytes(f2, new byte[] { 2 });

        ChatMediaTagParser.PurgeMediaDirectory(_mediaDir);

        Assert.False(File.Exists(f1));
        Assert.False(File.Exists(f2));
        Assert.True(Directory.Exists(_mediaDir));
    }
}
