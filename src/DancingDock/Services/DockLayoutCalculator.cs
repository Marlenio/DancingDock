using DancingDock.Interop;
using DancingDock.Models;

namespace DancingDock.Services;

/// <summary>
/// Pure geometry used to place the dock window on a monitor. Kept free of WPF
/// dependencies so it can be unit-tested. All values are in physical pixels.
/// </summary>
public static class DockLayoutCalculator
{
    /// <summary>
    /// Computes the dock window rectangle for the given edge/alignment/distance
    /// inside the given area. Callers pass the monitor work area so the dock
    /// never ends up underneath the taskbar.
    /// </summary>
    public static (int X, int Y, int Width, int Height) ComputeDockRect(
        int dockWidth, int dockHeight,
        DockEdge edge, DockAlignment alignment,
        int distance, int offset,
        NativeMethods.RECT area)
    {
        int mw = area.Width;
        int mh = area.Height;

        bool horizontal = edge == DockEdge.Top || edge == DockEdge.Bottom;
        int cross = horizontal ? dockWidth : dockHeight;   // length along the edge
        int thick = horizontal ? dockHeight : dockWidth;   // thickness perpendicular

        // Clamp to monitor size
        if (cross > (horizontal ? mw : mh))
        {
            cross = horizontal ? mw : mh;
        }

        int start;
        switch (alignment)
        {
            case DockAlignment.Start:
                start = 0;
                break;
            case DockAlignment.End:
                start = (horizontal ? mw : mh) - cross;
                break;
            default:
                start = ((horizontal ? mw : mh) - cross) / 2;
                break;
        }

        start += offset;

        int alongPos = start;
        int perpPos;
        switch (edge)
        {
            case DockEdge.Top:
                perpPos = area.Top + distance;
                break;
            case DockEdge.Bottom:
                perpPos = area.Bottom - distance - thick;
                break;
            case DockEdge.Left:
                perpPos = area.Left + distance;
                break;
            default: // Right
                perpPos = area.Right - distance - thick;
                break;
        }

        int x = horizontal ? area.Left + alongPos : perpPos;
        int y = horizontal ? perpPos : area.Top + alongPos;
        int w = horizontal ? cross : thick;
        int h = horizontal ? thick : cross;

        return (x, y, w, h);
    }

    /// <summary>
    /// Converts a physical-pixel rectangle to device-independent units.
    /// </summary>
    public static (double X, double Y, double Width, double Height) ToDip(
        int x, int y, int width, int height, double scale)
    {
        return (x / scale, y / scale, width / scale, height / scale);
    }
}