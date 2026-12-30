using System.Text.Json.Serialization;

namespace DancingDock.Models;

/// <summary>All user-configurable settings, persisted as JSON.</summary>
public class AppSettings
{
    // Appearance
    public string ActiveTheme { get; set; } = "Glass 3D";
    public double IconSize { get; set; } = 48;
    public double IconSpacing { get; set; } = 10;
    public bool ShowLabels { get; set; } = false;

    // Geometric shape of the dock background (independent from the colour theme).
    /// <summary>
    /// The background shape. Defaults to <see cref="DockShape.Classic"/> so
    /// configurations saved before the shape feature keep their exact look (§8).
    /// </summary>
    public DockShape ActiveShape { get; set; } = DockShape.Classic;
    /// <summary>Per-shape tunable parameters (corner radius, shelf depth, ...).</summary>
    public DockShapeSettings ShapeParams { get; set; } = new();

    // Background bar (adaptive rendering)
    /// <summary>
    /// When on, the theme background bar is re-computed every frame from the
    /// actual magnified icon geometry so it always hugs the icons instead of
    /// staying at the rest size (which let icons overflow during magnification).
    /// </summary>
    public bool AdaptiveBarEnabled { get; set; } = true;
    /// <summary>Padding in pixels between the bar edge and the icon bounding box.</summary>
    public double BarPadding { get; set; } = 10;
    /// <summary>
    /// Per-side padding overrides (spec §1). null = use the uniform
    /// <see cref="BarPadding"/> value for that side.
    /// </summary>
    public double? BarPaddingLeft { get; set; }
    public double? BarPaddingRight { get; set; }
    public double? BarPaddingTop { get; set; }
    public double? BarPaddingBottom { get; set; }
    /// <summary>Corner radius override for the bar. null = use the active theme value.</summary>
    public double? BarCornerRadiusOverride { get; set; }
    /// <summary>How the bar's cross-axis size behaves while magnifying.</summary>
    public BarHeightMode BarHeightMode { get; set; } = BarHeightMode.Fixed;

    // Magnification
    public bool MagnificationEnabled { get; set; } = true;
    public double MaxIconSize { get; set; } = 80;
    public double MagnificationRadius { get; set; } = 140;
    public double MagnificationIntensity { get; set; } = 1.0;
    public double AnimationDurationMs { get; set; } = 180;
    public double LiftAmount { get; set; } = 10;

    // Magnification engine (continuous wave)
    /// <summary>Influence radius expressed in icon slots (center-to-center distances).</summary>
    public double MagnificationRadiusItems { get; set; } = 1.7;
    /// <summary>Maximum magnification factor (1.0 = off, 1.55 = 155%).</summary>
    public double MagnificationMaxScale { get; set; } = 1.55;
    /// <summary>How much lateral expansion the magnified row may use.</summary>
    public DisplacementLimit HorizontalDisplacementLimit { get; set; } = DisplacementLimit.Balanced;
    public DancingDock.Rendering.MagnificationCurve MagnificationCurve { get; set; } = DancingDock.Rendering.MagnificationCurve.RaisedCosine;
    /// <summary>Pointer follow time constant, milliseconds.</summary>
    public double TrackTauMs { get; set; } = 30;
    /// <summary>Effect fade-in time constant, milliseconds.</summary>
    public double ActivateTauMs { get; set; } = 50;
    /// <summary>Effect fade-out time constant, milliseconds.</summary>
    public double DeactivateTauMs { get; set; } = 75;
    /// <summary>Scale the glass pedestals together with the icons.</summary>
    public bool ScaleBases { get; set; } = true;
    /// <summary>Scale the mirror reflections together with the icons.</summary>
    public bool ScaleReflections { get; set; } = true;
    /// <summary>Recompute element positions every frame while magnifying.</summary>
    public bool DynamicRelayout { get; set; } = true;
    /// <summary>Grow elements away from the screen edge instead of the geometric center.</summary>
    public bool EdgeAnchoredGrowth { get; set; } = true;
    /// <summary>Colored halo burst when an application is launched from the dock.</summary>
    public bool LaunchGlowEnabled { get; set; } = true;
    public int LaunchGlowMs { get; set; } = 700;
    /// <summary>Show the on-dock performance/geometry overlay.</summary>
    public bool DiagnosticMode { get; set; } = false;

    // Mirror reflection. These three live here rather than on DockTheme on purpose:
    // the reflection is a property of the dock, so the same flag, gap and width
    // apply to every colour theme and switching theme never changes them. They are
    // nullable because a config written before they moved out of the theme has no
    // such fields: null means "not set yet", and MainViewModel then seeds them from
    // the active theme, which used to carry them, so an existing setup keeps its look.
    /// <summary>Draw the mirror reflection under icons and widgets.</summary>
    public bool? ReflectionEnabled { get; set; }
    /// <summary>Gap in pixels between an element and the top of its reflection.</summary>
    public double? ReflectionGap { get; set; }
    /// <summary>Reflection width relative to the element (1.0 = same width).</summary>
    public double? ReflectionWidthScale { get; set; }

