using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DancingDock.Interop;
using DancingDock.Localization;
using DancingDock.Models;
using DancingDock.Services;
using DancingDock.Views;

namespace DancingDock.Widgets;

/// <summary>
/// Base class for dockbar widgets. Widgets are self-contained FrameworkElements
/// that redraw themselves on a configurable update interval. The architecture is
/// modular so new widgets (GPU, weather, ...) can be added without touching the dock.
/// </summary>
public abstract class WidgetVisual : FrameworkElement
{
    protected double WidgetSize;
    private System.Windows.Threading.DispatcherTimer? _timer;

    public DockItem Item { get; }
    public int UpdateIntervalMs { get; set; } = 1000;

    // Magnification: the dock engine drives CurrentScale and the window sets the
    // scale origin per edge (ScaleOriginForEdge), so a widget grows/shrinks on
    // mouse-over exactly like an app icon instead of staying at rest size.
    private readonly ScaleTransform _scaleTransform = new ScaleTransform(1, 1);
    public double CurrentScale { get; set; } = 1.0;

    protected WidgetVisual(DockItem item, double size)
    {
        Item = item;
        WidgetSize = size;
        Width = size;
        Height = size;
        RenderTransform = new TransformGroup { Children = { _scaleTransform } };
        RefreshAppearance();
    }

    /// <summary>
    /// Applies the per-widget appearance stored on the config item: overall
    /// opacity (spec §12.2) and a repaint so colour changes show immediately.
    /// Called on construction and after the properties dialog closes.
    /// </summary>
    public void RefreshAppearance()
    {
        Opacity = Math.Clamp(Item?.WidgetOpacity ?? 1.0, 0.1, 1.0);
        InvalidateVisual();
    }

    /// <summary>Sets the point (relative 0-1) the widget scales around.</summary>
    public void SetScaleOrigin(Point origin) => RenderTransformOrigin = origin;

    /// <summary>Applies the current magnification scale to the render transform.</summary>
    public void ApplyScale()
    {
        _scaleTransform.ScaleX = CurrentScale;
        _scaleTransform.ScaleY = CurrentScale;
    }

