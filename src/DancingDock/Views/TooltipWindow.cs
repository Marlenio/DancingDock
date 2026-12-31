using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DancingDock.Interop;
using DancingDock.Models;
using DancingDock.ViewModels;

namespace DancingDock.Views;

/// <summary>
/// Small borderless tooltip shown when hovering a dock item: name,
/// description, live widget data and running status. Positioned by the dock
/// window. Look (opacity, font size, text color) follows the user settings.
/// </summary>
public class TooltipWindow : Window
{
    private readonly MainViewModel _vm;

    /// <param name="item">The docked item being hovered.</param>
    /// <param name="vm">View model, for settings and localization.</param>
    /// <param name="widgetInfo">
    /// Live data line for widgets (CPU %, RAM, disk, network, clock, bin).
    /// Null for application items, which show the running status instead.
    /// </param>
    public TooltipWindow(DockItem item, MainViewModel vm, string? widgetInfo = null)
    {
        _vm = vm;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;

        var loc = L.Current;
        var s = vm.Settings;

        // User-configurable look (Settings → Behavior).
        // The opacity has to be baked into the brushes: this is a layered window
        // (AllowsTransparency, per-pixel alpha), and the compositor ignores
        // Window.Opacity there, so setting it left the tooltip fully solid at any
        // value. It fades the bubble — background, border and shadow — and not the
        // text, so a low opacity still leaves the label readable.
        double opacity = Math.Clamp(s.TooltipOpacity, 0.2, 1.0);
        double fontSize = Math.Clamp(s.TooltipFontSize, 8, 24);
        Color fontColor = ParseColor(s.TooltipFontColor, Color.FromRgb(0xF2, 0xF5, 0xF9));

        var panel = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };

