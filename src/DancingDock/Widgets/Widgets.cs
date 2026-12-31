using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using DancingDock.Interop;
using DancingDock.Localization;
using DancingDock.Models;
using DancingDock.Rendering;
using DancingDock.Services;
using DancingDock.Views;

namespace DancingDock.Widgets;

/// <summary>
/// Base class for dockbar widgets. Widgets are self-contained FrameworkElements
/// that redraw themselves on a configurable update interval. The architecture is
/// modular so new widgets (GPU, weather, ...) can be added without touching the dock.
/// </summary>
public abstract class WidgetVisual : FrameworkElement, IDockAnimatable
{
    protected double WidgetSize;
    private System.Windows.Threading.DispatcherTimer? _timer;

    public DockItem Item { get; }
    public int UpdateIntervalMs { get; set; } = 1000;

    private IconService? _iconService;
    private IconService? _subscribedIconService;
    private Action<DockItem>? _iconInvalidatedHandler;

    /// <summary>
    /// Rest extent along the dock axis. Horizontal docks use the drawing band;
    /// vertical docks use the complete height, including reflection and label.
    /// </summary>
    public double GetAxisExtent(bool horizontal)
    {
        if (horizontal) return WidgetSize;
        double labelHeight = Theme is { } theme && theme.LabelsVisible ? theme.LabelFontSize + 6 : 0;
        double calculated = WidgetSize + Math.Max(0, GetReflectionExtentBelowBand()) + labelHeight;
        double height = Height;
        if (double.IsNaN(height) || double.IsInfinity(height) || height <= 0)
            height = ActualHeight;
        if (double.IsNaN(height) || double.IsInfinity(height) || height <= 0)
            height = calculated;
        return Math.Max(height, calculated);
    }

    // Magnification: the dock engine drives CurrentScale and the window sets the
    // scale origin per edge (ScaleOriginForEdge), so a widget grows/shrinks on
    // mouse-over exactly like an app icon instead of staying at rest size.
    // The lift/swing transforms are the same ones the hover and launch effects
    // animate on icons (IDockAnimatable), in the same order as IconVisual.
    private readonly ScaleTransform _scaleTransform = new ScaleTransform(1, 1);
    private readonly TranslateTransform _liftTransform = new TranslateTransform(0, 0);
    private readonly RotateTransform _swingTransform = new RotateTransform(0);
    public double CurrentScale { get; set; } = 1.0;

    /// <summary>Lift in pixels along <see cref="LiftDirection"/> (effect animation).</summary>
    public double CurrentLift { get; set; }

    /// <summary>Glow strength 0..1; widgets have no glow border, so it becomes a soft halo.</summary>
    public double CurrentGlow { get; set; }

    /// <summary>Swing angle in degrees (effect animation).</summary>
    public double CurrentSwing { get; set; }

    /// <summary>Opacity multiplier for fade effects, on top of the per-widget opacity.</summary>
    public double CurrentOpacity { get; set; } = 1.0;

    /// <summary>Unit direction of the lift; the dock sets it per edge.</summary>
    public Point LiftDirection { get; set; } = new(0, -1);

    // Opacity the user set for this widget (spec §12.2); the fade effect multiplies it.
    private double _baseOpacity = 1.0;
    private DropShadowEffect? _glowEffect;

    protected WidgetVisual(DockItem item, double size)
    {
        Item = item;
        WidgetSize = size;
        Width = size;
        Height = size;
        RenderTransform = new TransformGroup { Children = { _scaleTransform, _liftTransform, _swingTransform } };
        // High-quality (Fant) image scaling so a large icon downscaled to the small
        // resting size stays smooth instead of showing jagged/broken edges.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Fant);
        // Safety net: if the widget leaves the visual tree without an explicit
        // StopTimer (a rebuild path, for instance), stop the polling timer so it
        // cannot leak and keep the widget, its bitmaps and its WMI/disk queries alive.
        Loaded += (_, _) => SubscribeIconInvalidation();
        Unloaded += (_, _) =>
        {
            StopTimer();
            UnsubscribeIconInvalidation();
        };
        RefreshAppearance();
    }

    /// <summary>
    /// Associates this widget with the icon service that owns the invalidation
    /// event. The factory can supply it without changing IconService itself.
    /// </summary>
    public void AttachIconService(IconService? iconService)
    {
        _iconService = iconService;
        SubscribeIconInvalidation();
    }

    private void SubscribeIconInvalidation()
    {
        if (!ReferenceEquals(_subscribedIconService, _iconService))
            UnsubscribeIconInvalidation();
        if (_iconService == null || _subscribedIconService != null) return;

        _subscribedIconService = _iconService;
        _iconInvalidatedHandler = OnIconInvalidated;
        _iconService.ItemInvalidated += _iconInvalidatedHandler;
    }

    private void UnsubscribeIconInvalidation()
    {
        if (_subscribedIconService != null && _iconInvalidatedHandler != null)
            _subscribedIconService.ItemInvalidated -= _iconInvalidatedHandler;
        _subscribedIconService = null;
        _iconInvalidatedHandler = null;
    }

    private void OnIconInvalidated(DockItem invalidated)
    {
        if (invalidated == null || Item == null || invalidated.Id != Item.Id) return;
        if (!Dispatcher.CheckAccess())
        {
            try { Dispatcher.BeginInvoke(new Action(() => OnIconInvalidated(invalidated))); }
            catch { /* dispatcher shutting down */ }
            return;
        }

        ClearCustomIconCaches();
        _reflectionBitmap = null;
        _contentBounds = null;
        InvalidateVisual();
    }

    /// <summary>Clears widget-specific custom icon bitmaps.</summary>
    protected virtual void ClearCustomIconCaches()
    {
        _customIconImage = null;
        _customIconLoadedFrom = null;
    }

    /// <summary>
    /// Applies the per-widget appearance stored on the config item: overall
    /// opacity (spec §12.2) and a repaint so colour changes show immediately.
    /// Called on construction and after the properties dialog closes.
    /// </summary>
    public void RefreshAppearance()
    {
        _baseOpacity = Math.Clamp(Item?.WidgetOpacity ?? 1.0, 0.1, 1.0);
        Opacity = _baseOpacity * Math.Clamp(CurrentOpacity, 0, 1);
        InvalidateVisual();
    }

    /// <summary>The active dock theme; drives the mirror reflection below the widget.</summary>
    public DockTheme? Theme { get; private set; }

    /// <summary>
    /// Shape-level reflection intensity multiplier (0..1, spec "Forme
    /// geometriche" §6). 1 = the theme's own reflection opacity.
    /// </summary>
    public double ReflectionIntensity { get; set; } = 1.0;

    /// <summary>
    /// Applies the active theme and repaints, so theme changes (reflection gap,
    /// width, opacity) show immediately — like the icon pedestals do.
    /// </summary>
    public void ApplyTheme(DockTheme theme)
    {
        Theme = theme;
        InvalidateVisual();
    }

    /// <summary>Sets the point (relative 0-1) the widget scales around.</summary>
    public void SetScaleOrigin(Point origin) => RenderTransformOrigin = origin;

