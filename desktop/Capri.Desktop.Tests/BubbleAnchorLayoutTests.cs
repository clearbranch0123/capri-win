using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Layout;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class BubbleAnchorLayoutTests
{
    [Fact]
    public void Compute_Prefers_Left_Or_Right_Beside_Avatar_And_Falls_Back_To_Above_Below()
    {
        // Right half of 1920x1080 screen -> Left (beside Capri, never floating above her head)
        var rightHalfBounds = new AvatarBoundsSnapshot(1050, 500, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var leftSide = BubbleAnchorLayout.Compute(rightHalfBounds, 448, 320);
        Assert.Equal(BubblePlacement.Left, leftSide.Placement);
        Assert.True(leftSide.Left + 448 <= rightHalfBounds.X + rightHalfBounds.Width * 0.14);

        // Left half of 1920x1080 screen -> Right
        var leftHalfBounds = new AvatarBoundsSnapshot(500, 500, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var rightSide = BubbleAnchorLayout.Compute(leftHalfBounds, 448, 320);
        Assert.Equal(BubblePlacement.Right, rightSide.Placement);
        Assert.True(rightSide.Left >= leftHalfBounds.X + leftHalfBounds.Width * 0.86);

        // Hugging right edge -> Left
        var rightEdge = new AvatarBoundsSnapshot(1630, 520, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var left = BubbleAnchorLayout.Compute(rightEdge, 420, 185);
        Assert.Equal(BubblePlacement.Left, left.Placement);
        Assert.True(left.Left + 420 <= rightEdge.X + rightEdge.Width * 0.14);

        // Hugging left edge -> Right
        var leftEdge = new AvatarBoundsSnapshot(-20, 520, 300, 420, 0, 0, 1920, 1032, "idle", false);
        var right = BubbleAnchorLayout.Compute(leftEdge, 420, 185);
        Assert.Equal(BubblePlacement.Right, right.Placement);
        Assert.True(right.Left >= leftEdge.X + leftEdge.Width * 0.86);

        // Narrow screen where neither Left nor Right fits -> falls back to Above / Below
        var narrowAbove = new AvatarBoundsSnapshot(250, 520, 300, 420, 0, 0, 800, 1032, "idle", false);
        var above = BubbleAnchorLayout.Compute(narrowAbove, 448, 185);
        Assert.Equal(BubblePlacement.Above, above.Placement);

        var narrowBelow = new AvatarBoundsSnapshot(250, 10, 300, 420, 0, 0, 800, 1032, "idle", true);
        var below = BubbleAnchorLayout.Compute(narrowBelow, 448, 185);
        Assert.Equal(BubblePlacement.Below, below.Placement);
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
        // Avatar near upper-right where 240px fits Left, and 300px stays locked to Left without oscillation.
        var bounds = new AvatarBoundsSnapshot(1500, 260, 300, 420, 0, 0, 1920, 1032, "idle", false, DpiScale: 1.0);
        var initial = BubbleAnchorLayout.Compute(bounds, 448, 240);
        var grown = BubbleAnchorLayout.Compute(bounds, 448, 300, preferredPlacement: initial.Placement);

        Assert.Equal(BubblePlacement.Left, initial.Placement);
        Assert.Equal(initial.Placement, grown.Placement);
        Assert.InRange(grown.Left, 12.0, 1920.0 - 12.0 - 448.0);
        Assert.InRange(grown.Top, 12.0, 1032.0 - 12.0 - 300.0);

        // MicroHudTab streamlined to exactly 3 tabs (Chat, Tasks, Controls)
        Assert.Equal(new[] { MicroHudTab.Chat, MicroHudTab.Tasks, MicroHudTab.Controls }, Enum.GetValues<MicroHudTab>());
    }
}
