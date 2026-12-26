using Capri.Desktop.Core.Ipc;

namespace Capri.Desktop.Core.Layout;

public enum CyberdeckDockSide
{
    LeftOfAvatar,
    RightOfAvatar,
}

public readonly record struct CyberdeckDockResult(
    double DeckLeft,
    double DeckTop,
    double DeckWidth,
    double DeckHeight,
    CyberdeckDockSide Side,
    double ParkAvatarPhysicalX,
    double ParkAvatarPhysicalY,
    bool ShouldParkAvatar,
    bool CanPerchOnTop = false);

/// <summary>
/// Computes DPI-aware, monitor-clamped geometry for the Docked HUD Cyberdeck
/// and the matching avatar parking coordinate beside the deck.
/// Supports mixed-DPI multi-monitor setups by converting target-monitor physical coordinates
/// into the window's current DPI coordinate space.
/// </summary>
public static class CyberdeckDockLayout
{
    public const double DefaultDockedWidth = 960.0;
    public const double DefaultDockedHeight = 640.0;

    public static CyberdeckDockResult Compute(
        AvatarBoundsSnapshot bounds,
        double preferredWidth = DefaultDockedWidth,
        double preferredHeight = DefaultDockedHeight,
        double windowDpiScaleX = 1.0,
        double windowDpiScaleY = 1.0,
        double gap = 6.0,
        double margin = 16.0)
    {
        ArgumentNullException.ThrowIfNull(bounds);

        double winSx = double.IsFinite(windowDpiScaleX) && windowDpiScaleX is >= 0.5 and <= 5.0 ? windowDpiScaleX : 1.0;
        double winSy = double.IsFinite(windowDpiScaleY) && windowDpiScaleY is >= 0.5 and <= 5.0 ? windowDpiScaleY : 1.0;
        double targetDpi = bounds.DpiScale is { } d && double.IsFinite(d) && d is >= 0.5 and <= 5.0 ? d : winSx;

        // Compute layout in the target monitor's DIP space so preferredWidth/Height reflect physical size on that monitor.
        double wl = bounds.WorkLeft / targetDpi;
        double wt = bounds.WorkTop / targetDpi;
        double ww = Math.Max(1.0, bounds.WorkWidth / targetDpi);
        double wh = Math.Max(1.0, bounds.WorkHeight / targetDpi);
        double wr = wl + ww;
        double wb = wt + wh;

        double effMarginX = Math.Min(margin, ww * 0.1);
        double effMarginY = Math.Min(margin, wh * 0.1);
        double usableW = Math.Max(1.0, ww - effMarginX * 2.0);
        double usableH = Math.Max(1.0, wh - effMarginY * 2.0);

        double prefW = double.IsFinite(preferredWidth) && preferredWidth > 320.0 ? preferredWidth : DefaultDockedWidth;
        double prefH = double.IsFinite(preferredHeight) && preferredHeight > 320.0 ? preferredHeight : DefaultDockedHeight;

        double deckW = Math.Min(prefW, usableW);
        double deckH = Math.Min(prefH, usableH);

        double ax = bounds.X / targetDpi;
        double ay = bounds.Y / targetDpi;
        double aw = Math.Max(60.0, bounds.Width / targetDpi);
        double ah = Math.Max(80.0, bounds.Height / targetDpi);

        // Trim transparent aura padding of the 300x420 avatar canvas for tight docking
        double bodyLeft = ax + aw * 0.14;
        double bodyRight = ax + aw * 0.86;
        double bodyBottom = ay + ah * 0.96;
        double bodyCenterX = (bodyLeft + bodyRight) * 0.5;
        double workCenterX = wl + ww * 0.5;

        bool avatarOnRight = bodyCenterX >= workCenterX;
        var side = avatarOnRight ? CyberdeckDockSide.LeftOfAvatar : CyberdeckDockSide.RightOfAvatar;

        double rawDeckLeft = avatarOnRight
            ? bodyLeft - gap - deckW
            : bodyRight + gap;
        double rawDeckTop = bodyBottom - deckH;

        double minDeckLeft = wl + effMarginX;
        double maxDeckLeft = Math.Max(minDeckLeft, wr - effMarginX - deckW);
        double minDeckTop = wt + effMarginY;
        double maxDeckTop = Math.Max(minDeckTop, wb - effMarginY - deckH);

        // Leave headroom above the deck when monitor height allows so Capri can perch cleanly on its top edge.
        double preferredPerchTop = wt + 130.0;
        double desiredRawTop = rawDeckTop;
        if (desiredRawTop < preferredPerchTop && maxDeckTop >= preferredPerchTop)
        {
            desiredRawTop = preferredPerchTop;
        }

        double deckLeftTargetDip = Math.Clamp(rawDeckLeft, minDeckLeft, maxDeckLeft);
        double deckTopTargetDip = Math.Clamp(desiredRawTop, minDeckTop, maxDeckTop);
        bool canPerchOnTop = (deckTopTargetDip - wt) >= 115.0;

        // Convert deck physical coordinates into the window's current DPI space so WPF places it on the exact target monitor.
        double physDeckLeft = deckLeftTargetDip * targetDpi;
        double physDeckTop = deckTopTargetDip * targetDpi;
        double physDeckW = deckW * targetDpi;
        double physDeckH = deckH * targetDpi;

        // Compute ideal avatar parking spot right beside the deck edge, clamped to monitor work area
        double rawParkLeftDip = avatarOnRight
            ? (deckLeftTargetDip + deckW + gap) - aw * 0.14
            : (deckLeftTargetDip - gap) - aw * 0.86;
        double rawParkTopDip = (deckTopTargetDip + deckH) - ah * 0.96;

        double minAvatarLeft = wl - aw * 0.08;
        double maxAvatarLeft = Math.Max(minAvatarLeft, wr - aw * 0.92);
        double minAvatarTop = wt;
        double maxAvatarTop = Math.Max(minAvatarTop, wb - ah * 0.96);

        double parkLeftDip = Math.Clamp(rawParkLeftDip, minAvatarLeft, maxAvatarLeft);
        double parkTopDip = Math.Clamp(rawParkTopDip, minAvatarTop, maxAvatarTop);

        double distDip = Math.Sqrt(Math.Pow(parkLeftDip - ax, 2) + Math.Pow(parkTopDip - ay, 2));
        bool shouldPark = distDip > 42.0;

        return new CyberdeckDockResult(
            DeckLeft: physDeckLeft / winSx,
            DeckTop: physDeckTop / winSy,
            DeckWidth: physDeckW / winSx,
            DeckHeight: physDeckH / winSy,
            Side: side,
            ParkAvatarPhysicalX: Math.Round(parkLeftDip * targetDpi),
            ParkAvatarPhysicalY: Math.Round(parkTopDip * targetDpi),
            ShouldParkAvatar: shouldPark,
            CanPerchOnTop: canPerchOnTop);
    }
}
