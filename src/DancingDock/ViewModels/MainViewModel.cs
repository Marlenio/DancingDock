using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DancingDock.Configuration;
using DancingDock.Localization;
using DancingDock.Models;
using DancingDock.Services;
using DancingDock.Themes;

namespace DancingDock.ViewModels;

/// <summary>
/// Central coordinator: owns the configuration, the services and the dock
/// items. Views (dock window, settings window) bind to this view-model.
/// </summary>
public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    public AppConfig Config { get; private set; } = new();
    public AppSettings Settings => Config.Settings;

    public ObservableCollection<DockItem> Items { get; } = new();

    public ConfigService ConfigService { get; }
    public IconService IconService { get; }
    public MonitorService MonitorService { get; }
    public RunningAppService RunningAppService { get; }
    public TrayService TrayService { get; }
    public AutoHideMouseService MouseService { get; }
    public LocalizationManager Loc { get; private set; }

    private DockTheme _activeTheme = ThemeLibrary.GetTheme(ThemeLibrary.Glass3D, Array.Empty<DockTheme>());
    public DockTheme ActiveTheme
    {
        get => _activeTheme;
        private set { _activeTheme = value; OnPropertyChanged(); ThemeChanged?.Invoke(); }
    }

    public event Action? ItemsChanged;
    public event Action? ThemeChanged;
    public event Action? SettingsChanged;
    /// <summary>Lightweight notification for live magnification preview (no rebuild).</summary>
    public event Action? MagnificationPreviewChanged;
    public event Action? ExitRequested;
    public event Action? ShowSettingsRequested;
    public event Action? ShowHideRequested;
    /// <summary>Raised when the tray menu asks for the About dialog.</summary>
    public event Action? AboutRequested;
    public event Action? LockChanged;

    private bool _disposed;

    public MainViewModel(string? configDirectory = null, bool safeMode = false)
    {
        ConfigService = new ConfigService(configDirectory);
        Logger.Initialize(ConfigService.LogDirectory);
        Config = ConfigService.Load();

        if (safeMode)
        {
            // Safe mode: reset appearance-related settings to defaults.
            var defaults = new AppSettings();
            Settings.ActiveTheme = defaults.ActiveTheme;
            Settings.IconSize = defaults.IconSize;
            Settings.IconSpacing = defaults.IconSpacing;
            Settings.MagnificationEnabled = defaults.MagnificationEnabled;
            Settings.MaxIconSize = defaults.MaxIconSize;
            Settings.MagnificationRadius = defaults.MagnificationRadius;
            Settings.DisplayMode = defaults.DisplayMode;
            Settings.Edge = defaults.Edge;
            Settings.Alignment = defaults.Alignment;
            Settings.AutoHideEnabled = false;
            ConfigService.Save(Config);
            Logger.Info("Started in safe mode; appearance settings reset.");
        }

        Loc = new LocalizationManager(Settings.Language);
        LocalizationManager.Current = Loc;

        IconService = new IconService(ConfigService.IconCacheDirectory)
        {
            ShowShortcutArrows = Settings.ShowShortcutArrows
        };
        MonitorService = new MonitorService();
        RunningAppService = new RunningAppService();
        TrayService = new TrayService();
        MouseService = new AutoHideMouseService();

        foreach (var item in Config.Items)
            Items.Add(item);

        ActiveTheme = ThemeLibrary.GetTheme(Settings.ActiveTheme, Config.CustomThemes);

        RunningAppService.SetItems(Items);
        RunningAppService.SetShowNonDocked(Settings.ShowOpenNonDockedApps);
        RunningAppService.RunningChanged += OnRunningChanged;
        MonitorService.MonitorsChanged += () => { SettingsChanged?.Invoke(); };

        TrayService.ShowHideRequested += () => ShowHideRequested?.Invoke();
        TrayService.SettingsRequested += () => ShowSettingsRequested?.Invoke();
        TrayService.LockToggleRequested += ToggleLock;
        TrayService.RestartRequested += Restart;
        TrayService.ExitRequested += () => ExitRequested?.Invoke();
        TrayService.AboutRequested += () => AboutRequested?.Invoke();
        TrayService.TooltipsEnabledProvider = () => Settings.TooltipsEnabled;
        TrayService.TooltipToggleRequested += ToggleTooltips;
    }

    /// <summary>Toggles hover tooltips from the tray menu (user request).</summary>
    private void ToggleTooltips()
    {
        Settings.TooltipsEnabled = !Settings.TooltipsEnabled;
        Save();
        RaiseSettingsChanged();
    }

    private void OnRunningChanged(Dictionary<Guid, RunningAppInfo> state)
    {
        foreach (var item in Items)
        {
            if (state.TryGetValue(item.Id, out var info))
            {
                item.IsRunning = info.IsRunning;
                item.WindowCount = info.WindowCount;
            }
        }
        RunningStateChanged?.Invoke();
    }

    public event Action? RunningStateChanged;

    // ---------- Item management ----------

    /// <summary>
    /// Re-registers the item list with the running-app scanner. SetItems takes a
    /// snapshot, so every runtime add/remove/move/import must re-sync it or new
    /// items would never be scanned for a running state.
    /// </summary>
    private void SyncRunningItems() => RunningAppService.SetItems(Items);

    public void AddItem(DockItem item, int index = -1)
    {
        if (Settings.Locked) return;
        if (index < 0 || index > Items.Count) index = Items.Count;
        Items.Insert(index, item);
        Config.Items = Items.ToList();
        Save();
        ItemsChanged?.Invoke();
        SyncRunningItems();
        Logger.Info($"Item added: {item.Name} ({item.Kind})");
    }

    public DockItem CreateItemFromPath(string path)
    {
        var kind = AppLauncher.ClassifyTarget(path);
        string name;
        try
        {
            name = kind == DockItemType.Url
                ? new Uri(path).Host
                : Path.GetFileNameWithoutExtension(path);
        }
        catch
        {
            name = path;
        }

        if (string.IsNullOrWhiteSpace(name)) name = path;

        return new DockItem
        {
            Name = name,
            Target = path,
            Kind = kind,
            ClickBehavior = Settings.DefaultClickBehavior,
            HoverEffect = Settings.DefaultHoverEffect,
            LaunchEffect = Settings.DefaultLaunchEffect
        };
    }

    public void RemoveItem(DockItem item)
    {
        if (Settings.Locked) return;
        Items.Remove(item);
        Config.Items = Items.ToList();
        Save();
        ItemsChanged?.Invoke();
        SyncRunningItems();
        Logger.Info($"Item removed: {item.Name}");
    }

    public void MoveItem(DockItem item, int newIndex)
    {
        if (Settings.Locked) return;
        int old = Items.IndexOf(item);
        if (old < 0) return;
        newIndex = Math.Clamp(newIndex, 0, Items.Count - 1);
        if (newIndex == old) return;
        Items.Move(old, newIndex);
        Config.Items = Items.ToList();
        Save();
        ItemsChanged?.Invoke();
        SyncRunningItems();
    }

    public void DuplicateItem(DockItem item)
    {
        if (Settings.Locked) return;
        var copy = item.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = item.Name + " (copy)";
        AddItem(copy, Items.IndexOf(item) + 1);
    }

    // ---------- Themes ----------

    public void SetTheme(string themeName) => SetTheme(themeName, persist: true);

    public void SetTheme(string themeName, bool persist)
    {
        Settings.ActiveTheme = themeName;
        ActiveTheme = ThemeLibrary.GetTheme(themeName, Config.CustomThemes);
        if (persist) Save();
    }

    public List<DockTheme> GetAllThemes()
    {
        var all = ThemeLibrary.GetBuiltInThemes();
        foreach (var t in Config.CustomThemes)
        {
            if (!all.Any(a => a.Name == t.Name)) all.Add(t);
        }
        return all;
    }

    public void SaveCustomTheme(DockTheme theme) => SaveCustomTheme(theme, persist: true);

    public void SaveCustomTheme(DockTheme theme, bool persist)
    {
        var existing = Config.CustomThemes.FirstOrDefault(t => t.Name == theme.Name);
        if (existing != null)
        {
            int idx = Config.CustomThemes.IndexOf(existing);
            Config.CustomThemes[idx] = theme;
        }
        else
        {
            Config.CustomThemes.Add(theme);
        }
        if (persist) Save();
    }

    // ---------- Persistence ----------

    public void Save()
    {
        try
        {
            Config.Items = Items.ToList();
            ConfigService.Save(Config);
        }
        catch (Exception ex)
        {
            Logger.Error("Save failed", ex);
        }
    }

    // Coalesces the rapid Save() calls coming from live slider drags (e.g. the
    // reflection gap/width sliders fire on every value change) into a single
    // disk write once the user pauses. Critical saves (item add/remove, Apply,
    // Restart) still call Save() synchronously.
    private System.Windows.Threading.DispatcherTimer? _saveDebounce;

    public void SaveDebounced()
    {
        if (_saveDebounce == null)
        {
            _saveDebounce = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _saveDebounce.Tick += (_, _) =>
            {
                _saveDebounce!.Stop();
                Save();
            };
        }
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    public void ExportConfiguration(string path) => ConfigService.ExportTo(path, Config);

    public void ImportConfiguration(string path)
    {
        var imported = ConfigService.ImportFrom(path);
        Config = imported;
        Items.Clear();
        foreach (var item in imported.Items) Items.Add(item);
        Loc.SetLanguage(imported.Settings.Language);
        ActiveTheme = ThemeLibrary.GetTheme(imported.Settings.ActiveTheme, imported.CustomThemes);
        Save();
        ItemsChanged?.Invoke();
        SettingsChanged?.Invoke();
        SyncRunningItems();
    }

    /// <summary>Notifies listeners that settings changed (used by the settings window).</summary>
    public void RaiseSettingsChanged()
    {
        // Keep the icon pipeline in sync with appearance-affecting options
        // (spec §9: shortcut-arrow show/hide).
        IconService.ShowShortcutArrows = Settings.ShowShortcutArrows;
        SettingsChanged?.Invoke();
    }

    public void RaiseMagnificationPreview() => MagnificationPreviewChanged?.Invoke();

    // ---------- Behavior ----------

    public void ToggleLock()
    {
        Settings.Locked = !Settings.Locked;
        Save();
        LockChanged?.Invoke();
    }

    public void HandleItemClick(DockItem item)
    {
        if (item.Kind == DockItemType.Separator) return;

        if (item.Kind == DockItemType.Widget) return; // widgets handle their own clicks

        var behavior = item.ClickBehavior;
        bool running = item.IsRunning;

        switch (behavior)
        {
            case ClickBehavior.AlwaysNewInstance:
                AppLauncher.Launch(item, forceNewInstance: true);
                break;

            case ClickBehavior.ActivateExisting:
                if (running && RunningAppService.BringToFront(item))
                {
                    // activated
                }
                else
                {
                    AppLauncher.Launch(item);
                }
                break;

            case ClickBehavior.LaunchIfNotRunning:
                if (!running)
                    AppLauncher.Launch(item);
                else if (item.IsRunning)
                    RunningAppService.BringToFront(item);
                break;
        }
    }

    public void StartMonitoring()
    {
        RunningAppService.Start(2000);
    }

    public void Restart()
    {
        Save();
        // Free the single-instance mutex BEFORE spawning the replacement: the new
        // process races this one's shutdown, and OnExit releases the mutex only
        // later, so the replacement would usually see "already running" and quit.
        App.ReleaseSingleInstanceLock();
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true
        };
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
            psi.ArgumentList.Add(arg);
        try
        {
            System.Diagnostics.Process.Start(psi);
            ExitRequested?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error("Restart failed", ex);
        }
    }

    public void RequestExit() => ExitRequested?.Invoke();

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _saveDebounce?.Stop(); // flush below, no stray timer write afterwards
        Save();
        RunningAppService.Dispose();
        MonitorService.Dispose();
        TrayService.Dispose();
        MouseService.Dispose();
        IconService.Dispose();
    }
}