using System.IO.Compression;
using Capri.Desktop.Core.Config;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class AvatarSkinManagerTests
{
    private static readonly byte[] MinimalPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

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

            // Export template produces valid zip
            var tplZip = Path.Combine(tmp, "template.zip");
            AvatarSkinManager.ExportSkinTemplateZip(tplZip);
            Assert.True(File.Exists(tplZip));
            using var tz = ZipFile.OpenRead(tplZip);
            Assert.NotNull(tz.GetEntry("manifest.json"));
            Assert.NotNull(tz.GetEntry("README.txt"));
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }
}
