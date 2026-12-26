using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Xunit;

namespace Capri.Desktop.Tests;

public class CyberdeckDockLayoutTests
{
    [Fact]
    public void DocksLeftOfAvatar_WhenAvatarOnRightSideOf1080pMonitor()
    {
        var bounds = new AvatarBoundsSnapshot(
            X: 1580, Y: 600, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.0);

        var res = CyberdeckDockLayout.Compute(bounds);

        Assert.Equal(CyberdeckDockSide.LeftOfAvatar, res.Side);
        Assert.Equal(CyberdeckDockLayout.DefaultDockedWidth, res.DeckWidth);
        Assert.Equal(CyberdeckDockLayout.DefaultDockedHeight, res.DeckHeight);
        Assert.InRange(res.DeckLeft, 16.0, 1920.0 - 16.0 - res.DeckWidth);
        Assert.InRange(res.DeckTop, 16.0, 1032.0 - 16.0 - res.DeckHeight);
        Assert.True(res.DeckLeft + res.DeckWidth <= bounds.X + bounds.Width * 0.25);
    }

    [Fact]
    public void DocksRightOfAvatar_WhenAvatarOnLeftSide()
    {
        var bounds = new AvatarBoundsSnapshot(
            X: 40, Y: 580, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.0);

        var res = CyberdeckDockLayout.Compute(bounds);

        Assert.Equal(CyberdeckDockSide.RightOfAvatar, res.Side);
        Assert.True(res.DeckLeft >= bounds.X + bounds.Width * 0.70);
        Assert.InRange(res.DeckLeft + res.DeckWidth, 0.0, 1920.0 - 15.9);
    }

    [Fact]
    public void ClampsDeckSizeAndParking_At150PercentDpiOn1080p()
    {
        // 1920x1032 physical at 150% DPI => 1280x688 DIP work area
        var bounds = new AvatarBoundsSnapshot(
            X: 1500, Y: 520, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.5);

        var res = CyberdeckDockLayout.Compute(
            bounds,
            preferredWidth: 960,
            preferredHeight: 640,
            windowDpiScaleX: 1.5,
            windowDpiScaleY: 1.5);

        Assert.Equal(960.0, res.DeckWidth);
        Assert.Equal(640.0, res.DeckHeight);
        Assert.InRange(res.DeckLeft, 16.0, 1280.0 - 16.0 - res.DeckWidth);
        Assert.InRange(res.DeckTop, 16.0, 688.0 - 16.0 - res.DeckHeight);
        // Physical park coordinate stays inside monitor physical bounds
        Assert.InRange(res.ParkAvatarPhysicalX, -40.0, 1920.0);
        Assert.InRange(res.ParkAvatarPhysicalY, 0.0, 1032.0);
    }

    [Fact]
    public void ShrinksDeckToFitSmallLaptopWorkArea()
    {
        var bounds = new AvatarBoundsSnapshot(
            X: 900, Y: 250, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1200, WorkHeight: 620,
            DpiScale: 1.0);

        var res = CyberdeckDockLayout.Compute(bounds, preferredWidth: 960, preferredHeight: 640);

        Assert.Equal(960.0, res.DeckWidth);
        Assert.Equal(588.0, res.DeckHeight); // 620 - 16*2
        Assert.Equal(16.0, res.DeckTop);
    }

    [Fact]
    public void RespectsSecondaryMonitorNegativeWorkLeft()
    {
        var bounds = new AvatarBoundsSnapshot(
            X: -400, Y: 560, Width: 300, Height: 420,
            WorkLeft: -1920, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.0);

        var res = CyberdeckDockLayout.Compute(bounds);

        Assert.Equal(CyberdeckDockSide.LeftOfAvatar, res.Side);
        Assert.InRange(res.DeckLeft, -1920.0 + 16.0, -16.0 - res.DeckWidth);
        Assert.InRange(res.ParkAvatarPhysicalX, -1960.0, 0.0);
    }

    [Fact]
    public void ConvertsToWindowDpi_OnMixedDpiMultiMonitor()
    {
        // Primary monitor is 100% DPI (windowDpiScale=1.0), secondary monitor on the left is 150% DPI (WorkLeft=-1920 physical).
        var bounds = new AvatarBoundsSnapshot(
            X: -360, Y: 540, Width: 300, Height: 420,
            WorkLeft: -1920, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.5);

        var res = CyberdeckDockLayout.Compute(
            bounds,
            preferredWidth: 960,
            preferredHeight: 640,
            windowDpiScaleX: 1.0,
            windowDpiScaleY: 1.0);

        // 960 DIP on 150% monitor == 1440 physical px == 1440 DIP in 100% window space
        Assert.Equal(1440.0, res.DeckWidth, precision: 2);
        Assert.Equal(960.0, res.DeckHeight, precision: 2);
        // Deck physical left must stay strictly inside secondary monitor [-1920 + 24, -24 - 1440]
        Assert.InRange(res.DeckLeft, -1920.0 + 24.0, -24.0 - res.DeckWidth);
    }

    [Fact]
    public void SetsCanPerchOnTop_WhenHeadroomAllows_AndFallsBackOnShortScreens()
    {
        var tallMonitor = new AvatarBoundsSnapshot(
            X: 1500, Y: 560, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1920, WorkHeight: 1032,
            DpiScale: 1.0);
        var tallRes = CyberdeckDockLayout.Compute(tallMonitor);
        Assert.True(tallRes.CanPerchOnTop);
        Assert.True(tallRes.DeckTop >= 115.0);

        var shortMonitor = new AvatarBoundsSnapshot(
            X: 1000, Y: 250, Width: 300, Height: 420,
            WorkLeft: 0, WorkTop: 0, WorkWidth: 1366, WorkHeight: 680,
            DpiScale: 1.0);
        var shortRes = CyberdeckDockLayout.Compute(shortMonitor);
        Assert.False(shortRes.CanPerchOnTop);
    }
}
