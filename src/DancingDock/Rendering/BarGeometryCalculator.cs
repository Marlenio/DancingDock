namespace DancingDock.Rendering;

/// <summary>
/// Pure geometry for the adaptive background bar. It computes, per frame, the
/// rectangle that hugs the union of the magnified icon bounds so the bar follows
/// the icons without any ScaleTransform (which would distort the corner radius
/// and the border). No WPF dependencies so it can be unit-tested.
/// </summary>
public static class BarGeometryCalculator
{
    /// <summary>An axis-aligned rectangle in window (DIP) coordinates.</summary>
    public readonly struct BarRect
    {
        public BarRect(double left, double top, double width, double height)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        public double Left { get; }
        public double Top { get; }
        public double Width { get; }
        public double Height { get; }
    }

    /// <summary>
    /// Rendered along-axis span of one slot. The layout position is solved so the
    /// rendered centre lands exactly on the engine centre for any scale origin, so
    /// the rendered extent is always <c>extent * scale</c>, centred on
    /// <paramref name="center"/>.
    /// </summary>
    public static (double Start, double End) AxisSpan(double center, double extent, double scale)
    {
        double half = extent * scale / 2.0;
        return (center - half, center + half);
    }

    /// <summary>
    /// Rendered cross-axis span of one slot. The element scales around its cross
    /// origin <paramref name="origin"/> (0 = start edge of the layout box, 1 = end
    /// edge), so the anchored side stays put and the element grows away from it.
    /// The rendered cross extent is always <c>extent * scale</c>.
    /// </summary>
    public static (double Start, double End) CrossSpan(double offset, double extent, double scale, double origin)
        => CrossBandSpan(offset, extent, extent, scale, origin);

    /// <summary>
    /// Rendered cross-axis span of a sub-band of the element. The band occupies
    /// <c>[offset, offset + bandHeight]</c> inside the element's layout box (whose
    /// full cross extent is <paramref name="fullExtent"/>) and scales together with
    /// the element around its cross origin <paramref name="origin"/>. Used to make
    /// the bar hug the visible icon pedestal (the content band) rather than the
    /// empty reflection/label space below it.
    /// </summary>
    public static (double Start, double End) CrossBandSpan(
        double offset, double bandHeight, double fullExtent, double scale, double origin)
    {
        double originCross = offset + fullExtent * origin;
        double start = originCross + (offset - originCross) * scale;
        double end = originCross + (offset + bandHeight - originCross) * scale;
        return (start, end);
    }

    /// <summary>
    /// Per-side padding around the content bounding box (spec §1: configurable
    /// PaddingLeft/Right/Top/Bottom). "Left/Top" are the start sides of the
    /// along-axis and cross-axis respectively.
    /// </summary>
    public readonly struct Padding
    {
        public Padding(double uniform)
            : this(uniform, uniform, uniform, uniform) { }

        public Padding(double start, double end, double crossStart, double crossEnd)
        {
            Start = start;
            End = end;
            CrossStart = crossStart;
            CrossEnd = crossEnd;
        }

        /// <summary>Padding before the content along the dock axis.</summary>
        public double Start { get; }
        /// <summary>Padding after the content along the dock axis.</summary>
        public double End { get; }
        /// <summary>Padding before the content across the dock axis.</summary>
        public double CrossStart { get; }
        /// <summary>Padding after the content across the dock axis.</summary>
        public double CrossEnd { get; }
    }

    /// <summary>
    /// Final bar rectangle: the union of the per-slot spans, grown by
    /// <paramref name="padding"/> and clamped to the window. In fixed-height mode
    /// the cross span is frozen to the rest union
    /// (<paramref name="restCrossStart"/>..<paramref name="restCrossEnd"/>) instead
    /// of following the magnified icons.
    /// </summary>
    public static BarRect Compute(
        IReadOnlyList<double> axisStarts,
        IReadOnlyList<double> axisEnds,
        IReadOnlyList<double> crossStarts,
        IReadOnlyList<double> crossEnds,
        double axisLength,
        double thickness,
        double padding,
        bool dynamicHeight,
        double restCrossStart,
        double restCrossEnd)
        => Compute(axisStarts, axisEnds, crossStarts, crossEnds, axisLength, thickness,
            new Padding(padding), dynamicHeight, restCrossStart, restCrossEnd);

    /// <summary>Per-side padding overload (spec §1).</summary>
    public static BarRect Compute(
        IReadOnlyList<double> axisStarts,
        IReadOnlyList<double> axisEnds,
        IReadOnlyList<double> crossStarts,
        IReadOnlyList<double> crossEnds,
        double axisLength,
        double thickness,
        Padding padding,
        bool dynamicHeight,
        double restCrossStart,
        double restCrossEnd)
    {
        if (axisStarts == null || axisStarts.Count == 0 || axisEnds == null || axisEnds.Count == 0)
            return new BarRect(0, 0, 0, 0);

        double axisLo = double.MaxValue, axisHi = double.MinValue;
        for (int i = 0; i < axisStarts.Count; i++)
        {
            if (axisStarts[i] < axisLo) axisLo = axisStarts[i];
            if (axisEnds[i] > axisHi) axisHi = axisEnds[i];
        }

        double crossLo, crossHi;
        if (dynamicHeight && crossStarts != null && crossStarts.Count > 0 && crossEnds != null)
        {
            crossLo = double.MaxValue;
            crossHi = double.MinValue;
            for (int i = 0; i < crossStarts.Count; i++)
            {
                if (crossStarts[i] < crossLo) crossLo = crossStarts[i];
                if (crossEnds[i] > crossHi) crossHi = crossEnds[i];
            }
        }
        else
        {
            crossLo = restCrossStart;
            crossHi = restCrossEnd;
        }

        double left = Math.Max(0, axisLo - padding.Start);
        double right = Math.Min(axisLength, axisHi + padding.End);
        double top = Math.Max(0, crossLo - padding.CrossStart);
        double bottom = Math.Min(thickness, crossHi + padding.CrossEnd);

        return new BarRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}