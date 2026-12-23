namespace DancingDock.Models;

/// <summary>
/// Geometric shape of the dockbar background. The shape is independent from the
/// colour theme: any shape can be combined with any theme (spec "Forme
/// geometriche personalizzabili" §3).
/// </summary>
public enum DockShape
{
    /// <summary>Rounded rectangle (the classic adaptive bar).</summary>
    Classic = 0,
    /// <summary>Elongated bar with semicircular ends.</summary>
    Capsule = 1,
    // 2 was "Glass Shelf", removed at the user's request. The value is left
    // unused so configurations saved for the shapes below keep their meaning.
    /// <summary>Thin floating plate under the icons.</summary>
    FloatingPlate = 3,
    /// <summary>Independent support pod under each icon/widget.</summary>
    IndividualPods = 4,
    /// <summary>Surface with chamfered (bevelled) corners.</summary>
    Chamfered = 5,
    // 6 was "Soft Curve", removed at the user's request.
    // 7 was "Glass Rail", removed at the user's request.
    /// <summary>No common background: icons keep shadows, reflections and indicators.</summary>
    FloatingIcons = 8,
}

/// <summary>
/// One customizable shape parameter shown in the settings gallery. The UI only
/// displays the parameters relevant to the selected shape (§6).
/// </summary>
public sealed record ShapeParamDef(string Id, string LabelKey, double Min, double Max, double Step, bool Percent);

/// <summary>
/// User-tunable parameters for the dockbar background shapes. Persisted in the
/// JSON configuration; missing values fall back to the defaults, so existing
/// configurations keep working (Classic remains the default shape, §8).
/// </summary>
public class DockShapeSettings
{
    /// <summary>Corner radius of the Classic / Individual Pods surfaces (px).</summary>
    public double CornerRadius { get; set; } = 14;

    /// <summary>
    /// Height of the Floating Plate / Individual Pods surfaces (px). 0 =
    /// automatic (a thin, sensible default per shape).
    /// </summary>
    public double BackgroundHeight { get; set; } = 0;

    /// <summary>Width of the chamfered corners (px).</summary>
    public double ChamferWidth { get; set; } = 12;

    /// <summary>Gap between two adjacent Individual Pods (px).</summary>
    public double PodSpacing { get; set; } = 8;

    /// <summary>Distance between the icons and the surface they rest on (px).</summary>
    public double IconBaseDistance { get; set; } = 6;

    /// <summary>Shadow intensity of the surface, 0..1.</summary>
    public double ShadowIntensity { get; set; } = 0.5;

    /// <summary>
    /// Reflection intensity multiplier applied to icon and widget reflections,
    /// 0..1 (1 = the theme's own reflection opacity).
    /// </summary>
    public double ReflectionIntensity { get; set; } = 1.0;

    /// <summary>Overall surface transparency, 0..1 (1 = fully opaque).</summary>
    public double Opacity { get; set; } = 1.0;

    public DockShapeSettings Clone() => (DockShapeSettings)MemberwiseClone();

    /// <summary>Reads a parameter by id (used by the settings UI).</summary>
    public double Get(string id) => id switch
    {
        "CornerRadius" => CornerRadius,
        "BackgroundHeight" => BackgroundHeight,
        "ChamferWidth" => ChamferWidth,
        "PodSpacing" => PodSpacing,
        "IconBaseDistance" => IconBaseDistance,
        "ShadowIntensity" => ShadowIntensity,
        "ReflectionIntensity" => ReflectionIntensity,
        "Opacity" => Opacity,
        _ => 0,
    };

    /// <summary>Writes a parameter by id (used by the settings UI).</summary>
    public void Set(string id, double value)
    {
        switch (id)
        {
            case "CornerRadius": CornerRadius = value; break;
            case "BackgroundHeight": BackgroundHeight = value; break;
            case "ChamferWidth": ChamferWidth = value; break;
            case "PodSpacing": PodSpacing = value; break;
            case "IconBaseDistance": IconBaseDistance = value; break;
            case "ShadowIntensity": ShadowIntensity = value; break;
            case "ReflectionIntensity": ReflectionIntensity = value; break;
            case "Opacity": Opacity = value; break;
        }
    }

    /// <summary>
    /// The parameters relevant to the given shape (§6: "mostrare esclusivamente i
    /// parametri pertinenti alla forma selezionata").
    /// </summary>
    public static IReadOnlyList<ShapeParamDef> RelevantParameters(DockShape shape)
    {
        var shadow = new ShapeParamDef("ShadowIntensity", "ShapeParam_ShadowIntensity", 0, 1, 0.05, true);
        var reflection = new ShapeParamDef("ReflectionIntensity", "ShapeParam_ReflectionIntensity", 0, 1, 0.05, true);
        var opacity = new ShapeParamDef("Opacity", "ShapeParam_Opacity", 0.05, 1, 0.05, true);
        var corner = new ShapeParamDef("CornerRadius", "ShapeParam_CornerRadius", 0, 40, 1, false);
        var baseDistance = new ShapeParamDef("IconBaseDistance", "ShapeParam_IconBaseDistance", 0, 40, 1, false);

        return shape switch
        {
            DockShape.Classic => new[] { corner, shadow, reflection, opacity },
            DockShape.Capsule => new[] { shadow, reflection, opacity },
            DockShape.FloatingPlate => new[]
            {
                new ShapeParamDef("BackgroundHeight", "ShapeParam_BackgroundHeight", 0, 40, 1, false),
                baseDistance, shadow, reflection, opacity,
            },
            DockShape.IndividualPods => new[]
            {
                corner,
                new ShapeParamDef("PodSpacing", "ShapeParam_PodSpacing", 0, 30, 1, false),
                baseDistance, shadow, reflection, opacity,
            },
            DockShape.Chamfered => new[]
            {
                new ShapeParamDef("ChamferWidth", "ShapeParam_ChamferWidth", 0, 40, 1, false),
                shadow, reflection, opacity,
            },
            // Floating Icons draws no surface: only the reflection multiplier applies.
            DockShape.FloatingIcons => new[] { reflection },
            _ => Array.Empty<ShapeParamDef>(),
        };
    }

    /// <summary>Localization key of the shape name (gallery + combo).</summary>
    public static string LocalizationKey(DockShape shape) => "Shape_" + shape;

    /// <summary>Parses a shape name; unknown values fall back to Classic (§8).</summary>
    public static DockShape Parse(string? name) => name switch
    {
        nameof(DockShape.Capsule) => DockShape.Capsule,
        nameof(DockShape.FloatingPlate) => DockShape.FloatingPlate,
        nameof(DockShape.IndividualPods) => DockShape.IndividualPods,
        nameof(DockShape.Chamfered) => DockShape.Chamfered,
        nameof(DockShape.FloatingIcons) => DockShape.FloatingIcons,
        _ => DockShape.Classic,
    };
}