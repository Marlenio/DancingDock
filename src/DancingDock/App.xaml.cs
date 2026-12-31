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
    private bool _mutexHeld;
    private bool _shuttingDown;
    private MainViewModel? _viewModel;
    private DockWindow? _dockWindow;
    private readonly List<System.Windows.Threading.DispatcherTimer> _debugTimers = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        // Single instance guard. A restart replacement waits for the old
        // instance to release the mutex instead of immediately quitting.
        bool restartHandoff = e.Args.Contains("--restart-handoff", StringComparer.OrdinalIgnoreCase);
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew && restartHandoff)
        {
            try
            {
                // The old instance releases the mutex immediately before its
                // exit request. Waiting avoids a timeout race where both
                // instances exit and no replacement remains. The wait is
                // bounded: if the old instance hangs and never releases, the
                // replacement must not block forever on startup.
                if (_mutex.WaitOne(TimeSpan.FromSeconds(15))) createdNew = true;
            }
            catch (AbandonedMutexException)
            {
                // The old instance died without releasing: the wait still
                // grants ownership, so the hand-off succeeded.
                createdNew = true;
            }
            catch (Exception ex)
            {
                Logger.Error("Restart hand-off wait failed", ex);
            }
        }
        _mutexHeld = createdNew;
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

        _viewModel.ExitRequested += OnExitRequested;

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
            StartDebugTimer(timer);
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
            StartDebugTimer(timer);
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
            StartDebugTimer(timer);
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
            StartDebugTimer(timer);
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
            StartDebugTimer(timer);
        }
    }

    private void StartDebugTimer(System.Windows.Threading.DispatcherTimer timer)
    {
        _debugTimers.Add(timer);
        timer.Start();
    }

    public void ShutdownFromDock()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        Dispatcher.BeginInvoke(() => Shutdown());
    }

    private void OnExitRequested() => ShutdownFromDock();

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;
        foreach (var timer in _debugTimers) timer.Stop();
        _debugTimers.Clear();
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        if (_viewModel != null) _viewModel.ExitRequested -= OnExitRequested;
        try { _dockWindow?.Close(); }
        catch (Exception ex) { Logger.Error("Error closing dock window", ex); }

        try { _viewModel?.Dispose(); }
        catch (Exception ex) { Logger.Error("Error during shutdown", ex); }

        _dockWindow = null;
        _viewModel = null;
        if (_mutexHeld && _mutex != null)
        {
            try { _mutex.ReleaseMutex(); }
            catch (Exception ex) { Logger.Error("Error releasing single-instance mutex", ex); }
        }
        _mutexHeld = false;
        _mutex?.Dispose();
        _mutex = null;

        base.OnExit(e);
    }

    /// <summary>Releases the mutex without disposing it, for the restart hand-off.</summary>
    public static bool ReleaseSingleInstanceLock()
    {
        if (Current is not App app || app._mutex == null) return false;
        if (!app._mutexHeld) return true;
        try
        {
            app._mutex.ReleaseMutex();
            app._mutexHeld = false;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("Could not release single-instance mutex", ex);
            return false;
        }
    }

    /// <summary>Reacquires the mutex after a failed restart, keeping this instance usable.</summary>
    public static bool ReacquireSingleInstanceLock()
    {
        if (Current is not App app || app._mutex == null) return false;
        if (app._mutexHeld) return true;
        try
        {
            if (!app._mutex.WaitOne(0)) return false;
            app._mutexHeld = true;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("Could not reacquire single-instance mutex", ex);
            return false;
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