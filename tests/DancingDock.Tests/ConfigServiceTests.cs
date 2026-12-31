using System.IO;
using System.Text.Json;
using DancingDock.Configuration;
using DancingDock.Models;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for atomic JSON configuration: save/load round-trip, backup recovery,
/// migration and export/import. Uses a temporary directory per test.
/// </summary>
public class ConfigServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "DancingDockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void Constructor_CreatesExpectedDirectories()
    {
        var service = new ConfigService(_tempDir);

        Assert.True(Directory.Exists(_tempDir));
        Assert.True(Directory.Exists(service.IconCacheDirectory));
        Assert.True(Directory.Exists(service.LogDirectory));
        Assert.True(Directory.Exists(service.AssetsDirectory));
    }

    [Fact]
    public void Load_NoConfigFile_ReturnsDefaults()
    {
        var service = new ConfigService(_tempDir);
        var config = service.Load();

        Assert.NotNull(config);
        Assert.NotNull(config.Settings);
        Assert.NotNull(config.Items);
        Assert.Equal(AppConfig.CurrentSchemaVersion, config.SchemaVersion);
    }

    [Fact]
    public void Save_ThenLoad_RoundTrips()
    {
        var service = new ConfigService(_tempDir);

        var config = new AppConfig();
        config.Settings.IconSize = 64;
        config.Settings.ActiveTheme = "Dark Glass";
        config.Items.Add(new DockItem { Name = "Notepad", Target = @"C:\Windows\System32\notepad.exe" });
        config.Items.Add(new DockItem { Name = "Sep", Kind = DockItemType.Separator });

        service.Save(config);

        Assert.True(File.Exists(service.ConfigFilePath));
        Assert.False(File.Exists(service.ConfigFilePath + ".tmp"), "temp file must not remain");

        var loaded = service.Load();
        Assert.Equal(64, loaded.Settings.IconSize);
        Assert.Equal("Dark Glass", loaded.Settings.ActiveTheme);
        Assert.Equal(2, loaded.Items.Count);
        Assert.Equal("Notepad", loaded.Items[0].Name);
        Assert.Equal(DockItemType.Separator, loaded.Items[1].Kind);
    }

    /// <summary>
    /// The two behaviour options must survive a save/load cycle: the bar-activation
    /// choice is an enum and the launch-effect size a plain 1..10 number.
    /// </summary>
    [Fact]
    public void Save_ThenLoad_BarActivationAndLaunchStrength_RoundTrip()
    {
        var service = new ConfigService(_tempDir);

        var config = new AppConfig();
        config.Settings.BarActivationMode = BarActivationMode.OnHover;
        config.Settings.LaunchEffectStrength = 9;
        service.Save(config);

        var loaded = service.Load();
        Assert.Equal(BarActivationMode.OnHover, loaded.Settings.BarActivationMode);
        Assert.Equal(9, loaded.Settings.LaunchEffectStrength);
    }

    [Fact]
    public void Save_CreatesBackup_OfPreviousConfig_OnSecondSave()
    {
        var service = new ConfigService(_tempDir);

        var first = new AppConfig();
        first.Settings.IconSize = 48;
        var second = new AppConfig();
        second.Settings.IconSize = 72;

        service.Save(first);
        Assert.False(File.Exists(service.BackupFilePath), "no backup after first save");

        service.Save(second);
        Assert.True(File.Exists(service.BackupFilePath), "backup created on second save");

        var backup = service.ImportFrom(service.BackupFilePath);
        Assert.Equal(48, backup.Settings.IconSize);
        Assert.Equal(72, service.Load().Settings.IconSize);
    }

    [Fact]
    public void Load_CorruptMainFile_RecoversFromBackup()
    {
        var service = new ConfigService(_tempDir);

        // Write a valid config, save again to create a backup, then corrupt the main file.
        var config = new AppConfig();
        config.Settings.IconSize = 72;
        service.Save(config);
        service.Save(config);

        File.WriteAllText(service.ConfigFilePath, "{ this is not valid json !!!");

        var loaded = service.Load();
        Assert.Equal(72, loaded.Settings.IconSize); // recovered from backup
    }

    [Fact]
    public void Load_BothFilesCorrupt_ReturnsDefaults()
    {
        var service = new ConfigService(_tempDir);

        File.WriteAllText(service.ConfigFilePath, "garbage");
        File.WriteAllText(service.BackupFilePath, "more garbage");

        var loaded = service.Load();
        Assert.NotNull(loaded);
        Assert.NotNull(loaded.Settings);
    }

    [Fact]
    public void Migrate_OldSchemaVersion_UpdatesVersion()
    {
        var config = new AppConfig { SchemaVersion = 0 };
        config.Settings = null!;
        config.Items = null!;
        config.CustomThemes = null!;

        var migrated = ConfigService.Migrate(config);

        Assert.Equal(AppConfig.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.NotNull(migrated.Settings);
        Assert.NotNull(migrated.Items);
        Assert.NotNull(migrated.CustomThemes);
    }

    [Fact]
    public void ExportImport_RoundTrips()
    {
        var service = new ConfigService(_tempDir);

        var config = new AppConfig();
        config.Settings.IconSize = 56;
        config.Items.Add(new DockItem { Name = "Calc", Target = @"C:\Windows\System32\calc.exe" });

        string exportPath = Path.Combine(_tempDir, "export.json");
        service.ExportTo(exportPath, config);
        Assert.True(File.Exists(exportPath));

        var imported = service.ImportFrom(exportPath);
        Assert.Equal(56, imported.Settings.IconSize);
        Assert.Single(imported.Items);
        Assert.Equal("Calc", imported.Items[0].Name);
    }

    [Fact]
    public void Save_WritesValidJson()
    {
        var service = new ConfigService(_tempDir);
        service.Save(new AppConfig());

        string json = File.ReadAllText(service.ConfigFilePath);
        using var doc = JsonDocument.Parse(json); // throws if invalid
        Assert.True(doc.RootElement.ValueKind == JsonValueKind.Object);
    }
}