using DancingDock.Interop;
using DancingDock.Models;

namespace DancingDock.Services;

/// <summary>
/// Pure geometry used to place the dock window on a monitor. Kept free of WPF
/// dependencies so it can be unit-tested. All values are in physical pixels.
/// </summary>
public static class DockLayoutCalculator
{
    /// <summary>Extent along the dock axis: width for top/bottom, height for left/right.</summary>
    public static double AxisExtent(double width, double height, DockEdge edge)
        => edge == DockEdge.Top || edge == DockEdge.Bottom ? width : height;

    /// <summary>Extent perpendicular to the dock axis.</summary>
    public static double CrossExtent(double width, double height, DockEdge edge)
        => edge == DockEdge.Top || edge == DockEdge.Bottom ? height : width;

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
        // Use 64-bit intermediates so extreme offsets/distances cannot overflow.
        // A malformed RECT with inverted edges is treated as an empty area.
        long mw = Math.Max(0L, (long)area.Right - area.Left);
        long mh = Math.Max(0L, (long)area.Bottom - area.Top);
        long areaLeft = area.Left;
        long areaTop = area.Top;
        long areaRight = areaLeft + mw;
        long areaBottom = areaTop + mh;

        bool horizontal = edge == DockEdge.Top || edge == DockEdge.Bottom;
        long axisLength = horizontal ? mw : mh;
        long crossLength = horizontal ? mh : mw;
        // The inputs are integers, so the orientation helpers preserve them exactly.
        long cross = Math.Clamp((long)AxisExtent(dockWidth, dockHeight, edge), 0, axisLength);
        long thick = Math.Clamp((long)CrossExtent(dockWidth, dockHeight, edge), 0, crossLength);

        long start;
        switch (alignment)
        {
            case DockAlignment.Start:
                start = 0;
                break;
            case DockAlignment.End:
                start = axisLength - cross;
                break;
            default:
                start = (axisLength - cross) / 2;
                break;
        }

        // Offset is relative to the aligned position, but the final rectangle
        // must remain inside the monitor along the dock axis.
        start = Math.Clamp(start + offset, 0, axisLength - cross);

        long perpPos;
        switch (edge)
        {
            case DockEdge.Top:
                perpPos = areaTop + distance;
                break;
            case DockEdge.Bottom:
                perpPos = areaBottom - distance - thick;
                break;
            case DockEdge.Left:
                perpPos = areaLeft + distance;
                break;
            default: // Right
                perpPos = areaRight - distance - thick;
                break;
        }

        // Clamp the cross axis as well: excessive thickness/distance must not
        // push any part of the dock outside the work area.
        long minPerp = horizontal ? areaTop : areaLeft;
        long maxPerp = horizontal ? areaBottom - thick : areaRight - thick;
        perpPos = Math.Clamp(perpPos, minPerp, maxPerp);

        long x = horizontal ? areaLeft + start : perpPos;
        long y = horizontal ? perpPos : areaTop + start;
        int w = (int)(horizontal ? cross : thick);
        int h = (int)(horizontal ? thick : cross);

        return ((int)x, (int)y, w, h);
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