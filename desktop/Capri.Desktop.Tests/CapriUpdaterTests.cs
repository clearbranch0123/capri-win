using System.Security.Cryptography;
using Capri.Desktop.Core.Updates;
using Xunit;

namespace Capri.Desktop.Tests;

public class CapriUpdaterTests
{
    [Theory]
    [InlineData("v0.8.0", "0.7.2", 1)]
    [InlineData("0.7.2", "v0.7.2", 0)]
    [InlineData("0.7.1", "0.7.2", -1)]
    [InlineData("0.8.0", "0.8.0-rc1", 1)]
    [InlineData("0.8.0-rc1", "0.8.0", -1)]
    [InlineData("1.0.0", "0.9.9", 1)]
    public void CompareSemVerOrdersVersionsCorrectly(string a, string b, int expectedSign)
    {
        int cmp = CapriUpdater.CompareSemVer(a, b);
        Assert.Equal(expectedSign, Math.Sign(cmp));
    }

    [Fact]
    public void DetectInstallFlavorIdentifiesAllFiveLayouts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"capri_upd_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var instSc = Path.Combine(root, "inst_sc");
            Directory.CreateDirectory(instSc);
            File.WriteAllText(Path.Combine(instSc, "unins000.exe"), "");
            File.WriteAllText(Path.Combine(instSc, "coreclr.dll"), "");
            Assert.Equal(CapriInstallFlavor.InstallerSelfContained, CapriUpdater.DetectInstallFlavor(instSc));

            var instFd = Path.Combine(root, "inst_fd");
            Directory.CreateDirectory(instFd);
            File.WriteAllText(Path.Combine(instFd, "unins000.exe"), "");
            Assert.Equal(CapriInstallFlavor.InstallerFrameworkDependent, CapriUpdater.DetectInstallFlavor(instFd));

            var portSc = Path.Combine(root, "port_sc");
            Directory.CreateDirectory(portSc);
            File.WriteAllText(Path.Combine(portSc, "coreclr.dll"), "");
            Assert.Equal(CapriInstallFlavor.PortableSelfContained, CapriUpdater.DetectInstallFlavor(portSc));

            var portFd = Path.Combine(root, "port_fd");
            Directory.CreateDirectory(portFd);
            Assert.Equal(CapriInstallFlavor.PortableFrameworkDependent, CapriUpdater.DetectInstallFlavor(portFd));

            Assert.Equal(CapriInstallFlavor.DevSource, CapriUpdater.DetectInstallFlavor(@"C:\repo\desktop\Capri.Desktop\bin\Release\net10.0-windows\"));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void ParseReleaseJsonSelectsMatchingAssetAndChecksums()
    {
        const string json = """
        {
          "tag_name": "v0.8.0",
          "html_url": "https://github.com/clearbranch0123/capri-win/releases/tag/v0.8.0",
          "body": "Big update!",
          "assets": [
            { "name": "Capri-Setup-win-x64-sc-v0.8.0.exe", "browser_download_url": "https://github.com/clearbranch0123/capri-win/releases/download/v0.8.0/Capri-Setup-win-x64-sc-v0.8.0.exe", "size": 12345 },
            { "name": "Capri-Portable-win-x64-fd-v0.8.0.zip", "browser_download_url": "https://github.com/clearbranch0123/capri-win/releases/download/v0.8.0/Capri-Portable-win-x64-fd-v0.8.0.zip", "size": 6789 },
            { "name": "SHA256SUMS-v0.8.0.txt", "browser_download_url": "https://github.com/clearbranch0123/capri-win/releases/download/v0.8.0/SHA256SUMS-v0.8.0.txt", "size": 300 },
            { "name": "Capri-Setup-win-x64-fd-v0.8.0.exe", "browser_download_url": "http://evil.example.com/payload.exe", "size": 999 }
          ]
        }
        """;

        var sc = CapriUpdater.ParseReleaseJson(json, "0.7.2", CapriInstallFlavor.InstallerSelfContained);
        Assert.True(sc.UpdateAvailable);
        Assert.Equal("v0.8.0", sc.LatestVersion);
        Assert.Equal("Capri-Setup-win-x64-sc-v0.8.0.exe", sc.MatchedAsset?.Name);
        Assert.Equal("SHA256SUMS-v0.8.0.txt", sc.ChecksumsAsset?.Name);

        // Untrusted http://evil.example.com asset must be rejected!
        var fd = CapriUpdater.ParseReleaseJson(json, "0.7.2", CapriInstallFlavor.InstallerFrameworkDependent);
        Assert.Null(fd.MatchedAsset);
    }

    [Fact]
    public async Task ParseSha256SumsAndVerifyFileChecksDigestStrictly()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"capri_sha_{Guid.NewGuid():N}.bin");
        try
        {
            var payload = "capri-v0.8.0-release-binary"u8.ToArray();
            await File.WriteAllBytesAsync(tmp, payload);
            var expected = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

            var parsed = CapriUpdater.ParseSha256Sums($"{expected}  Capri-Setup-win-x64-sc-v0.8.0.exe\n# comment\ninvalid");
            Assert.True(parsed.TryGetValue("Capri-Setup-win-x64-sc-v0.8.0.exe", out var hash));
            Assert.Equal(expected, hash);
            Assert.True(await CapriUpdater.VerifyFileSha256Async(tmp, expected));
            Assert.False(await CapriUpdater.VerifyFileSha256Async(tmp, new string('0', 64)));
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }
}