    /// <summary>Applies the current magnification scale (kept for callers that only
    /// care about the engine scale; it is the same push the effects use).</summary>
    public void ApplyScale() => ApplyAnimationState();

    /// <summary>
    /// Pushes the animated state (engine scale plus the hover/launch effect values)
    /// onto the transforms. Same composition order as the icons: scale, lift, swing.
    /// </summary>
    public void ApplyAnimationState()
    {
        _scaleTransform.ScaleX = CurrentScale;
        _scaleTransform.ScaleY = CurrentScale;
        _liftTransform.X = CurrentLift * LiftDirection.X;
        _liftTransform.Y = CurrentLift * LiftDirection.Y;
        _swingTransform.Angle = CurrentSwing;
        Opacity = _baseOpacity * Math.Clamp(CurrentOpacity, 0, 1);

        // Icons own a glow border; a widget has none, so the same effect strength
        // reads as a soft accent halo around the drawing.
        if (CurrentGlow > 0.001)
        {
            _glowEffect ??= new DropShadowEffect
            {
                Color = Color.FromRgb(0x6F, 0xB8, 0xFF),
                BlurRadius = 24,
                ShadowDepth = 0,
                Opacity = 0
            };
            _glowEffect.Opacity = Math.Clamp(CurrentGlow, 0, 1) * 0.85;
            _glowEffect.BlurRadius = 12 + 20 * Math.Clamp(CurrentGlow, 0, 1);
            Effect = _glowEffect;
        }
        else if (Effect != null)
        {
            Effect = null;
        }
    }

