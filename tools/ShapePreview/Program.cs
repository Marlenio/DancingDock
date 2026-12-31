using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DancingDock.Models;
using DancingDock.Rendering;
using DancingDock.Themes;

namespace ShapePreview;

/// <summary>
/// Standalone harness: renders every dockbar background shape (using the real
/// ShapeGeometryBuilder) into a single PNG grid so the geometry can be
/// inspected without opening the dock. Run with an output path argument.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "shapes.png";

        var shapes = new[]
        {
            DockShape.Classic, DockShape.Capsule,
            DockShape.FloatingPlate, DockShape.IndividualPods, DockShape.Chamfered,
            DockShape.FloatingIcons,
        };

        // Two themes to prove shape/theme independence: a light glass and a dark one.
        var themes = new[] { ThemeLibrary.GetTheme("Aero Glass", Array.Empty<DockTheme>()),
                             ThemeLibrary.GetTheme("Dark Glass", Array.Empty<DockTheme>()) };

        const int cellW = 240, cellH = 120, labelH = 26, pad = 16;
        int cols = themes.Length;
        int rows = shapes.Length;
        int width = cols * cellW + (cols + 1) * pad;
        int height = rows * (cellH + labelH) + (rows + 1) * pad + 40;

        var theme = themes[0];
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            // Background + title.
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x28)), null,
                new Rect(0, 0, width, height));
            var titleFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var title = new FormattedText("DancingDock — geometric shapes (theme: " + theme.DisplayName + ")",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                titleFont, 18, Brushes.White, 1.0);
            dc.DrawText(title, new Point(pad, 10));

            double y = 40;
            foreach (var shape in shapes)
            {
                double x = pad;
                foreach (var th in themes)
                {
                    DrawShapeCell(dc, shape, th, x, y, cellW, cellH);
                    x += cellW + pad;
                }
                y += cellH + labelH + pad;
            }
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        string fullOutPath = Path.GetFullPath(outPath);
        string? parentDirectory = Path.GetDirectoryName(fullOutPath);
        if (!string.IsNullOrEmpty(parentDirectory)) Directory.CreateDirectory(parentDirectory);
        using var fs = File.Create(fullOutPath);
        encoder.Save(fs);

        Console.WriteLine("Wrote " + fullOutPath);
        return 0;
    }

    private static void DrawShapeCell(DrawingContext dc, DockShape shape, DockTheme theme,
        double x, double y, double w, double h)
    {
        // Cell frame.
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x31, 0x3A)),
            new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x42, 0x4D)), 1),
            new Rect(x, y, w, h), 8, 8);

        // A representative dock: bar rect hugging a row of icons, band span, slot spans.
        double barLeft = x + 20, barWidth = w - 40;
        double bandTop = y + 30, bandBottom = y + 30 + 40; // 40px icon band
        var rect = new BarGeometryCalculator.BarRect(barLeft, bandTop, barWidth, bandBottom - bandTop);
        var spans = new List<(double, double)>();
        int n = 4;
        double slotW = barWidth / n;
        for (int i = 0; i < n; i++)
            spans.Add((barLeft + i * slotW + 4, barLeft + (i + 1) * slotW - 4));

        var drawing = ShapeGeometryBuilder.Build(new ShapeGeometryBuilder.BuildInput
        {
            Shape = shape,
            Params = new DockShapeSettings(),
            Rect = rect,
            SlotSpans = spans,
            BandCrossStart = bandTop,
            BandCrossEnd = bandBottom,
            IsHorizontal = true,
            Theme = theme,
        });

        // Clip to the cell so surfaces that extend below the band stay inside.
        dc.PushClip(new RectangleGeometry(new Rect(x + 1, y + 1, w - 2, h - 2)));

        // Paint the shape layers first (the dock draws the surface BEHIND the
        // icons), same as ShapeSurface.OnRender.
        foreach (var layer in drawing.Layers)
        {
            Pen? pen = null;
            if (layer.Border != null && layer.BorderThickness > 0)
                pen = new Pen(layer.Border, layer.BorderThickness);
            dc.DrawGeometry(layer.Fill, pen, layer.Geometry);
        }

        // Fake icons (rounded squares) on top, so the "resting on the surface"
        // reads clearly.
        foreach (var (s, e) in spans)
        {
            double iw = e - s;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x9A, 0xB4, 0xC8)),
                null, new Rect(s, bandTop + 4, iw, 32), 6, 6);
        }

        dc.Pop();

        // Shape name.
        var font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var name = DockShapeSettings.LocalizationKey(shape).Replace("Shape_", "");
        var text = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, font, 12, new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE6)), 1.0);
        dc.DrawText(text, new Point(x + 8, y + h - 20));
    }
}