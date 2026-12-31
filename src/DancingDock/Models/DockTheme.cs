using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DancingDock.Models;

/// <summary>
/// Visual definition of a dockbar theme. All themes are data so they can be
/// customized, exported and imported by the user.
/// </summary>
public class DockTheme : INotifyPropertyChanged
{
    private string _name = "Glass 3D";
    public string Name { get => _name; set { _name = value; OnPropertyChanged(); } }

    private string _displayName = "Glass 3D";
    public string DisplayName { get => _displayName; set { _displayName = value; OnPropertyChanged(); } }

    private bool _isBuiltIn = true;
    public bool IsBuiltIn { get => _isBuiltIn; set { _isBuiltIn = value; OnPropertyChanged(); } }

    // Pedestal (the 3D glass support under each icon)
    private double _pedestalOpacity = 0.35;
    public double PedestalOpacity { get => _pedestalOpacity; set { _pedestalOpacity = value; OnPropertyChanged(); } }

    private string _pedestalColorTop = "#66FFFFFF";
    public string PedestalColorTop { get => _pedestalColorTop; set { _pedestalColorTop = value; OnPropertyChanged(); } }

    private string _pedestalColorBottom = "#224060A0";
    public string PedestalColorBottom { get => _pedestalColorBottom; set { _pedestalColorBottom = value; OnPropertyChanged(); } }

    private double _pedestalCornerRadius = 14;
    public double PedestalCornerRadius { get => _pedestalCornerRadius; set { _pedestalCornerRadius = value; OnPropertyChanged(); } }

    private double _pedestalPadding = 6;
    public double PedestalPadding { get => _pedestalPadding; set { _pedestalPadding = value; OnPropertyChanged(); } }

    private bool _pedestalVisible = true;
    public bool PedestalVisible { get => _pedestalVisible; set { _pedestalVisible = value; OnPropertyChanged(); } }

    // Edge lighting / border
    private string _borderColor = "#88FFFFFF";
    public string BorderColor { get => _borderColor; set { _borderColor = value; OnPropertyChanged(); } }

    private double _borderThickness = 1.0;
    public double BorderThickness { get => _borderThickness; set { _borderThickness = value; OnPropertyChanged(); } }

    // Shadow
    private double _shadowIntensity = 0.55;
    public double ShadowIntensity { get => _shadowIntensity; set { _shadowIntensity = value; OnPropertyChanged(); } }

    private double _shadowBlur = 12;
    public double ShadowBlur { get => _shadowBlur; set { _shadowBlur = value; OnPropertyChanged(); } }

    private string _shadowColor = "#000000";
    public string ShadowColor { get => _shadowColor; set { _shadowColor = value; OnPropertyChanged(); } }

    // Reflection. Enabled/gap/width are stamped over by the shared values in
    // AppSettings (MainViewModel.WithSharedReflection): the mirror belongs to the
    // dock, so it must not change when the user switches theme. The height ratio and
    // the opacity stay per theme, they are part of the theme's look.
    private bool _reflectionEnabled = true;
    public bool ReflectionEnabled { get => _reflectionEnabled; set { _reflectionEnabled = value; OnPropertyChanged(); } }

    private double _reflectionHeightRatio = 0.35;
    public double ReflectionHeightRatio { get => _reflectionHeightRatio; set { _reflectionHeightRatio = value; OnPropertyChanged(); } }

    private double _reflectionOpacity = 0.35;
    public double ReflectionOpacity { get => _reflectionOpacity; set { _reflectionOpacity = value; OnPropertyChanged(); } }
    /// <summary>
    /// Gap in pixels between the element (icon pedestal / widget) and the top of
    /// its mirror reflection. 0 = the reflection touches the element.
    /// </summary>
    private double _reflectionGap = 0;
    public double ReflectionGap { get => _reflectionGap; set { _reflectionGap = value; OnPropertyChanged(); } }
    /// <summary>
    /// Reflection width relative to the element: 1.0 = same width as the icon,
    /// values above 1 widen the reflection beyond the icon.
    /// </summary>
    private double _reflectionWidthScale = 1.0;
    public double ReflectionWidthScale { get => _reflectionWidthScale; set { _reflectionWidthScale = value; OnPropertyChanged(); } }