    /// <summary>
    /// Resolves the user-selected accent color for this widget from its config entry
    /// (DockItem.WidgetColor). Returns null when no color is set, so callers fall
    /// back to their default palette.
    /// </summary>
    protected Color? ResolveAccentColor()
    {
        var text = Item?.WidgetColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    /// <summary>Accent brush for the user-selected color, or null when unset.</summary>
    protected Brush? ResolveAccentBrush()
    {
        var color = ResolveAccentColor();
        return color.HasValue ? Frozen(color.Value) : null;
    }

    public void StartTimer()
    {
        StopTimer();
        _timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(250, UpdateIntervalMs))
        };
        _timer.Tick += (_, _) => { Update(); RebuildReflectionBitmap(); InvalidateVisual(); };
        _timer.Start();
        Update();
    }

    public virtual void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    private bool _queryRunning;

    /// <summary>
    /// Runs a blocking system query off the UI thread and marshals the apply
    /// step back onto it, so slow providers (disk, network, shell) never
    /// freeze the dock. Single-flight: while a query is in flight, later
    /// ticks skip instead of piling up. The apply step runs on the UI thread
    /// and refreshes the reflection and the visual.
    /// </summary>
    protected void QueryAsync(Action backgroundQuery, Action applyOnUi)
    {
        if (_queryRunning) return;
        _queryRunning = true;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { backgroundQuery(); }
            catch { /* keep last values */ }
            finally
            {
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _queryRunning = false;
                        try { applyOnUi(); } catch { /* keep last values */ }
                        RebuildReflectionBitmap();
                        InvalidateVisual();
                    }));
                }
                catch { /* dispatcher is shutting down; the widget is going away */ }
            }
        });
    }

    /// <summary>Refresh internal data. Called on the UI thread.</summary>
    public virtual void Update() { }

    /// <summary>
    /// Live info line shown in the hover tooltip (user request: widgets report
    /// their current data in the tooltip, like the system widgets do). Null =
    /// no extra line; the tooltip then shows only the item name/description.
    /// </summary>
    public virtual string? GetTooltipInfo() => null;

    protected abstract void RenderWidget(DrawingContext dc);

    protected override void OnRender(DrawingContext dc)
    {
        try
        {
            RenderContent(dc);

            // Mirror reflection below the drawing area, like the icon reflection.
            DrawWidgetReflection(dc);
        }
        catch (Exception ex)
        {
            // A widget error must never crash the dock.
            Logger.Error($"Widget render error ({Item.Name}): {ex.Message}");
        }
    }

    /// <summary>
    /// Draws the widget's visible content (background + data/custom icon) into
    /// <paramref name="dc"/>. Extracted from OnRender so the reflection bitmap can
    /// reuse the exact same drawing without re-rendering the live element (which
    /// RenderTargetBitmap.Render cannot capture reliably).
    /// </summary>
    private void RenderContent(DrawingContext dc)
    {
        DrawWidgetBackground(dc);

        // Custom icon modes (spec §12.2): CustomIcon replaces the data drawing
        // with the user's icon; CustomWithOverlay keeps the data drawing and
        // stamps the icon in the bottom-right corner.
        var icon = ResolveCustomIconImage();
        var mode = Item?.WidgetIconMode ?? WidgetIconMode.Original;
        if (icon != null && mode == WidgetIconMode.CustomIcon)
        {
            DrawCustomIcon(dc, icon);
        }
        else
        {
            RenderWidget(dc);
            if (icon != null && mode == WidgetIconMode.CustomWithOverlay)
                DrawCustomIconOverlay(dc, icon);
        }
    }

    // Cached, vertically-flipped bitmap of the widget content. It is built
    // OUTSIDE the render pass (the content is drawn into an offscreen DrawingVisual,
    // since RenderTargetBitmap.Render cannot capture a live element) and refreshed
    // on every timer tick so the reflection tracks the live data.
    private RenderTargetBitmap? _reflectionBitmap;
    private bool _reflectionRebuildPending;
    private Rect? _contentBounds;

    /// <summary>
    /// Tight bounds of the widget's visible content inside its WidgetSize x
    /// WidgetSize drawing area. The mirror reflection hugs these bounds instead of
    /// the whole drawing area, so a widget whose content is smaller than its band
    /// (the digital clock's text block) gets a reflection that sits right under the
    /// content, at the same distance as the icons' reflections.
    /// </summary>
    protected virtual Rect GetContentBounds() => new(0, 0, WidgetSize, WidgetSize);

    /// <summary>
    /// How far the mirror reflection reaches below the widget's drawing band (DIP),
    /// measured from the band's bottom edge. It can be smaller than the band's own
    /// reflection height — even negative — when the content does not fill the band.
    /// The dock uses it to size the element box and the bar's reflection reserve.
    /// </summary>
    public double GetReflectionExtentBelowBand()
    {
        var theme = Theme;
        if (theme == null || !theme.ReflectionEnabled) return 0;
        var bounds = ContentBounds();
        double height = Math.Max(0, bounds.Height) * Math.Max(0, theme.ReflectionHeightRatio);
        return bounds.Bottom + Math.Max(0, theme.ReflectionGap) + height - WidgetSize;
    }

    /// <summary>Content bounds: the cached value from the last reflection rebuild.</summary>
    private Rect ContentBounds() => _contentBounds ?? GetContentBounds();

    /// <summary>
    /// Draws the mirror reflection below the widget: the cached, flipped content
    /// bitmap drawn in horizontal slices that fade out with distance — the same
    /// look as the icon reflection. It mirrors only the content bounds (not the
    /// whole drawing area) and sits <see cref="DockTheme.ReflectionGap"/> below
    /// them, so widgets whose content is smaller than their band are not left with
    /// a detached, oversized reflection.
    /// </summary>
    private void DrawWidgetReflection(DrawingContext dc)
    {
        var theme = Theme;
        if (theme == null || !theme.ReflectionEnabled) return;
        double gap = Math.Max(0, theme.ReflectionGap);
        double ratio = Math.Max(0, theme.ReflectionHeightRatio);

        var bounds = ContentBounds();
        double contentTop = Math.Clamp(bounds.Top, 0, WidgetSize);
        double contentBottom = Math.Clamp(bounds.Bottom, 0, WidgetSize);
        double contentHeight = contentBottom - contentTop;
        double bandHeight = contentHeight * ratio;
        if (bandHeight <= 0) return;
        double width = WidgetSize * Math.Max(0.1, theme.ReflectionWidthScale);

        // The bitmap is built outside the render pass; on the very first frame it
        // is not ready yet, so schedule the build and skip drawing this frame.
        var flipped = _reflectionBitmap;
        if (flipped == null)
        {
            ScheduleReflectionRebuild();
            return;
        }

        int size = flipped.PixelWidth;
        double k = size / Math.Max(1.0, WidgetSize);   // bitmap pixels per DIP
        // Rows of the flipped bitmap that hold the mirrored content: the bitmap is
        // the full drawing area mirrored as a whole, so the content's rows sit at
        // [size - contentBottom, size - contentTop] (already in mirror order).
        int srcTop = Math.Max(0, (int)Math.Round(size - contentBottom * k));
        int srcBottom = Math.Min(size, (int)Math.Round(size - contentTop * k));
        int srcHeight = Math.Max(1, srcBottom - srcTop);

        double top = contentBottom + gap;
        double left = (WidgetSize - width) / 2;
        const int slices = 12;
        double sliceH = bandHeight / slices;
        for (int i = 0; i < slices; i++)
        {
            double opacity = theme.ReflectionOpacity * Math.Clamp(ReflectionIntensity, 0, 1)
                * (1.0 - (double)i / slices);
            if (opacity <= 0.01) continue;
            int y0 = srcTop + i * srcHeight / slices;
            int y1 = srcTop + (i + 1) * srcHeight / slices;
            var src = new CroppedBitmap(flipped, new Int32Rect(0, y0, size, Math.Max(1, y1 - y0)));
            var dst = new Rect(left, top + i * sliceH, width, sliceH + 0.5);
            dc.PushOpacity(opacity);
            dc.DrawImage(src, dst);
            dc.Pop();
        }
    }

    /// <summary>
    /// Queues a reflection-bitmap rebuild for after the current render pass
    /// (RenderTargetBitmap.Render must not run inside OnRender).
    /// </summary>
    private void ScheduleReflectionRebuild()
    {
        if (_reflectionRebuildPending) return;
        _reflectionRebuildPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _reflectionRebuildPending = false;
            RebuildReflectionBitmap();
            InvalidateVisual();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Renders the widget content into an offscreen bitmap and stores a
    /// vertically-flipped copy for the reflection. The content is drawn directly
    /// into a DrawingVisual (RenderTargetBitmap.Render cannot capture a live
    /// element reliably), so this never touches the on-screen render pass. Called
    /// from the timer tick and after the first render.
    /// </summary>
    protected void RebuildReflectionBitmap()
    {
        // Nothing to mirror when the theme has no reflection: skip the two
        // offscreen renders (RenderTargetBitmap is the most expensive part of
        // every timer tick). DrawWidgetReflection re-schedules a build the moment
        // a theme with reflection is applied.
        if (Theme == null || !Theme.ReflectionEnabled)
        {
            _reflectionBitmap = null;
            return;
        }

        try
        {
            int px = Math.Max(1, (int)Math.Ceiling(WidgetSize));
            _contentBounds = GetContentBounds();

            // Draw the content into an offscreen visual, then rasterise it.
            var content = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(content, BitmapScalingMode.Fant);
            using (var cdc = content.RenderOpen())
            {
                RenderContent(cdc);
            }
            var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(content);
            bmp.Freeze();

            // Mirror it vertically once, so each horizontal slice below is already
            // in reflection orientation (top slice = bottom of the content).
            int size = bmp.PixelWidth;
            var flipped = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var fdc = visual.RenderOpen())
            {
                fdc.PushTransform(new ScaleTransform(1, -1, 0, size / 2.0));
                fdc.DrawImage(bmp, new Rect(0, 0, size, size));
            }
            flipped.Render(visual);
            flipped.Freeze();
            _reflectionBitmap = flipped;
        }
        catch (Exception ex)
        {
            Logger.Error($"Widget reflection bitmap failed ({Item.Name}): {ex.Message}");
        }
    }

    // Cached custom-icon bitmap, keyed by the path it was loaded from.
    private ImageSource? _customIconImage;
    private string? _customIconLoadedFrom;

    /// <summary>
    /// Loads (and caches) the widget's custom icon from <see cref="DockItem.CustomIconPath"/>.
    /// Returns null when no icon is set or the file cannot be read.
    /// </summary>
    private ImageSource? ResolveCustomIconImage()
    {
        var path = Item?.CustomIconPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _customIconImage = null;
            _customIconLoadedFrom = null;
            return null;
        }
        if (_customIconImage != null && _customIconLoadedFrom == path) return _customIconImage;
        _customIconImage = null;
        _customIconLoadedFrom = null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            _customIconImage = bmp;
            _customIconLoadedFrom = path;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Draws the custom icon centred, fitted to the widget (CustomIcon mode).</summary>
    private void DrawCustomIcon(DrawingContext dc, ImageSource icon)
    {
        double margin = WidgetSize * 0.12;
        double box = Math.Max(1, WidgetSize - 2 * margin);
        DrawIconFitted(dc, icon, new Rect(margin, margin, box, box));
    }

    /// <summary>Draws the custom icon small in the bottom-right corner (CustomWithOverlay mode).</summary>
    private void DrawCustomIconOverlay(DrawingContext dc, ImageSource icon)
    {
        double size = WidgetSize * 0.40;
        double margin = WidgetSize * 0.05;
        double x = WidgetSize - size - margin;
        double y = WidgetSize - size - margin;
        // A soft dark disc behind the icon keeps it legible over any widget content.
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x18, 0x20)), null,
            new Point(x + size / 2, y + size / 2), size / 2, size / 2);
        DrawIconFitted(dc, icon, new Rect(x, y, size, size));
    }

    /// <summary>Draws <paramref name="icon"/> inside <paramref name="box"/>, preserving aspect ratio.</summary>
    protected static void DrawIconFitted(DrawingContext dc, ImageSource icon, Rect box)
    {
        double iw = icon.Width, ih = icon.Height;
        Rect dest = box;
        if (!(double.IsInfinity(iw) || double.IsInfinity(ih) || iw <= 0 || ih <= 0))
        {
            double scale = Math.Min(box.Width / iw, box.Height / ih);
            double w = iw * scale, h = ih * scale;
            dest = new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        }
        dc.DrawImage(icon, dest);
    }

    /// <summary>
    /// Draws the shared circular gauge used by the CPU, RAM and disk widgets.
    /// Lives on the base class so every gauge widget can call it as an instance
    /// method and pick up the per-widget text/indicator colours.
    /// </summary>
    protected void DrawGauge(DrawingContext dc, double percent, string label, bool danger, double size, Color? accent = null)
    {
        // Centre the gauge inside the widget's drawing area so it lines up with the
        // app-icon pedestal (the dock anchors both elements to the same cross-axis
        // offset). The gauge keeps its 56px design size but is centred, not pinned
        // to the top-left corner.
        double gauge = Math.Max(16, Math.Min(56, size - 4));
        double m = (size - gauge) / 2;
        var rect = new Rect(m, m, gauge, gauge);
        double stroke = 6;
        var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        // Keep the radius positive even at very small icon sizes (fit-to-screen
        // can shrink the widgets well below the 56px design size); a negative
        // radius makes DrawEllipse/ArcTo throw every tick.
        double radius = Math.Max(1, rect.Width / 2 - stroke);

        // Track
        var trackPen = new Pen(TrackBrush, stroke);
        trackPen.Freeze();
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        // Value arc (270 degrees sweep starting at 135°). The figure must START on the
        // circle itself (at startAngle), not at the centre — otherwise the pen draws a
        // radius spoke from the middle instead of an arc that follows the ring.
        double sweep = 270 * Math.Clamp(percent, 0, 100) / 100.0;
        // Danger state honours the user's indicator colour when set (spec §12.2).
        var dangerColor = ResolveIndicatorColor() ?? Color.FromRgb(0xE0, 0x5A, 0x5A);
        var brush = danger
            ? Frozen(dangerColor)
            : (accent.HasValue ? Frozen(accent.Value) : AccentBrush);
        var pts = new StreamGeometry();
        using (var ctx = pts.Open())
        {
            double startAngle = 135;
            double endAngle = startAngle + sweep;
            ctx.BeginFigure(PointOnCircle(center, radius, startAngle), false, false);
            ctx.ArcTo(PointOnCircle(center, radius, endAngle), new Size(radius, radius),
                0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        pts.Freeze();
        var valuePen = new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        valuePen.Freeze();
        dc.DrawGeometry(null, valuePen, pts);

        // Percentage text — drawn with the same brush as the value arc, so the
        // widget's foreground colour also colours the readout (user request).
        var ft = new FormattedText($"{percent:0}%",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, brush, 1.0);
        // Identifier label (e.g. "CPU", "GPU 0", "C:\") stacked under the percentage
        // so the user can tell same-kind widgets apart at a glance. It shares the
        // value brush, so it always matches the gauge: the "Primo piano" colour the
        // user picked, the default accent when none is set, and the danger colour
        // when the gauge is in a warning state (user request).
        FormattedText? fl = string.IsNullOrWhiteSpace(label) ? null : new FormattedText(label,
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 8.5, brush, 1.0);
        const double gap = 1;
        double totalH = ft.Height + (fl?.Height ?? 0) + (fl != null ? gap : 0);
        double top = center.Y - totalH / 2;
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, top));
        if (fl != null)
            dc.DrawText(fl, new Point(center.X - fl.Width / 2, top + ft.Height + gap));
    }

    /// <summary>Point on a circle at the given radius and angle (degrees).</summary>
    protected static Point PointOnCircle(Point center, double radius, double degrees)
    {
        double rad = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }

    /// <summary>
    /// Draws the user-selected background (Properties → Background) as a rounded card
    /// behind the widget content. No-op when no background color is set, so widgets
    /// keep their transparent default look.
    /// </summary>
    private void DrawWidgetBackground(DrawingContext dc)
    {
        var text = Item?.WidgetBackgroundColor;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(text);
            double inset = 1.5;
            double radius = Math.Min(9, WidgetSize * 0.18);
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null,
                new Rect(inset, inset, WidgetSize - 2 * inset, WidgetSize - 2 * inset),
                radius, radius);
        }
        catch { /* ignore an invalid color string */ }
    }

    // Default palette. TextBrush is an instance property so a per-widget text
    // colour (DockItem.WidgetTextColor, spec §12.2) overrides it everywhere text
    // is drawn without touching each widget's render code.
    protected Brush TextBrush => ResolveBrush(Item?.WidgetTextColor, Color.FromRgb(0xE8, 0xEC, 0xF2));
    // Frozen, shared brushes: these were properties that allocated a fresh
    // SolidColorBrush on every render pass (every timer tick and animation frame).
    protected static readonly Brush AccentBrush = Freeze(Color.FromRgb(0x5A, 0xB8, 0x7C));
    protected static readonly Brush TrackBrush = Freeze(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // Small shared cache of frozen brushes keyed by colour, so per-frame colour
    // brushes (gauge arcs, accents) are allocated once and reused across widgets
    // and frames. Frozen brushes are immutable and safe to share.
    private static readonly Dictionary<Color, SolidColorBrush> _brushCache = new();
    protected static Brush Frozen(Color c)
    {
        if (!_brushCache.TryGetValue(c, out var b))
        {
            b = new SolidColorBrush(c);
            b.Freeze();
            _brushCache[c] = b;
        }
        return b;
    }

    /// <summary>Parses a hex colour string, falling back to <paramref name="fallback"/> when unset/invalid.</summary>
    protected static Color ResolveColor(string? text, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    private static Brush ResolveBrush(string? text, Color fallback)
        => Frozen(ResolveColor(text, fallback));

    /// <summary>
    /// The "indicator" colour (spec §12.2): used for warning/danger states such as
    /// a gauge running hot. Null when the user has not chosen one.
    /// </summary>
    protected Color? ResolveIndicatorColor()
    {
        var text = Item?.WidgetIndicatorColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    /// <summary>
    /// The "hand" colour (spec §12.2): the analogue clock hands. Null when unset,
    /// so the clock falls back to its default palette.
    /// </summary>
    protected Color? ResolveHandColor()
    {
        var text = Item?.WidgetHandColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    protected static string FormatBytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int u = 0;
        double v = bytes;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v:0.#} {units[u]}";
    }
}

public class CpuWidget : WidgetVisual
{
    private ulong _lastIdle, _lastKernel, _lastUser;
    private bool _initialized;
    private double _percent;

    public CpuWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return;
            ulong i = idle.ToInt64() >= 0 ? (ulong)idle.ToInt64() : 0;
            ulong k = kernel.ToInt64() >= 0 ? (ulong)kernel.ToInt64() : 0;
            ulong u = user.ToInt64() >= 0 ? (ulong)user.ToInt64() : 0;

            if (_initialized)
            {
                // A FILETIME counter can reset (or its Int64 form can be negative):
                // an unsigned subtraction would wrap to an astronomically large
                // delta and the gauge would show a meaningless value.
                ulong dIdle = i >= _lastIdle ? i - _lastIdle : 0;
                ulong dKernel = k >= _lastKernel ? k - _lastKernel : 0;
                ulong dUser = u >= _lastUser ? u - _lastUser : 0;
                ulong total = dKernel + dUser; // kernel time includes idle
                if (total > 0 && total >= dIdle)
                    _percent = 100.0 * (total - dIdle) / total;
            }
            _lastIdle = i; _lastKernel = k; _lastUser = u;
            _initialized = true;
        }
        catch { /* keep last value */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoCpu", (int)Math.Round(_percent), Environment.ProcessorCount);

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, "CPU", _percent >= 85, WidgetSize, ResolveAccentColor());
    }
}