    /// <summary>
    /// Resolves the user-selected accent color for this widget from its config entry
    /// (DockItem.WidgetColor). Returns null when no color is set, so callers fall
    /// back to their default palette.
    /// </summary>
    protected Color? ResolveAccentColor()
    {
        var text = Item?.WidgetColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    /// <summary>Accent brush for the user-selected color, or null when unset.</summary>
    protected Brush? ResolveAccentBrush()
    {
        var color = ResolveAccentColor();
        return color.HasValue ? new SolidColorBrush(color.Value) : null;
    }

    public void StartTimer()
    {
        StopTimer();
        _timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(250, UpdateIntervalMs))
        };
        _timer.Tick += (_, _) => { Update(); InvalidateVisual(); };
        _timer.Start();
        Update();
    }

    public void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>Refresh internal data. Called on the UI thread.</summary>
    public virtual void Update() { }

    /// <summary>
    /// Live info line shown in the hover tooltip (user request: widgets report
    /// their current data in the tooltip, like the system widgets do). Null =
    /// no extra line; the tooltip then shows only the item name/description.
    /// </summary>
    public virtual string? GetTooltipInfo() => null;

    protected abstract void RenderWidget(DrawingContext dc);

    protected override void OnRender(DrawingContext dc)
    {
        try
        {
            DrawWidgetBackground(dc);

            // Custom icon modes (spec §12.2): CustomIcon replaces the data drawing
            // with the user's icon; CustomWithOverlay keeps the data drawing and
            // stamps the icon in the bottom-right corner.
            var icon = ResolveCustomIconImage();
            var mode = Item?.WidgetIconMode ?? WidgetIconMode.Original;
            if (icon != null && mode == WidgetIconMode.CustomIcon)
            {
                DrawCustomIcon(dc, icon);
            }
            else
            {
                RenderWidget(dc);
                if (icon != null && mode == WidgetIconMode.CustomWithOverlay)
                    DrawCustomIconOverlay(dc, icon);
            }
        }
        catch (Exception ex)
        {
            // A widget error must never crash the dock.
            Logger.Error($"Widget render error ({Item.Name}): {ex.Message}");
        }
    }

    // Cached custom-icon bitmap, keyed by the path it was loaded from.
    private ImageSource? _customIconImage;
    private string? _customIconLoadedFrom;

    /// <summary>
    /// Loads (and caches) the widget's custom icon from <see cref="DockItem.CustomIconPath"/>.
    /// Returns null when no icon is set or the file cannot be read.
    /// </summary>
    private ImageSource? ResolveCustomIconImage()
    {
        var path = Item?.CustomIconPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        if (_customIconImage != null && _customIconLoadedFrom == path) return _customIconImage;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            _customIconImage = bmp;
            _customIconLoadedFrom = path;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Draws the custom icon centred, fitted to the widget (CustomIcon mode).</summary>
    private void DrawCustomIcon(DrawingContext dc, ImageSource icon)
    {
        double margin = WidgetSize * 0.12;
        double box = Math.Max(1, WidgetSize - 2 * margin);
        DrawIconFitted(dc, icon, new Rect(margin, margin, box, box));
    }

    /// <summary>Draws the custom icon small in the bottom-right corner (CustomWithOverlay mode).</summary>
    private void DrawCustomIconOverlay(DrawingContext dc, ImageSource icon)
    {
        double size = WidgetSize * 0.40;
        double margin = WidgetSize * 0.05;
        double x = WidgetSize - size - margin;
        double y = WidgetSize - size - margin;
        // A soft dark disc behind the icon keeps it legible over any widget content.
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x18, 0x20)), null,
            new Point(x + size / 2, y + size / 2), size / 2, size / 2);
        DrawIconFitted(dc, icon, new Rect(x, y, size, size));
    }

    /// <summary>Draws <paramref name="icon"/> inside <paramref name="box"/>, preserving aspect ratio.</summary>
    private static void DrawIconFitted(DrawingContext dc, ImageSource icon, Rect box)
    {
        double iw = icon.Width, ih = icon.Height;
        if (double.IsInfinity(iw) || double.IsInfinity(ih) || iw <= 0 || ih <= 0)
        {
            dc.DrawImage(icon, box);
            return;
        }
        double scale = Math.Min(box.Width / iw, box.Height / ih);
        double w = iw * scale, h = ih * scale;
        dc.DrawImage(icon, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
    }

    /// <summary>
    /// Draws the shared circular gauge used by the CPU, RAM and disk widgets.
    /// Lives on the base class so every gauge widget can call it as an instance
    /// method and pick up the per-widget text/indicator colours.
    /// </summary>
    protected void DrawGauge(DrawingContext dc, double percent, string label, bool danger, double size, Color? accent = null)
    {
        // Centre the gauge inside the widget's drawing area so it lines up with the
        // app-icon pedestal (the dock anchors both elements to the same cross-axis
        // offset). The gauge keeps its 56px design size but is centred, not pinned
        // to the top-left corner.
        double gauge = Math.Min(56, size - 4);
        double m = (size - gauge) / 2;
        var rect = new Rect(m, m, gauge, gauge);
        double stroke = 6;
        var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        double radius = rect.Width / 2 - stroke;

        // Track
        dc.DrawEllipse(null, new Pen(TrackBrush, stroke), center, radius, radius);

        // Value arc (270 degrees sweep starting at 135°). The figure must START on the
        // circle itself (at startAngle), not at the centre — otherwise the pen draws a
        // radius spoke from the middle instead of an arc that follows the ring.
        double sweep = 270 * Math.Clamp(percent, 0, 100) / 100.0;
        // Danger state honours the user's indicator colour when set (spec §12.2).
        var dangerColor = ResolveIndicatorColor() ?? Color.FromRgb(0xE0, 0x5A, 0x5A);
        var brush = danger
            ? new SolidColorBrush(dangerColor)
            : (accent.HasValue ? new SolidColorBrush(accent.Value) : AccentBrush);
        var pts = new StreamGeometry();
        using (var ctx = pts.Open())
        {
            double startAngle = 135;
            double endAngle = startAngle + sweep;
            ctx.BeginFigure(PointOnCircle(center, radius, startAngle), false, false);
            ctx.ArcTo(PointOnCircle(center, radius, endAngle), new Size(radius, radius),
                0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        pts.Freeze();
        dc.DrawGeometry(null, new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, pts);

        // Percentage text
        var ft = new FormattedText($"{percent:0}%",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, TextBrush, 1.0);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    /// <summary>Point on a circle at the given radius and angle (degrees).</summary>
    protected static Point PointOnCircle(Point center, double radius, double degrees)
    {
        double rad = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }

    /// <summary>
    /// Draws the user-selected background (Properties → Background) as a rounded card
    /// behind the widget content. No-op when no background color is set, so widgets
    /// keep their transparent default look.
    /// </summary>
    private void DrawWidgetBackground(DrawingContext dc)
    {
        var text = Item?.WidgetBackgroundColor;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(text);
            double inset = 1.5;
            double radius = Math.Min(9, WidgetSize * 0.18);
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null,
                new Rect(inset, inset, WidgetSize - 2 * inset, WidgetSize - 2 * inset),
                radius, radius);
        }
        catch { /* ignore an invalid color string */ }
    }

    // Default palette. TextBrush is an instance property so a per-widget text
    // colour (DockItem.WidgetTextColor, spec §12.2) overrides it everywhere text
    // is drawn without touching each widget's render code.
    protected Brush TextBrush => ResolveBrush(Item?.WidgetTextColor, Color.FromRgb(0xE8, 0xEC, 0xF2));
    protected static Brush AccentBrush => new SolidColorBrush(Color.FromRgb(0x5A, 0xB8, 0x7C));
    protected static Brush TrackBrush => new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    /// <summary>Parses a hex colour string, falling back to <paramref name="fallback"/> when unset/invalid.</summary>
    protected static Color ResolveColor(string? text, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    private static Brush ResolveBrush(string? text, Color fallback)
        => new SolidColorBrush(ResolveColor(text, fallback));

    /// <summary>
    /// The "indicator" colour (spec §12.2): used for warning/danger states such as
    /// a gauge running hot. Null when the user has not chosen one.
    /// </summary>
    protected Color? ResolveIndicatorColor()
    {
        var text = Item?.WidgetIndicatorColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    /// <summary>
    /// The "hand" colour (spec §12.2): the analogue clock hands. Null when unset,
    /// so the clock falls back to its default palette.
    /// </summary>
    protected Color? ResolveHandColor()
    {
        var text = Item?.WidgetHandColor;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return null; }
    }

    protected static string FormatBytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int u = 0;
        double v = bytes;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v:0.#} {units[u]}";
    }
}

public class CpuWidget : WidgetVisual
{
    private ulong _lastIdle, _lastKernel, _lastUser;
    private bool _initialized;
    private double _percent;

    public CpuWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return;
            ulong i = idle.ToInt64() >= 0 ? (ulong)idle.ToInt64() : 0;
            ulong k = kernel.ToInt64() >= 0 ? (ulong)kernel.ToInt64() : 0;
            ulong u = user.ToInt64() >= 0 ? (ulong)user.ToInt64() : 0;

            if (_initialized)
            {
                ulong dIdle = i - _lastIdle;
                ulong dKernel = k - _lastKernel;
                ulong dUser = u - _lastUser;
                ulong total = dKernel + dUser; // kernel time includes idle
                if (total > 0)
                    _percent = 100.0 * (total - dIdle) / total;
            }
            _lastIdle = i; _lastKernel = k; _lastUser = u;
            _initialized = true;
        }
        catch { /* keep last value */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoCpu", (int)Math.Round(_percent), Environment.ProcessorCount);

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, L.Current.Get("Widget_Cpu"), _percent >= 85, WidgetSize, ResolveAccentColor());
    }
}

