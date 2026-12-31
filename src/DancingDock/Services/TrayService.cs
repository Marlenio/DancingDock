using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DancingDock.Interop;
using DancingDock.Themes;

namespace DancingDock.Services;

/// <summary>
/// Notification-area (system tray) icon with context menu, implemented with the
/// raw Shell_NotifyIcon API (no external dependencies). The hidden message window
/// is a WPF HwndSource, which keeps the app free of WinForms dependencies.
/// <para>
/// The menu is a WPF <see cref="ContextMenu"/> rather than a native TrackPopupMenu:
/// the system menu paints a grey gutter and a grey hover block over a white panel,
/// which does not match the rest of the application. The menu is built here (the
/// commands and their texts belong to the tray) but opened by the dock window,
/// which is the only part of the app with a visual tree to anchor a popup to.
/// </para>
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
    /// Raised when the user right-clicks the tray icon: the owner (DockWindow)
    /// opens <see cref="BuildContextMenu"/> at the cursor.
    /// </summary>
    public event Action? ContextMenuRequested;

    /// <summary>
    /// Current tooltip state, used to draw the check mark on the tray menu
    /// item. Set by the owner (MainViewModel) before Install().
    /// </summary>
    public Func<bool>? TooltipsEnabledProvider { get; set; }

    /// <summary>Reports the current dock lock state so the menu can show its check mark.</summary>
    public Func<bool>? LockedEnabledProvider { get; set; }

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
        if (!_added)
            Logger.Warn($"Shell_NotifyIcon NIM_ADD failed (Win32 error {Marshal.GetLastWin32Error()}).");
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
        else Logger.Warn($"Shell_NotifyIcon NIM_ADD after TaskbarCreated failed (Win32 error {Marshal.GetLastWin32Error()}).");
    }

    public void UpdateTooltip(string tip)
    {
        if (!_added || _nid.hWnd == IntPtr.Zero) return;
        _nid.uFlags |= NativeMethods.NIF_TIP;
        _nid.szTip = tip.Length > 127 ? tip[..127] : tip;
        if (!NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref _nid))
            Logger.Warn($"Shell_NotifyIcon NIM_MODIFY failed (Win32 error {Marshal.GetLastWin32Error()}).");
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

    /// <summary>
    /// Asks the owner to show the tray menu at the cursor. The menu itself is built
    /// by <see cref="BuildContextMenu"/>; it needs the dock window as its anchor.
    /// </summary>
    public void ShowContextMenu() => ContextMenuRequested?.Invoke();

    /// <summary>
    /// Builds the notification-area menu. The commands live with the tray, so the
    /// menu is assembled here; the caller only positions and opens it.
    /// </summary>
    public ContextMenu BuildContextMenu()
    {
        var loc = L.Current;
        var menu = new ContextMenu();

        void Add(string key, Action action, bool isChecked = false)
        {
            var mi = new MenuItem { Header = loc.Get(key) };
            // Toggle items carry a check mark reflecting their live state so the
            // user can see what is on without triggering the command.
            if (isChecked || key == "Tray_Tooltips" || key == "Tray_Lock")
            {
                mi.IsCheckable = true;
                mi.IsChecked = key switch
                {
                    "Tray_Tooltips" => TooltipsEnabledProvider?.Invoke() == true,
                    "Tray_Lock" => LockedEnabledProvider?.Invoke() == true,
                    _ => isChecked
                };
            }
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }

        Add("Tray_ShowHide", () => ShowHideRequested?.Invoke());
        Add("Settings", () => SettingsRequested?.Invoke());
        Add("Tray_Lock", () => LockToggleRequested?.Invoke());
        Add("Tray_Tooltips", () => TooltipToggleRequested?.Invoke());
        Add("Tray_Restart", () => RestartRequested?.Invoke());
        menu.Items.Add(new Separator());
        Add("Menu_About", () => AboutRequested?.Invoke());
        Add("Tray_Exit", () => ExitRequested?.Invoke());

        // One flat surface in the window palette instead of the system menu's
        // grey gutter over a white panel.
        MenuTheme.Apply(menu);
        return menu;
    }

    public void Remove()
    {
        if (_added)
        {
            if (!NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref _nid))
                Logger.Warn($"Shell_NotifyIcon NIM_DELETE failed (Win32 error {Marshal.GetLastWin32Error()}).");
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
            if (!NativeMethods.SetWindowPos(_source.Handle, IntPtr.Zero, -32000, -32000, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE))
                Logger.Warn($"SetWindowPos failed for the tray message window (Win32 error {Marshal.GetLastWin32Error()}).");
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
                        // The menu is a WPF popup, so it is opened by the dock window.
                        _owner.ShowContextMenu();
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

        public void Dispose()
        {
            _source.RemoveHook(Hook);
            _source.Dispose();
        }
    }
}