public class RamWidget : WidgetVisual
{
    private double _percent;
    private ulong _totalPhys, _usedPhys;

    public RamWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (NativeMethods.GlobalMemoryStatusEx(ref status))
            {
                _percent = status.dwMemoryLoad;
                _totalPhys = status.ullTotalPhys;
                _usedPhys = status.ullTotalPhys - status.ullAvailPhys;
            }
        }
        catch { /* keep last */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoRam", (int)Math.Round(_percent),
            (_usedPhys / 1073741824.0).ToString("0.#"), (_totalPhys / 1073741824.0).ToString("0.#"));

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, "RAM", _percent >= 90, WidgetSize, ResolveAccentColor());
    }
}

public class DiskWidget : WidgetVisual
{
    private double _percent;
    private string _drive = "C";
    private long _totalBytes, _freeBytes;

    public DiskWidget(DockItem item, double size) : base(item, size) { }

    /// <summary>
    /// Fixed/removable drives that are ready, as drive letters (e.g. "C"). Used by the
    /// widget's right-click Disk menu so the user can pick which disk to monitor when
    /// more than one is present.
    /// </summary>
    public static IReadOnlyList<string> GetAvailableDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                try { if (d.IsReady) drives.Add(d.Name.TrimEnd('\\', ':')); }
                catch { /* drive not ready */ }
            }
        }
        catch { /* enumeration failed */ }
        return drives;
    }

    public override void Update()
    {
        // Prefer the user-selected drive (Disk menu); fall back to the system drive.
        string root = !string.IsNullOrWhiteSpace(Item.WidgetDisk)
            ? Item.WidgetDisk.TrimEnd('\\', ':') + ":\\"
            : (Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System)) ?? "C:\\");

        // DriveInfo on a slow or unreachable (network) drive can block for a
        // long time: query off the UI thread and apply the sample there.
        string? name = null; long total = 0, free = 0; bool ok = false;
        QueryAsync(
            () =>
            {
                var drive = new DriveInfo(root);
                total = drive.TotalSize;
                if (total > 0)
                {
                    free = drive.AvailableFreeSpace;
                    name = drive.Name.TrimEnd('\\', ':');
                    ok = true;
                }
            },
            () =>
            {
                if (!ok || name == null) return;
                _drive = name;
                _totalBytes = total;
                _freeBytes = free;
                _percent = 100.0 * (total - free) / total;
            });
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoDisk", _drive, (int)Math.Round(_percent),
            FormatBytes(_freeBytes), FormatBytes(_totalBytes));

    protected override void RenderWidget(DrawingContext dc)
    {
        // Label inside the ring identifies the monitored drive (e.g. "C:\").
        DrawGauge(dc, _percent, _drive + ":\\", _percent >= 90, WidgetSize, ResolveAccentColor());
    }
}

