using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Capri.Desktop.Controls;

public enum HudTailSide
{
    None,
    BottomRight,
    BottomLeft,
    Left,
    Right,
    Top,
}

/// <summary>
/// Vector cyberpunk HUD frame with 45-degree chamfered corners, optional top notch,
/// solid neon offset edge (bottom-right), optional directional speech tail,
/// and exact geometric clipping for child content.
/// </summary>
public class ChamferedBorder : Decorator
{
    public static readonly DependencyProperty BackgroundProperty =
        DependencyProperty.Register(nameof(Background), typeof(System.Windows.Media.Brush), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty =
        DependencyProperty.Register(nameof(BorderBrush), typeof(System.Windows.Media.Brush), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty =
        DependencyProperty.Register(nameof(BorderThickness), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty PaddingProperty =
        DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty CornerCutProperty =
        DependencyProperty.Register(nameof(CornerCut), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty TopLeftCutProperty =
        DependencyProperty.Register(nameof(TopLeftCut), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty TopRightCutProperty =
        DependencyProperty.Register(nameof(TopRightCut), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty BottomRightCutProperty =
        DependencyProperty.Register(nameof(BottomRightCut), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty BottomLeftCutProperty =
        DependencyProperty.Register(nameof(BottomLeftCut), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty HasTopNotchProperty =
        DependencyProperty.Register(nameof(HasTopNotch), typeof(bool), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty OffsetBrushProperty =
        DependencyProperty.Register(nameof(OffsetBrush), typeof(System.Windows.Media.Brush), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty OffsetDepthProperty =
        DependencyProperty.Register(nameof(OffsetDepth), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TailSideProperty =
        DependencyProperty.Register(nameof(TailSide), typeof(HudTailSide), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(HudTailSide.None, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TailSizeProperty =
        DependencyProperty.Register(nameof(TailSize), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(11.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TailOffsetRatioProperty =
        DependencyProperty.Register(nameof(TailOffsetRatio), typeof(double), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(0.42, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMainframeShellProperty =
        DependencyProperty.Register(nameof(IsMainframeShell), typeof(bool), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty LeftSpineBrushProperty =
        DependencyProperty.Register(nameof(LeftSpineBrush), typeof(System.Windows.Media.Brush), typeof(ChamferedBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public System.Windows.Media.Brush? Background
    {
        get => (System.Windows.Media.Brush?)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public System.Windows.Media.Brush? BorderBrush
    {
        get => (System.Windows.Media.Brush?)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public double BorderThickness
    {
        get => (double)GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    public double CornerCut
    {
        get => (double)GetValue(CornerCutProperty);
        set => SetValue(CornerCutProperty, value);
    }

    public double TopLeftCut
    {
        get => (double)GetValue(TopLeftCutProperty);
        set => SetValue(TopLeftCutProperty, value);
    }

    public double TopRightCut
    {
        get => (double)GetValue(TopRightCutProperty);
        set => SetValue(TopRightCutProperty, value);
    }

    public double BottomRightCut
    {
        get => (double)GetValue(BottomRightCutProperty);
        set => SetValue(BottomRightCutProperty, value);
    }

    public double BottomLeftCut
    {
        get => (double)GetValue(BottomLeftCutProperty);
        set => SetValue(BottomLeftCutProperty, value);
    }

    public bool HasTopNotch
    {
        get => (bool)GetValue(HasTopNotchProperty);
        set => SetValue(HasTopNotchProperty, value);
    }

    public System.Windows.Media.Brush? OffsetBrush
    {
        get => (System.Windows.Media.Brush?)GetValue(OffsetBrushProperty);
        set => SetValue(OffsetBrushProperty, value);
    }

    public double OffsetDepth
    {
        get => (double)GetValue(OffsetDepthProperty);
        set => SetValue(OffsetDepthProperty, value);
    }

    public HudTailSide TailSide
    {
        get => (HudTailSide)GetValue(TailSideProperty);
        set => SetValue(TailSideProperty, value);
    }

    public double TailSize
    {
        get => (double)GetValue(TailSizeProperty);
        set => SetValue(TailSizeProperty, value);
    }

    public double TailOffsetRatio
    {
        get => (double)GetValue(TailOffsetRatioProperty);
        set => SetValue(TailOffsetRatioProperty, value);
    }

    public bool IsMainframeShell
    {
        get => (bool)GetValue(IsMainframeShellProperty);
        set => SetValue(IsMainframeShellProperty, value);
    }

    public System.Windows.Media.Brush? LeftSpineBrush
    {
        get => (System.Windows.Media.Brush?)GetValue(LeftSpineBrushProperty);
        set => SetValue(LeftSpineBrushProperty, value);
    }

    private Thickness GetTailReserve()
    {
        double t = TailSide == HudTailSide.None ? 0.0 : Math.Max(0.0, TailSize);
        return TailSide switch
        {
            HudTailSide.BottomRight or HudTailSide.BottomLeft => new Thickness(0, 0, 0, t),
            HudTailSide.Top => new Thickness(0, t, 0, 0),
            HudTailSide.Left => new Thickness(t, 0, 0, 0),
            HudTailSide.Right => new Thickness(0, 0, t, 0),
            _ => new Thickness(0),
        };
    }

    private double ResolveCut(double specific, double fallback, double maxCut)
    {
        double raw = double.IsNaN(specific) ? fallback : specific;
        return Math.Clamp(raw, 0.0, maxCut);
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size constraint)
    {
        var pad = Padding;
        var tail = GetTailReserve();
        double spineL = LeftSpineBrush is not null ? 8.0 : 0.0;
        double off = OffsetBrush is not null ? Math.Max(0.0, OffsetDepth) : 0.0;
        double bt = Math.Max(0.0, BorderThickness);

        double extraW = pad.Left + pad.Right + tail.Left + spineL + tail.Right + off + bt * 2.0;
        double extraH = pad.Top + pad.Bottom + tail.Top + tail.Bottom + off + bt * 2.0;

        if (Child is null)
        {
            return new System.Windows.Size(extraW, extraH);
        }

        var childAvail = new System.Windows.Size(
            Math.Max(0.0, constraint.Width - extraW),
            Math.Max(0.0, constraint.Height - extraH));
        Child.Measure(childAvail);
        var desired = Child.DesiredSize;
        return new System.Windows.Size(desired.Width + extraW, desired.Height + extraH);
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size arrangeSize)
    {
        var pad = Padding;
        var tail = GetTailReserve();
        double spineL = LeftSpineBrush is not null ? 8.0 : 0.0;
        double off = OffsetBrush is not null ? Math.Max(0.0, OffsetDepth) : 0.0;
        double bt = Math.Max(0.0, BorderThickness);

        if (Child is not null)
        {
            double x = tail.Left + spineL + bt + pad.Left;
            double y = tail.Top + bt + pad.Top;
            double w = Math.Max(0.0, arrangeSize.Width - tail.Left - spineL - tail.Right - off - bt * 2.0 - pad.Left - pad.Right);
            double h = Math.Max(0.0, arrangeSize.Height - tail.Top - tail.Bottom - off - bt * 2.0 - pad.Top - pad.Bottom);
            Child.Arrange(new Rect(x, y, w, h));

            // Clip child cleanly inside the chamfered hull so nothing ever bleeds out.
            double bodyW = Math.Max(0.0, arrangeSize.Width - tail.Left - spineL - tail.Right - off);
            double bodyH = Math.Max(0.0, arrangeSize.Height - tail.Top - tail.Bottom - off);
            if (bodyW > 2.0 && bodyH > 2.0)
            {
                var clipRect = new Rect(-pad.Left, -pad.Top, Math.Max(0.0, bodyW - bt * 2.0), Math.Max(0.0, bodyH - bt * 2.0));
                Child.Clip = BuildHullGeometry(clipRect, includeTail: false, includeNotch: HasTopNotch);
            }
            else
            {
                Child.Clip = null;
            }
        }

        return arrangeSize;
    }

    private StreamGeometry BuildHullGeometry(Rect r, bool includeTail, bool includeNotch)
    {
        double w = r.Width;
        double h = r.Height;
        double maxCut = Math.Max(0.0, Math.Min(w, h) * 0.45);
        double tl = ResolveCut(TopLeftCut, CornerCut, maxCut);
        double tr = ResolveCut(TopRightCut, CornerCut, maxCut);
        double br = ResolveCut(BottomRightCut, CornerCut, maxCut);
        double bl = ResolveCut(BottomLeftCut, CornerCut, maxCut);

        double left = r.Left;
        double top = r.Top;
        double right = r.Right;
        double bottom = r.Bottom;
        double t = includeTail && TailSide != HudTailSide.None ? Math.Max(0.0, TailSize) : 0.0;

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            if (IsMainframeShell && w > 220.0 && h > 140.0)
            {
                double notchSpan = Math.Min(164.0, w * 0.28);
                double notchDrop = Math.Min(12.0, h * 0.03);
                double sideRatioMf = double.IsFinite(TailOffsetRatio) ? Math.Clamp(TailOffsetRatio, 0.18, 0.82) : 0.56;

                ctx.BeginFigure(new System.Windows.Point(left + tl, top), true, true);
                ctx.LineTo(new System.Windows.Point(right - notchSpan, top), true, true);
                ctx.LineTo(new System.Windows.Point(right - notchSpan + notchDrop, top + notchDrop), true, true);
                ctx.LineTo(new System.Windows.Point(right - tr, top + notchDrop), true, true);
                if (tr > 0) ctx.LineTo(new System.Windows.Point(right, top + notchDrop + tr), true, true);

                if (includeTail && TailSide == HudTailSide.Right && h > 64.0 && t > 1.0)
                {
                    double cy = top + Math.Clamp(h * sideRatioMf, 32.0, h - 32.0);
                    ctx.LineTo(new System.Windows.Point(right, cy - t * 0.78), true, true);
                    ctx.LineTo(new System.Windows.Point(right + t, cy), true, true);
                    ctx.LineTo(new System.Windows.Point(right, cy + t * 0.78), true, true);
                }

                ctx.LineTo(new System.Windows.Point(right, bottom - br), true, true);
                if (br > 0) ctx.LineTo(new System.Windows.Point(right - br, bottom), true, true);

                ctx.LineTo(new System.Windows.Point(left + notchSpan, bottom), true, true);
                ctx.LineTo(new System.Windows.Point(left + notchSpan - notchDrop, bottom - notchDrop), true, true);
                ctx.LineTo(new System.Windows.Point(left + bl, bottom - notchDrop), true, true);
                if (bl > 0) ctx.LineTo(new System.Windows.Point(left, bottom - notchDrop - bl), true, true);

                if (includeTail && TailSide == HudTailSide.Left && h > 64.0 && t > 1.0)
                {
                    double cy = top + Math.Clamp(h * sideRatioMf, 32.0, h - 32.0);
                    ctx.LineTo(new System.Windows.Point(left, cy + t * 0.78), true, true);
                    ctx.LineTo(new System.Windows.Point(left - t, cy), true, true);
                    ctx.LineTo(new System.Windows.Point(left, cy - t * 0.78), true, true);
                }

                ctx.LineTo(new System.Windows.Point(left, top + tl), true, true);
                geom.Freeze();
                return geom;
            }

            // Start at top-left chamfer end
            ctx.BeginFigure(new System.Windows.Point(left + tl, top), true, true);

            // Top edge (optional tail or cyberpunk notch)
            if (includeTail && TailSide == HudTailSide.Top && w > 80.0 && t > 1.0)
            {
                double cx = left + w * 0.5;
                ctx.LineTo(new System.Windows.Point(cx - t * 0.85, top), true, true);
                ctx.LineTo(new System.Windows.Point(cx, top - t), true, true);
                ctx.LineTo(new System.Windows.Point(cx + t * 0.85, top), true, true);
            }
            else if (includeNotch && w > 140.0)
            {
                double nx = left + w * 0.60;
                double outerHalf = 11.0;
                double innerHalf = 6.0;
                double nd = 3.5;
                ctx.LineTo(new System.Windows.Point(nx - outerHalf, top), true, true);
                ctx.LineTo(new System.Windows.Point(nx - innerHalf, top + nd), true, true);
                ctx.LineTo(new System.Windows.Point(nx + innerHalf, top + nd), true, true);
                ctx.LineTo(new System.Windows.Point(nx + outerHalf, top), true, true);
            }

            ctx.LineTo(new System.Windows.Point(right - tr, top), true, true);
            if (tr > 0) ctx.LineTo(new System.Windows.Point(right, top + tr), true, true);

            double sideRatio = double.IsFinite(TailOffsetRatio) ? Math.Clamp(TailOffsetRatio, 0.15, 0.85) : 0.42;

            // Right edge (optional tail)
            if (includeTail && TailSide == HudTailSide.Right && h > 54.0 && t > 1.0)
            {
                double cy = top + Math.Clamp(h * sideRatio, 24.0, h - 24.0);
                ctx.LineTo(new System.Windows.Point(right, cy - t * 0.72), true, true);
                ctx.LineTo(new System.Windows.Point(right + t, cy), true, true);
                ctx.LineTo(new System.Windows.Point(right, cy + t * 0.72), true, true);
            }

            ctx.LineTo(new System.Windows.Point(right, bottom - br), true, true);
            if (br > 0) ctx.LineTo(new System.Windows.Point(right - br, bottom), true, true);

            // Bottom edge (optional tail)
            if (includeTail && TailSide == HudTailSide.BottomRight && w > 90.0 && t > 1.0)
            {
                double tx = right - Math.Max(br + 26.0, w * 0.22);
                ctx.LineTo(new System.Windows.Point(tx + t * 0.85, bottom), true, true);
                ctx.LineTo(new System.Windows.Point(tx + t * 0.15, bottom + t), true, true);
                ctx.LineTo(new System.Windows.Point(tx - t * 0.65, bottom), true, true);
            }
            else if (includeTail && TailSide == HudTailSide.BottomLeft && w > 90.0 && t > 1.0)
            {
                double tx = left + Math.Max(bl + 26.0, w * 0.22);
                ctx.LineTo(new System.Windows.Point(tx + t * 0.65, bottom), true, true);
                ctx.LineTo(new System.Windows.Point(tx - t * 0.15, bottom + t), true, true);
                ctx.LineTo(new System.Windows.Point(tx - t * 0.85, bottom), true, true);
            }

            ctx.LineTo(new System.Windows.Point(left + bl, bottom), true, true);
            if (bl > 0) ctx.LineTo(new System.Windows.Point(left, bottom - bl), true, true);

            // Left edge (optional tail)
            if (includeTail && TailSide == HudTailSide.Left && h > 54.0 && t > 1.0)
            {
                double cy = top + Math.Clamp(h * sideRatio, 24.0, h - 24.0);
                ctx.LineTo(new System.Windows.Point(left, cy + t * 0.72), true, true);
                ctx.LineTo(new System.Windows.Point(left - t, cy), true, true);
                ctx.LineTo(new System.Windows.Point(left, cy - t * 0.72), true, true);
            }

            ctx.LineTo(new System.Windows.Point(left, top + tl), true, true);
        }

        geom.Freeze();
        return geom;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 1.0 || h <= 1.0) return;

        var tail = GetTailReserve();
        double spineL = LeftSpineBrush is not null ? 8.0 : 0.0;
        double off = OffsetBrush is not null ? Math.Max(0.0, OffsetDepth) : 0.0;
        double bt = Math.Max(0.0, BorderThickness);
        double half = bt * 0.5;

        double bodyW = Math.Max(0.0, w - tail.Left - spineL - tail.Right - off);
        double bodyH = Math.Max(0.0, h - tail.Top - tail.Bottom - off);
        if (bodyW <= 1.0 || bodyH <= 1.0) return;

        var bodyRect = new Rect(tail.Left + spineL + half, tail.Top + half, Math.Max(0.0, bodyW - bt), Math.Max(0.0, bodyH - bt));

        // 1. Optional solid neon cyberpunk offset backing (bottom-right hard edge)
        if (OffsetBrush is not null && off > 0.1)
        {
            var offsetRect = new Rect(bodyRect.Left + off, bodyRect.Top + off, bodyRect.Width, bodyRect.Height);
            var offsetGeom = BuildHullGeometry(offsetRect, includeTail: true, includeNotch: HasTopNotch);
            dc.DrawGeometry(OffsetBrush, null, offsetGeom);
        }

        // 2. Main chamfered hull fill + crisp border stroke
        var mainGeom = BuildHullGeometry(bodyRect, includeTail: true, includeNotch: HasTopNotch);
        System.Windows.Media.Pen? pen = null;
        if (BorderBrush is not null && bt > 0.0)
        {
            pen = new System.Windows.Media.Pen(BorderBrush, bt)
            {
                LineJoin = PenLineJoin.Miter,
                MiterLimit = 2.0,
            };
            pen.Freeze();
        }

        dc.DrawGeometry(Background, pen, mainGeom);

        // 3. Optional crimson left tech spine (Mainframe / HUD v2 signature rail)
        if (LeftSpineBrush is not null && bodyRect.Height > 60.0)
        {
            double spineW = 3.5;
            double sx = Math.Max(0.5, bodyRect.Left - 6.5);
            double topY = bodyRect.Top + 14.0;
            double botY = bodyRect.Bottom - (IsMainframeShell ? 24.0 : 14.0);
            if (botY > topY + 20.0)
            {
                var spine = new StreamGeometry();
                using (var sctx = spine.Open())
                {
                    sctx.BeginFigure(new System.Windows.Point(sx, topY + 10.0), true, true);
                    sctx.LineTo(new System.Windows.Point(sx + spineW, topY), true, true);
                    sctx.LineTo(new System.Windows.Point(sx + spineW, botY - 10.0), true, true);
                    sctx.LineTo(new System.Windows.Point(sx, botY), true, true);
                }
                spine.Freeze();
                dc.DrawGeometry(LeftSpineBrush, null, spine);
            }
        }
    }
}
