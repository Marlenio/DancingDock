using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DancingDock.Rendering;

namespace DancingDock.Views;

/// <summary>
/// Paints the dockbar background shape. The element stretches over the whole
/// dock window and draws the vector geometries produced by
/// <see cref="ShapeGeometryBuilder"/> in window coordinates, so the shape
/// follows the adaptive bar rectangle and the magnified icon spans every frame
/// (spec §5) without any ScaleTransform.
/// </summary>
public class ShapeSurface : FrameworkElement
{
    private ShapeDrawing? _drawing;
    private DropShadowEffect? _shadow;

    /// <summary>
    /// Replaces the current drawing and repaints. Null hides the surface.
    /// Called from the dock's bar refresh path (rest and per animation frame).
    /// </summary>
    public void SetDrawing(ShapeDrawing? drawing)
    {
        _drawing = drawing;

        // Soft shadow under the surface (spec §6 "intensità dell'ombra").
        if (drawing != null && drawing.ShadowOpacity > 0.01)
        {
            // Reuse a single effect instance: the adaptive bar calls this every
            // animation frame, and allocating a fresh DropShadowEffect each time
            // churns the render thread (an effect maps to a shader pass that WPF
            // re-creates whenever the Effect property is replaced).
            _shadow ??= new DropShadowEffect { ShadowDepth = 2, Direction = 270 };
            _shadow.Color = drawing.ShadowColor;
            _shadow.BlurRadius = drawing.ShadowBlur;
            _shadow.Opacity = drawing.ShadowOpacity;
            Effect = _shadow;
        }
        else
        {
            Effect = null;
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var drawing = _drawing;
        if (drawing == null) return;

        foreach (var layer in drawing.Layers)
        {
            Pen? pen = null;
            if (layer.Border != null && layer.BorderThickness > 0)
                pen = new Pen(layer.Border, layer.BorderThickness);
            dc.DrawGeometry(layer.Fill, pen, layer.Geometry);
        }
    }
}