using System.Threading;
using System.Windows;
using DancingDock.Services;
using DancingDock.Themes;
using DancingDock.ViewModels;
using DancingDock.Views;

namespace DancingDock;

/// <summary>
/// Application entry point. Enforces a single instance, supports the
/// --safe command line switch and routes the exit request to shutdown.
/// </summary>
public partial class App : Application
{
    private const string MutexName = "DancingDock.SingleInstance";

    private Mutex? _mutex;
    private MainViewModel? _viewModel;
    private DockWindow? _dockWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        // Single instance guard.
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                L.Current.Get("Msg_AlreadyRunning"),
                L.Current.Get("AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        bool safeMode = e.Args.Contains("--safe", StringComparer.OrdinalIgnoreCase);

        try
        {
            _viewModel = new MainViewModel(safeMode: safeMode);
        }
        catch (Exception ex)
        {
            Logger.Error("Fatal startup error", ex);
            MessageBox.Show(
                ex.Message + "\n\n" + L.Current.Get("Msg_StartupFailedSafeMode"),
                L.Current.Get("AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }

        _viewModel.ExitRequested += () => Dispatcher.BeginInvoke(() => Shutdown());

        // Window palette (Settings, item properties, dialogs) is resolved once at
        // startup, before any window is created; the Settings window re-applies it
        // live when the user changes the "Window theme" option.
        WindowTheme.ApplySetting(_viewModel.Settings.UiTheme);

        _dockWindow = new DockWindow(_viewModel);
        _dockWindow.Show();

        // Debug/verification hook: --debug-tooltip[=N] shows the tooltip for the
        // item at slot index N (default 0) shortly after startup, so tooltip
        // rendering can be checked without a physical hover.
        string? dbg = null;
        foreach (var a in e.Args)
            if (a.StartsWith("--debug-tooltip", StringComparison.OrdinalIgnoreCase)) { dbg = a; break; }
        if (dbg != null)
        {
            int idx = 0;
            int eq = dbg.IndexOf('=');
            if (eq >= 0) int.TryParse(dbg.Substring(eq + 1), out idx);
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2500)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dockWindow.DebugShowTooltip(idx);
            };
            timer.Start();
        }

        // Debug/verification hook: --debug-settings opens the Settings window a
        // moment after startup, so the window palette (light/dark/auto) can be
        // checked without going through the tray menu. --debug-props[=N] does the
        // same for the item properties dialog of slot N.
        if (e.Args.Contains("--debug-settings", StringComparer.OrdinalIgnoreCase))
        {
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1200)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dockWindow?.DebugOpenSettings();
            };
            timer.Start();
        }

        // Debug/verification hook: --debug-traymenu pops the notification-area menu
        // at startup, so its look can be checked without hunting for the tray icon
        // (Windows keeps several icons in the overflow flyout).
        if (e.Args.Contains("--debug-traymenu", StringComparer.OrdinalIgnoreCase))
        {
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1500)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dockWindow?.DebugShowTrayMenu();
            };
            timer.Start();
        }

        string? props = null;
        foreach (var a in e.Args)
            if (a.StartsWith("--debug-props", StringComparison.OrdinalIgnoreCase)) { props = a; break; }
        if (props != null)
        {
            int idx = 0;
            int eq = props.IndexOf('=');
            if (eq >= 0) int.TryParse(props.Substring(eq + 1), out idx);
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1200)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dockWindow?.DebugOpenItemProperties(idx);
            };
            timer.Start();
        }

        // Debug/verification hook: --debug-effect=<name> plays one hover/launch
        // effect on the first icon, or on the first widget with "widget:<name>"
        // (e.g. --debug-effect=fade). An optional "@<ms>" suffix delays the trigger,
        // so the frame can be captured after the dock finished its start-up
        // animation and the desktop behind it has settled.
        string? effect = null;
        foreach (var a in e.Args)
            if (a.StartsWith("--debug-effect", StringComparison.OrdinalIgnoreCase)) { effect = a; break; }
        if (effect != null)
        {
            string spec = "bounce";
            int eq = effect.IndexOf('=');
            if (eq >= 0) spec = effect.Substring(eq + 1);
            int delayMs = 1500;
            int at = spec.IndexOf('@');
            if (at >= 0)
            {
                int.TryParse(spec.Substring(at + 1), out delayMs);
                spec = spec.Substring(0, at);
                if (delayMs < 200) delayMs = 200;
            }
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(delayMs)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _dockWindow?.DebugPlayEffect(spec);
            };
            timer.Start();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _viewModel?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error("Error during shutdown", ex);
        }

        if (_mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch { /* already released */ }
            _mutex.Dispose();
        }

        base.OnExit(e);
    }

    /// <summary>
    /// Releases the single-instance mutex early (without disposing it). Used by
    /// Restart: the replacement process starts while this one is still shutting
    /// down, and since OnExit releases the mutex only later, the new instance
    /// would otherwise see "already running" and quit.
    /// </summary>
    public static void ReleaseSingleInstanceLock()
    {
        if (Current is App app && app._mutex != null)
        {
            try { app._mutex.ReleaseMutex(); } catch { /* already released */ }
        }
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("Unhandled dispatcher exception", e.Exception);
        e.Handled = true;
        MessageBox.Show(
            e.Exception.Message,
            L.Current.Get("AppName"),
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            Logger.Error("Unhandled domain exception", ex);
    }
}