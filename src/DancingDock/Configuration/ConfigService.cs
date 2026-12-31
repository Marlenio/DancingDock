using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DancingDock.Models;
using DancingDock.Services;

namespace DancingDock.Configuration;

/// <summary>Root of the persisted configuration document.</summary>
public class AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public AppSettings Settings { get; set; } = new();
    public List<DockItem> Items { get; set; } = new();
    /// <summary>User-created / customized themes (built-ins are re-created at runtime).</summary>
    public List<DockTheme> CustomThemes { get; set; } = new();

    // Keep unknown root fields when a current-schema document is loaded and saved.
    // Future schema versions are rejected before any save, so their data is not
    // silently discarded or downgraded.
    [JsonExtensionData]
    public Dictionary<string, object>? Extra { get; set; }
}

/// <summary>
/// Loads and saves the configuration with atomic writes, automatic backup of
/// the previous version and recovery from corrupted files.
/// </summary>
public class ConfigService
{
    public const string AppFolderName = "DancingDock";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigDirectory { get; }
    public string ConfigFilePath => Path.Combine(ConfigDirectory, "config.json");
    public string BackupFilePath => ConfigFilePath + ".bak";
    public string IconCacheDirectory => Path.Combine(ConfigDirectory, "IconCache");
    public string LogDirectory => Path.Combine(ConfigDirectory, "Logs");
    public string AssetsDirectory => Path.Combine(ConfigDirectory, "Assets");