    // Running indicator
    private string _indicatorColor = "#FF54D98C";
    public string IndicatorColor { get => _indicatorColor; set { _indicatorColor = value; OnPropertyChanged(); } }

    private double _indicatorIntensity = 0.9;
    public double IndicatorIntensity { get => _indicatorIntensity; set { _indicatorIntensity = value; OnPropertyChanged(); } }

    private double _indicatorSize = 6;
    public double IndicatorSize { get => _indicatorSize; set { _indicatorSize = value; OnPropertyChanged(); } }

    // Optional background bar behind the whole dock (Frosted Glass style)
    private bool _barVisible = false;
    public bool BarVisible { get => _barVisible; set { _barVisible = value; OnPropertyChanged(); } }

    private string _barColor = "#33101820";
    public string BarColor { get => _barColor; set { _barColor = value; OnPropertyChanged(); } }

    private double _barCornerRadius = 18;
    public double BarCornerRadius { get => _barCornerRadius; set { _barCornerRadius = value; OnPropertyChanged(); } }
    /// <summary>
    /// When true the bar keeps a fixed height and only expands along the dock
    /// axis (width for a horizontal dock) while icons magnify, instead of
    /// growing in height with them. Used by the glass themes (Aero/Royal).
    /// </summary>
    private bool _barFixedHeight = false;
    public bool BarFixedHeight { get => _barFixedHeight; set { _barFixedHeight = value; OnPropertyChanged(); } }

    // Labels
    private bool _labelsVisible = false;
    public bool LabelsVisible { get => _labelsVisible; set { _labelsVisible = value; OnPropertyChanged(); } }

    private string _labelColor = "#E6FFFFFF";
    public string LabelColor { get => _labelColor; set { _labelColor = value; OnPropertyChanged(); } }

    private double _labelFontSize = 11;
    public double LabelFontSize { get => _labelFontSize; set { _labelFontSize = value; OnPropertyChanged(); } }

    // Glow effect color (used by the icon glow overlay)
    private string _glowColor = "#6666CCFF";
    public string GlowColor { get => _glowColor; set { _glowColor = value; OnPropertyChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Copies the theme values without copying event subscribers.</summary>
    public DockTheme Clone()
    {
        var clone = new DockTheme();
        clone.CopyFrom(this);
        return clone;
    }

    /// <summary>Copies values into an existing instance without replacing its handlers.</summary>
    internal void CopyFrom(DockTheme source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(this, source)) return;

        _name = source._name;
        _displayName = source._displayName;
        _isBuiltIn = source._isBuiltIn;
        _pedestalOpacity = source._pedestalOpacity;
        _pedestalColorTop = source._pedestalColorTop;
        _pedestalColorBottom = source._pedestalColorBottom;
        _pedestalCornerRadius = source._pedestalCornerRadius;
        _pedestalPadding = source._pedestalPadding;
        _pedestalVisible = source._pedestalVisible;
        _borderColor = source._borderColor;
        _borderThickness = source._borderThickness;
        _shadowIntensity = source._shadowIntensity;
        _shadowBlur = source._shadowBlur;
        _shadowColor = source._shadowColor;
        _reflectionEnabled = source._reflectionEnabled;
        _reflectionHeightRatio = source._reflectionHeightRatio;
        _reflectionOpacity = source._reflectionOpacity;
        _reflectionGap = source._reflectionGap;
        _reflectionWidthScale = source._reflectionWidthScale;
        _indicatorColor = source._indicatorColor;
        _indicatorIntensity = source._indicatorIntensity;
        _indicatorSize = source._indicatorSize;
        _barVisible = source._barVisible;
        _barColor = source._barColor;
        _barCornerRadius = source._barCornerRadius;
        _barFixedHeight = source._barFixedHeight;
        _labelsVisible = source._labelsVisible;
        _labelColor = source._labelColor;
        _labelFontSize = source._labelFontSize;
        _glowColor = source._glowColor;
        OnPropertyChanged(string.Empty);
    }
}