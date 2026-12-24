using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DancingDock.Interop;

namespace DancingDock.Services;

/// <summary>
/// Notification-area (system tray) icon with context menu, implemented with
/// the raw Shell_NotifyIcon API and a native popup menu (no external
/// dependencies). The hidden message window is a WPF HwndSource, which keeps
/// the app free of WinForms dependencies.
/// </summary>
public class TrayService : IDisposable
{
    private TrayWindow? _window;
    private NativeMethods.NOTIFYICONDATA _nid;
    private IntPtr _iconHandle;
    private bool _added;

    public event Action? ShowHideRequested;
    public event Action? SettingsRequested;
    public event Action? LockToggleRequested;
    public event Action? RestartRequested;
    public event Action? ExitRequested;
    /// <summary>Raised by the "About" entry of the tray menu.</summary>
    public event Action? AboutRequested;
    /// <summary>Raised when the user toggles tooltips from the tray menu.</summary>
    public event Action? TooltipToggleRequested;

    /// <summary>
    /// Current tooltip state, used to draw the check mark on the tray menu
    /// item. Set by the owner (MainViewModel) before Install().
    /// </summary>
    public Func<bool>? TooltipsEnabledProvider { get; set; }

    public void Install()
    {
        _window = new TrayWindow(this);

        _nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _window.Handle,
            uID = 1,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = NativeMethods.WM_TRAYICON,
            hIcon = _iconHandle = CreateTrayIcon(),
            szTip = "DancingDock"
        };

