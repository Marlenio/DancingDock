using DancingDock.Models;

namespace DancingDock.Themes;

/// <summary>
/// Built-in theme library. All themes are original designs expressed as data,
/// so users can customize, export and import them.
/// </summary>
public static class ThemeLibrary
{
    public const string Glass3D = "Glass 3D";
    public const string FrostedGlass = "Frosted Glass";
    public const string DarkGlass = "Dark Glass";
    public const string Minimal = "Minimal";
    public const string Neon = "Neon";
    public const string AeroGlass = "Aero Glass";
    public const string RoyalGlass = "Royal Glass";

    public static List<DockTheme> GetBuiltInThemes() => new()
    {
        new DockTheme
        {
            Name = Glass3D,
            DisplayName = "Glass 3D",
            IsBuiltIn = true,
            PedestalVisible = true,
            PedestalOpacity = 0.35,
            PedestalColorTop = "#70FFFFFF",
            PedestalColorBottom = "#284060A0",
            PedestalCornerRadius = 14,
            PedestalPadding = 6,
            BorderColor = "#90FFFFFF",
            BorderThickness = 1.0,
            ShadowIntensity = 0.55,
            ShadowBlur = 12,
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.35,
            ReflectionOpacity = 0.35,
            IndicatorColor = "#FF54D98C",
            IndicatorIntensity = 0.9,
            IndicatorSize = 6,
            BarVisible = false,
            LabelsVisible = false,
            GlowColor = "#6666CCFF"
        },
        new DockTheme
        {
            Name = FrostedGlass,
            DisplayName = "Frosted Glass",
            IsBuiltIn = true,
            PedestalVisible = false,
            PedestalOpacity = 0.0,
            PedestalColorTop = "#40FFFFFF",
            PedestalColorBottom = "#20FFFFFF",
            PedestalCornerRadius = 12,
            PedestalPadding = 4,
            BorderColor = "#40FFFFFF",
            BorderThickness = 0,
            ShadowIntensity = 0.35,
            ShadowBlur = 8,
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.3,
            ReflectionOpacity = 0.25,
            IndicatorColor = "#FF7FD4FF",
            IndicatorIntensity = 0.8,
            IndicatorSize = 5,
            BarVisible = true,
            BarColor = "#42182430",
            BarCornerRadius = 18,
            LabelsVisible = false,
            GlowColor = "#55AADDFF"
        },
        new DockTheme
        {
            Name = DarkGlass,
            DisplayName = "Dark Glass",
            IsBuiltIn = true,
            PedestalVisible = true,
            PedestalOpacity = 0.55,
            PedestalColorTop = "#50202830",
            PedestalColorBottom = "#70101418",
            PedestalCornerRadius = 14,
            PedestalPadding = 6,
            BorderColor = "#A066CCFF",
            BorderThickness = 1.2,
            ShadowIntensity = 0.65,
            ShadowBlur = 14,
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.32,
            ReflectionOpacity = 0.3,
            IndicatorColor = "#FFFFC857",
            IndicatorIntensity = 1.0,
            IndicatorSize = 6,
            BarVisible = false,
            LabelsVisible = false,
            GlowColor = "#6666CCFF"
        },
        new DockTheme
        {
            Name = Minimal,
            DisplayName = "Minimal",
            IsBuiltIn = true,
            PedestalVisible = false,
            PedestalOpacity = 0.0,
            PedestalColorTop = "#00FFFFFF",
            PedestalColorBottom = "#00FFFFFF",
            PedestalCornerRadius = 8,
            PedestalPadding = 2,
            BorderColor = "#00FFFFFF",
            BorderThickness = 0,
            ShadowIntensity = 0.25,
            ShadowBlur = 5,
            ReflectionEnabled = false,
            ReflectionHeightRatio = 0,
            ReflectionOpacity = 0,
            IndicatorColor = "#FF4A4A4A",
            IndicatorIntensity = 0.8,
            IndicatorSize = 5,
            BarVisible = false,
            LabelsVisible = false,
            GlowColor = "#33000000"
        },
        new DockTheme
        {
            Name = Neon,
            DisplayName = "Neon",
            IsBuiltIn = true,
            PedestalVisible = true,
            PedestalOpacity = 0.12,
            PedestalColorTop = "#1800FFFF",
            PedestalColorBottom = "#18FF00FF",
            PedestalCornerRadius = 16,
            PedestalPadding = 7,
            BorderColor = "#C000FFFF",
            BorderThickness = 1.4,
            ShadowIntensity = 0.4,
            ShadowBlur = 16,
            ShadowColor = "#FF220044",
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.4,
            ReflectionOpacity = 0.4,
            IndicatorColor = "#FF00FFCC",
            IndicatorIntensity = 1.0,
            IndicatorSize = 7,
            BarVisible = false,
            LabelsVisible = false,
            GlowColor = "#AA00FFFF"
        },
        // Light periwinkle glass bar inspired by the Windows 7-style dock in the
        // reference recording: translucent lavender-blue band, gold run dots.
        new DockTheme
        {
            Name = AeroGlass,
            DisplayName = "Aero Glass",
            IsBuiltIn = true,
            PedestalVisible = false,
            PedestalOpacity = 0.0,
            PedestalColorTop = "#40FFFFFF",
            PedestalColorBottom = "#20FFFFFF",
            PedestalCornerRadius = 12,
            PedestalPadding = 4,
            BorderColor = "#50C8D8FF",
            BorderThickness = 1.0,
            ShadowIntensity = 0.4,
            ShadowBlur = 10,
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.35,
            ReflectionOpacity = 0.35,
            IndicatorColor = "#FFFDF16C",
            IndicatorIntensity = 1.0,
            IndicatorSize = 6,
            BarVisible = true,
            BarColor = "#80AAB4F5",
            BarCornerRadius = 16,
            BarFixedHeight = true,
            LabelsVisible = false,
            GlowColor = "#66AAB4F5"
        },
        // Deeper royal blue-violet variant of the same glass-bar look.
        new DockTheme
        {
            Name = RoyalGlass,
            DisplayName = "Royal Glass",
            IsBuiltIn = true,
            PedestalVisible = false,
            PedestalOpacity = 0.0,
            PedestalColorTop = "#40FFFFFF",
            PedestalColorBottom = "#20FFFFFF",
            PedestalCornerRadius = 12,
            PedestalPadding = 4,
            BorderColor = "#50A8B8FF",
            BorderThickness = 1.0,
            ShadowIntensity = 0.45,
            ShadowBlur = 12,
            ReflectionEnabled = true,
            ReflectionHeightRatio = 0.35,
            ReflectionOpacity = 0.35,
            IndicatorColor = "#FFFDF16C",
            IndicatorIntensity = 1.0,
            IndicatorSize = 6,
            BarVisible = true,
            BarColor = "#8C465FD7",
            BarCornerRadius = 16,
            BarFixedHeight = true,
            LabelsVisible = false,
            GlowColor = "#66465FD7"
        }
    };

    public static DockTheme GetTheme(string name, IEnumerable<DockTheme> customThemes)
    {
        var custom = customThemes.FirstOrDefault(t =>
            string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        if (custom != null) return custom;

        var builtIn = GetBuiltInThemes().FirstOrDefault(t =>
            string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        return builtIn ?? GetBuiltInThemes()[0];
    }
}