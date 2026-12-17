using Capri.Desktop.Core.Supervision;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class RuntimeLocatorTests
{
    [Fact]
    public void ResolveBrain_And_ResolveAvatar_Prefer_Packaged_Layout_When_Present()
    {
        var pkgDir = Path.Combine(Path.GetTempPath(), $"capri_pkg_layout_{Guid.NewGuid():N}");
        var brainDir = Path.Combine(pkgDir, "brain");
        var spritesDir = Path.Combine(pkgDir, "assets", "sprites_v2");
        Directory.CreateDirectory(brainDir);
        Directory.CreateDirectory(spritesDir);

        var brainExe = Path.Combine(brainDir, "capri-brain.exe");
        var avatarExe = Path.Combine(pkgDir, "capri-avatar-win.exe");
        File.WriteAllText(brainExe, "stub");
        File.WriteAllText(avatarExe, "stub");

        try
        {
            var brainSpec = RuntimeLocator.ResolveBrain("capri-brain-test", baseDirOverride: pkgDir);
            Assert.Equal(brainExe, brainSpec.FileName);
            Assert.Equal(new[] { "--pipe", "capri-brain-test" }, brainSpec.Arguments);
            Assert.Equal(brainDir, brainSpec.WorkingDirectory);

            var avatarSpec = RuntimeLocator.ResolveAvatar("capri-avatar-test", "capri-deck-test", baseDirOverride: pkgDir);
            Assert.NotNull(avatarSpec);
            Assert.Equal(avatarExe, avatarSpec!.FileName);
            Assert.Contains("--sprites-dir", avatarSpec.Arguments);
            Assert.Contains(spritesDir, avatarSpec.Arguments);
        }
        finally
        {
            Directory.Delete(pkgDir, recursive: true);
        }
    }
}
