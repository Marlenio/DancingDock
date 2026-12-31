using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DancingDock.Interop;

namespace DancingDock.Services;

public record MonitorInfo(string DeviceName, NativeMethods.RECT Bounds, NativeMethods.RECT WorkArea, double Dpi, bool IsPrimary)
{
    public double Scale => Dpi / 96.0;
}

/// <summary>
/// Enumerates monitors (bounds, work area, DPI) and raises events when the
/// display configuration changes.
/// </summary>
public class MonitorService : IDisposable
{
    private readonly MessageWindow _messageWindow;

    public event Action? MonitorsChanged;

    public MonitorService()
    {
        _messageWindow = new MessageWindow();
        _messageWindow.DisplayChangeCallback = () => MonitorsChanged?.Invoke();
    }

    public List<MonitorInfo> GetMonitors()
    {
        var monitors = new List<MonitorInfo>();

        // lprcClip = NULL => enumerate all monitors (whole screen).
        bool enumerated = NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdc, ref NativeMethods.RECT lprc, IntPtr lParam) =>
        {
            var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
            {
                uint dpiX = 96;
                int dpiHr = NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out dpiX, out _);
                // A failed DPI query leaves dpiX = 0, which would make the monitor
                // Scale 0 and turn every DIP conversion into Infinity.
                if (dpiHr != 0)
                    Logger.Warn($"GetDpiForMonitor failed for monitor {hMonitor} (HRESULT 0x{dpiHr:X8}); using 96 DPI.");
                if (dpiHr != 0 || dpiX == 0) dpiX = 96;
                bool isPrimary = (mi.dwFlags & 1) != 0; // MONITORINFOF_PRIMARY

                // Stable identity: bounds signature. If the display layout
                // changes the signature no longer matches and the dock falls
                // back to the primary monitor (documented behavior).
                string signature = $"{mi.rcMonitor.Left},{mi.rcMonitor.Top},{mi.rcMonitor.Width},{mi.rcMonitor.Height}";
                monitors.Add(new MonitorInfo(signature, mi.rcMonitor, mi.rcWork, dpiX, isPrimary));
            }
            return true;
        }, IntPtr.Zero);
        if (!enumerated)
            Logger.Warn($"EnumDisplayMonitors failed (Win32 error {Marshal.GetLastWin32Error()}).");

        return monitors;
    }

    public MonitorInfo GetPrimaryMonitor()
    {
        // Enumerate once: two separate enumerations double the native work and
        // can combine results from two different display states if a monitor is
        // unplugged in between.
        var monitors = GetMonitors();
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault()
            ?? throw new InvalidOperationException("No monitor available.");
    }

    /// <summary>
    /// Resolves the configured monitor; falls back to the primary monitor when
    /// the configured one is no longer present.
    /// </summary>
    public MonitorInfo ResolveMonitor(string monitorName)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) throw new InvalidOperationException("No monitor available.");

        if (!string.IsNullOrEmpty(monitorName))
        {
            var match = monitors.FirstOrDefault(m => m.DeviceName == monitorName);
            if (match != null) return match;
            Logger.Warn($"Configured monitor '{monitorName}' not found; falling back to primary.");
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    public void Dispose() => _messageWindow.Dispose();

    /// <summary>Hidden window that receives WM_DISPLAYCHANGE broadcasts.</summary>
    private sealed class MessageWindow : IDisposable
    {
        private const int WM_DISPLAYCHANGE = 0x007E;

        private readonly HwndSource _source;

        public Action? DisplayChangeCallback;

        public MessageWindow()
        {
            var parameters = new HwndSourceParameters("DancingDockMessageWindow")
            {
                Width = 0,
                Height = 0,
                ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE
            };
            _source = new HwndSource(parameters);
            // Park the window off-screen so it is never visible.
            if (!NativeMethods.SetWindowPos(_source.Handle, IntPtr.Zero, -32000, -32000, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE))
                Logger.Warn($"SetWindowPos failed for the monitor message window (Win32 error {Marshal.GetLastWin32Error()}).");
            _source.AddHook(Hook);
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DISPLAYCHANGE)
            {
                try { DisplayChangeCallback?.Invoke(); } catch { /* ignore */ }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            _source.RemoveHook(Hook);
            _source.Dispose();
        }
    }
}