public class RamWidget : WidgetVisual
{
    private double _percent;
    private ulong _totalPhys, _usedPhys;

    public RamWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (NativeMethods.GlobalMemoryStatusEx(ref status))
            {
                _percent = status.dwMemoryLoad;
                _totalPhys = status.ullTotalPhys;
                _usedPhys = status.ullTotalPhys - status.ullAvailPhys;
            }
        }
        catch { /* keep last */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoRam", (int)Math.Round(_percent),
            (_usedPhys / 1073741824.0).ToString("0.#"), (_totalPhys / 1073741824.0).ToString("0.#"));

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, L.Current.Get("Widget_Ram"), _percent >= 90, WidgetSize, ResolveAccentColor());
    }
}

public class DiskWidget : WidgetVisual
{
    private double _percent;
    private string _drive = "C";
    private long _totalBytes, _freeBytes;

    public DiskWidget(DockItem item, double size) : base(item, size) { }

    /// <summary>
    /// Fixed/removable drives that are ready, as drive letters (e.g. "C"). Used by the
    /// widget's right-click Disk menu so the user can pick which disk to monitor when
    /// more than one is present.
    /// </summary>
    public static IReadOnlyList<string> GetAvailableDrives()
    {
        var drives = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                try { if (d.IsReady) drives.Add(d.Name.TrimEnd('\\', ':')); }
                catch { /* drive not ready */ }
            }
        }
        catch { /* enumeration failed */ }
        return drives;
    }

    public override void Update()
    {
        try
        {
            // Prefer the user-selected drive (Disk menu); fall back to the system drive.
            string root = !string.IsNullOrWhiteSpace(Item.WidgetDisk)
                ? Item.WidgetDisk.TrimEnd('\\', ':') + ":\\"
                : (Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System)) ?? "C:\\");
            var drive = new DriveInfo(root);
            _drive = drive.Name.TrimEnd('\\', ':');
            _totalBytes = drive.TotalSize;
            _freeBytes = drive.AvailableFreeSpace;
            if (drive.TotalSize > 0)
                _percent = 100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
        }
        catch { /* keep last */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoDisk", _drive, (int)Math.Round(_percent),
            FormatBytes(_freeBytes), FormatBytes(_totalBytes));

    protected override void RenderWidget(DrawingContext dc)
    {
        DrawGauge(dc, _percent, L.Current.Format("Widget_DiskValue", _drive, 0), _percent >= 90, WidgetSize, ResolveAccentColor());
    }
}

