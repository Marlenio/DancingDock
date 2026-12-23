using System.Windows;
using System.Windows.Media;
using DancingDock.Models;
using DancingDock.Views;

namespace DancingDock.Rendering;

/// <summary>
/// One painted layer of a shape: a vector geometry with an optional fill and
/// border. All geometries are produced at runtime from parameters (spec §4:
/// no static images), in window (DIP) coordinates.
/// </summary>
public sealed class ShapeLayer
{
    public Geometry Geometry { get; set; } = Geometry.Empty;
    public Brush? Fill { get; set; }
    public Brush? Border { get; set; }
    public double BorderThickness { get; set; }
}

/// <summary>
/// The complete drawing of one background shape: the main surface layers plus
/// the per-slot pod geometries (Individual Pods) and the shadow settings.
/// </summary>
public sealed class ShapeDrawing
{
    public List<ShapeLayer> Layers { get; } = new();
    public List<Geometry> PodGeometries { get; } = new();
    public double ShadowOpacity { get; set; }
    public double ShadowBlur { get; set; } = 12;
    public Color ShadowColor { get; set; } = Colors.Black;
}

/// <summary>
/// Builds the vector geometry of every dockbar background shape from
/// parameters (spec §4). Pure computation on WPF geometry types, so it can be
/// unit-tested without a window. The geometries adapt to the dock width, the
/// number of elements and their magnified spans (§5): the caller passes the
/// per-frame bar rectangle and the rendered axis span of every slot.
/// </summary>
public static class ShapeGeometryBuilder
{
    /// <summary>Per-frame inputs of the geometry build.</summary>
    public sealed class BuildInput
    {
        /// <summary>The shape to build.</summary>
        public DockShape Shape;
        /// <summary>Shape parameters (corner radius, depth, ...).</summary>
        public DockShapeSettings Params = new();
        /// <summary>The adaptive bar rectangle hugging the icons (window coords).</summary>
        public BarGeometryCalculator.BarRect Rect;
        /// <summary>Rendered along-axis span of every slot (window coords).</summary>
        public IReadOnlyList<(double Start, double End)> SlotSpans = Array.Empty<(double, double)>();
        /// <summary>Cross-axis span of the icon content band at rest (window coords).</summary>
        public double BandCrossStart;
        public double BandCrossEnd;
        /// <summary>True for top/bottom docks (the dock axis is horizontal).</summary>
        public bool IsHorizontal = true;
        /// <summary>The active colour theme (fills, borders, shadow, glow).</summary>
        public DockTheme Theme = new();
        /// <summary>
        /// Corner radius override from the settings (Adaptive background section).
        /// Wins over the theme value for the Classic shape; null = theme value.
        /// </summary>
        public double? CornerRadiusOverride;
    }

