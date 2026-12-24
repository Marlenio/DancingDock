using System.Threading;
using System.Windows;
using DancingDock.Services;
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