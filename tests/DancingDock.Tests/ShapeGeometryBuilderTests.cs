using System.Text.Json;
using DancingDock.Models;
using DancingDock.Rendering;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the geometric shape system (spec "Forme geometriche
/// personalizzabili"): geometry generation, parameter relevance, persistence
/// and backward compatibility with configurations saved before the feature.
/// </summary>
public class ShapeGeometryBuilderTests
{
    private static DockTheme Theme() => new()
    {
        Name = "Test",
        BarVisible = true,
        BarColor = "#80AAB4F5",
        BorderColor = "#50C8D8FF",
        BorderThickness = 1.0,
        ShadowColor = "#000000",
        ShadowBlur = 10,
        GlowColor = "#66AAB4F5",
    };

    private static ShapeGeometryBuilder.BuildInput Input(
        DockShape shape,
        BarGeometryCalculator.BarRect? rect = null,
        IReadOnlyList<(double Start, double End)>? spans = null) => new()
    {
        Shape = shape,
        Params = new DockShapeSettings(),
        Rect = rect ?? new BarGeometryCalculator.BarRect(10, 20, 300, 60),
        SlotSpans = spans ?? new List<(double, double)> { (10, 50), (60, 100), (110, 150) },
        BandCrossStart = 20,
        BandCrossEnd = 80,
        IsHorizontal = true,
        Theme = Theme(),
    };

    [Theory]
    [InlineData(DockShape.Classic)]
    [InlineData(DockShape.Capsule)]
    [InlineData(DockShape.FloatingPlate)]
    [InlineData(DockShape.IndividualPods)]
    [InlineData(DockShape.Chamfered)]
    public void Build_EverySurfaceShape_ProducesLayers(DockShape shape)
    {
        var drawing = ShapeGeometryBuilder.Build(Input(shape));
        Assert.NotEmpty(drawing.Layers);
        foreach (var layer in drawing.Layers)
            Assert.NotNull(layer.Geometry);
    }

    [Fact]
    public void Build_FloatingIcons_ProducesNoBackground()
    {
        // §2: no common background, icons keep shadows/reflections/indicators.
        var drawing = ShapeGeometryBuilder.Build(Input(DockShape.FloatingIcons));
        Assert.Empty(drawing.Layers);
        Assert.Empty(drawing.PodGeometries);
    }

    [Fact]
    public void Build_Classic_HugsTheBarRect()
    {
        var rect = new BarGeometryCalculator.BarRect(10, 20, 300, 60);
        var drawing = ShapeGeometryBuilder.Build(Input(DockShape.Classic, rect));
        var bounds = drawing.Layers[0].Geometry.Bounds;
        Assert.Equal(10, bounds.X, 3);
        Assert.Equal(20, bounds.Y, 3);
        Assert.Equal(300, bounds.Width, 3);
        Assert.Equal(60, bounds.Height, 3);
    }

    [Fact]
    public void Build_Capsule_RadiusIsHalfTheSmallerSide()
    {
        // A capsule of height 60 must span exactly the rect: the semicircular
        // ends are clamped to half the smaller side, never beyond the rect.
        var rect = new BarGeometryCalculator.BarRect(0, 0, 200, 60);
        var drawing = ShapeGeometryBuilder.Build(Input(DockShape.Capsule, rect));
        var geometry = Assert.IsType<System.Windows.Media.RectangleGeometry>(drawing.Layers[0].Geometry);
        Assert.Equal(30, geometry.RadiusX, 3);
        Assert.Equal(30, geometry.RadiusY, 3);
        var bounds = geometry.Bounds;
        Assert.Equal(0, bounds.X, 3);
        Assert.Equal(200, bounds.Width, 3);
        Assert.Equal(60, bounds.Height, 3);
    }

    [Fact]
    public void Build_Chamfered_StaysInsideTheRect()
    {
        var rect = new BarGeometryCalculator.BarRect(5, 5, 100, 40);
        var drawing = ShapeGeometryBuilder.Build(Input(DockShape.Chamfered, rect));
        var geometry = drawing.Layers[0].Geometry;
        var path = geometry.GetFlattenedPathGeometry();
        var figure = Assert.Single(path.Figures);
        Assert.Equal(new System.Windows.Point(17, 5), figure.StartPoint);
        var vertices = new List<System.Windows.Point>();
        foreach (var segment in figure.Segments)
        {
            switch (segment)
            {
                case System.Windows.Media.LineSegment line:
                    vertices.Add(line.Point);
                    break;
                case System.Windows.Media.PolyLineSegment poly:
                    vertices.AddRange(poly.Points);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unexpected chamfer segment type: {segment.GetType().Name}");
            }
        }

        Assert.True(figure.IsClosed);
        if (vertices.Count == 0 || vertices[^1] != figure.StartPoint)
            vertices.Add(figure.StartPoint);

        var expected = new[]
        {
            new System.Windows.Point(93, 5),
            new System.Windows.Point(105, 17),
            new System.Windows.Point(105, 33),
            new System.Windows.Point(93, 45),
            new System.Windows.Point(17, 45),
            new System.Windows.Point(5, 33),
            new System.Windows.Point(5, 17),
            new System.Windows.Point(17, 5),
        };
        Assert.Equal(expected, vertices);

        var bounds = geometry.Bounds;
        Assert.InRange(bounds.X, 5, 17); // chamfer cuts the corner
        Assert.InRange(bounds.Right, 100, 105);
        Assert.InRange(bounds.Height, 28, 40);
    }

    [Fact]
    public void Build_IndividualPods_OnePodPerSlot()
    {
        var spans = new List<(double, double)> { (10, 50), (60, 100), (110, 150) };
        var drawing = ShapeGeometryBuilder.Build(Input(DockShape.IndividualPods, spans: spans));
        Assert.Equal(3, drawing.PodGeometries.Count);

        // Each pod hugs its own slot (minus half the pod spacing on each side).
        for (int i = 0; i < spans.Count; i++)
        {
            var bounds = drawing.PodGeometries[i].Bounds;
            Assert.InRange(bounds.X, spans[i].Item1 - 1, spans[i].Item1 + 5);
            Assert.InRange(bounds.Right, spans[i].Item2 - 5, spans[i].Item2 + 1);
        }
    }

    [Fact]
    public void Build_IndividualPods_PodsGrowWithTheSlots()
    {
        // §5: the individual supports enlarge together with their element.
        var narrow = new List<(double, double)> { (10, 30) };
        var wide = new List<(double, double)> { (10, 90) };
        double narrowWidth = ShapeGeometryBuilder.Build(Input(DockShape.IndividualPods, spans: narrow))
            .PodGeometries[0].Bounds.Width;
        double wideWidth = ShapeGeometryBuilder.Build(Input(DockShape.IndividualPods, spans: wide))
            .PodGeometries[0].Bounds.Width;
        Assert.True(wideWidth > narrowWidth);
    }

    [Fact]
    public void Build_FloatingPlate_AndPods_SitBelowTheBand()
    {
        foreach (var shape in new[] { DockShape.FloatingPlate, DockShape.IndividualPods })
        {
            var drawing = ShapeGeometryBuilder.Build(Input(shape));
            Assert.NotEmpty(drawing.Layers);
            // Surface top = band bottom + icon-base distance (default 6).
            Assert.True(drawing.Layers[0].Geometry.Bounds.Top >= 86,
                $"{shape} must rest below the icon band");
        }
    }

    [Fact]
    public void Build_OpacityParameter_ScalesTheFillAlpha()
    {
        var input = Input(DockShape.Classic);
        input.Params.Opacity = 0.5;
        var drawing = ShapeGeometryBuilder.Build(input);
        var fill = Assert.IsType<System.Windows.Media.SolidColorBrush>(drawing.Layers[0].Fill);
        // Theme bar colour alpha is 0x80 (128); at 50% opacity it must halve.
        Assert.Equal(64d, fill.Color.A, 2);
    }

    [Fact]
    public void Build_VerticalDock_StaysInWindowCoordinates()
    {
        var input = Input(DockShape.Classic, new BarGeometryCalculator.BarRect(30, 10, 50, 400));
        input.IsHorizontal = false;
        var drawing = ShapeGeometryBuilder.Build(input);
        var bounds = drawing.Layers[0].Geometry.Bounds;
        // Vertical dock: the cross axis (x) is the bar thickness, the axis (y) its length.
        Assert.Equal(30, bounds.X, 3);
        Assert.Equal(10, bounds.Y, 3);
        Assert.Equal(50, bounds.Width, 3);
        Assert.Equal(400, bounds.Height, 3);
    }

    [Fact]
    public void Build_ShadowIntensity_IsCarriedToTheDrawing()
    {
        var input = Input(DockShape.Classic);
        input.Params.ShadowIntensity = 0.25;
        var drawing = ShapeGeometryBuilder.Build(input);
        Assert.Equal(0.25d, drawing.ShadowOpacity, 3);
    }
}

/// <summary>
/// Tests for the shape settings model: defaults, parameter relevance per
/// shape, name parsing and JSON backward compatibility (§8).
/// </summary>
public class DockShapeSettingsTests
{
    [Fact]
    public void Defaults_ClassicIsTheDefaultShape()
    {
        var settings = new AppSettings();
        Assert.Equal(DockShape.Classic, settings.ActiveShape);
        Assert.NotNull(settings.ShapeParams);
        Assert.Equal(14, settings.ShapeParams.CornerRadius);
    }

    [Fact]
    public void GetSet_RoundTrips()
    {
        var p = new DockShapeSettings();
        p.Set("PodSpacing", 33);
        p.Set("Opacity", 0.4);
        Assert.Equal(33, p.Get("PodSpacing"));
        Assert.Equal(0.4, p.Get("Opacity"));
    }

    [Theory]
    [InlineData(DockShape.Classic, "CornerRadius")]
    [InlineData(DockShape.FloatingPlate, "BackgroundHeight")]
    [InlineData(DockShape.IndividualPods, "PodSpacing")]
    [InlineData(DockShape.Chamfered, "ChamferWidth")]
    public void RelevantParameters_ContainsShapeSpecific(DockShape shape, string paramId)
    {
        var defs = DockShapeSettings.RelevantParameters(shape);
        Assert.Contains(defs, d => d.Id == paramId);
    }

    [Fact]
    public void RelevantParameters_Classic_HidesShelfParameters()
    {
        var defs = DockShapeSettings.RelevantParameters(DockShape.Classic);
        Assert.DoesNotContain(defs, d => d.Id == "PodSpacing");
        Assert.DoesNotContain(defs, d => d.Id == "ChamferWidth");
    }

    [Fact]
    public void RelevantParameters_FloatingIcons_OnlyReflection()
    {
        // No surface is drawn, so only the reflection multiplier applies.
        var defs = DockShapeSettings.RelevantParameters(DockShape.FloatingIcons);
        Assert.Single(defs);
        Assert.Equal("ReflectionIntensity", defs[0].Id);
    }

    [Theory]
    [InlineData("Capsule", DockShape.Capsule)]
    [InlineData("FloatingIcons", DockShape.FloatingIcons)]
    // Removed shapes (Glass Shelf / Glass Rail / Soft Curve) fall back to Classic.
    [InlineData("GlassShelf", DockShape.Classic)]
    [InlineData("GlassRail", DockShape.Classic)]
    [InlineData("DoesNotExist", DockShape.Classic)]
    [InlineData(null, DockShape.Classic)]
    public void Parse_UnknownFallsBackToClassic(string? name, DockShape expected)
    {
        Assert.Equal(expected, DockShapeSettings.Parse(name));
    }

    [Fact]
    public void LegacyConfig_WithoutShapeFields_LoadsAsClassic()
    {
        // §8: configurations saved before the shape feature must keep working,
        // with Classic as the default shape.
        string legacyJson = """
        {
            "SchemaVersion": 1,
            "Settings": { "ActiveTheme": "Glass 3D", "IconSize": 48 },
            "Items": [],
            "CustomThemes": []
        }
        """;
        var config = JsonSerializer.Deserialize<Configuration.AppConfig>(legacyJson);
        Assert.NotNull(config);
        Assert.Equal(DockShape.Classic, config!.Settings.ActiveShape);
        Assert.NotNull(config.Settings.ShapeParams);
        Assert.Equal(14, config.Settings.ShapeParams.CornerRadius);
    }

    [Fact]
    public void Migrate_RemovedShapeValue_FallsBackToClassic()
    {
        // "Soft Curve" (value 6) was removed; a configuration saved with it
        // deserialises to an undefined enum value and must be normalised to
        // Classic on load rather than rendering nothing.
        var config = new Configuration.AppConfig
        {
            Settings = new AppSettings { ActiveShape = (DockShape)6 },
        };
        Configuration.ConfigService.Migrate(config);
        Assert.Equal(DockShape.Classic, config.Settings.ActiveShape);
    }

    [Fact]
    public void Migrate_ValidShapeValue_IsPreserved()
    {
        // Shapes that still exist keep their numeric value across migration
        // (the enum gaps at 2/6/7 must not shift FloatingIcons=8).
        var config = new Configuration.AppConfig
        {
            Settings = new AppSettings { ActiveShape = DockShape.FloatingIcons },
        };
        Configuration.ConfigService.Migrate(config);
        Assert.Equal(DockShape.FloatingIcons, config.Settings.ActiveShape);
        Assert.Equal(8, (int)DockShape.FloatingIcons);
    }

    [Fact]
    public void ShapeSettings_RoundTripThroughJson()
    {
        var settings = new AppSettings
        {
            ActiveShape = DockShape.FloatingPlate,
        };
        settings.ShapeParams.BackgroundHeight = 27;
        settings.ShapeParams.Opacity = 0.7;

        string json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.Equal(DockShape.FloatingPlate, restored!.ActiveShape);
        Assert.Equal(27, restored.ShapeParams.BackgroundHeight);
        Assert.Equal(0.7d, restored.ShapeParams.Opacity, 3);
    }
}

/// <summary>
/// Verifies that every shape and shape-parameter localization key resolves in
/// both languages (runs against the compiled assembly, so it catches a key
/// that is present in source but missing from the built dictionary).
/// </summary>
public class ShapeLocalizationTests
{
    private static readonly DockShape[] AllShapes =
    {
        DockShape.Classic, DockShape.Capsule, DockShape.FloatingPlate,
        DockShape.IndividualPods, DockShape.Chamfered, DockShape.FloatingIcons,
    };

    [Fact]
    public void ShapeNames_ResolveInBothLanguages()
    {
        var loc = new DancingDock.Localization.LocalizationManager("en");
        foreach (var shape in AllShapes)
        {
            string key = DockShapeSettings.LocalizationKey(shape);
            loc.SetLanguage("en");
            string en = loc.Get(key);
            loc.SetLanguage("it");
            string it = loc.Get(key);
            // A missing key falls back to the raw key, so neither may equal it.
            Assert.NotEqual(key, en);
            Assert.NotEqual(key, it);
            Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.False(string.IsNullOrWhiteSpace(it));
        }
    }

    [Theory]
    [InlineData(DockShape.Classic)]
    [InlineData(DockShape.Capsule)]
    [InlineData(DockShape.FloatingPlate)]
    [InlineData(DockShape.IndividualPods)]
    [InlineData(DockShape.Chamfered)]
    [InlineData(DockShape.FloatingIcons)]
    public void ShapeParameterLabels_ResolveInBothLanguages(DockShape shape)
    {
        var loc = new DancingDock.Localization.LocalizationManager("en");
        foreach (var def in DockShapeSettings.RelevantParameters(shape))
        {
            loc.SetLanguage("en");
            string en = loc.Get(def.LabelKey);
            loc.SetLanguage("it");
            string it = loc.Get(def.LabelKey);
            Assert.NotEqual(def.LabelKey, en);
            Assert.NotEqual(def.LabelKey, it);
        }
    }
}