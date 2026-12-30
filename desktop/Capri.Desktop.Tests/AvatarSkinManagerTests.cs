using System.IO.Compression;
using Capri.Desktop.Core.Config;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class AvatarSkinManagerTests
{
    // Minimal valid PNG header with 240x384 IHDR chunk
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0x00, 0x00, 0x00, 0xF0, // width = 240
        0x00, 0x00, 0x01, 0x80, // height = 384
    ];

    private static readonly byte[] PixelBombPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0x00, 0x00, 0xC3, 0x50, // width = 50000
        0x00, 0x00, 0xC3, 0x50, // height = 50000
    ];

    [Fact]
    public void ImportAndListSkinZip_ValidatesPngAndBlocksTraversal()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"capri-skin-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var goodZip = Path.Combine(tmp, "Neon Cyber.zip");
            using (var z = ZipFile.Open(goodZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("idle.png").Open()) s.Write(MinimalPng);
                using (var w = new StreamWriter(z.CreateEntry("manifest.json").Open())) w.Write("""{"name":"Neon"}""");
            }

            var id = AvatarSkinManager.ImportSkinZip(goodZip, tmp);
            Assert.Equal("neon-cyber", id);

            var skins = AvatarSkinManager.ListSkins(tmp);
            Assert.Contains("default", skins);
            Assert.Contains("neon-cyber", skins);

            // Reject traversal
            var badZip = Path.Combine(tmp, "evil.zip");
            using (var z = ZipFile.Open(badZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("../idle.png").Open()) s.Write(MinimalPng);
            }
            Assert.Throws<InvalidDataException>(() => AvatarSkinManager.ImportSkinZip(badZip, tmp));

            // Reject non-PNG disguised as idle.png
            var fakePngZip = Path.Combine(tmp, "fake.zip");
            using (var z = ZipFile.Open(fakePngZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("idle.png").Open()) s.Write("not-a-png"u8);
            }
            Assert.Throws<InvalidDataException>(() => AvatarSkinManager.ImportSkinZip(fakePngZip, tmp));

            // Reject PNG pixel-bomb (50000x50000 IHDR)
            var bombZip = Path.Combine(tmp, "bomb.zip");
            using (var z = ZipFile.Open(bombZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("idle.png").Open()) s.Write(PixelBombPng);
            }
            Assert.Throws<InvalidDataException>(() => AvatarSkinManager.ImportSkinZip(bombZip, tmp));

            // Export template produces valid zip
            var tplZip = Path.Combine(tmp, "template.zip");
            AvatarSkinManager.ExportSkinTemplateZip(tplZip);
            Assert.True(File.Exists(tplZip));
            using var tz = ZipFile.OpenRead(tplZip);
            Assert.NotNull(tz.GetEntry("manifest.json"));
            Assert.NotNull(tz.GetEntry("README.txt"));

            // Non-ASCII (Cyrillic) skin names produce distinct deterministic custom-<hash> IDs
            var cyrZip1 = Path.Combine(tmp, "КаприНеон.zip");
            var cyrZip2 = Path.Combine(tmp, "КаприКибер.zip");
            using (var z = ZipFile.Open(cyrZip1, ZipArchiveMode.Create))
            {
                using var s = z.CreateEntry("idle.png").Open();
                s.Write(MinimalPng);
            }
            using (var z = ZipFile.Open(cyrZip2, ZipArchiveMode.Create))
            {
                using var s = z.CreateEntry("idle.png").Open();
                s.Write(MinimalPng);
            }
            var cyrId1 = AvatarSkinManager.ImportSkinZip(cyrZip1, tmp);
            var cyrId2 = AvatarSkinManager.ImportSkinZip(cyrZip2, tmp);
            Assert.StartsWith("custom-", cyrId1);
            Assert.StartsWith("custom-", cyrId2);
            Assert.NotEqual(cyrId1, cyrId2);

            // Re-importing same skin clears stale sprite files from previous version
            var skinDir = Path.Combine(AvatarSkinManager.GetSkinsRoot(tmp), "neon-cyber");
            var staleFile = Path.Combine(skinDir, "blink.png");
            File.WriteAllBytes(staleFile, MinimalPng);
            Assert.True(File.Exists(staleFile));
            AvatarSkinManager.ImportSkinZip(goodZip, tmp);
            Assert.False(File.Exists(staleFile));
            Assert.True(File.Exists(Path.Combine(skinDir, "idle.png")));

            // Single nested subfolder inside ZIP (Windows "Compress to ZIP") is unwrapped cleanly
            var nestedZip = Path.Combine(tmp, "Nested Pack.zip");
            using (var z = ZipFile.Open(nestedZip, ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("nested_pack/idle.png").Open()) s.Write(MinimalPng);
                using (var w = new StreamWriter(z.CreateEntry("nested_pack/manifest.json").Open())) w.Write("""{"name":"Nested"}""");
            }
            var nestedId = AvatarSkinManager.ImportSkinZip(nestedZip, tmp);
            Assert.Equal("nested-pack", nestedId);
            Assert.True(File.Exists(Path.Combine(AvatarSkinManager.GetSkinsRoot(tmp), "nested-pack", "idle.png")));
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }
}