    public ConfigService(string? configDirectory = null)
    {
        ConfigDirectory = configDirectory ?? ResolveConfigDirectory();
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(IconCacheDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(AssetsDirectory);
    }

    /// <summary>
    /// Portable mode: a "Data" folder next to the executable (or a portable.dat
    /// marker) makes the app store everything locally without touching %APPDATA%.
    /// </summary>
    public static string ResolveConfigDirectory()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string portableMarker = Path.Combine(baseDir, "portable.dat");
            string dataDir = Path.Combine(baseDir, "Data");
            if (File.Exists(portableMarker) || Directory.Exists(dataDir))
                return dataDir;
        }
        catch
        {
            // fall through to %APPDATA%
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, AppFolderName);
    }

    public AppConfig Load()
    {
        // A future document must never be replaced by a recovery/save operation:
        // its unknown fields belong to a newer version of the application.
        EnsureNoFutureSchemaFile(ConfigFilePath);

        AppConfig? config = TryLoadFile(ConfigFilePath);
        if (config != null) return config;

        Logger.Warn("Main configuration file missing or invalid, trying backup.");
        EnsureNoFutureSchemaFile(BackupFilePath);
        config = TryLoadFile(BackupFilePath);
        if (config != null)
        {
            Logger.Info("Recovered configuration from backup.");
            try
            {
                // Repair the main file immediately and atomically. Save refuses
                // to copy an invalid main file over the valid backup.
                Save(config);
            }
            catch (Exception ex)
            {
                Logger.Error($"Could not repair recovered configuration: {ex.Message}");
            }
            return config;
        }

        Logger.Info("No valid configuration found, using defaults.");
        return new AppConfig();
    }

    private AppConfig? TryLoadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                ?? throw new InvalidDataException("Configuration is empty.");
            return Migrate(config);
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to read configuration '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>Applies schema migrations and normalizes deserialized data.</summary>
    public static AppConfig Migrate(AppConfig config)
    {
        if (config == null) throw new InvalidDataException("Configuration is empty.");
        EnsureSupportedSchema(config);

        config.Settings ??= new AppSettings();
        config.Items ??= new List<DockItem>();
        config.CustomThemes ??= new List<DockTheme>();
        config.Items = config.Items.Where(item => item != null).ToList();
        config.CustomThemes = config.CustomThemes.Where(theme => theme != null).ToList();

        NormalizeSettings(config.Settings);
        foreach (var item in config.Items) NormalizeItem(item);
        foreach (var theme in config.CustomThemes) NormalizeTheme(theme);

        if (config.SchemaVersion < 1) config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        return config;
    }

    private static void EnsureSupportedSchema(AppConfig config)
    {
        if (config.SchemaVersion > AppConfig.CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Configuration schema {config.SchemaVersion} is newer than supported schema {AppConfig.CurrentSchemaVersion}.");
    }

    private static void EnsureNoFutureSchemaFile(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!string.Equals(property.Name, "SchemaVersion", StringComparison.OrdinalIgnoreCase)) continue;
                    double schema = 0;
                    if (property.Value.ValueKind == JsonValueKind.Number)
                    {
                        schema = property.Value.GetDouble();
                    }
                    else if (property.Value.ValueKind == JsonValueKind.String
                        && double.TryParse(property.Value.GetString(), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out schema))
                    {
                        // Keep the parsed value for the check below.
                    }
                    else
                    {
                        continue;
                    }
                    if (schema > AppConfig.CurrentSchemaVersion)
                        throw new InvalidDataException(
                            $"Configuration '{path}' uses schema {schema}, which is newer than supported schema {AppConfig.CurrentSchemaVersion}.");
                }
            }
        }
        catch (JsonException)
        {
            // Invalid JSON is handled by TryLoadFile; it must not be backed up.
        }
    }

    private static double Normalize(double value, double fallback, double min, double max)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static double? NormalizeNullable(double? value, double? fallback, double min, double max)
        => value is double v && double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static void NormalizeSettings(AppSettings s)
    {
        s.ActiveTheme = string.IsNullOrWhiteSpace(s.ActiveTheme) ? "Glass 3D" : s.ActiveTheme;
        s.MonitorName ??= string.Empty;
        s.Language ??= string.Empty;
        s.UiTheme ??= "auto";
        s.TooltipFontColor ??= "#F2F5F9";
        s.TooltipBackgroundColor ??= "#1E242C";

        s.IconSize = Normalize(s.IconSize, 48, 24, 96);
        s.IconSpacing = Normalize(s.IconSpacing, 10, 0, 40);
        s.MaxIconSize = Normalize(s.MaxIconSize, 80, 48, 160);
        s.MagnificationRadius = Normalize(s.MagnificationRadius, 140, 0, 100000);
        s.MagnificationIntensity = Normalize(s.MagnificationIntensity, 1, 0, 10);
        s.AnimationDurationMs = Normalize(s.AnimationDurationMs, 180, 0, 600);
        s.LiftAmount = Normalize(s.LiftAmount, 10, 0, 40);
        s.MagnificationRadiusItems = Normalize(s.MagnificationRadiusItems, 1.7, 0.5, 5);
        s.MagnificationMaxScale = Normalize(s.MagnificationMaxScale, 1.55, 1, 2);
        s.TrackTauMs = Normalize(s.TrackTauMs, 30, 5, 100);
        s.ActivateTauMs = Normalize(s.ActivateTauMs, 50, 10, 200);
        s.DeactivateTauMs = Normalize(s.DeactivateTauMs, 75, 10, 300);
        s.LaunchGlowMs = (int)Normalize(s.LaunchGlowMs, 700, 400, 1000);
        s.LaunchEffectStrength = (int)Normalize(s.LaunchEffectStrength, AppSettings.LaunchEffectStrengthDefault,
            AppSettings.LaunchEffectStrengthMin, AppSettings.LaunchEffectStrengthMax);
        s.EdgeDistance = (int)Normalize(s.EdgeDistance, 8, AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax);
        s.Offset = (int)Normalize(s.Offset, 0, -4000, 4000);
        s.AutoHideShowDelayMs = (int)Normalize(s.AutoHideShowDelayMs, 150, 0, 60000);
        s.AutoHideHideDelayMs = (int)Normalize(s.AutoHideHideDelayMs, 600, 0, 60000);
        s.AutoHideActivationZone = (int)Normalize(s.AutoHideActivationZone, 6, 0, 1000);
        s.TooltipDelayMs = (int)Normalize(s.TooltipDelayMs, 400, 0, 60000);
        s.TooltipOpacity = Normalize(s.TooltipOpacity, 0.92, 0.2, 1);
        s.TooltipFontSize = Normalize(s.TooltipFontSize, 12, 8, 24);
        s.WidgetUpdateIntervalMs = (int)Normalize(s.WidgetUpdateIntervalMs, 1000, 250, 5000);
        s.BarPadding = Normalize(s.BarPadding, 10, 0, 40);
        s.BarPaddingLeft = NormalizeNullable(s.BarPaddingLeft, null, 0, 40);
        s.BarPaddingRight = NormalizeNullable(s.BarPaddingRight, null, 0, 40);
        s.BarPaddingTop = NormalizeNullable(s.BarPaddingTop, null, 0, 40);
        s.BarPaddingBottom = NormalizeNullable(s.BarPaddingBottom, null, 0, 40);
        s.BarCornerRadiusOverride = NormalizeNullable(s.BarCornerRadiusOverride, null, 0, 40);
        s.ReflectionGap = NormalizeNullable(s.ReflectionGap, null, 0, 20);
        s.ReflectionWidthScale = NormalizeNullable(s.ReflectionWidthScale, null, 0.5, 2);

        if (!Enum.IsDefined(s.ActiveShape)) s.ActiveShape = DockShape.Classic;
        if (!Enum.IsDefined(s.BarHeightMode)) s.BarHeightMode = BarHeightMode.Fixed;
        if (!Enum.IsDefined(s.HorizontalDisplacementLimit)) s.HorizontalDisplacementLimit = DisplacementLimit.Balanced;
        if (!Enum.IsDefined(s.MagnificationCurve)) s.MagnificationCurve = DancingDock.Rendering.MagnificationCurve.RaisedCosine;
        if (!Enum.IsDefined(s.Edge)) s.Edge = DockEdge.Bottom;
        if (!Enum.IsDefined(s.Alignment)) s.Alignment = DockAlignment.Center;
        if (!Enum.IsDefined(s.DisplayMode)) s.DisplayMode = DisplayMode.AlwaysVisible;
        if (!Enum.IsDefined(s.BarActivationMode)) s.BarActivationMode = BarActivationMode.OnClick;
        if (!Enum.IsDefined(s.DefaultClickBehavior)) s.DefaultClickBehavior = ClickBehavior.ActivateExisting;
        if (!Enum.IsDefined(s.DefaultHoverEffect)) s.DefaultHoverEffect = HoverEffect.Zoom;
        if (!Enum.IsDefined(s.DefaultLaunchEffect)) s.DefaultLaunchEffect = HoverEffect.Bounce;
        if (!Enum.IsDefined(s.AddEffect)) s.AddEffect = HoverEffect.Bounce;
        if (!Enum.IsDefined(s.RemoveEffect)) s.RemoveEffect = HoverEffect.Fade;
        if (!Enum.IsDefined(s.ShowHideEffect)) s.ShowHideEffect = HoverEffect.Fade;

        s.ShapeParams ??= new DockShapeSettings();
        NormalizeShapeParams(s.ShapeParams);
    }

    private static void NormalizeShapeParams(DockShapeSettings p)
    {
        p.CornerRadius = Normalize(p.CornerRadius, 14, 0, 40);
        p.BackgroundHeight = Normalize(p.BackgroundHeight, 0, 0, 40);
        p.ChamferWidth = Normalize(p.ChamferWidth, 12, 0, 40);
        p.PodSpacing = Normalize(p.PodSpacing, 8, 0, 30);
        p.IconBaseDistance = Normalize(p.IconBaseDistance, 6, 0, 40);
        p.ShadowIntensity = Normalize(p.ShadowIntensity, 0.5, 0, 1);
        p.ReflectionIntensity = Normalize(p.ReflectionIntensity, 1, 0, 1);
        p.Opacity = Normalize(p.Opacity, 1, 0.05, 1);
    }

    private static void NormalizeItem(DockItem item)
    {
        item.Name ??= string.Empty;
        item.Target ??= string.Empty;
        item.Arguments ??= string.Empty;
        item.WorkingDirectory ??= string.Empty;
        item.CustomIconPath ??= string.Empty;
        item.Description ??= string.Empty;
        item.CustomTooltip ??= string.Empty;
        item.WidgetColor ??= string.Empty;
        item.WidgetBackgroundColor ??= string.Empty;
        item.WidgetDisk ??= string.Empty;
        item.WidgetGpu ??= string.Empty;
        item.WidgetAppPath ??= string.Empty;
        item.WidgetAppArguments ??= string.Empty;
        item.WidgetAppWorkingDir ??= string.Empty;
        item.WidgetBinIconEmptyPath ??= string.Empty;
        item.WidgetBinIconFullPath ??= string.Empty;
        item.AppUserModelId ??= string.Empty;
        item.WidgetIndicatorColor ??= string.Empty;
        item.WidgetTextColor ??= string.Empty;
        item.WidgetHandColor ??= string.Empty;

        if (!Enum.IsDefined(item.Kind)) item.Kind = DockItemType.Application;
        if (!Enum.IsDefined(item.ClickBehavior)) item.ClickBehavior = ClickBehavior.ActivateExisting;
        if (!Enum.IsDefined(item.HoverEffect)) item.HoverEffect = HoverEffect.Zoom;
        if (!Enum.IsDefined(item.LaunchEffect)) item.LaunchEffect = HoverEffect.Bounce;
        if (!Enum.IsDefined(item.WidgetKind)) item.WidgetKind = WidgetKind.Cpu;
        if (!Enum.IsDefined(item.WidgetIconMode)) item.WidgetIconMode = WidgetIconMode.Original;
        item.CustomSize = item.CustomSize is double size && double.IsFinite(size)
            ? Math.Clamp(size, 1, 1024) : null;
        item.WidgetUpdateIntervalMs = item.WidgetUpdateIntervalMs is int interval
            ? Math.Clamp(interval, 250, 5000) : null;
        item.WidgetOpacity = Normalize(item.WidgetOpacity, 1, 0.2, 1);
    }

    private static void NormalizeTheme(DockTheme theme)
    {
        theme.Name = string.IsNullOrWhiteSpace(theme.Name) ? "Custom" : theme.Name;
        theme.DisplayName = string.IsNullOrWhiteSpace(theme.DisplayName) ? theme.Name : theme.DisplayName;
        theme.PedestalColorTop ??= "#66FFFFFF";
        theme.PedestalColorBottom ??= "#224060A0";
        theme.BorderColor ??= "#88FFFFFF";
        theme.ShadowColor ??= "#000000";
        theme.IndicatorColor ??= "#FF54D98C";
        theme.BarColor ??= "#33101820";
        theme.LabelColor ??= "#E6FFFFFF";
        theme.GlowColor ??= "#6666CCFF";
        theme.PedestalOpacity = Normalize(theme.PedestalOpacity, 0.35, 0, 1);
        theme.PedestalCornerRadius = Normalize(theme.PedestalCornerRadius, 14, 0, 1000);
        theme.PedestalPadding = Normalize(theme.PedestalPadding, 6, 0, 1000);
        theme.BorderThickness = Normalize(theme.BorderThickness, 1, 0, 1000);
        theme.ShadowIntensity = Normalize(theme.ShadowIntensity, 0.55, 0, 1);
        theme.ShadowBlur = Normalize(theme.ShadowBlur, 12, 0, 1000);
        theme.ReflectionHeightRatio = Normalize(theme.ReflectionHeightRatio, 0.35, 0, 10);
        theme.ReflectionOpacity = Normalize(theme.ReflectionOpacity, 0.35, 0, 1);
        theme.ReflectionGap = Normalize(theme.ReflectionGap, 0, 0, 1000);
        theme.ReflectionWidthScale = Normalize(theme.ReflectionWidthScale, 1, 0.1, 10);
        theme.IndicatorIntensity = Normalize(theme.IndicatorIntensity, 0.9, 0, 1);
        theme.IndicatorSize = Normalize(theme.IndicatorSize, 6, 0, 1000);
        theme.BarCornerRadius = Normalize(theme.BarCornerRadius, 18, 0, 1000);
        theme.LabelFontSize = Normalize(theme.LabelFontSize, 11, 1, 1000);
    }

    private static void RequireEnum<T>(T value, string name) where T : struct, Enum
    {
        if (!Enum.IsDefined(value)) throw new InvalidDataException($"Undefined {name} value.");
    }

    private static void RequireRange(double value, double min, double max, string name)
    {
        if (!double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException($"Invalid {name} value.");
    }

    private static void RequireNullableRange(double? value, double min, double max, string name)
    {
        if (value is double v) RequireRange(v, min, max, name);
    }

    private static void ValidateImported(AppConfig config)
    {
        EnsureSupportedSchema(config);
        if (config.Settings == null || config.Items == null || config.CustomThemes == null)
            throw new InvalidDataException("Imported configuration has null root collections or settings.");

        var s = config.Settings;
        if (s.ShapeParams == null) throw new InvalidDataException("Imported ShapeParams is null.");
        RequireEnum(s.ActiveShape, nameof(s.ActiveShape));
        RequireEnum(s.BarHeightMode, nameof(s.BarHeightMode));
        RequireEnum(s.HorizontalDisplacementLimit, nameof(s.HorizontalDisplacementLimit));
        RequireEnum(s.MagnificationCurve, nameof(s.MagnificationCurve));
        RequireEnum(s.Edge, nameof(s.Edge));
        RequireEnum(s.Alignment, nameof(s.Alignment));
        RequireEnum(s.DisplayMode, nameof(s.DisplayMode));
        RequireEnum(s.BarActivationMode, nameof(s.BarActivationMode));
        RequireEnum(s.DefaultClickBehavior, nameof(s.DefaultClickBehavior));
        RequireEnum(s.DefaultHoverEffect, nameof(s.DefaultHoverEffect));
        RequireEnum(s.DefaultLaunchEffect, nameof(s.DefaultLaunchEffect));
        RequireEnum(s.AddEffect, nameof(s.AddEffect));
        RequireEnum(s.RemoveEffect, nameof(s.RemoveEffect));
        RequireEnum(s.ShowHideEffect, nameof(s.ShowHideEffect));

        RequireRange(s.IconSize, 24, 96, nameof(s.IconSize));
        RequireRange(s.IconSpacing, 0, 40, nameof(s.IconSpacing));
        RequireRange(s.MaxIconSize, 48, 160, nameof(s.MaxIconSize));
        RequireRange(s.MagnificationRadius, 0, 100000, nameof(s.MagnificationRadius));
        RequireRange(s.MagnificationIntensity, 0, 10, nameof(s.MagnificationIntensity));
        RequireRange(s.AnimationDurationMs, 0, 600, nameof(s.AnimationDurationMs));
        RequireRange(s.LiftAmount, 0, 40, nameof(s.LiftAmount));
        RequireRange(s.MagnificationRadiusItems, 0.5, 5, nameof(s.MagnificationRadiusItems));
        RequireRange(s.MagnificationMaxScale, 1, 2, nameof(s.MagnificationMaxScale));
        RequireRange(s.TrackTauMs, 5, 100, nameof(s.TrackTauMs));
        RequireRange(s.ActivateTauMs, 10, 200, nameof(s.ActivateTauMs));
        RequireRange(s.DeactivateTauMs, 10, 300, nameof(s.DeactivateTauMs));
        RequireRange(s.LaunchGlowMs, 400, 1000, nameof(s.LaunchGlowMs));
        RequireRange(s.LaunchEffectStrength, AppSettings.LaunchEffectStrengthMin, AppSettings.LaunchEffectStrengthMax,
            nameof(s.LaunchEffectStrength));
        RequireRange(s.EdgeDistance, AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax, nameof(s.EdgeDistance));
        RequireRange(s.Offset, -4000, 4000, nameof(s.Offset));
        RequireRange(s.AutoHideShowDelayMs, 0, 60000, nameof(s.AutoHideShowDelayMs));
        RequireRange(s.AutoHideHideDelayMs, 0, 60000, nameof(s.AutoHideHideDelayMs));
        RequireRange(s.AutoHideActivationZone, 0, 1000, nameof(s.AutoHideActivationZone));
        RequireRange(s.TooltipDelayMs, 0, 60000, nameof(s.TooltipDelayMs));
        RequireRange(s.TooltipOpacity, 0.2, 1, nameof(s.TooltipOpacity));
        RequireRange(s.TooltipFontSize, 8, 24, nameof(s.TooltipFontSize));
        RequireRange(s.WidgetUpdateIntervalMs, 250, 5000, nameof(s.WidgetUpdateIntervalMs));
        RequireRange(s.BarPadding, 0, 40, nameof(s.BarPadding));
        RequireNullableRange(s.BarPaddingLeft, 0, 40, nameof(s.BarPaddingLeft));
        RequireNullableRange(s.BarPaddingRight, 0, 40, nameof(s.BarPaddingRight));
        RequireNullableRange(s.BarPaddingTop, 0, 40, nameof(s.BarPaddingTop));
        RequireNullableRange(s.BarPaddingBottom, 0, 40, nameof(s.BarPaddingBottom));
        RequireNullableRange(s.BarCornerRadiusOverride, 0, 40, nameof(s.BarCornerRadiusOverride));
        RequireNullableRange(s.ReflectionGap, 0, 20, nameof(s.ReflectionGap));
        RequireNullableRange(s.ReflectionWidthScale, 0.5, 2, nameof(s.ReflectionWidthScale));

        var p = s.ShapeParams;
        RequireRange(p.CornerRadius, 0, 40, nameof(p.CornerRadius));
        RequireRange(p.BackgroundHeight, 0, 40, nameof(p.BackgroundHeight));
        RequireRange(p.ChamferWidth, 0, 40, nameof(p.ChamferWidth));
        RequireRange(p.PodSpacing, 0, 30, nameof(p.PodSpacing));
        RequireRange(p.IconBaseDistance, 0, 40, nameof(p.IconBaseDistance));
        RequireRange(p.ShadowIntensity, 0, 1, nameof(p.ShadowIntensity));
        RequireRange(p.ReflectionIntensity, 0, 1, nameof(p.ReflectionIntensity));
        RequireRange(p.Opacity, 0.05, 1, nameof(p.Opacity));

        foreach (var item in config.Items)
        {
            if (item == null) throw new InvalidDataException("Imported Items contains null.");
            RequireEnum(item.Kind, nameof(item.Kind));
            RequireEnum(item.ClickBehavior, nameof(item.ClickBehavior));
            RequireEnum(item.HoverEffect, nameof(item.HoverEffect));
            RequireEnum(item.LaunchEffect, nameof(item.LaunchEffect));
            RequireEnum(item.WidgetKind, nameof(item.WidgetKind));
            RequireEnum(item.WidgetIconMode, nameof(item.WidgetIconMode));
            if (item.CustomSize is double size) RequireRange(size, 1, 1024, nameof(item.CustomSize));
            if (item.WidgetUpdateIntervalMs is int interval) RequireRange(interval, 250, 5000,
                nameof(item.WidgetUpdateIntervalMs));
            RequireRange(item.WidgetOpacity, 0.2, 1, nameof(item.WidgetOpacity));
        }

        foreach (var theme in config.CustomThemes)
        {
            if (theme == null) throw new InvalidDataException("Imported CustomThemes contains null.");
            RequireRange(theme.PedestalOpacity, 0, 1, nameof(theme.PedestalOpacity));
            RequireRange(theme.PedestalCornerRadius, 0, 1000, nameof(theme.PedestalCornerRadius));
            RequireRange(theme.PedestalPadding, 0, 1000, nameof(theme.PedestalPadding));
            RequireRange(theme.BorderThickness, 0, 1000, nameof(theme.BorderThickness));
            RequireRange(theme.ShadowIntensity, 0, 1, nameof(theme.ShadowIntensity));
            RequireRange(theme.ShadowBlur, 0, 1000, nameof(theme.ShadowBlur));
            RequireRange(theme.ReflectionHeightRatio, 0, 10, nameof(theme.ReflectionHeightRatio));
            RequireRange(theme.ReflectionOpacity, 0, 1, nameof(theme.ReflectionOpacity));
            RequireRange(theme.ReflectionGap, 0, 1000, nameof(theme.ReflectionGap));
            RequireRange(theme.ReflectionWidthScale, 0.1, 10, nameof(theme.ReflectionWidthScale));
            RequireRange(theme.IndicatorIntensity, 0, 1, nameof(theme.IndicatorIntensity));
            RequireRange(theme.IndicatorSize, 0, 1000, nameof(theme.IndicatorSize));
            RequireRange(theme.BarCornerRadius, 0, 1000, nameof(theme.BarCornerRadius));
            RequireRange(theme.LabelFontSize, 1, 1000, nameof(theme.LabelFontSize));
        }
    }

    private bool CanBackupMain()
    {
        try
        {
            if (!File.Exists(ConfigFilePath)) return false;
            var main = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigFilePath), JsonOptions);
            if (main == null) return false;
            ValidateImported(main);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Atomic save: serialize to a temp file, back up only a valid current file,
    /// then move the temp file into place.
    /// </summary>
    public void Save(AppConfig config)
    {
        // Validate before touching the schema or any file. In particular, a
        // future document is rejected rather than silently downgraded.
        EnsureNoFutureSchemaFile(ConfigFilePath);
        Migrate(config);
        string tempPath = ConfigFilePath + ".tmp";

        try
        {
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(tempPath, json);

            // Never copy a corrupt/invalid main file over a valid backup. If the
            // main file is invalid, the new temp file still repairs it atomically.
            if (CanBackupMain()) File.Copy(ConfigFilePath, BackupFilePath, overwrite: true);
            File.Move(tempPath, ConfigFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to save configuration: {ex.Message}");
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* ignore */ }
            throw;
        }
    }

    public void ExportTo(string destinationPath, AppConfig config)
    {
        EnsureSupportedSchema(config);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(destinationPath, json);
    }

    public AppConfig ImportFrom(string sourcePath)
    {
        EnsureNoFutureSchemaFile(sourcePath);
        string json = File.ReadAllText(sourcePath);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
            ?? throw new InvalidDataException("Imported configuration is empty.");
        // Validation is deliberately strict for imports. Migrate is used only
        // after validation, so an invalid import cannot alter the live config.
        ValidateImported(config);
        return Migrate(config);
    }
}