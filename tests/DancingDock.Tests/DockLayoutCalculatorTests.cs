using DancingDock.Interop;
using DancingDock.Models;
using DancingDock.Services;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the pure dock geometry calculations.
/// </summary>
public class DockLayoutCalculatorTests
{
    private static NativeMethods.RECT Monitor(int left, int top, int width, int height) => new()
    {
        Left = left,
        Top = top,
        Right = left + width,
        Bottom = top + height
    };

    [Fact]
    public void Bottom_Center_Alignment()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 0, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(560, x);            // (1920 - 800) / 2
        Assert.Equal(1016, y);           // 1080 - 0 - 64
        Assert.Equal(800, w);
        Assert.Equal(64, h);
    }

    [Fact]
    public void Bottom_WithDistance()
    {
        var (x, y, _, _) = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 10, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(1080 - 10 - 64, y);
    }

    [Fact]
    public void Bottom_NegativeDistance_IsClampedToWorkAreaEdge()
    {
        // Regression (DD-02): the Settings slider used to offer negative
        // distances that silently behaved like 0. The calculator keeps the
        // dock inside the work area for any negative input.
        var (xNeg, yNeg, _, _) = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, -10, 0, Monitor(0, 0, 1920, 1080));
        var (_, yZero, _, _) = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 0, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(yZero, yNeg);
        Assert.Equal(1080 - 64, yNeg);
        Assert.Equal(560, xNeg);
    }

    [Fact]
    public void Top_Edge()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            600, 50, DockEdge.Top, DockAlignment.Center, 5, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(5, y);
        Assert.Equal(600, w);
        Assert.Equal(50, h);
    }

    [Fact]
    public void Left_Edge()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            64, 700, DockEdge.Left, DockAlignment.Center, 8, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(8, x);
        Assert.Equal((1080 - 700) / 2, y);
        Assert.Equal(64, w);
        Assert.Equal(700, h);
    }

    [Fact]
    public void Right_Edge()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            64, 700, DockEdge.Right, DockAlignment.Center, 8, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(1920 - 8 - 64, x);
        Assert.Equal(64, w);
        Assert.Equal(700, h);
    }

    [Fact]
    public void Alignment_Start_And_End()
    {
        var monitor = Monitor(0, 0, 1920, 1080);

        var start = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Start, 0, 0, monitor);
        Assert.Equal(0, start.X);

        var end = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.End, 0, 0, monitor);
        Assert.Equal(1920 - 800, end.X);
    }

    [Fact]
    public void Offset_ShiftsAlongEdge()
    {
        var monitor = Monitor(0, 0, 1920, 1080);

        var centered = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 0, 0, monitor);
        var offset = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 0, 100, monitor);

        Assert.Equal(centered.X + 100, offset.X);
    }

    [Fact]
    public void SecondaryMonitor_OffsetBounds()
    {
        // Monitor at (1920, 0) — dock must be placed relative to its own bounds.
        var monitor = Monitor(1920, 0, 2560, 1440);

        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            800, 64, DockEdge.Bottom, DockAlignment.Center, 0, 120, monitor);

        Assert.Equal(1920 + (2560 - 800) / 2 + 120, x);
        Assert.Equal(1440 - 64, y);
        Assert.Equal(800, w);
        Assert.Equal(64, h);
    }

    [Fact]
    public void DockWiderThanMonitor_IsClamped()
    {
        var (x, y, w, _) = DockLayoutCalculator.ComputeDockRect(
            3000, 64, DockEdge.Bottom, DockAlignment.Center, 0, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(1920, w);
        Assert.Equal(0, x);
    }

    [Fact]
    public void Bottom_ExcessiveThickness_IsClampedToMonitorHeight()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            800, 2000, DockEdge.Bottom, DockAlignment.Center, 0, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(560, x);
        Assert.Equal(0, y);
        Assert.Equal(800, w);
        Assert.Equal(1080, h);
    }

    [Fact]
    public void Left_ExcessiveThickness_IsClampedToMonitorWidth()
    {
        var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
            2000, 700, DockEdge.Left, DockAlignment.Center, 0, 0, Monitor(0, 0, 1920, 1080));

        Assert.Equal(0, x);
        Assert.Equal(190, y);
        Assert.Equal(1920, w);
        Assert.Equal(700, h);
    }

    [Fact]
    public void ToDip_ConvertsPhysicalToLogical()
    {
        var (x, y, w, h) = DockLayoutCalculator.ToDip(1920, 1080, 800, 64, 2.0);

        Assert.Equal(960, x);
        Assert.Equal(540, y);
        Assert.Equal(400, w);
        Assert.Equal(32, h);
    }
}