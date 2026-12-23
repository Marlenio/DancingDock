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
        AppConfig? config = TryLoadFile(ConfigFilePath);
        if (config != null)
        {
            config = Migrate(config);
            return config;
        }

        Logger.Warn("Main configuration file missing or invalid, trying backup.");
        config = TryLoadFile(BackupFilePath);
        if (config != null)
        {
            Logger.Info("Recovered configuration from backup.");
            config = Migrate(config);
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
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            return config;
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to read configuration '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>Applies schema migrations for future versions.</summary>
    public static AppConfig Migrate(AppConfig config)
    {
        if (config.SchemaVersion < 1)
        {
            // Future migration steps go here, e.g.:
            // if (config.SchemaVersion < 2) { ...; config.SchemaVersion = 2; }
            config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        }

        config.Settings ??= new AppSettings();
        config.Items ??= new List<DockItem>();
        config.CustomThemes ??= new List<DockTheme>();

        // Shapes that were removed (e.g. "Soft Curve" = 6) leave a gap in the
        // enum. A configuration saved with one of them would deserialize to an
        // undefined value, so normalise it back to the default shape.
        if (!Enum.IsDefined(config.Settings.ActiveShape))
            config.Settings.ActiveShape = DockShape.Classic;

        return config;
    }

    /// <summary>
    /// Atomic save: serialize to a temp file, back up the current file, then
    /// move the temp file into place.
    /// </summary>
    public void Save(AppConfig config)
    {
        config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        string tempPath = ConfigFilePath + ".tmp";

        try
        {
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(tempPath, json);

            if (File.Exists(ConfigFilePath))
            {
                File.Copy(ConfigFilePath, BackupFilePath, overwrite: true);
            }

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
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(destinationPath, json);
    }

    public AppConfig ImportFrom(string sourcePath)
    {
        string json = File.ReadAllText(sourcePath);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
            ?? throw new InvalidDataException("Imported configuration is empty.");
        return Migrate(config);
    }
}