public class NetworkWidget : WidgetVisual
{
    private ulong _lastReceived, _lastSent;
    private bool _initialized;
    private DateTime _lastTime = DateTime.UtcNow;
    private double _downKbps, _upKbps;

    public NetworkWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            ulong received = 0, sent = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var stats = ni.GetIPStatistics();
                received += (ulong)Math.Max(0, stats.BytesReceived);
                sent += (ulong)Math.Max(0, stats.BytesSent);
            }

            var now = DateTime.UtcNow;
            double dt = (now - _lastTime).TotalSeconds;
            if (_initialized && dt > 0.05)
            {
                _downKbps = (received - _lastReceived) * 8.0 / dt / 1024.0;
                _upKbps = (sent - _lastSent) * 8.0 / dt / 1024.0;
            }
            _lastReceived = received; _lastSent = sent;
            _lastTime = now;
            _initialized = true;
        }
        catch { /* keep last */ }
    }

    public override string? GetTooltipInfo()
        => L.Current.Format("Widget_InfoNet",
            FormatBytes(_upKbps * 1024 / 8), FormatBytes(_downKbps * 1024 / 8));

    protected override void RenderWidget(DrawingContext dc)
    {
        // Up arrow (green) and down arrow (blue) with rates. Coordinates are laid out
        // for the icon-sized drawing area so the whole cluster stays inside the widget
        // (and therefore inside the icon pedestal) instead of clipping at the right edge.
        var up = new StreamGeometry();
        using (var c = up.Open())
        {
            c.BeginFigure(new Point(4, 20), true, true);
            c.LineTo(new Point(10, 10), true, false);
            c.LineTo(new Point(16, 20), true, false);
        }
        up.Freeze();
        dc.DrawGeometry(ResolveAccentBrush() ?? AccentBrush, null, up);

        var down = new StreamGeometry();
        using (var c = down.Open())
        {
            c.BeginFigure(new Point(4, 34), true, true);
            c.LineTo(new Point(10, 44), true, false);
            c.LineTo(new Point(16, 34), true, false);
        }
        down.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x5A, 0x9C, 0xD8)), null, down);

        var ft = new FormattedText(FormatBytes(_downKbps * 1024 / 8) + "/s",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9, TextBrush, 1.0);
        dc.DrawText(ft, new Point(20, 33));

        var ft2 = new FormattedText(FormatBytes(_upKbps * 1024 / 8) + "/s",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9, TextBrush, 1.0);
        dc.DrawText(ft2, new Point(20, 12));
    }
}