        var name = new TextBlock
        {
            Text = item.Name,
            FontSize = fontSize + 1,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fontColor)
        };
        panel.Children.Add(name);

        // Body line: the user's custom tooltip (spec §12.1/§12.2) wins over the
        // plain description when set.
        string body = !string.IsNullOrWhiteSpace(item.CustomTooltip)
            ? item.CustomTooltip
            : item.Description;
        if (!string.IsNullOrWhiteSpace(body))
        {
            panel.Children.Add(new TextBlock
            {
                Text = body,
                FontSize = Math.Max(8, fontSize - 1),
                Foreground = new SolidColorBrush(WithAlpha(fontColor, 0.72)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 260,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (widgetInfo != null)
        {
            // Widget live data line (user request): shown in a soft accent blue.
            panel.Children.Add(new TextBlock
            {
                Text = widgetInfo,
                FontSize = Math.Max(8, fontSize - 1),
                Foreground = new SolidColorBrush(Color.FromRgb(0x9E, 0xCB, 0xFF)),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        else if (vm.Settings.ShowRunningIndicator)
        {
            string status = item.IsRunning
                ? string.Format(loc.Get("Status_Running"), item.WindowCount)
                : loc.Get("Status_NotRunning");
            panel.Children.Add(new TextBlock
            {
                Text = status,
                FontSize = Math.Max(8, fontSize - 1),
                Foreground = new SolidColorBrush(item.IsRunning
                    ? Color.FromRgb(0x54, 0xD9, 0x8C)
                    : Color.FromRgb(0x8A, 0x93, 0x9E)),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }

        // Background color (spec §11 "background colour"). Supports #RRGGBB and
        // #AARRGGBB; the TooltipOpacity factor multiplies whatever alpha that colour
        // carries, so an opaque background still fades and a semi-transparent one
        // fades further.
        Color bgColor = ParseColor(s.TooltipBackgroundColor, Color.FromArgb(0xE6, 0x1E, 0x24, 0x2C));

        var border = new Border
        {
            Background = new SolidColorBrush(WithAlpha(bgColor, opacity)),
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(WithAlpha(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), opacity)),
            BorderThickness = new Thickness(1),
            Child = panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Opacity = 0.5 * opacity
            }
        };

        Content = border;
    }

    private static Color ParseColor(string text, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    private static Color WithAlpha(Color color, double alpha)
        => Color.FromArgb((byte)Math.Round(color.A * alpha), color.R, color.G, color.B);

    /// <summary>
    /// Positions the tooltip. Horizontally it follows the center of the hovered
    /// element (animated, window coordinates). On the tooltip side it sits just
    /// beyond the element's own animated outer edge (<paramref name="edgeWin"/>,
    /// window coordinates) so it stays close to the icon instead of beyond the
    /// whole dock window; when no edge is supplied it falls back to the window
    /// edge.
    /// </summary>
    // Kept for callers that only have one center coordinate. New dock
    // integrations should use the overload with separate X/Y centers.
    public void ShowAt(Window anchor, double centerWin, double? edgeWin = null)
    {
        bool horizontal = _vm.Settings.Edge == DockEdge.Top || _vm.Settings.Edge == DockEdge.Bottom;
        ShowAt(
            anchor,
            horizontal ? centerWin : anchor.Width / 2.0,
            horizontal ? anchor.Height / 2.0 : centerWin,
            edgeWin);
    }

    public void ShowAt(Window anchor, double centerXWin, double centerYWin, double? edgeWin)
    {
        Show();
        UpdateLayout();

        // SizeToContent leaves Width/Height as NaN. ActualWidth/ActualHeight are
        // the laid-out values; the content measurement is a safe fallback for a
        // window that has not completed its first layout pass.
        double width = ActualWidth;
        double height = ActualHeight;
        if (!IsUsableSize(width)) width = Width;
        if (!IsUsableSize(height)) height = Height;
        if (!IsUsableSize(width) || !IsUsableSize(height))
        {
            if (Content is FrameworkElement content)
            {
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var desired = content.DesiredSize;
                if (!IsUsableSize(width) && IsUsableSize(desired.Width)) width = desired.Width;
                if (!IsUsableSize(height) && IsUsableSize(desired.Height)) height = desired.Height;
            }
        }
        width = IsUsableSize(width) ? width : 0;
        height = IsUsableSize(height) ? height : 0;

        // Screen coordinates of the element's current center (dock window is borderless).
        double centerX = anchor.Left + centerXWin;
        double centerY = anchor.Top + centerYWin;

        double offsetX, offsetY;
        const double gap = 6;

        switch (_vm.Settings.Edge)
        {
            case DockEdge.Bottom:
                // Above the icon (the dock grows upward): icon top edge. Fallback
                // (no edge) = window top edge, i.e. the original window-edge placement.
                offsetX = centerX - width / 2;
                offsetY = anchor.Top + (edgeWin ?? 0) - height - gap;
                break;
            case DockEdge.Top:
                // Below the icon (the dock grows downward): icon bottom edge. Fallback
                // (no edge) = window bottom edge, i.e. the original window-edge placement.
                offsetX = centerX - width / 2;
                offsetY = anchor.Top + (edgeWin ?? anchor.Height) + gap;
                break;
            case DockEdge.Left:
                // Right of the icon (the dock grows rightward): icon right edge.
                offsetX = anchor.Left + (edgeWin ?? anchor.Width) + gap;
                offsetY = centerY - height / 2;
                break;
            default: // Right
                // Left of the icon (the dock grows leftward): icon left edge.
                offsetX = anchor.Left + (edgeWin ?? 0) - width - gap;
                offsetY = centerY - height / 2;
                break;
        }

        // Keep on screen: clamp against the work area of the monitor that
        // contains the dock. SystemParameters.WorkArea is the PRIMARY monitor
        // only, so with the dock on a secondary monitor the tooltip was dragged
        // back toward the primary instead of staying on its own screen.
        var wa = GetAnchorWorkArea(anchor);
        offsetX = Math.Max(wa.Left + 4, Math.Min(offsetX, wa.Right - width - 4));
        offsetY = Math.Max(wa.Top + 4, Math.Min(offsetY, wa.Bottom - height - 4));

        Left = offsetX;
        Top = offsetY;
    }

    private static bool IsUsableSize(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value) && value > 0;

    /// <summary>
    /// Work area (in DIPs, the same space as Window.Left/Top) of the monitor
    /// nearest to the anchor window's centre.
    /// </summary>
    private static Rect GetAnchorWorkArea(Window anchor)
    {
        try
        {
            double scale = 1.0;
            if (PresentationSource.FromVisual(anchor)?.CompositionTarget != null)
                scale = PresentationSource.FromVisual(anchor)!.CompositionTarget!.TransformToDevice.M11;
            if (scale <= 0) scale = 1.0;

            var pt = new NativeMethods.POINT
            {
                x = (int)Math.Round((anchor.Left + anchor.Width / 2) * scale),
                y = (int)Math.Round((anchor.Top + anchor.Height / 2) * scale)
            };
            IntPtr hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (hMon != IntPtr.Zero && NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                return new Rect(
                    mi.rcWork.Left / scale, mi.rcWork.Top / scale,
                    (mi.rcWork.Right - mi.rcWork.Left) / scale,
                    (mi.rcWork.Bottom - mi.rcWork.Top) / scale);
            }
        }
        catch { /* fall back below */ }
        return SystemParameters.WorkArea;
    }
}