public class NetworkWidget : WidgetVisual
{
    private ulong _lastReceived, _lastSent;
    private bool _initialized;
    private long _lastTimestamp = Stopwatch.GetTimestamp();
    private double _downKbps, _upKbps;

    public NetworkWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        // GetAllNetworkInterfaces + GetIPStatistics can take tens of ms and
        // stall on disabled or VPN interfaces: sample off the UI thread and
        // compute the rate from the sample on it.
        ulong received = 0, sent = 0; bool ok = false;
        QueryAsync(
            () =>
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var stats = ni.GetIPStatistics();
                    received += (ulong)Math.Max(0, stats.BytesReceived);
                    sent += (ulong)Math.Max(0, stats.BytesSent);
                }
                ok = true;
            },
            () =>
            {
                if (ok) ApplyNetworkSample(received, sent);
            });
    }

    private void ApplyNetworkSample(ulong received, ulong sent)
    {
        try
        {
            long now = Stopwatch.GetTimestamp();
            double dt = MagnificationEngine.MonotonicElapsedSeconds(_lastTimestamp, now);
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            if (_initialized && dt > 0.05)
            {
                // The aggregate totals can drop (an interface going down or being
                // removed, or a counter reset): an unsigned subtraction would wrap
                // to ~1.8e19 and the widget would briefly show an absurd rate.
                ulong dRx = received >= _lastReceived ? received - _lastReceived : 0;
                ulong dTx = sent >= _lastSent ? sent - _lastSent : 0;
                _downKbps = dRx * 8.0 / dt / 1024.0;
                _upKbps = dTx * 8.0 / dt / 1024.0;
            }
            _lastReceived = received; _lastSent = sent;
            _lastTimestamp = now;
            _initialized = true;
        }
        catch { /* keep last */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoNet",
            FormatBytes(_upKbps * 1024 / 8), FormatBytes(_downKbps * 1024 / 8));

    protected override void RenderWidget(DrawingContext dc)
    {
        // Up arrow (green) and down arrow (blue) with rates. The two rows are
        // measured, then the whole cluster is centred in the drawing area on both
        // axes (user request) instead of being pinned to the top-left corner.
        var ci = System.Globalization.CultureInfo.CurrentCulture;
        var typeface = new Typeface("Segoe UI");
        var ftUp = new FormattedText(FormatBytes(_upKbps * 1024 / 8) + "/s",
            ci, FlowDirection.LeftToRight, typeface, 9, TextBrush, 1.0);
        var ftDown = new FormattedText(FormatBytes(_downKbps * 1024 / 8) + "/s",
            ci, FlowDirection.LeftToRight, typeface, 9, TextBrush, 1.0);

        const double arrowW = 12, arrowH = 10, gapArrowText = 4, rowGap = 4, rowH = 14;
        double textW = Math.Max(ftUp.Width, ftDown.Width);
        double clusterW = arrowW + gapArrowText + textW;
        double totalH = rowH * 2 + rowGap;
        double startX = (WidgetSize - clusterW) / 2;
        double startY = (WidgetSize - totalH) / 2;
        double arrowX = startX;
        double textX = startX + arrowW + gapArrowText;

        // Up row.
        double upTop = startY;
        double upArrowY = upTop + (rowH - arrowH) / 2;
        var up = new StreamGeometry();
        using (var c = up.Open())
        {
            c.BeginFigure(new Point(arrowX, upArrowY + arrowH), true, true);
            c.LineTo(new Point(arrowX + arrowW / 2, upArrowY), true, false);
            c.LineTo(new Point(arrowX + arrowW, upArrowY + arrowH), true, false);
        }
        up.Freeze();
        dc.DrawGeometry(ResolveAccentBrush() ?? AccentBrush, null, up);
        dc.DrawText(ftUp, new Point(textX, upTop + (rowH - ftUp.Height) / 2));

        // Down row.
        double downTop = startY + rowH + rowGap;
        double downArrowY = downTop + (rowH - arrowH) / 2;
        var down = new StreamGeometry();
        using (var c = down.Open())
        {
            c.BeginFigure(new Point(arrowX, downArrowY), true, true);
            c.LineTo(new Point(arrowX + arrowW / 2, downArrowY + arrowH), true, false);
            c.LineTo(new Point(arrowX + arrowW, downArrowY), true, false);
        }
        down.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x5A, 0x9C, 0xD8)), null, down);
        dc.DrawText(ftDown, new Point(textX, downTop + (rowH - ftDown.Height) / 2));
    }
}