public class ClockDigitalWidget : WidgetVisual
{
    public ClockDigitalWidget(DockItem item, double size) : base(item, size) { }

    public override string? GetTooltipInfo()
        => DateTime.Now.ToString("dddd, d MMMM yyyy HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

    protected override void RenderWidget(DrawingContext dc)
    {
        // Font sizes scale with the widget drawing area so the clock stays readable
        // when the dock renders it enlarged (the digital clock is bigger than a
        // standard icon). The time + date block is centered as a whole.
        double timeFont = WidgetSize * 0.30;
        double dateFont = WidgetSize * 0.19;
        double gap = WidgetSize * 0.06;

        // The chosen colour (Properties > Colors) tints both the time and the date;
        // the date keeps a reduced alpha so the time stays the dominant element.
        Color baseColor = ResolveAccentColor() ?? Color.FromRgb(0xE8, 0xEC, 0xF2);
        Brush timeBrush = ResolveAccentBrush() ?? TextBrush;
        Brush dateBrush = new SolidColorBrush(Color.FromArgb(0xC0, baseColor.R, baseColor.G, baseColor.B));

        var ft = new FormattedText(DateTime.Now.ToString("HH:mm"),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), timeFont, timeBrush, 1.0);

        var ft2 = new FormattedText(DateTime.Now.ToString("dd MMM"),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), dateFont, dateBrush, 1.0);

        double totalH = ft.Height + gap + ft2.Height;
        // Vertically centre the time+date block inside the drawing area. The dock
        // centres the whole drawing band on the bar's cross centre, so centring the
        // block here makes the clock sit centred in the bar, like the icons.
        double topY = (WidgetSize - totalH) / 2.0;
        dc.DrawText(ft, new Point((WidgetSize - ft.Width) / 2, topY));
        dc.DrawText(ft2, new Point((WidgetSize - ft2.Width) / 2, topY + ft.Height + gap));
    }
}

public class ClockAnalogWidget : WidgetVisual
{
    public ClockAnalogWidget(DockItem item, double size) : base(item, size) { }

