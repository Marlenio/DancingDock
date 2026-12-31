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
    private bool? _nonDockedAppsEnabled;

    public MainViewModel(string? configDirectory = null, bool safeMode = false)
    {
        ConfigService = new ConfigService(configDirectory);
        Logger.Initialize(ConfigService.LogDirectory);
        Config = ConfigService.Load();

        if (safeMode)
        {
            // Safe mode resets the complete dock appearance/layout/animation
            // configuration. Preserve behavior, localization, autostart and the
            // dialog theme so recovery does not unexpectedly change those choices.
            var previous = Settings;
            Config.Settings = new AppSettings
            {
                DefaultClickBehavior = previous.DefaultClickBehavior,
                ShowRunningIndicator = previous.ShowRunningIndicator,
                ShowOpenNonDockedApps = previous.ShowOpenNonDockedApps,
                Locked = previous.Locked,
                Language = previous.Language,
                AutoStart = previous.AutoStart,
                UiTheme = previous.UiTheme,
                Extra = previous.Extra
            };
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

        var startupTheme = ThemeLibrary.GetTheme(Settings.ActiveTheme, Config.CustomThemes);
        // Configs written before the reflection settings moved out of the theme keep
        // the values there: seed the shared settings once so an existing setup keeps
        // the gap and width the user dialled in instead of snapping back to defaults.
        Settings.ReflectionEnabled ??= startupTheme.ReflectionEnabled;
        Settings.ReflectionGap ??= startupTheme.ReflectionGap;
        Settings.ReflectionWidthScale ??= startupTheme.ReflectionWidthScale;
        ActiveTheme = WithSharedReflection(startupTheme);

        RunningAppService.SetItems(Items);
        RunningAppService.SetShowNonDocked(Settings.ShowOpenNonDockedApps);
        _nonDockedAppsEnabled = Settings.ShowOpenNonDockedApps;
        RunningAppService.RunningChanged += OnRunningChanged;
        RunningAppService.NonDockedWindowsChanged += OnNonDockedWindowsChanged;
        MonitorService.MonitorsChanged += OnMonitorsChanged;

        TrayService.ShowHideRequested += OnTrayShowHideRequested;
        TrayService.SettingsRequested += OnTraySettingsRequested;
        TrayService.LockToggleRequested += ToggleLock;
        TrayService.RestartRequested += Restart;
        TrayService.ExitRequested += OnTrayExitRequested;
        TrayService.AboutRequested += OnTrayAboutRequested;
        TrayService.TooltipsEnabledProvider = () => Settings.TooltipsEnabled;
        TrayService.TooltipToggleRequested += ToggleTooltips;
    }

    /// <summary>Toggles hover tooltips from the tray menu (user request).</summary>
    private void ToggleTooltips()
    {
        bool old = Settings.TooltipsEnabled;
        Settings.TooltipsEnabled = !old;
        try { Save(); }
        catch
        {
            Settings.TooltipsEnabled = old;
            throw;
        }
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

    private void OnMonitorsChanged() => RaiseSettingsChanged();
    private void OnTrayShowHideRequested() => ShowHideRequested?.Invoke();
    private void OnTraySettingsRequested() => ShowSettingsRequested?.Invoke();
    private void OnTrayExitRequested() => ExitRequested?.Invoke();
    private void OnTrayAboutRequested() => AboutRequested?.Invoke();

    public event Action? RunningStateChanged;
    public event Action<IReadOnlyList<RunningAppService.WindowEntry>>? NonDockedWindowsChanged;

    private void OnNonDockedWindowsChanged(IReadOnlyList<RunningAppService.WindowEntry> windows)
        => NonDockedWindowsChanged?.Invoke(windows);

    private void SyncNonDockedApps()
    {
        bool show = Settings.ShowOpenNonDockedApps;
        RunningAppService.SetShowNonDocked(show);
        if (!show && _nonDockedAppsEnabled == true)
        {
            // RunningAppService does not emit while disabled; explicitly clear
            // the last non-docked list for subscribers.
            NonDockedWindowsChanged?.Invoke(Array.Empty<RunningAppService.WindowEntry>());
        }
        _nonDockedAppsEnabled = show;
    }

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
        var updated = Items.ToList();
        updated.Insert(index, item);
        SaveItems(updated);
        Items.Insert(index, item);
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
        int index = Items.IndexOf(item);
        if (index < 0) return;
        var updated = Items.ToList();
        updated.RemoveAt(index);
        SaveItems(updated);
        Items.RemoveAt(index);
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
        var updated = Items.ToList();
        updated.RemoveAt(old);
        updated.Insert(newIndex, item);
        SaveItems(updated);
        Items.Move(old, newIndex);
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
        string oldName = Settings.ActiveTheme;
        var oldTheme = ActiveTheme;
        try
        {
            Settings.ActiveTheme = themeName;
            ActiveTheme = WithSharedReflection(ThemeLibrary.GetTheme(themeName, Config.CustomThemes));
            if (persist) Save();
        }
        catch
        {
            Settings.ActiveTheme = oldName;
            ActiveTheme = oldTheme;
            throw;
        }
    }

    public List<DockTheme> GetAllThemes()
    {
        var all = ThemeLibrary.GetBuiltInThemes();
        foreach (var t in Config.CustomThemes)
        {
            if (!all.Any(a => a.Name == t.Name)) all.Add(t);
        }
        return all.Select(WithSharedReflection).ToList();
    }

    /// <summary>
    /// Stamps the shared reflection settings onto a theme. The mirror is a property
    /// of the dock, not of the colour theme: the enable flag, the gap under the
    /// icons and the width are the same for every theme, so switching theme never
    /// changes them. The visuals keep reading the theme object, so every theme the
    /// app hands out (the active one, the gallery list) gets these values applied.
    /// </summary>
    private DockTheme WithSharedReflection(DockTheme theme) => WithSharedReflection(theme, Settings);

    private DockTheme WithSharedReflection(DockTheme theme, AppSettings s)
    {
        theme.ReflectionEnabled = s.ReflectionEnabled ?? true;
        theme.ReflectionGap = Math.Max(0, s.ReflectionGap ?? 0);
        theme.ReflectionWidthScale = Math.Max(0.1, s.ReflectionWidthScale ?? 1.0);
        return theme;
    }

    /// <summary>
    /// Updates the shared reflection settings and repaints: the active theme is
    /// replaced with a patched copy so ThemeChanged fires and the dock re-measures
    /// the mirror strip.
    /// </summary>
    public void SetSharedReflection(bool enabled, double gap, double widthScale)
    {
        var s = Settings;
        s.ReflectionEnabled = enabled;
        s.ReflectionGap = Math.Max(0, gap);
        s.ReflectionWidthScale = Math.Max(0.1, widthScale);
        ActiveTheme = WithSharedReflection(ActiveTheme.Clone());
    }

    public void SaveCustomTheme(DockTheme theme) => SaveCustomTheme(theme, persist: true);

    public void SaveCustomTheme(DockTheme theme, bool persist)
    {
        var original = Config.CustomThemes.ToList();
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
        if (persist)
        {
            try { Save(); }
            catch
            {
                Config.CustomThemes.Clear();
                Config.CustomThemes.AddRange(original);
                throw;
            }
        }
    }

    // ---------- Persistence ----------

    public void Save() => SaveItems(Items);

    private void SaveItems(IEnumerable<DockItem> items)
    {
        // ConfigService normalizes its input. Use deep copies so normalization or
        // a failed write cannot mutate the live settings/items/themes.
        try
        {
            var candidateItems = items.Select(item => item.Clone()).ToList();
            var candidate = new AppConfig
            {
                SchemaVersion = Config.SchemaVersion,
                Settings = CloneSettings(Config.Settings),
                Items = candidateItems,
                CustomThemes = Config.CustomThemes.Select(theme => theme.Clone()).ToList()
            };
            ConfigService.Save(candidate);
            // Keep the live object identities. Callers update ObservableCollection
            // only after this method succeeds; Config.Items mirrors the same list.
            Config.Items = items.ToList();
            Config.SchemaVersion = candidate.SchemaVersion;
        }
        catch (Exception ex)
        {
            ShowError("Save failed", ex);
            throw;
        }
    }

    private static AppSettings CloneSettings(AppSettings settings)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(settings);
        return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }

    private static void ShowError(string operation, Exception ex)
    {
        Logger.Error(operation, ex);
        try
        {
            System.Windows.MessageBox.Show(ex.Message, L.Current.Get("AppName"),
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
        catch { /* the original exception is still propagated */ }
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
                try { Save(); }
                catch { /* Save has already reported the error. */ }
            };
        }
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    public void ExportConfiguration(string path) => ConfigService.ExportTo(path, Config);

    public void ImportConfiguration(string path)
    {
        // ImportFrom validates a separate object. Prepare every dependent object
        // before saving or changing the live configuration.
        var imported = ConfigService.ImportFrom(path);
        imported.Items = imported.Items.Select(item => item.Clone()).ToList();
        imported.CustomThemes = imported.CustomThemes.Select(theme => theme.Clone()).ToList();
        var importedTheme = WithSharedReflection(
            ThemeLibrary.GetTheme(imported.Settings.ActiveTheme, imported.CustomThemes), imported.Settings);
        var importedLoc = new LocalizationManager(imported.Settings.Language);

        // Persist the candidate first. If validation or the atomic save fails,
        // Config, Items, themes and localization remain untouched.
        try { ConfigService.Save(imported); }
        catch (Exception ex)
        {
            ShowError("Import save failed", ex);
            throw;
        }

        Config = imported;
        Items.Clear();
        foreach (var item in imported.Items) Items.Add(item);
        Config.Items = Items.ToList();
        Loc = importedLoc;
        LocalizationManager.Current = Loc;
        ActiveTheme = importedTheme;
        IconService.ShowShortcutArrows = Settings.ShowShortcutArrows;
        SyncRunningItems();
        RunningAppService.SetShowNonDocked(Settings.ShowOpenNonDockedApps);
        try { WindowTheme.ApplySetting(Settings.UiTheme); }
        catch (Exception ex) { Logger.Error("Could not apply imported window theme", ex); }

        ItemsChanged?.Invoke();
        RaiseSettingsChanged();
    }

    /// <summary>Notifies listeners that settings changed (used by the settings window).</summary>
    public void RaiseSettingsChanged()
    {
        // ApplyLive can write a typed offset before this notification. Keep the
        // same bounds as Apply and PositionDock.
        Settings.Offset = Math.Clamp(Settings.Offset, -4000, 4000);
        Settings.EdgeDistance = Math.Clamp(Settings.EdgeDistance,
            AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax);
        IconService.ShowShortcutArrows = Settings.ShowShortcutArrows;
        SyncNonDockedApps();

        // All callers use this single notification point, after the service
        // synchronization above. ImportConfiguration does not raise it again.
        SettingsChanged?.Invoke();
    }

    public void RaiseMagnificationPreview() => MagnificationPreviewChanged?.Invoke();

    // ---------- Behavior ----------

    public void ToggleLock()
    {
        bool old = Settings.Locked;
        Settings.Locked = !old;
        try { Save(); }
        catch
        {
            Settings.Locked = old;
            throw;
        }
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
        // A failed save aborts the hand-off and leaves this instance running.
        Save();

        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true
        };
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
        {
            if (!arg.Equals("--restart-handoff", StringComparison.OrdinalIgnoreCase))
                psi.ArgumentList.Add(arg);
        }
        // The replacement waits for this instance to release the single-instance
        // mutex. Starting it first gives us a verified hand-off point.
        psi.ArgumentList.Add("--restart-handoff");

        System.Diagnostics.Process? replacement = null;
        try
        {
            replacement = System.Diagnostics.Process.Start(psi);
            if (replacement == null) throw new InvalidOperationException("The replacement process could not be started.");
        }
        catch (Exception ex)
        {
            replacement?.Dispose();
            App.ReacquireSingleInstanceLock();
            ShowError("Restart failed", ex);
            return; // do not request exit; the old instance stays alive
        }

        if (!App.ReleaseSingleInstanceLock())
        {
            try { if (!replacement.HasExited) replacement.Kill(); } catch { /* best effort */ }
            replacement.Dispose();
            App.ReacquireSingleInstanceLock();
            ShowError("Restart failed", new InvalidOperationException("The single-instance mutex could not be released."));
            return;
        }

        replacement.Dispose();
        ExitRequested?.Invoke();
    }

    public void RequestExit() => ExitRequested?.Invoke();

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _saveDebounce?.Stop();
        _saveDebounce = null;

        RunningAppService.RunningChanged -= OnRunningChanged;
        RunningAppService.NonDockedWindowsChanged -= OnNonDockedWindowsChanged;
        MonitorService.MonitorsChanged -= OnMonitorsChanged;
        TrayService.ShowHideRequested -= OnTrayShowHideRequested;
        TrayService.SettingsRequested -= OnTraySettingsRequested;
        TrayService.LockToggleRequested -= ToggleLock;
        TrayService.RestartRequested -= Restart;
        TrayService.ExitRequested -= OnTrayExitRequested;
        TrayService.AboutRequested -= OnTrayAboutRequested;
        TrayService.TooltipToggleRequested -= ToggleTooltips;
        TrayService.TooltipsEnabledProvider = null;

        try { Save(); }
        finally
        {
            DisposeService(RunningAppService, nameof(RunningAppService));
            DisposeService(MonitorService, nameof(MonitorService));
            DisposeService(TrayService, nameof(TrayService));
            DisposeService(MouseService, nameof(MouseService));
            DisposeService(IconService, nameof(IconService));
        }
    }

    private static void DisposeService(IDisposable service, string name)
    {
        try { service.Dispose(); }
        catch (Exception ex) { Logger.Error($"Error disposing {name}", ex); }
    }
}