public class ClockDigitalWidget : WidgetVisual
{
    public ClockDigitalWidget(DockItem item, double size) : base(item, size) { }

    public override string? GetTooltipInfo()
        => DateTime.Now.ToString("dddd, d MMMM yyyy HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>
    /// Builds the time + date text block (fonts, colours and the vertical position
    /// that centres it in the drawing area). Shared by the renderer and by
    /// <see cref="GetContentBounds"/> so the mirror reflection hugs the text block
    /// instead of the whole (larger) drawing band.
    /// </summary>
    private (FormattedText Time, FormattedText Date, double TopY, double TotalHeight) BuildTextBlock()
    {
        // Font sizes scale with the widget drawing area; kept modest so the clock
        // matches the footprint of the other widgets (user request). The time + date
        // block is centered as a whole.
        double timeFont = WidgetSize * 0.25;
        double dateFont = WidgetSize * 0.15;
        double gap = WidgetSize * 0.05;

        // The chosen colour (Properties > Colors) tints both the time and the date;
        // the date keeps a reduced alpha so the time stays the dominant element.
        Color baseColor = ResolveAccentColor() ?? Color.FromRgb(0xE8, 0xEC, 0xF2);
        Brush timeBrush = ResolveAccentBrush() ?? TextBrush;
        Brush dateBrush = new SolidColorBrush(Color.FromArgb(0xC0, baseColor.R, baseColor.G, baseColor.B));

        var ft = new FormattedText(DateTime.Now.ToString("HH:mm"),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), timeFont, timeBrush, 1.0);

        var ft2 = new FormattedText(DateTime.Now.ToString("dd MMM"),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), dateFont, dateBrush, 1.0);

        double totalH = ft.Height + gap + ft2.Height;
        // Vertically centre the time+date block inside the drawing area. The dock
        // centres the whole drawing band on the bar's cross centre, so centring the
        // block here makes the clock sit centred in the bar, like the icons.
        return (ft, ft2, (WidgetSize - totalH) / 2.0, totalH);
    }

    protected override void RenderWidget(DrawingContext dc)
    {
        var (ft, ft2, topY, _) = BuildTextBlock();
        dc.DrawText(ft, new Point((WidgetSize - ft.Width) / 2, topY));
        dc.DrawText(ft2, new Point((WidgetSize - ft2.Width) / 2, topY + ft.Height + WidgetSize * 0.05));
    }

    /// <summary>
    /// The reflection mirrors the visible content: the whole band when a user
    /// background card is drawn (so the solid card reflects as a solid card, like
    /// the other dock items), otherwise the centred time+date block.
    /// </summary>
    protected override Rect GetContentBounds()
    {
        if (!string.IsNullOrWhiteSpace(Item?.WidgetBackgroundColor))
            return new Rect(0, 0, WidgetSize, WidgetSize);
        var (_, _, topY, totalH) = BuildTextBlock();
        return new Rect(0, topY, WidgetSize, totalH);
    }
}

public class ClockAnalogWidget : WidgetVisual
{
    public ClockAnalogWidget(DockItem item, double size) : base(item, size) { }

    public override string? GetTooltipInfo()
        => DateTime.Now.ToString("dddd, d MMMM yyyy HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

    protected override void RenderWidget(DrawingContext dc)
    {
        double c = WidgetSize / 2;
        var center = new Point(c, c);
        double radius = c - 4;

        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0x10, 0x18, 0x20)),
            new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), 1.5),
            center, radius, radius);

        var now = DateTime.Now;
        var accent = ResolveAccentColor();
        // Hour/minute hands honour the user's hand colour (spec §12.2), then the
        // accent colour, then the default light grey.
        var hand = ResolveHandColor() ?? accent;
        DrawHand(dc, center, radius * 0.5, (now.Hour % 12) * 30 + now.Minute * 0.5, 3, hand);      // hour
        DrawHand(dc, center, radius * 0.7, now.Minute * 6, 2, hand);                               // minute
        DrawHand(dc, center, radius * 0.8, now.Second * 6, 1, Color.FromArgb(0xC0, 0xE0, 0x5A, 0x5A)); // second
    }

    private void DrawHand(DrawingContext dc, Point center, double length, double degrees, double thickness, Color? color = null)
    {
        var end = PointOnCircle(center, length, degrees - 90);
        dc.DrawLine(new Pen(new SolidColorBrush(color ?? Color.FromRgb(0xE8, 0xEC, 0xF2)), thickness)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, center, end);
    }
}

/// <summary>
/// GPU usage widget: overall graphics-adapter utilisation read from the Windows
/// GPU performance counters (WMI). The only utilisation counter Windows exposes
/// is per-process/per-engine (\GPU Engine\Utilization Percentage), so the value
/// shown for an adapter is its busiest engine's total load: per-process
/// utilisations are summed per engine, then the maximum across the adapter's
/// engines is taken (clamped to 0–100). When several adapters are present the
/// user picks which one to monitor from the widget's right-click menu (stored on
/// the item as <see cref="DockItem.WidgetGpu"/>), exactly like the Disk widget's
/// drive menu. The WMI query runs off the UI thread so the dock never stutters.
/// </summary>
public class GpuWidget : WidgetVisual
{
    private double _percent;
    private string _gpuName = string.Empty;
    private int _generation;
    private bool _queryPending;

    // A snapshot contains all data needed by every GPU widget, not just LUIDs.
    // The list and dictionaries are never mutated after publication.
    private sealed class GpuSnapshot
    {
        public GpuSnapshot(
            List<string> luids,
            Dictionary<(string Luid, int Eng), double> engineTotals,
            Dictionary<string, HashSet<string>> engineTypes,
            bool success = true)
        {
            Luids = luids.AsReadOnly();
            EngineTotals = engineTotals;
            EngineTypes = engineTypes;
            Success = success;
        }

        public IReadOnlyList<string> Luids { get; }
        public Dictionary<(string Luid, int Eng), double> EngineTotals { get; }
        public Dictionary<string, HashSet<string>> EngineTypes { get; }
        public bool Success { get; }
    }

    private sealed class CallbackRegistration
    {
        public CallbackRegistration(
            System.Windows.Threading.Dispatcher dispatcher,
            Action<GpuSnapshot> callback)
        {
            Dispatcher = dispatcher;
            Callback = callback;
        }

        public System.Windows.Threading.Dispatcher Dispatcher { get; }
        public Action<GpuSnapshot> Callback { get; }
    }