    public override string? GetTooltipInfo()
        => DateTime.Now.ToString("dddd, d MMMM yyyy HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

    protected override void RenderWidget(DrawingContext dc)
    {
        double c = WidgetSize / 2;
        var center = new Point(c, c);
        double radius = c - 4;

        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0x10, 0x18, 0x20)),
            new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), 1.5),
            center, radius, radius);

        var now = DateTime.Now;
        var accent = ResolveAccentColor();
        // Hour/minute hands honour the user's hand colour (spec §12.2), then the
        // accent colour, then the default light grey.
        var hand = ResolveHandColor() ?? accent;
        DrawHand(dc, center, radius * 0.5, (now.Hour % 12) * 30 + now.Minute * 0.5, 3, hand);      // hour
        DrawHand(dc, center, radius * 0.7, now.Minute * 6, 2, hand);                               // minute
        DrawHand(dc, center, radius * 0.8, now.Second * 6, 1, Color.FromArgb(0xC0, 0xE0, 0x5A, 0x5A)); // second
    }

    private void DrawHand(DrawingContext dc, Point center, double length, double degrees, double thickness, Color? color = null)
    {
        var end = PointOnCircle(center, length, degrees - 90);
        dc.DrawLine(new Pen(new SolidColorBrush(color ?? Color.FromRgb(0xE8, 0xEC, 0xF2)), thickness)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, center, end);
    }
}

public class RecycleBinWidget : WidgetVisual
{
    private long _itemCount;
    private long _sizeBytes;

    public RecycleBinWidget(DockItem item, double size) : base(item, size) { }

    public override void Update()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
            if (NativeMethods.SHQueryRecycleBin(null, ref info) == 0)
            {
                _itemCount = info.i64NumItems;
                _sizeBytes = info.i64Size;
            }
        }
        catch { /* keep last */ }
    }

    public bool IsEmpty => _itemCount == 0;

    public override string? GetTooltipInfo()
        => IsEmpty
            ? L.Current.Get("Widget_BinEmpty")
            : L.Current.Format("Widget_InfoBinFull", _itemCount, FormatBytes(_sizeBytes));

    protected override void RenderWidget(DrawingContext dc)
    {
        double c = WidgetSize / 2;
        var body = new Rect(c - 12, c - 8, 24, 22);
        var lid = new Rect(c - 14, c - 12, 28, 5);

        // Accent color (Properties > Colors menu) tints the bin; falls back to the
        // default recycle-bin blue when no color is chosen.
        var accent = ResolveAccentColor();
        var binColor = accent ?? Color.FromArgb(0xD0, 0x9A, 0xB8, 0xD8);
        var binBrush = new SolidColorBrush(binColor);
        dc.DrawRoundedRectangle(binBrush, null, body, 3, 3);
        dc.DrawRoundedRectangle(binBrush, null, lid, 2, 2);

        // Fill level indicator: full bin shows contents above the rim.
        if (!IsEmpty)
        {
            var fillColor = accent.HasValue
                ? Color.FromArgb(0xC0, (byte)(accent.Value.R * 0.72), (byte)(accent.Value.G * 0.72), (byte)(accent.Value.B * 0.72))
                : Color.FromArgb(0xC0, 0x6A, 0x88, 0xA8);
            var fill = new SolidColorBrush(fillColor);
            dc.DrawRoundedRectangle(fill, null, new Rect(c - 9, c - 6, 18, 6), 2, 2);
        }

        var ft = new FormattedText(IsEmpty ? "0" : _itemCount.ToString(),
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 9, TextBrush, 1.0);
        dc.DrawText(ft, new Point(c - ft.Width / 2, c + 16));
    }

    public void Empty()
    {
        try
        {
            NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
                NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);
            Update();
            InvalidateVisual();
        }
        catch (Exception ex)
        {
            Logger.Error("Empty recycle bin failed", ex);
        }
    }
}

/// <summary>Factory: creates the widget visual for a given kind.</summary>
public static class WidgetFactory
{
    public static WidgetVisual? Create(WidgetKind kind, DockItem item, double size)
    {
        return kind switch
        {
            WidgetKind.Cpu => new CpuWidget(item, size),
            WidgetKind.Ram => new RamWidget(item, size),
            WidgetKind.Disk => new DiskWidget(item, size),
            WidgetKind.Network => new NetworkWidget(item, size),
            WidgetKind.ClockDigital => new ClockDigitalWidget(item, size),
            WidgetKind.ClockAnalog => new ClockAnalogWidget(item, size),
            WidgetKind.RecycleBin => new RecycleBinWidget(item, size),
            _ => null
        };
    }
}