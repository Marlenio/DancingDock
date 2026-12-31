using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using DancingDock.Models;
using DancingDock.Rendering;

namespace DancingDock.Views;

/// <summary>
/// Visual representation of a single dock item: glass pedestal, icon,
/// dynamically generated mirror reflection, running indicator and label.
/// All geometry is produced at runtime; no static reflection assets.
/// </summary>
public class IconVisual : Grid, IDockAnimatable
{
    private readonly Border _pedestal;
    private readonly Border _glowBorder;
    private readonly Border _halo;
    private readonly Image _iconImage;
    private readonly Grid _iconGrid;
    private Image? _reflectionImage;
    private readonly Ellipse _indicator;
    private TextBlock? _label;
    private readonly ScaleTransform _scaleTransform;
    private readonly TranslateTransform _liftTransform;
    private readonly RotateTransform _swingTransform;
    private readonly ScaleTransform _pedestalCounter;
    private readonly ScaleTransform _reflectionCounter;
    private Point _scaleOrigin = new(0.5, 1.0);

    // Reflection row geometry, needed to express the counter-scale origin in
    // the reflection image's local coordinates. Updated with the theme.
    private double _reflectionRowHeight;
    private double _reflectionGap;

    public DockItem Item { get; }
    public DockTheme Theme { get; private set; }

    /// <summary>Current animated scale (driven by the render loop).</summary>
    public double CurrentScale { get; set; } = 1.0;

    /// <summary>Current animated lift in pixels (positive = up).</summary>
    public double CurrentLift { get; set; }

    /// <summary>Current animated opacity (fade effects / auto-hide).</summary>
    public double CurrentOpacity { get; set; } = 1.0;

    /// <summary>Current swing angle in degrees.</summary>
    public double CurrentSwing { get; set; }

    /// <summary>Current glow strength 0..1.</summary>
    public double CurrentGlow { get; set; }

    /// <summary>0..1 intensity of the launch glow halo burst.</summary>
    public double CurrentLaunchGlow { get; set; }

    /// <summary>Whether the pedestal assembly should keep its rest size.</summary>
    public bool ScaleBases { get; set; } = true;

    /// <summary>Whether the reflection should keep its rest size.</summary>
    public bool ScaleReflections { get; set; } = true;

    /// <summary>
    /// Shape-level reflection intensity multiplier (0..1, spec "Forme
    /// geometriche" §6). 1 = the theme's own reflection opacity.
    /// </summary>
    public double ReflectionIntensity { get; set; } = 1.0;

    /// <summary>Applies the shape reflection-intensity multiplier to the mirror.</summary>
    public void ApplyReflectionIntensity(double multiplier)
    {
        ReflectionIntensity = Math.Clamp(multiplier, 0, 1);
        if (_reflectionImage != null)
            _reflectionImage.Opacity = Theme.ReflectionEnabled
                ? Theme.ReflectionOpacity * ReflectionIntensity
                : 0;
    }

    /// <summary>
    /// Unit direction of the hover lift, in element-local coordinates. The dock
    /// sets it per edge so the icon lifts away from the screen edge.
    /// </summary>
    public Point LiftDirection { get; set; } = new(0, -1);

    public double BaseSize { get; private set; }

    /// <summary>
    /// Rest extent along the dock axis: the icon band for a horizontal dock,
    /// or the complete element height (including reflection and label) for a
    /// vertical dock.
    /// </summary>
    public double GetAxisExtent(bool horizontal)
    {
        if (horizontal) return BaseSize;
        double height = Height;
        if (double.IsNaN(height) || double.IsInfinity(height) || height <= 0)
            height = ActualHeight;
        return double.IsNaN(height) || double.IsInfinity(height) || height <= 0
            ? BaseSize
            : height;
    }