        _added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref _nid);
        if (!_added) Logger.Warn("Shell_NotifyIcon NIM_ADD failed.");
    }

    /// <summary>
    /// Re-registers the icon after explorer.exe (re)starts: the taskbar drops
    /// every Shell_NotifyIcon registration when it exits, and it broadcasts
    /// "TaskbarCreated" once it is back. Without this the tray icon disappears
    /// until the app itself is restarted.
    /// </summary>
    private void ReAdd()
    {
        if (_nid.hWnd == IntPtr.Zero) return;
        _added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref _nid);
        if (_added) Logger.Info("Tray icon re-registered after TaskbarCreated.");
    }

    public void UpdateTooltip(string tip)
    {
        if (!_added || _nid.hWnd == IntPtr.Zero) return;
        _nid.uFlags |= NativeMethods.NIF_TIP;
        _nid.szTip = tip.Length > 127 ? tip[..127] : tip;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref _nid);
    }

    private static IntPtr CreateTrayIcon()
    {
        try
        {
            // The application artwork, shipped as the "AppIcon" resource (App.xaml).
            BitmapSource? source = null;
            bool fromResource = false;
            try
            {
                source = Application.Current?.Resources["AppIcon"] as BitmapSource;
                fromResource = source != null;
            }
            catch { /* fall through to generated icon */ }

            if (source == null)
            {
                // Generate a simple original icon: rounded glass tile with a dock row.
                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    var bg = new LinearGradientBrush(
                        Color.FromRgb(0x3A, 0x7D, 0xD6), Color.FromRgb(0x1E, 0x3A, 0x5F),
                        new Point(0, 0), new Point(1, 1));
                    dc.DrawRoundedRectangle(bg, null, new Rect(1, 1, 30, 30), 7, 7);
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(5, 18, 5, 8), 2, 2);
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(13, 14, 6, 12), 2, 2);
                    dc.DrawRoundedRectangle(Brushes.White, null, new Rect(22, 10, 6, 16), 2, 2);
                }

                var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                rtb.Freeze();
                source = rtb;
            }
            else
            {
                source = ScaleToTraySize(source);
            }

            Logger.Debug($"Tray icon: {(fromResource ? "AppIcon resource" : "generated fallback")} at {source.PixelWidth}px");
            return BitmapSourceToHIcon(source);
        }
        catch (Exception ex)
        {
            Logger.Error("Tray icon generation failed", ex);
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// Resamples the artwork to the size the shell actually draws the notification-area
    /// icon at (16 px at 100% scaling, 24 px at 150%). Handing Shell_NotifyIcon the 256 px
    /// resource makes the shell scale it with a cheap filter and the small icon turns to
    /// mush, which is exactly what the thin outlines of this artwork cannot survive.
    /// </summary>
    private static BitmapSource ScaleToTraySize(BitmapSource source)
    {
        int want = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
        if (want <= 0) want = 32;
        if (source.PixelWidth <= want) return source;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new ImageBrush(source) { Stretch = Stretch.Fill }, null,
                new Rect(0, 0, want, want));
        }

        var rtb = new RenderTargetBitmap(want, want, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>
    /// Converts a WPF BitmapSource to a Win32 HICON via a PNG round-trip
    /// through System.Drawing.Bitmap.GetHicon().
    /// </summary>
    private static IntPtr BitmapSourceToHIcon(BitmapSource source)
    {
        using var ms = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(ms);
        ms.Position = 0;
        using var bmp = new System.Drawing.Bitmap(ms);
        return bmp.GetHicon();
    }

    public void ShowContextMenu()
    {
        _window?.ShowMenu();
    }

    public void Remove()
    {
        if (_added)
        {
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref _nid);
            _added = false;
        }
        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        Remove();
        _window?.Dispose();
        _window = null;
    }

    /// <summary>
    /// Hidden message window (WPF HwndSource) that receives the tray callback
    /// messages and owns the native context menu.
    /// </summary>
    private sealed class TrayWindow : IDisposable
    {
        // Menu command identifiers.
        private const int IdShowHide = 1;
        private const int IdSettings = 2;
        private const int IdLock = 3;
        private const int IdRestart = 4;
        private const int IdExit = 5;
        private const int IdTooltips = 6;
        private const int IdAbout = 7;

        private readonly TrayService _owner;
        private readonly HwndSource _source;
        // Shell broadcast sent by explorer.exe when it starts: the taskbar has
        // just lost every tray registration, so the icon must be re-added.
        private readonly uint _taskbarCreated;

        public IntPtr Handle => _source.Handle;

        public TrayWindow(TrayService owner)
        {
            _owner = owner;
            _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
            var parameters = new HwndSourceParameters("DancingDockTray")
            {
                Width = 0,
                Height = 0,
                ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE
            };
            _source = new HwndSource(parameters);
            // Park the window off-screen so it is never visible.
            NativeMethods.SetWindowPos(_source.Handle, IntPtr.Zero, -32000, -32000, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            _source.AddHook(Hook);
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_taskbarCreated != 0 && msg == (int)_taskbarCreated)
            {
                _owner.ReAdd();
                return IntPtr.Zero;
            }
            if (msg == NativeMethods.WM_TRAYICON)
            {
                int mouseMsg = lParam.ToInt32();
                switch (mouseMsg)
                {
                    case NativeMethods.WM_RBUTTONUP:
                        ShowMenu();
                        handled = true;
                        break;
                    case NativeMethods.WM_LBUTTONDBLCLK:
                        _owner.ShowHideRequested?.Invoke();
                        handled = true;
                        break;
                }
            }
            return IntPtr.Zero;
        }

        public void ShowMenu()
        {
            IntPtr menu = IntPtr.Zero;
            try
            {
                menu = NativeMethods.CreatePopupMenu();
                if (menu == IntPtr.Zero) return;

                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdShowHide, L.Current.Get("Tray_ShowHide"));
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdSettings, L.Current.Get("Settings"));
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdLock, L.Current.Get("Tray_Lock"));
                // Tooltips toggle; the check mark reflects the current state.
                uint tooltipFlags = NativeMethods.MF_STRING |
                    (_owner.TooltipsEnabledProvider?.Invoke() == true ? NativeMethods.MF_CHECKED : 0);
                NativeMethods.AppendMenuW(menu, tooltipFlags, (UIntPtr)IdTooltips, L.Current.Get("Tray_Tooltips"));
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdRestart, L.Current.Get("Tray_Restart"));
                // About sits below a separator, just above Exit, as in every shell menu.
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, string.Empty);
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdAbout, L.Current.Get("Menu_About"));
                NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, (UIntPtr)IdExit, L.Current.Get("Tray_Exit"));

                if (!NativeMethods.GetCursorPos(out NativeMethods.POINT pt))
                    pt = default;

                // TrackPopupMenu requires the owner window to be foreground for
                // correct dismissal behaviour.
                NativeMethods.SetForegroundWindow(_source.Handle);

                int cmd = NativeMethods.TrackPopupMenu(
                    menu, NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD,
                    pt.x, pt.y, 0, _source.Handle, IntPtr.Zero);

                switch (cmd)
                {
                    case IdShowHide: _owner.ShowHideRequested?.Invoke(); break;
                    case IdSettings: _owner.SettingsRequested?.Invoke(); break;
                    case IdLock: _owner.LockToggleRequested?.Invoke(); break;
                    case IdTooltips: _owner.TooltipToggleRequested?.Invoke(); break;
                    case IdRestart: _owner.RestartRequested?.Invoke(); break;
                    case IdAbout: _owner.AboutRequested?.Invoke(); break;
                    case IdExit: _owner.ExitRequested?.Invoke(); break;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Tray menu failed", ex);
            }
            finally
            {
                if (menu != IntPtr.Zero) NativeMethods.DestroyMenu(menu);
            }
        }

        public void Dispose()
        {
            _source.RemoveHook(Hook);
            _source.Dispose();
        }
    }
}