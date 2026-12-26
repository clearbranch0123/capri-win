using Capri.Desktop.Core.Ipc;

namespace Capri.Desktop.Core.Layout;

public enum BubblePlacement
{
    Above,
    Below,
    Left,
    Right,
}

public enum MicroHudTab
{
    Chat,
    Tasks,
    Actions,
    Controls,
}

public readonly record struct BubbleAnchorResult(
    double Left,
    double Top,
    BubblePlacement Placement);

/// <summary>
/// Computes DPI-aware smart positioning for the Companion Bubble around the avatar
/// (Above, Below, Left, or Right) without ever clipping outside the active monitor's work area.
/// </summary>
public static class BubbleAnchorLayout
{
    public const double DefaultMicroHudWidth = 448.0;
    public const double DefaultMicroHudMaxHeight = 440.0;
    public const double MinMicroHudMaxHeight = 260.0;

    /// <summary>
    /// Computes a monitor-safe maximum DIP height for the Micro-HUD so it never grows into a full window
    /// on compact laptops or high-DPI displays.
    /// </summary>
    public static double ComputeMaxHudHeight(
        AvatarBoundsSnapshot? bounds,
        double preferredMaxHeight = DefaultMicroHudMaxHeight,
        double dpiScaleY = 1.0)
    {
        double pref = double.IsFinite(preferredMaxHeight) && preferredMaxHeight >= MinMicroHudMaxHeight
            ? preferredMaxHeight
            : DefaultMicroHudMaxHeight;
        if (bounds is null || !double.IsFinite(bounds.WorkHeight) || bounds.WorkHeight <= 0)
        {
            return pref;
        }
        double? avatarDpi = bounds.DpiScale is { } d && double.IsFinite(d) && d is >= 0.5 and <= 5.0 ? d : null;
        double sy = avatarDpi ?? (double.IsFinite(dpiScaleY) && dpiScaleY is >= 0.5 and <= 5.0 ? dpiScaleY : 1.0);
        double workHeightDip = bounds.WorkHeight / sy;
        return Math.Clamp(Math.Floor(workHeightDip * 0.62), MinMicroHudMaxHeight, pref);
    }

    public static BubbleAnchorResult Compute(
        AvatarBoundsSnapshot bounds,
        double bubbleWidth,
        double bubbleHeight,
        double dpiScaleX = 1.0,
        double dpiScaleY = 1.0,
        double gap = 10.0,
        double margin = 12.0,
        BubblePlacement? preferredPlacement = null)
    {
        ArgumentNullException.ThrowIfNull(bounds);

        double? avatarDpi = bounds.DpiScale is { } d && double.IsFinite(d) && d is >= 0.5 and <= 5.0 ? d : null;
        double sx = avatarDpi ?? (double.IsFinite(dpiScaleX) && dpiScaleX is >= 0.5 and <= 5.0 ? dpiScaleX : 1.0);
        double sy = avatarDpi ?? (double.IsFinite(dpiScaleY) && dpiScaleY is >= 0.5 and <= 5.0 ? dpiScaleY : 1.0);

        double bw = double.IsFinite(bubbleWidth) && bubbleWidth > 40.0 ? bubbleWidth : 420.0;
        double bh = double.IsFinite(bubbleHeight) && bubbleHeight > 40.0 ? bubbleHeight : 185.0;

        double ax = bounds.X / sx;
        double ay = bounds.Y / sy;
        double aw = bounds.Width / sx;
        double ah = bounds.Height / sy;

        double wl = bounds.WorkLeft / sx;
        double wt = bounds.WorkTop / sy;
        double ww = bounds.WorkWidth / sx;
        double wh = bounds.WorkHeight / sy;
        double wr = wl + ww;
        double wb = wt + wh;

        double usableLeft = wl + margin;
        double usableRight = Math.Max(usableLeft, wr - margin);
        double usableTop = wt + margin;
        double usableBottom = Math.Max(usableTop, wb - margin);

        // Trim transparent aura padding of the 300x420 avatar canvas for tight visual anchoring
        double bodyLeft = ax + aw * 0.14;
        double bodyRight = ax + aw * 0.86;
        double bodyTop = ay + ah * 0.14;
        double bodyBottom = ay + ah * 0.96;
        double bodyCenterX = (bodyLeft + bodyRight) * 0.5;

        double spaceAbove = bodyTop - gap - usableTop;
        double spaceBelow = usableBottom - (bodyBottom + gap);
        double spaceLeft = bodyLeft - gap - usableLeft;
        double spaceRight = usableRight - (bodyRight + gap);
        double workCenterX = wl + ww * 0.5;
        bool avatarOnRight = bodyCenterX >= workCenterX;

        BubblePlacement placement;
        if (preferredPlacement is { } locked)
        {
            placement = locked;
        }
        else if (avatarOnRight && spaceLeft >= bw)
        {
            placement = BubblePlacement.Left;
        }
        else if (!avatarOnRight && spaceRight >= bw)
        {
            placement = BubblePlacement.Right;
        }
        else if (spaceLeft >= bw)
        {
            placement = BubblePlacement.Left;
        }
        else if (spaceRight >= bw)
        {
            placement = BubblePlacement.Right;
        }
        else if (spaceAbove >= bh)
        {
            placement = BubblePlacement.Above;
        }
        else if (spaceBelow >= bh)
        {
            placement = BubblePlacement.Below;
        }
        else
        {
            placement = PickLargestSide(spaceAbove, spaceBelow, spaceLeft, spaceRight);
        }

        double rawLeft;
        double rawTop;
        switch (placement)
        {
            case BubblePlacement.Above:
                rawLeft = bodyCenterX - bw * 0.5;
                rawTop = bodyTop - gap - bh;
                break;
            case BubblePlacement.Below:
                rawLeft = bodyCenterX - bw * 0.5;
                rawTop = bodyBottom + gap;
                break;
            case BubblePlacement.Left:
                rawLeft = bodyLeft - gap - bw;
                rawTop = bodyTop + 12.0;
                break;
            case BubblePlacement.Right:
            default:
                rawLeft = bodyRight + gap;
                rawTop = bodyTop + 12.0;
                break;
        }

        double maxLeft = Math.Max(usableLeft, usableRight - bw);
        double maxTop = Math.Max(usableTop, usableBottom - bh);
        double clampedLeft = Math.Clamp(rawLeft, usableLeft, maxLeft);
        double clampedTop = Math.Clamp(rawTop, usableTop, maxTop);

        return new BubbleAnchorResult(clampedLeft, clampedTop, placement);
    }

    private static BubblePlacement PickLargestSide(double above, double below, double left, double right)
    {
        var best = BubblePlacement.Above;
        double bestSpace = above;
        if (below > bestSpace)
        {
            bestSpace = below;
            best = BubblePlacement.Below;
        }
        if (left > bestSpace)
        {
            bestSpace = left;
            best = BubblePlacement.Left;
        }
        if (right > bestSpace)
        {
            best = BubblePlacement.Right;
        }
        return best;
    }
}
