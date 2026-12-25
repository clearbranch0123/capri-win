using Capri.Desktop.Core.Config;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class DesktopSidecarConfigTests
{
    [Fact]
    public void Sidecar_RoundTrips_Without_Touching_ConfigYaml()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"capri_sidecar_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var cfg = new DesktopSidecarConfig
            {
                ThemeBackdrop = "acrylic",
                WindowWidth = 1120,
                WindowHeight = 760,
                WindowLeft = 100,
                WindowTop = 50,
                StartMinimized = true,
                HeartbeatMs = 4000,
                MaxRestartsPerMinute = 4,
                AutoStartAvatar = false,
                OpenCyberdeckOnStartup = true,
                GlobalHotkeysEnabled = true,
                UiLanguage = "en",
                OnboardingCompleted = true,
            };

            DesktopSidecarStore.Save(cfg, tempDir);
            Assert.True(File.Exists(Path.Combine(tempDir, DesktopSidecarStore.FileName)));
            Assert.False(File.Exists(Path.Combine(tempDir, "config.yaml")));

            var loaded = DesktopSidecarStore.Load(tempDir);
            Assert.Equal("acrylic", loaded.ThemeBackdrop);
            Assert.Equal(1120, loaded.WindowWidth);
            Assert.Equal(760, loaded.WindowHeight);
            Assert.Equal(100, loaded.WindowLeft);
            Assert.Equal(50, loaded.WindowTop);
            Assert.True(loaded.StartMinimized);
            Assert.Equal(4000, loaded.HeartbeatMs);
            Assert.Equal(4, loaded.MaxRestartsPerMinute);
            Assert.False(loaded.AutoStartAvatar);
            Assert.True(loaded.OpenCyberdeckOnStartup);
            Assert.True(loaded.GlobalHotkeysEnabled);
            Assert.Equal("en", loaded.UiLanguage);
            Assert.True(loaded.OnboardingCompleted);

            // Corrupt JSON degrades gracefully to defaults
            File.WriteAllText(Path.Combine(tempDir, DesktopSidecarStore.FileName), "{not-valid-json");
            var fallback = DesktopSidecarStore.Load(tempDir);
            Assert.Equal("mica", fallback.ThemeBackdrop);
            Assert.Equal(5000, fallback.HeartbeatMs);
            Assert.False(fallback.OpenCyberdeckOnStartup);
            Assert.False(fallback.GlobalHotkeysEnabled);
            Assert.False(fallback.OnboardingCompleted);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