    /// <summary>
    /// Shared single-flight WMI query and TTL cache. Concurrent widgets and menu
    /// requests subscribe to the same background query instead of each querying
    /// WMI independently.
    /// </summary>
    private static class GpuQueryService
    {
        private const double CacheTtlSeconds = 5.0;
        private static readonly object Sync = new();
        private static readonly List<CallbackRegistration> Callbacks = new();
        private static GpuSnapshot? _cache;
        private static System.Threading.Tasks.Task? _inFlight;
        private static long _cacheTimestamp;

        public static void Request(
            System.Windows.Threading.Dispatcher dispatcher,
            Action<GpuSnapshot> callback)
        {
            GpuSnapshot? cached = null;
            lock (Sync)
            {
                if (IsCacheValidLocked())
                {
                    cached = _cache;
                }
                else
                {
                    Callbacks.Add(new CallbackRegistration(dispatcher, callback));
                    if (_inFlight == null)
                        _inFlight = System.Threading.Tasks.Task.Run(QueryAndPublish);
                    return;
                }
            }

            if (cached != null)
                Publish(new CallbackRegistration(dispatcher, callback), cached);
        }

        public static IReadOnlyList<string> GetCachedLuids(out bool refresh)
        {
            lock (Sync)
            {
                refresh = !IsCacheValidLocked();
                return _cache != null ? _cache.Luids : Array.Empty<string>();
            }
        }

        private static bool IsCacheValidLocked()
        {
            if (_cache == null) return false;
            double elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - _cacheTimestamp)
                / (double)System.Diagnostics.Stopwatch.Frequency;
            return elapsed >= 0 && elapsed < CacheTtlSeconds;
        }

        private static void QueryAndPublish()
        {
            GpuSnapshot snapshot;
            try
            {
                snapshot = QuerySnapshot();
            }
            catch (Exception ex)
            {
                Logger.Warn($"GPU query failed: {ex.Message}");
                snapshot = new GpuSnapshot(
                    new List<string>(),
                    new Dictionary<(string Luid, int Eng), double>(),
                    new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase),
                    success: false);
            }

            CallbackRegistration[] callbacks;
            lock (Sync)
            {
                if (snapshot.Success)
                {
                    _cache = snapshot;
                    _cacheTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                }
                callbacks = Callbacks.ToArray();
                Callbacks.Clear();
                _inFlight = null;
            }