    /// <summary>
    /// Builds the drawing for the given input. Returns an empty drawing for
    /// <see cref="DockShape.FloatingIcons"/> (no common background, §2).
    /// </summary>
    public static ShapeDrawing Build(BuildInput input)
    {
        var drawing = new ShapeDrawing
        {
            ShadowOpacity = Math.Clamp(input.Params.ShadowIntensity, 0, 1),
            ShadowBlur = Math.Max(1, input.Theme.ShadowBlur),
            ShadowColor = IconVisual.ParseColor(input.Theme.ShadowColor),
        };

        if (input.Shape == DockShape.FloatingIcons) return drawing;

        var theme = input.Theme;
        var p = input.Params;
        double opacity = Math.Clamp(p.Opacity, 0.05, 1);

        // Fill: the theme bar colour, scaled by the shape opacity parameter.
        // Themes without a visible bar still carry a sensible BarColor, so any
        // shape can be combined with any theme (§3).
        Color barColor = IconVisual.ParseColor(theme.BarColor);
        var fill = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Round(barColor.A * opacity), barColor.R, barColor.G, barColor.B));

        Color borderColor = IconVisual.ParseColor(theme.BorderColor);
        Brush? border = theme.BorderThickness > 0 && borderColor.A > 0
            ? new SolidColorBrush(Color.FromArgb(
                (byte)Math.Round(borderColor.A * opacity), borderColor.R, borderColor.G, borderColor.B))
            : null;
        double borderThickness = Math.Max(0, theme.BorderThickness);

        switch (input.Shape)
        {
            case DockShape.Classic:
            {
                double radius = input.CornerRadiusOverride ?? theme.BarCornerRadius;
                drawing.Layers.Add(new ShapeLayer
                {
                    Geometry = RoundedRect(input.Rect, radius),
                    Fill = fill,
                    Border = border,
                    BorderThickness = borderThickness,
                });
                break;
            }
            case DockShape.Capsule:
            {
                // Semicircular ends: the radius is half the smaller side.
                double radius = Math.Min(input.Rect.Width, input.Rect.Height) / 2.0;
                drawing.Layers.Add(new ShapeLayer
                {
                    Geometry = RoundedRect(input.Rect, radius),
                    Fill = fill,
                    Border = border,
                    BorderThickness = borderThickness,
                });
                break;
            }
            case DockShape.Chamfered:
            {
                double c = Math.Min(p.ChamferWidth, Math.Min(input.Rect.Width, input.Rect.Height) / 2.0);
                drawing.Layers.Add(new ShapeLayer
                {
                    Geometry = ChamferedRect(input.Rect, c),
                    Fill = fill,
                    Border = border,
                    BorderThickness = borderThickness,
                });
                break;
            }
            case DockShape.FloatingPlate:
            {
                double height = p.BackgroundHeight > 0 ? p.BackgroundHeight : 12;
                var rect = SurfaceRect(input, height);
                drawing.Layers.Add(new ShapeLayer
                {
                    Geometry = RoundedRect(rect, Math.Min(height / 2.0, 8)),
                    Fill = fill,
                    Border = border,
                    BorderThickness = borderThickness,
                });
                break;
            }
            case DockShape.IndividualPods:
            {
                AddIndividualPods(drawing, input, fill, border, borderThickness);
                break;
            }
        }

        return drawing;
    }

    /// <summary>
    /// The rectangle of a surface that rests under the icon band (Floating
    /// Plate, Individual Pods): starts at the band bottom plus the configured
    /// icon-to-base distance, spans the full bar width and the given height.
    /// </summary>
    private static BarGeometryCalculator.BarRect SurfaceRect(BuildInput input, double height)
    {
        double top = input.BandCrossEnd + Math.Max(0, input.Params.IconBaseDistance);
        if (input.IsHorizontal)
            return new BarGeometryCalculator.BarRect(input.Rect.Left, top, input.Rect.Width, height);
        // Vertical dock: the cross axis is horizontal, so the surface sits to the
        // inner side of the icon band (BarRect.Left is the cross coordinate).
        return new BarGeometryCalculator.BarRect(top, input.Rect.Top, height, input.Rect.Height);
    }

    private static void AddIndividualPods(
        ShapeDrawing drawing, BuildInput input, Brush fill, Brush? border, double borderThickness)
    {
        var p = input.Params;
        double podHeight = p.BackgroundHeight > 0 ? p.BackgroundHeight : 10;
        double top = input.BandCrossEnd + Math.Max(0, p.IconBaseDistance);
        double gap = Math.Max(0, p.PodSpacing) / 2.0;
        double radius = Math.Min(p.CornerRadius, podHeight / 2.0);

        foreach (var (start, end) in input.SlotSpans)
        {
            // Each pod hugs its own slot and grows/shrinks with it (§5).
            double a = start + gap;
            double b = end - gap;
            if (b - a <= 1) continue;

            var rect = input.IsHorizontal
                ? new BarGeometryCalculator.BarRect(a, top, b - a, podHeight)
                : new BarGeometryCalculator.BarRect(top, a, podHeight, b - a);
            drawing.PodGeometries.Add(RoundedRect(rect, radius));
        }

        // Pods are painted as regular layers so the surface renderer stays simple.
        foreach (var pod in drawing.PodGeometries)
            drawing.Layers.Add(new ShapeLayer
            {
                Geometry = pod,
                Fill = fill,
                Border = border,
                BorderThickness = borderThickness,
            });
    }

    /// <summary>Rounded rectangle geometry, radius clamped to half the smaller side.</summary>
    public static Geometry RoundedRect(BarGeometryCalculator.BarRect rect, double radius)
    {
        double r = Math.Clamp(radius, 0, Math.Min(rect.Width, rect.Height) / 2.0);
        var geo = new RectangleGeometry(new Rect(rect.Left, rect.Top, rect.Width, rect.Height), r, r);
        geo.Freeze();
        return geo;
    }

    /// <summary>Rectangle with 45° chamfered corners of width <paramref name="c"/>.</summary>
    public static Geometry ChamferedRect(BarGeometryCalculator.BarRect rect, double c)
    {
        c = Math.Clamp(c, 0, Math.Min(rect.Width, rect.Height) / 2.0);
        double l = rect.Left, t = rect.Top, r = rect.Left + rect.Width, b = rect.Top + rect.Height;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(l + c, t), true, true);
            ctx.LineTo(new Point(r - c, t), true, false);
            ctx.LineTo(new Point(r, t + c), true, false);
            ctx.LineTo(new Point(r, b - c), true, false);
            ctx.LineTo(new Point(r - c, b), true, false);
            ctx.LineTo(new Point(l + c, b), true, false);
            ctx.LineTo(new Point(l, b - c), true, false);
            ctx.LineTo(new Point(l, t + c), true, false);
        }
        geo.Freeze();
        return geo;
    }
}