    public IconVisual(DockItem item, DockTheme theme, ImageSource? icon, double baseSize)
    {
        Item = item;
        Theme = theme;
        BaseSize = baseSize;

        _scaleTransform = new ScaleTransform(1, 1);
        _liftTransform = new TranslateTransform(0, 0);
        _swingTransform = new RotateTransform(0);
        _pedestalCounter = new ScaleTransform(1, 1);
        _reflectionCounter = new ScaleTransform(1, 1);

        var group = new TransformGroup { Children = { _scaleTransform, _liftTransform, _swingTransform } };
        RenderTransform = group;
        RenderTransformOrigin = new Point(0.5, 1.0); // grow upward from the base

        double reflectionHeight = theme.ReflectionEnabled
            ? Math.Max(0, baseSize * theme.ReflectionHeightRatio)
            : 0;
        double reflectionGap = theme.ReflectionEnabled ? Math.Max(0, theme.ReflectionGap) : 0;
        double labelHeight = theme.LabelsVisible ? theme.LabelFontSize + 6 : 0;
        _reflectionRowHeight = reflectionHeight;
        _reflectionGap = reflectionGap;

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // pedestal
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(reflectionHeight + reflectionGap) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(labelHeight) });

        // ----- Pedestal (3D glass support) -----
        _pedestal = new Border
        {
            CornerRadius = new CornerRadius(theme.PedestalCornerRadius),
            BorderThickness = new Thickness(theme.BorderThickness),
            Effect = CreateShadow(theme),
            Visibility = theme.PedestalVisible ? Visibility.Visible : Visibility.Collapsed
        };
        UpdatePedestalBrushes(theme);

        // ----- Glow overlay (Neon / glow effect) -----
        _glowBorder = new Border
        {
            CornerRadius = new CornerRadius(theme.PedestalCornerRadius),
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(ParseColor(theme.GlowColor)),
            Opacity = 0,
            IsHitTestVisible = false
        };

        // ----- Icon -----
        _iconImage = new Image
        {
            Source = icon,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(theme.PedestalPadding),
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(_iconImage, BitmapScalingMode.HighQuality);

        // ----- Launch glow halo (colored burst behind the pedestal) -----
        _halo = new Border
        {
            CornerRadius = new CornerRadius(theme.PedestalCornerRadius + 6),
            Margin = new Thickness(-8),
            Opacity = 0,
            IsHitTestVisible = false
        };
        UpdateHaloBrush(theme);

        var iconGrid = new Grid { Width = baseSize, Height = baseSize, HorizontalAlignment = HorizontalAlignment.Center };
        _iconGrid = iconGrid;
        iconGrid.Children.Add(_halo);
        iconGrid.Children.Add(_pedestal);
        iconGrid.Children.Add(_glowBorder);
        iconGrid.Children.Add(_iconImage);

        // Counter-scales keep the pedestal / reflection at rest size when the
        // corresponding magnification option is disabled.
        _pedestal.RenderTransform = _pedestalCounter;
        _glowBorder.RenderTransform = _pedestalCounter;
        _halo.RenderTransform = _pedestalCounter;

        // ----- Running indicator -----
        _indicator = new Ellipse
        {
            Width = theme.IndicatorSize,
            Height = theme.IndicatorSize,
            Fill = new SolidColorBrush(ParseColor(theme.IndicatorColor)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 4, 4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        if (theme.IndicatorIntensity > 0)
        {
            _indicator.Effect = new DropShadowEffect
            {
                Color = ParseColor(theme.IndicatorColor),
                BlurRadius = 8 * theme.IndicatorIntensity,
                ShadowDepth = 0,
                Opacity = theme.IndicatorIntensity
            };
        }
        iconGrid.Children.Add(_indicator);
        _indicator.RenderTransform = _pedestalCounter;

        SetRow(iconGrid, 0);
        Children.Add(iconGrid);

        UpdateVisualStructure(icon);
    }

    /// <summary>
    /// Rebuilds the optional rows and keeps the element box in sync with the
    /// current theme, icon and base size. Reflection and label elements are
    /// created lazily so a theme or icon change can add them later.
    /// </summary>
    private void UpdateVisualStructure(ImageSource? icon)
    {
        while (RowDefinitions.Count < 3) RowDefinitions.Add(new RowDefinition());

        double reflectionHeight = Theme.ReflectionEnabled
            ? Math.Max(0, BaseSize * Theme.ReflectionHeightRatio)
            : 0;
        double reflectionGap = Theme.ReflectionEnabled ? Math.Max(0, Theme.ReflectionGap) : 0;
        double labelHeight = Theme.LabelsVisible ? Theme.LabelFontSize + 6 : 0;
        _reflectionRowHeight = reflectionHeight;
        _reflectionGap = reflectionGap;

        RowDefinitions[0].Height = GridLength.Auto;
        RowDefinitions[1].Height = new GridLength(reflectionHeight + reflectionGap);
        RowDefinitions[2].Height = new GridLength(labelHeight);
        _iconGrid.Width = BaseSize;
        _iconGrid.Height = BaseSize;

        bool reflectionVisible = Theme.ReflectionEnabled && reflectionHeight > 0 && icon != null;
        if (reflectionVisible)
        {
            Image reflection;
            if (_reflectionImage == null)
            {
                reflection = new Image
                {
                    Stretch = Stretch.Fill,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    IsHitTestVisible = false
                };
                _reflectionImage = reflection;
                RenderOptions.SetBitmapScalingMode(reflection, BitmapScalingMode.HighQuality);
                reflection.RenderTransform = _reflectionCounter;

                var mask = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 1),
                    EndPoint = new Point(0.5, 0)
                };
                mask.GradientStops.Add(new GradientStop(Colors.Black, 0.0));
                mask.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * 0.35), 0, 0, 0), 0.5));
                mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                reflection.OpacityMask = mask;
                SetRow(reflection, 1);
                Children.Add(reflection);
            }
            else
            {
                reflection = _reflectionImage;
            }

            reflection.Source = icon;
            reflection.Width = BaseSize;
            reflection.Margin = new Thickness(0, reflectionGap, 0, 0);
            reflection.Opacity = Theme.ReflectionOpacity * ReflectionIntensity;
            reflection.LayoutTransform = CreateReflectionTransform(Theme);
            reflection.Visibility = Visibility.Visible;
        }
        else if (_reflectionImage != null)
        {
            _reflectionImage.Visibility = Visibility.Collapsed;
        }

        if (Theme.LabelsVisible)
        {
            TextBlock label;
            if (_label == null)
            {
                label = new TextBlock
                {
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _label = label;
                SetRow(label, 2);
                Children.Add(label);
            }
            else
            {
                label = _label;
            }

            label.Text = Item.Name;
            label.Foreground = new SolidColorBrush(ParseColor(Theme.LabelColor));
            label.FontSize = Theme.LabelFontSize;
            label.MaxWidth = BaseSize + 20;
            label.Visibility = Visibility.Visible;
        }
        else if (_label != null)
        {
            _label.Visibility = Visibility.Collapsed;
        }

        Width = BaseSize;
        Height = BaseSize + reflectionHeight + reflectionGap + labelHeight;
        ClipToBounds = false;
    }

    /// <summary>
    /// Layout transform for the reflection image: vertical mirror plus the
    /// optional horizontal widening (theme <c>ReflectionWidthScale</c>). Both
    /// scales share the same centre, so widening stays symmetric around the
    /// reflection's own axis.
    /// </summary>
    private static Transform CreateReflectionTransform(DockTheme theme)
    {
        double widthScale = Math.Max(0.1, theme.ReflectionWidthScale);
        return new TransformGroup
        {
            Children =
            {
                new ScaleTransform(1, -1, 0.5, 0.5),
                new ScaleTransform(widthScale, 1, 0.5, 0.5)
            }
        };
    }

    private static Effect? CreateShadow(DockTheme theme)
    {
        if (theme.ShadowIntensity <= 0) return null;
        return new DropShadowEffect
        {
            Color = ParseColor(theme.ShadowColor),
            BlurRadius = theme.ShadowBlur,
            ShadowDepth = 3,
            Opacity = theme.ShadowIntensity,
            Direction = 270
        };
    }

    private void UpdatePedestalBrushes(DockTheme theme)
    {
        var bg = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        bg.GradientStops.Add(new GradientStop(ParseColor(theme.PedestalColorTop), 0.0));
        bg.GradientStops.Add(new GradientStop(ParseColor(theme.PedestalColorBottom), 1.0));
        bg.Opacity = theme.PedestalOpacity;
        _pedestal.Background = bg;

        var border = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        Color edge = ParseColor(theme.BorderColor);
        border.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Min(255, edge.A + 40), edge.R, edge.G, edge.B), 0.0));
        border.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(edge.A / 2), edge.R, edge.G, edge.B), 1.0));
        _pedestal.BorderBrush = border;
    }

    public void ApplyTheme(DockTheme theme, ImageSource? icon, double baseSize)
    {
        Theme = theme;
        BaseSize = baseSize;

        _pedestal.Visibility = theme.PedestalVisible ? Visibility.Visible : Visibility.Collapsed;
        _pedestal.CornerRadius = new CornerRadius(theme.PedestalCornerRadius);
        _pedestal.BorderThickness = new Thickness(theme.BorderThickness);
        _pedestal.Effect = theme.ShadowIntensity > 0 ? CreateShadow(theme) : null;
        UpdatePedestalBrushes(theme);

        _glowBorder.CornerRadius = new CornerRadius(theme.PedestalCornerRadius);
        _glowBorder.BorderBrush = new SolidColorBrush(ParseColor(theme.GlowColor));
        UpdateHaloBrush(theme);

        _iconImage.Source = icon;
        _iconImage.Margin = new Thickness(theme.PedestalPadding);

        _indicator.Fill = new SolidColorBrush(ParseColor(theme.IndicatorColor));
        _indicator.Width = _indicator.Height = theme.IndicatorSize;

        UpdateVisualStructure(icon);
    }

    /// <summary>
    /// Shows or hides the running dot. The window count is not drawn on the
    /// icon (the dot participates in the pedestal counter-transform and the
    /// scale-origin math); it is reported in the hover tooltip instead.
    /// </summary>
    public void SetRunning(bool running)
    {
        _indicator.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetIcon(ImageSource? icon)
    {
        _iconImage.Source = icon;
        UpdateVisualStructure(icon);
    }

    /// <summary>
    /// Sets the point (relative to the element, 0..1) the magnification grows
    /// from. The dock edge decides it: a bottom dock grows upward from its
    /// base, a top dock grows downward from its top, and so on.
    /// </summary>
    public void SetScaleOrigin(Point origin)
    {
        _scaleOrigin = origin;
        RenderTransformOrigin = origin;
    }

    private void UpdateHaloBrush(DockTheme theme)
    {
        var color = ParseColor(theme.GlowColor);
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(color.A * 0.9), color.R, color.G, color.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(color.A * 0.45), color.R, color.G, color.B), 0.6));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        _halo.Background = brush;
    }

    /// <summary>Applies the current animated state to transforms/opacity.</summary>
    public void ApplyAnimationState()
    {
        _scaleTransform.ScaleX = CurrentScale;
        _scaleTransform.ScaleY = CurrentScale;
        _liftTransform.X = CurrentLift * LiftDirection.X;
        _liftTransform.Y = CurrentLift * LiftDirection.Y;
        _swingTransform.Angle = CurrentSwing;
        _glowBorder.Opacity = Math.Max(CurrentGlow, CurrentLaunchGlow * 0.85);
        _halo.Opacity = CurrentLaunchGlow;
        Opacity = CurrentOpacity;

        // Counter-scales: keep pedestal / reflection at rest size when the
        // corresponding option is off. The counter origin is the element's
        // scale origin expressed in each part's local coordinates.
        double s = Math.Max(1.0, CurrentScale);
        double inv = 1.0 / s;
        double w = Width, h = Height;
        double ax = _scaleOrigin.X * w;
        double ay = _scaleOrigin.Y * h;

        if (!ScaleBases)
        {
            _pedestalCounter.ScaleX = _pedestalCounter.ScaleY = inv;
            // RenderTransformOrigin is a FRACTION of each part's own size: express
            // the element's scale origin (ax, ay) in each part's local coordinates
            // so the counter-scale exactly cancels the element scale and the part
            // keeps its rest size and position. (Absolute DIP values here would
            // translate the parts by a multiple of their size and fling them off.)
            _pedestal.RenderTransformOrigin = new Point(ax / BaseSize, ay / BaseSize);
            _glowBorder.RenderTransformOrigin = new Point(ax / BaseSize, ay / BaseSize);
            // Halo fills the icon grid with a -8 margin: size BaseSize+16 at (-8,-8).
            _halo.RenderTransformOrigin = new Point((ax + 8) / (BaseSize + 16), (ay + 8) / (BaseSize + 16));
            // Indicator sits bottom-right of the icon grid with a 4px margin.
            double ind = Math.Max(1.0, _indicator.Width);
            double indX = BaseSize - ind - 4, indY = BaseSize - ind - 4;
            _indicator.RenderTransformOrigin = new Point((ax - indX) / ind, (ay - indY) / ind);
        }
        else
        {
            _pedestalCounter.ScaleX = _pedestalCounter.ScaleY = 1.0;
        }

        if (_reflectionImage != null)
        {
            if (!ScaleReflections)
            {
                _reflectionCounter.ScaleX = _reflectionCounter.ScaleY = inv;
                // Reflection sits below the pedestal row (height = BaseSize),
                // pushed down by the reflection gap; its own height is the row height.
                double rh = Math.Max(1.0, _reflectionRowHeight);
                _reflectionImage.RenderTransformOrigin = new Point(ax / BaseSize, (ay - BaseSize - _reflectionGap) / rh);
            }
            else
            {
                _reflectionCounter.ScaleX = _reflectionCounter.ScaleY = 1.0;
            }
        }
    }

    internal static Color ParseColor(string value)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(value);
            return color;
        }
        catch
        {
            return Colors.White;
        }
    }
}