            foreach (var registration in callbacks)
                Publish(registration, snapshot);
        }

        private static void Publish(CallbackRegistration registration, GpuSnapshot snapshot)
        {
            try
            {
                if (registration.Dispatcher.CheckAccess())
                    registration.Callback(snapshot);
                else
                    registration.Dispatcher.BeginInvoke(new Action(() => registration.Callback(snapshot)));
            }
            catch { /* dispatcher shutting down */ }
        }

        private static GpuSnapshot QuerySnapshot()
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");

            // Sum each engine's per-process utilisation, grouped by (adapter, engine).
            var engineTotals = new Dictionary<(string Luid, int Eng), double>();
            var engTypes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var luids = new List<string>();
            using var results = searcher.Get(); // the collection owns unmanaged WMI handles
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    string name = mo["Name"]?.ToString() ?? string.Empty;
                    var m = GpuWidget.EngineInstance.Match(name);
                    if (!m.Success) continue;
                    string luid = m.Groups[1].Value + "_" + m.Groups[2].Value;
                    if (!int.TryParse(m.Groups[3].Value, out int eng)) continue;
                    double util = 0;
                    var raw = mo["UtilizationPercentage"];
                    if (raw != null) double.TryParse(raw.ToString(), out util);

                    if (!luids.Contains(luid)) luids.Add(luid);
                    if (!engTypes.TryGetValue(luid, out var types))
                    {
                        types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        engTypes[luid] = types;
                    }
                    types.Add(m.Groups[4].Value);
                    var key = (luid, eng);
                    engineTotals[key] = engineTotals.GetValueOrDefault(key) + util;
                }
            }

            luids.Sort(StringComparer.OrdinalIgnoreCase);
            luids = GpuWidget.FilterRealAdapters(luids, engTypes);
            return new GpuSnapshot(luids, engineTotals, engTypes);
        }
    }

    public GpuWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        if (_queryPending) return;
        _queryPending = true;
        int generation = _generation;
        string selected = Item?.WidgetGpu ?? string.Empty;
        try
        {
            GpuQueryService.Request(System.Windows.Threading.Dispatcher.CurrentDispatcher, snapshot =>
            {
                // StopTimer invalidates this request. A newer request may already
                // be pending, so a stale callback must not clear its flag.
                if (generation != _generation) return;
                _queryPending = false;
                ApplySnapshot(snapshot, selected);
                RebuildReflectionBitmap();
                InvalidateVisual();
            });
        }
        catch
        {
            _queryPending = false;
        }
    }

    public override void StopTimer()
    {
        base.StopTimer();
        System.Threading.Interlocked.Increment(ref _generation);
        _queryPending = false;
    }

    private void ApplySnapshot(GpuSnapshot snapshot, string selected)
    {
        if (!snapshot.Success) return; // keep the last good value on WMI failure
        var luids = snapshot.Luids;
        if (luids.Count == 0)
        {
            _percent = 0;
            _gpuName = string.Empty;
            return;
        }

        if (!string.IsNullOrEmpty(selected) &&
            !luids.Any(l => l.Equals(selected, StringComparison.OrdinalIgnoreCase)))
            selected = string.Empty;

        double percent = -1;
        string matchedLuid = string.Empty;
        foreach (var luid in luids)
        {
            double adapterUtil = 0;
            foreach (var entry in snapshot.EngineTotals)
            {
                if (entry.Key.Luid == luid && entry.Value > adapterUtil) adapterUtil = entry.Value;
            }
            adapterUtil = Math.Clamp(adapterUtil, 0, 100);

            bool match = string.IsNullOrEmpty(selected)
                ? percent < 0
                : luid.Equals(selected, StringComparison.OrdinalIgnoreCase);
            if (match)
            {
                percent = adapterUtil;
                matchedLuid = luid;
                if (!string.IsNullOrEmpty(selected)) break;
            }
        }

        if (percent >= 0)
        {
            int idx = -1;
            for (int i = 0; i < luids.Count; i++)
            {
                if (luids[i].Equals(matchedLuid, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            _percent = percent;
            _gpuName = idx >= 0 ? "GPU " + idx : matchedLuid;
        }
    }

    // Matches the adapter LUID, engine index and engine type inside a GPUEngine
    // instance name, e.g. "pid_123_luid_0x00000000_0x00014FD5_phys_0_eng_0_engtype_3D".
    private static readonly System.Text.RegularExpressions.Regex EngineInstance =
        new(@"luid_(0x[0-9A-Fa-f]+)_(0x[0-9A-Fa-f]+)_phys_\d+_eng_(\d+)_engtype_(\w+)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Hides virtual/software render adapters from the list. Those (the WDM basic
    /// render driver and similar) expose only a single "3D" engine, while real
    /// GPUs expose a full engine set (3D, Copy, VideoEncode, …). They are removed
    /// only when at least one richer adapter is present, so a system whose only
    /// "adapter" is a virtual one still shows it rather than nothing.
    /// </summary>
    private static List<string> FilterRealAdapters(
        List<string> luids, Dictionary<string, HashSet<string>> engTypes)
    {
        static bool IsVirtual(string l, Dictionary<string, HashSet<string>> t) =>
            t.TryGetValue(l, out var s) && s.Count == 1 && s.Contains("3D");
        if (!luids.Any(l => !IsVirtual(l, engTypes))) return luids;
        return luids.Where(l => !IsVirtual(l, engTypes)).ToList();
    }

    /// <summary>
    /// Returns the cached adapter list immediately and schedules a background
    /// refresh when the TTL has expired. An optional callback is invoked on the
    /// UI dispatcher when a fresh list is available for asynchronous menu
    /// population; no WMI query is performed on the calling thread.
    /// </summary>
    public static IReadOnlyList<string> GetAvailableGpus(Action<IReadOnlyList<string>>? onUpdated = null)
    {
        var luids = GpuQueryService.GetCachedLuids(out bool refresh);
        if (refresh || onUpdated != null)
        {
            GpuQueryService.Request(System.Windows.Threading.Dispatcher.CurrentDispatcher,
                snapshot =>
                {
                    if (snapshot.Success) onUpdated?.Invoke(snapshot.Luids);
                });
        }
        return luids;
    }

    public override string? GetTooltipInfo()
    {
        string name = string.IsNullOrEmpty(_gpuName) ? "GPU" : _gpuName;
        return L.Current.Format("Widget_InfoGpu", (int)Math.Round(_percent), name);
    }

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, string.IsNullOrEmpty(_gpuName) ? "GPU" : _gpuName, _percent >= 90, WidgetSize, ResolveAccentColor());
    }
}

public class RecycleBinWidget : WidgetVisual
{
    private long _itemCount;
    private long _sizeBytes;

    public RecycleBinWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        // SHQueryRecycleBin walks the bin and can take a while on large bins:
        // query off the UI thread and apply the result there.
        long items = 0, size = 0; bool ok = false;
        QueryAsync(
            () =>
            {
                var info = new NativeMethods.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
                if (NativeMethods.SHQueryRecycleBin(null, ref info) == 0)
                {
                    items = info.i64NumItems;
                    size = info.i64Size;
                    ok = true;
                }
            },
            () =>
            {
                if (!ok) return;
                _itemCount = items;
                _sizeBytes = size;
            });
    }

    public bool IsEmpty => _itemCount == 0;

    public override string? GetTooltipInfo()
        => IsEmpty
            ? L.Current.Get("Widget_BinEmpty")
            : L.Current.Format("Widget_InfoBinFull", _itemCount, FormatBytes(_sizeBytes));

    protected override void RenderWidget(DrawingContext dc)
    {
        double c = WidgetSize / 2;

        // User-supplied icons (one per state) replace the drawn bin and fill the band
        // like an app icon, so the bin matches the size of the other dock items. The
        // item count remains available in the tooltip.
        var icon = ResolveBinIcon(IsEmpty);
        if (icon != null)
        {
            double margin = WidgetSize * 0.12;
            DrawIconFitted(dc, icon, new Rect(margin, margin, WidgetSize - 2 * margin, WidgetSize - 2 * margin));
            return;
        }

        var body = new Rect(c - 12, c - 8, 24, 22);
        var lid = new Rect(c - 14, c - 12, 28, 5);

        // Accent color (Properties > Colors menu) tints the bin; falls back to the
        // default recycle-bin blue when no color is chosen.
        var accent = ResolveAccentColor();
        var binColor = accent ?? Color.FromArgb(0xD0, 0x9A, 0xB8, 0xD8);
        var binBrush = new SolidColorBrush(binColor);
        dc.DrawRoundedRectangle(binBrush, null, body, 3, 3);
        dc.DrawRoundedRectangle(binBrush, null, lid, 2, 2);

        // Fill level indicator: full bin shows contents above the rim.
        if (!IsEmpty)
        {
            var fillColor = accent.HasValue
                ? Color.FromArgb(0xC0, (byte)(accent.Value.R * 0.72), (byte)(accent.Value.G * 0.72), (byte)(accent.Value.B * 0.72))
                : Color.FromArgb(0xC0, 0x6A, 0x88, 0xA8);
            var fill = new SolidColorBrush(fillColor);
            dc.DrawRoundedRectangle(fill, null, new Rect(c - 9, c - 6, 18, 6), 2, 2);
        }

        var ft = new FormattedText(IsEmpty ? "0" : _itemCount.ToString(),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9, TextBrush, 1.0);
        dc.DrawText(ft, new Point(c - ft.Width / 2, c + 16));
    }

    // Cached bitmaps for the two state icons, keyed by the path each was loaded from.
    private ImageSource? _binIconEmpty;
    private string? _binIconEmptyLoadedFrom;
    private ImageSource? _binIconFull;
    private string? _binIconFullLoadedFrom;

    protected override void ClearCustomIconCaches()
    {
        base.ClearCustomIconCaches();
        _binIconEmpty = null;
        _binIconEmptyLoadedFrom = null;
        _binIconFull = null;
        _binIconFullLoadedFrom = null;
    }

    /// <summary>
    /// Loads (and caches) the user icon for the given bin state. Returns null when
    /// no icon is configured or the file cannot be read, so the caller falls back
    /// to the drawn bin.
    /// </summary>
    private ImageSource? ResolveBinIcon(bool empty)
    {
        var path = empty ? Item?.WidgetBinIconEmptyPath : Item?.WidgetBinIconFullPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        if (empty)
        {
            if (_binIconEmpty != null && _binIconEmptyLoadedFrom == path) return _binIconEmpty;
        }
        else
        {
            if (_binIconFull != null && _binIconFullLoadedFrom == path) return _binIconFull;
        }
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            if (empty) { _binIconEmpty = bmp; _binIconEmptyLoadedFrom = path; }
            else { _binIconFull = bmp; _binIconFullLoadedFrom = path; }
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void Empty()
    {
        try
        {
            int hr = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
                NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);
            if (hr < 0) System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
            Update();
            InvalidateVisual();
        }
        catch (Exception ex)
        {
            Logger.Error("Empty recycle bin failed", ex);
        }
    }
}

/// <summary>Factory: creates the widget visual for a given kind.</summary>
public static class WidgetFactory
{
    public static WidgetVisual? Create(
        WidgetKind kind, DockItem item, double size, IconService? iconService = null)
    {
        WidgetVisual? widget = kind switch
        {
            WidgetKind.Cpu => new CpuWidget(item, size),
            WidgetKind.Ram => new RamWidget(item, size),
            WidgetKind.Disk => new DiskWidget(item, size),
            WidgetKind.Gpu => new GpuWidget(item, size),
            WidgetKind.Network => new NetworkWidget(item, size),
            WidgetKind.ClockDigital => new ClockDigitalWidget(item, size),
            WidgetKind.ClockAnalog => new ClockAnalogWidget(item, size),
            WidgetKind.RecycleBin => new RecycleBinWidget(item, size),
            _ => null
        };
        widget?.AttachIconService(iconService);
        return widget;
    }
}