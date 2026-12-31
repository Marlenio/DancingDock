using System.ComponentModel;
using System.Runtime.InteropServices;
using DancingDock.Interop;

namespace DancingDock.Services;

/// <summary>
/// Applies the Win32 window styles that make the dock behave like an overlay:
/// no taskbar button, no Alt+Tab entry, no focus stealing.
/// </summary>
public static class WindowService
{
    public static void ApplyOverlayStyle(IntPtr hWnd)
    {
        try
        {
            long exStyle = GetWindowStyle(hWnd);
            exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            SetWindowStyle(hWnd, NativeMethods.GWL_EXSTYLE, exStyle);
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to apply overlay window style", ex);
        }
    }

    public static void SetTopmost(IntPtr hWnd, bool topmost)
    {
        try
        {
            if (!NativeMethods.SetWindowPos(hWnd,
                topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowPos failed");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to set topmost state", ex);
        }
    }

    /// <summary>
    /// A WPF context menu only receives clicks while its owner window is active:
    /// the menu popup window itself is created disabled, and the clicks are routed
    /// to the owner through mouse capture, which requires an active window.
    /// The dock is a non-activating overlay, so while a menu is open the
    /// WS_EX_NOACTIVATE flag is lifted. The window that had the focus before is
    /// returned so the caller can hand it back with <see cref="EndMenuInput"/>.
    /// </summary>
    public static IntPtr BeginMenuInput(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return IntPtr.Zero;
        long originalExStyle = 0;
        bool styleChangeAttempted = false;
        bool keepMenuStyle = false;
        try
        {
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            originalExStyle = GetWindowStyle(hWnd);
            styleChangeAttempted = true;
            SetWindowStyle(hWnd, NativeMethods.GWL_EXSTYLE, originalExStyle & ~NativeMethods.WS_EX_NOACTIVATE);
            keepMenuStyle = true;
            return foreground;
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to let the dock window take focus for the menu", ex);
            return IntPtr.Zero;
        }
        finally
        {
            if (styleChangeAttempted && !keepMenuStyle)
            {
                try { SetWindowStyle(hWnd, NativeMethods.GWL_EXSTYLE, originalExStyle); }
                catch (Exception ex) { Logger.Error("Failed to restore the overlay window style", ex); }
            }
        }
    }

    /// <summary>Restores the overlay style taken by <see cref="BeginMenuInput"/>.</summary>
    public static void EndMenuInput(IntPtr hWnd, IntPtr foreground)
    {
        if (hWnd == IntPtr.Zero) return;
        try
        {
            if (foreground != IntPtr.Zero && foreground != hWnd &&
                !NativeMethods.SetForegroundWindow(foreground))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetForegroundWindow failed");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to restore the foreground window", ex);
        }
        finally
        {
            try
            {
                long exStyle = GetWindowStyle(hWnd);
                SetWindowStyle(hWnd, NativeMethods.GWL_EXSTYLE, exStyle | NativeMethods.WS_EX_NOACTIVATE);
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to restore the overlay window style", ex);
            }
        }
    }

    /// <summary>
    /// Lifts the window to the top of the non-topmost band without activating it.
    /// Used by "Always visible" mode, where the dock is a normal window that
    /// another application can otherwise sit on top of and swallow the click.
    /// With <paramref name="aboveTopmost"/> the window joins the topmost band
    /// instead, which is the only way to get over an always-on-top window.
    /// </summary>
    public static void RaiseToTop(IntPtr hWnd, bool aboveTopmost = false)
    {
        if (hWnd == IntPtr.Zero) return;
        try
        {
            if (!NativeMethods.SetWindowPos(hWnd, aboveTopmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_TOP,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowPos failed");
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to raise dock window", ex);
        }
    }

    private static long GetWindowStyle(IntPtr hWnd)
    {
        NativeMethods.SetLastError(0);
        IntPtr value = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE);
        int error = Marshal.GetLastWin32Error();
        if (value == IntPtr.Zero && error != 0)
            throw new Win32Exception(error, "GetWindowLongPtr failed");
        return value.ToInt64();
    }

    private static void SetWindowStyle(IntPtr hWnd, int index, long value)
    {
        NativeMethods.SetLastError(0);
        IntPtr previous = NativeMethods.SetWindowLongPtr(hWnd, index, new IntPtr(value));
        int error = Marshal.GetLastWin32Error();
        if (previous == IntPtr.Zero && error != 0)
            throw new Win32Exception(error, "SetWindowLongPtr failed");
    }

    /// <summary>
    /// Walks up the parent/owner chain to the top-level window owning
    /// <paramref name="hwnd"/>: a hit-test can return a child window, whose own styles
    /// and z-order say nothing about the window the user actually clicked.
    /// </summary>
    public static IntPtr TopLevelRoot(IntPtr hwnd)
    {
        IntPtr root = hwnd;
        IntPtr parent = NativeMethods.GetParent(root);
        while (parent != IntPtr.Zero)
        {
            root = parent;
            parent = NativeMethods.GetParent(root);
        }
        return root;
    }

    /// <summary>
    /// Reports whether the window currently under the screen point is an
    /// always-on-top window. The hit-test can return a child window, whose own
    /// styles say nothing about z-order, so its top-level owner is checked.
    /// </summary>
    public static bool PointCoveredByTopmostWindow(int x, int y)
    {
        try
        {
            IntPtr hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { x = x, y = y });
            if (hit == IntPtr.Zero) return false;

            IntPtr root = TopLevelRoot(hit);

            long ex = NativeMethods.GetWindowLongPtr(root, NativeMethods.GWL_EXSTYLE).ToInt64();
            return (ex & NativeMethods.WS_EX_TOPMOST) != 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reports whether the screen point is currently owned by a window other than
    /// <paramref name="hWnd"/>. For layered windows this respects per-pixel alpha,
    /// so a transparent pixel counts as "covered".
    /// </summary>
    public static bool PointOwnedByOtherWindow(IntPtr hWnd, int x, int y)
    {
        try
        {
            IntPtr hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { x = x, y = y });
            return hit != IntPtr.Zero && hit != hWnd;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Detects whether the foreground window is a fullscreen application
    /// (games, video players) covering its monitor.
    /// </summary>
    public static bool IsForegroundFullscreen()
    {
        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            // The desktop shell ("Program Manager" / Progman, and the WorkerW
            // wallpaper host) has no caption and covers the whole screen, but it
            // is not a fullscreen application — never treat it as one.
            if (IsShellWindow(fg)) return false;

            int style = NativeMethods.GetWindowLong(fg, NativeMethods.GWL_STYLE);
            if ((style & NativeMethods.WS_CAPTION) != 0) return false;
            if ((style & NativeMethods.WS_THICKFRAME) != 0) return false;

            if (!NativeMethods.GetWindowRect(fg, out var rect)) return false;

            IntPtr monitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref mi)) return false;

            // Window must cover at least 95% of the monitor.
            double coverageX = (double)rect.Width / mi.rcMonitor.Width;
            double coverageY = (double)rect.Height / mi.rcMonitor.Height;
            return coverageX >= 0.95 && coverageY >= 0.95;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True for desktop shell windows (Progman = "Program Manager", WorkerW =
    /// wallpaper host). These cover the screen but are not applications.
    /// </summary>
    private static bool IsShellWindow(IntPtr hWnd)
    {
        try
        {
            var sb = new System.Text.StringBuilder(64);
            NativeMethods.GetClassName(hWnd, sb, sb.Capacity);
            string cls = sb.ToString();
            return cls == "Progman" || cls == "WorkerW";
        }
        catch
        {
            return false;
        }
    }
}