    // Hover / launch effects: the dock-wide pair shown in Settings ▸ Animations.
    // The render loop reads them for every icon and widget, so the whole bar
    // animates the same way. The "Default" prefix stays because configs written
    // before the per-item pickers were removed already store these names.
    public HoverEffect DefaultHoverEffect { get; set; } = HoverEffect.Zoom;
    public HoverEffect DefaultLaunchEffect { get; set; } = HoverEffect.Bounce;
    /// <summary>
    /// How far the launch effect throws the icon or widget: a 1..10 slider scaling
    /// the amplitude of the lift / swing / zoom / fade / glow, not its duration.
    /// <see cref="LaunchEffectStrengthDefault"/> (5) is exactly what the effects
    /// were always drawn with, so an existing configuration keeps its look; 10 is
    /// the biggest throw, 3.5×.
    /// </summary>
    public int LaunchEffectStrength { get; set; } = LaunchEffectStrengthDefault;
    public const int LaunchEffectStrengthMin = 1;
    public const int LaunchEffectStrengthMax = 10;
    public const int LaunchEffectStrengthDefault = 5;

    /// <summary>
    /// Amplitude multiplier for a launch-effect step: 1 → 0.2×, 5 → 1.0× (the
    /// historical size) and 10 → 3.5×. The lower half of the slider keeps the old
    /// 0.2× per step, the upper half opens up to the big throws; out-of-range
    /// values are clamped, so a hand edited config cannot make an icon leave the bar.
    /// </summary>
    public static double LaunchEffectAmplitude(int strength)
    {
        int step = Math.Clamp(strength, LaunchEffectStrengthMin, LaunchEffectStrengthMax);
        return step <= 5
            ? 0.2 * step
            : 1.0 + 0.5 * (step - 5);
    }
    public HoverEffect AddEffect { get; set; } = HoverEffect.Bounce;
    public HoverEffect RemoveEffect { get; set; } = HoverEffect.Fade;
    public HoverEffect ShowHideEffect { get; set; } = HoverEffect.Fade;

    // Positioning
    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public DockAlignment Alignment { get; set; } = DockAlignment.Center;
    /// <summary>
    /// Distance from the screen edge in pixels. Negative values slide the dock under
    /// the taskbar or off the edge; the range the Settings window offers is
    /// <see cref="EdgeDistanceMin"/>..<see cref="EdgeDistanceMax"/>.
    /// </summary>
    public int EdgeDistance { get; set; } = 8;
    public const int EdgeDistanceMin = -10;
    public const int EdgeDistanceMax = 300;
    public int Offset { get; set; } = 0;
    /// <summary>Monitor device name, or empty for the primary monitor.</summary>
    public string MonitorName { get; set; } = string.Empty;

    // Display mode
    public DisplayMode DisplayMode { get; set; } = DisplayMode.AlwaysVisible;
    /// <summary>
    /// In "Always visible" mode the dock lives in the normal band, so an
    /// always-on-top window can sit on it. When this is on, the lift the dock
    /// takes goes into the topmost band as well, i.e. above those windows.
    /// </summary>
    public bool LiftAboveTopmost { get; set; } = true;
    /// <summary>
    /// What brings the bar back to the front when a window covers it in
    /// "Always visible" mode: a click on a visible part of the bar (the default,
    /// and the only behaviour up to 0.3.3.0) or simply moving the pointer onto it.
    /// </summary>
    public BarActivationMode BarActivationMode { get; set; } = BarActivationMode.OnClick;
    public bool AutoHideEnabled { get; set; } = false;
    public int AutoHideShowDelayMs { get; set; } = 150;
    public int AutoHideHideDelayMs { get; set; } = 600;
    public int AutoHideActivationZone { get; set; } = 6;
    public bool AnimateAutoHide { get; set; } = true;
    public bool HideOnFullscreen { get; set; } = true;

    // Behavior
    public ClickBehavior DefaultClickBehavior { get; set; } = ClickBehavior.ActivateExisting;
    public bool ShowRunningIndicator { get; set; } = true;
    public bool ShowOpenNonDockedApps { get; set; } = false;
    public bool Locked { get; set; } = false;
    public int TooltipDelayMs { get; set; } = 400;
    public bool TooltipsEnabled { get; set; } = true;
    /// <summary>Tooltip opacity, 0.2–1.0 (user request: configurable tooltip look).</summary>
    public double TooltipOpacity { get; set; } = 0.92;
    /// <summary>Tooltip body font size in device-independent pixels.</summary>
    public double TooltipFontSize { get; set; } = 12;
    /// <summary>Tooltip title/text color as a hex value (e.g. "#F2F5F9").</summary>
    public string TooltipFontColor { get; set; } = "#F2F5F9";
    /// <summary>
    /// Tooltip background color as a hex value. Supports 6-digit (#RRGGBB) and
    /// 8-digit (#AARRGGBB) forms; the alpha channel is combined with the
    /// TooltipOpacity setting (§11 "background colour").
    /// </summary>
    public string TooltipBackgroundColor { get; set; } = "#1E242C";

    // Icons
    /// <summary>
    /// Show the small shortcut-arrow overlay on link icons (§9). When off, the
    /// plain target icon is used. Changing this regenerates the icon cache.
    /// </summary>
    public bool ShowShortcutArrows { get; set; } = true;

    // Widgets
    public int WidgetUpdateIntervalMs { get; set; } = 1000;

    // Performance
    public bool SuspendAnimationsWhenIdle { get; set; } = true;

    // Localization: empty = follow Windows
    public string Language { get; set; } = string.Empty;

    // Autostart
    public bool AutoStart { get; set; } = false;

    // Settings UI theme: "auto", "light", "dark"
    public string UiTheme { get; set; } = "auto";

    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; set; }
}