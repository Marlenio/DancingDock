using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DancingDock.Models;

/// <summary>
/// Visual definition of a dockbar theme. All themes are data so they can be
/// customized, exported and imported by the user.
/// </summary>
public class DockTheme : INotifyPropertyChanged
{
    public string Name { get; set; } = "Glass 3D";
    public string DisplayName { get; set; } = "Glass 3D";
    public bool IsBuiltIn { get; set; } = true;

    // Pedestal (the 3D glass support under each icon)
    public double PedestalOpacity { get; set; } = 0.35;
    public string PedestalColorTop { get; set; } = "#66FFFFFF";
    public string PedestalColorBottom { get; set; } = "#224060A0";
    public double PedestalCornerRadius { get; set; } = 14;
    public double PedestalPadding { get; set; } = 6;
    public bool PedestalVisible { get; set; } = true;

    // Edge lighting / border
    public string BorderColor { get; set; } = "#88FFFFFF";
    public double BorderThickness { get; set; } = 1.0;

    // Shadow
    public double ShadowIntensity { get; set; } = 0.55;
    public double ShadowBlur { get; set; } = 12;
    public string ShadowColor { get; set; } = "#000000";

    // Reflection. Enabled/gap/width are stamped over by the shared values in
    // AppSettings (MainViewModel.WithSharedReflection): the mirror belongs to the
    // dock, so it must not change when the user switches theme. The height ratio and
    // the opacity stay per theme, they are part of the theme's look.
    public bool ReflectionEnabled { get; set; } = true;
    public double ReflectionHeightRatio { get; set; } = 0.35;
    public double ReflectionOpacity { get; set; } = 0.35;
    /// <summary>
    /// Gap in pixels between the element (icon pedestal / widget) and the top of
    /// its mirror reflection. 0 = the reflection touches the element.
    /// </summary>
    public double ReflectionGap { get; set; } = 0;
    /// <summary>
    /// Reflection width relative to the element: 1.0 = same width as the icon,
    /// values above 1 widen the reflection beyond the icon.
    /// </summary>
    public double ReflectionWidthScale { get; set; } = 1.0;

    // Running indicator
    public string IndicatorColor { get; set; } = "#FF54D98C";
    public double IndicatorIntensity { get; set; } = 0.9;
    public double IndicatorSize { get; set; } = 6;

    // Optional background bar behind the whole dock (Frosted Glass style)
    public bool BarVisible { get; set; } = false;
    public string BarColor { get; set; } = "#33101820";
    public double BarCornerRadius { get; set; } = 18;
    /// <summary>
    /// When true the bar keeps a fixed height and only expands along the dock
    /// axis (width for a horizontal dock) while icons magnify, instead of
    /// growing in height with them. Used by the glass themes (Aero/Royal).
    /// </summary>
    public bool BarFixedHeight { get; set; } = false;

    // Labels
    public bool LabelsVisible { get; set; } = false;
    public string LabelColor { get; set; } = "#E6FFFFFF";
    public double LabelFontSize { get; set; } = 11;

    // Glow effect color (used by the icon glow overlay)
    public string GlowColor { get; set; } = "#6666CCFF";

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public DockTheme Clone() => (DockTheme)MemberwiseClone();
}