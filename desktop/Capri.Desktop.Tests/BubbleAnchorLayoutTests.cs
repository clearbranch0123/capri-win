using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class BubbleAnchorLayoutTests
{
    [Fact]
    public void Compute_Selects_Above_Below_Left_Right_Around_Avatar()
    {
        // Middle of 1920x1080 screen -> Above
        var centerBounds = new AvatarBoundsSnapshot(810, 500, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var above = BubbleAnchorLayout.Compute(centerBounds, 420, 185);
        Assert.Equal(BubblePlacement.Above, above.Placement);
        Assert.True(above.Top + 185 <= centerBounds.Y + centerBounds.Height * 0.14);

        // Perched high near top edge -> Below
        var topBounds = new AvatarBoundsSnapshot(810, 10, 300, 420, 0, 0, 1920, 1032, "idle", true);
        var below = BubbleAnchorLayout.Compute(topBounds, 420, 185);
        Assert.Equal(BubblePlacement.Below, below.Placement);
        Assert.True(below.Top >= topBounds.Y + topBounds.Height * 0.96);

        // Hugging right edge -> Left
        var rightBounds = new AvatarBoundsSnapshot(1630, 520, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var left = BubbleAnchorLayout.Compute(rightBounds, 420, 185);
        Assert.Equal(BubblePlacement.Left, left.Placement);
        Assert.True(left.Left + 420 <= rightBounds.X + rightBounds.Width * 0.14);

        // Hugging left edge -> Right
        var leftBounds = new AvatarBoundsSnapshot(-20, 520, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var right = BubbleAnchorLayout.Compute(leftBounds, 420, 185);
        Assert.Equal(BubblePlacement.Right, right.Placement);
        Assert.True(right.Left >= leftBounds.X + leftBounds.Width * 0.86);
    }

    [Fact]
    public void Compute_Scales_For_150_Percent_Dpi_And_Clamps_Negative_Monitor()
    {
        // Secondary left monitor [-1920, 0) at 150% DPI -> DIP work area [-1280, 0), width 1280, height 688
        var secBounds = new AvatarBoundsSnapshot(-1890, 400, 300, 420, -1920, 0, 1920, 1032, "idle", false);
        var res = BubbleAnchorLayout.Compute(secBounds, 420, 185, dpiScaleX: 1.5, dpiScaleY: 1.5);

        Assert.Equal(BubblePlacement.Right, res.Placement);
        Assert.InRange(res.Left, -1280 + 12, 0 - 12 - 420);
        Assert.InRange(res.Top, 12, 688 - 12 - 185);
    }

    [Fact]
    public void Compute_Prefers_Avatar_Monitor_DpiScale_Over_Stale_Bubble_Window_Dpi()
    {
        // Avatar sits near right edge of a 150% DPI secondary monitor (physical 1920x1032 -> DIP 1280x688)
        // even while bubble window fallback DPI still reports 1.0 (from primary monitor).
        var avatarBounds = new AvatarBoundsSnapshot(1630, 520, 300, 420, 0, 0, 1920, 1032, "idle", false, DpiScale: 1.5);
        var res = BubbleAnchorLayout.Compute(avatarBounds, 420, 185, dpiScaleX: 1.0, dpiScaleY: 1.0);

        Assert.Equal(BubblePlacement.Left, res.Placement);
        // Avatar bodyLeft in 1.5 DPI DIPs: (1630 + 42) / 1.5 = 1114.67 -> left = 1114.67 - 10 - 420 = 684.67
        Assert.InRange(res.Left, 680.0, 690.0);
        Assert.InRange(res.Top, 12.0, 688.0 - 12.0 - 185.0);

        // Out-of-range DpiScale falls back cleanly to 1.0
        var clamped = BubbleAnchorLayout.Compute(avatarBounds with { DpiScale = 10.0 }, 420, 185, dpiScaleX: 1.0, dpiScaleY: 1.0);
        Assert.Equal(BubblePlacement.Left, clamped.Placement);
        Assert.InRange(clamped.Left, 1200.0, 1260.0);
    }

    [Fact]
    public void ComputeMaxHudHeight_CapsForShortAndHighDpiScreens()
    {
        // 1080p at 100% DPI -> 62% of 1032 = 639 -> capped at preferred 440
        var normal = new AvatarBoundsSnapshot(800, 500, 300, 420, 0, 0, 1920, 1032, "idle", false, DpiScale: 1.0);
        Assert.Equal(440.0, BubbleAnchorLayout.ComputeMaxHudHeight(normal));

        // 1080p at 150% DPI -> WorkHeight DIP = 688 -> 62% = 426
        var hiDpi = new AvatarBoundsSnapshot(800, 500, 300, 420, 0, 0, 1920, 1032, "idle", false, DpiScale: 1.5);
        Assert.InRange(BubbleAnchorLayout.ComputeMaxHudHeight(hiDpi), 420.0, 430.0);

        // Very short screen -> clamped to floor 260
        var tiny = new AvatarBoundsSnapshot(200, 100, 300, 420, 0, 0, 800, 380, "idle", false, DpiScale: 1.0);
        Assert.Equal(BubbleAnchorLayout.MinMicroHudMaxHeight, BubbleAnchorLayout.ComputeMaxHudHeight(tiny));

        // Null, zero, and NaN WorkHeight fall back cleanly to preferred max height
        Assert.Equal(440.0, BubbleAnchorLayout.ComputeMaxHudHeight(null));
        Assert.Equal(440.0, BubbleAnchorLayout.ComputeMaxHudHeight(normal with { WorkHeight = 0 }));
        Assert.Equal(440.0, BubbleAnchorLayout.ComputeMaxHudHeight(normal with { WorkHeight = double.NaN }));
    }

    [Fact]
    public void Compute_WithPreferredPlacement_DoesNotOscillateOnHeightGrowth()
    {
        // Avatar near upper-right where 240px fits Above, but 255px would flip to Left if unlocked.
        var bounds = new AvatarBoundsSnapshot(1500, 260, 300, 420, 0, 0, 1920, 1032, "idle", false, DpiScale: 1.0);
        var initial = BubbleAnchorLayout.Compute(bounds, 448, 240);
        var grown = BubbleAnchorLayout.Compute(bounds, 448, 300, preferredPlacement: initial.Placement);

        Assert.Equal(initial.Placement, grown.Placement);
        Assert.InRange(grown.Left, 12.0, 1920.0 - 12.0 - 448.0);
        Assert.InRange(grown.Top, 12.0, 1032.0 - 12.0 - 300.0);
    }
}
