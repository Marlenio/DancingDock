using DancingDock.Rendering;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the pure adaptive-bar geometry. These lock in the invariants the
/// dock relies on: the rendered axis span is centred on the engine centre, the
/// cross span scales around the anchored edge, and the final rectangle is the
/// padded union of the per-slot spans clamped to the window.
/// </summary>
public class BarGeometryCalculatorTests
{
    private static void AssertClose(double expected, double actual, double tol = 1e-9)
        => Assert.True(Math.Abs(expected - actual) <= tol,
            $"expected {expected}, got {actual}");

    // ------------------------------------------------------------------
    // AxisSpan
    // ------------------------------------------------------------------

    [Fact]
    public void AxisSpan_AtRest_IsCentrePlusMinusHalfExtent()
    {
        var (start, end) = BarGeometryCalculator.AxisSpan(100, 60, 1.0);
        AssertClose(70, start);
        AssertClose(130, end);
    }

    [Fact]
    public void AxisSpan_Magnified_GrowsSymmetricallyAboutCentre()
    {
        // The engine centre is the rendered centre for any scale origin, so the
        // span is centre ± extent*scale/2 regardless of the visual's origin.
        var (start, end) = BarGeometryCalculator.AxisSpan(100, 60, 1.55);
        AssertClose(100 - 60 * 1.55 / 2, start);
        AssertClose(100 + 60 * 1.55 / 2, end);
        AssertClose(60 * 1.55, end - start);
    }

    // ------------------------------------------------------------------
    // CrossBandSpan
    // ------------------------------------------------------------------

    [Fact]
    public void CrossBandSpan_AtRest_IsOffsetPlusBand_WhateverTheOrigin()
    {
        foreach (double origin in new[] { 0.0, 0.5, 1.0 })
        {
            var (start, end) = BarGeometryCalculator.CrossBandSpan(10, 60, 80, 1.0, origin);
            AssertClose(10, start);
            AssertClose(70, end);
        }
    }

    [Fact]
    public void CrossBandSpan_BottomAnchored_GrowsUpwards_KeepingBottomFixed()
    {
        // origin = 1 (bottom dock): the anchored side (element bottom) stays put,
        // the band grows away from it (upwards).
        var (start, end) = BarGeometryCalculator.CrossBandSpan(10, 60, 80, 1.55, 1.0);
        AssertClose(60 * 1.55, end - start);            // rendered extent scales
        AssertClose(10 + 80 * 1.0 + (10 - (10 + 80 * 1.0)) * 1.55, start);
        Assert.True(start < 10, "bottom-anchored band should move up when magnified");
    }

    [Fact]
    public void CrossBandSpan_TopAnchored_KeepsTopFixed()
    {
        // origin = 0 (top dock): the top stays put, the band grows downwards.
        var (start, end) = BarGeometryCalculator.CrossBandSpan(10, 60, 80, 1.55, 0.0);
        AssertClose(10, start);
        AssertClose(10 + 60 * 1.55, end);
    }

    [Fact]
    public void CrossBandSpan_Centred_ScalesAboutElementCentre()
    {
        // origin = 0.5: scaling is about offset + fullExtent*0.5.
        double originCross = 10 + 80 * 0.5; // 50
        var (start, end) = BarGeometryCalculator.CrossBandSpan(10, 60, 80, 1.55, 0.5);
        AssertClose(originCross + (10 - originCross) * 1.55, start);
        AssertClose(originCross + (70 - originCross) * 1.55, end);
        AssertClose(60 * 1.55, end - start);
    }

    [Fact]
    public void CrossSpan_FullExtent_MatchesCrossBandSpan()
    {
        // CrossSpan is the special case band == fullExtent.
        var a = BarGeometryCalculator.CrossSpan(10, 80, 1.55, 1.0);
        var b = BarGeometryCalculator.CrossBandSpan(10, 80, 80, 1.55, 1.0);
        AssertClose(a.Start, b.Start);
        AssertClose(a.End, b.End);
    }

    // ------------------------------------------------------------------
    // Compute
    // ------------------------------------------------------------------

    [Fact]
    public void Compute_UnionPlusPadding_ClampedToWindow()
    {
        // Two slots: spans [0..60] and [70..130] along the axis, [10..70] across.
        var axisStarts = new[] { 0.0, 70.0 };
        var axisEnds = new[] { 60.0, 130.0 };
        var crossStarts = new[] { 10.0, 10.0 };
        var crossEnds = new[] { 70.0, 70.0 };

        var rect = BarGeometryCalculator.Compute(
            axisStarts, axisEnds, crossStarts, crossEnds,
            axisLength: 200, thickness: 100, padding: 10,
            dynamicHeight: true, restCrossStart: 10, restCrossEnd: 70);

        AssertClose(0, rect.Left);      // 0 - 10 clamped to 0
        AssertClose(140, rect.Width);   // (130+10) - 0
        AssertClose(0, rect.Top);       // 10 - 10 clamped to 0
        AssertClose(80, rect.Height);   // (70+10) - 0
    }

    [Fact]
    public void Compute_DynamicHeight_FollowsMagnifiedCrossSpan()
    {
        // A single magnified slot: cross span grew from [10..70] to [-34..59].
        var axisStarts = new[] { 53.5 };
        var axisEnds = new[] { 146.5 };
        var crossStarts = new[] { -34.0 };
        var crossEnds = new[] { 59.0 };

        var rect = BarGeometryCalculator.Compute(
            axisStarts, axisEnds, crossStarts, crossEnds,
            axisLength: 200, thickness: 100, padding: 10,
            dynamicHeight: true, restCrossStart: 10, restCrossEnd: 70);

        // Dynamic: cross union is [-34..59], padded to [-44..69], clamped to [0..69].
        AssertClose(0, rect.Top);
        AssertClose(69, rect.Height);
    }

    [Fact]
    public void Compute_FixedHeight_UsesRestCrossSpan()
    {
        // Same magnified slot, but fixed-height mode freezes the cross span to the
        // rest union [10..70] instead of following the magnified [-34..59].
        var axisStarts = new[] { 53.5 };
        var axisEnds = new[] { 146.5 };
        var crossStarts = new[] { -34.0 };
        var crossEnds = new[] { 59.0 };

        var rect = BarGeometryCalculator.Compute(
            axisStarts, axisEnds, crossStarts, crossEnds,
            axisLength: 200, thickness: 100, padding: 10,
            dynamicHeight: false, restCrossStart: 10, restCrossEnd: 70);

        // Fixed: cross union is the rest [10..70], padded to [0..80].
        AssertClose(0, rect.Top);
        AssertClose(80, rect.Height);
    }

    [Fact]
    public void Compute_EmptyInput_ReturnsZeroRect()
    {
        var rect = BarGeometryCalculator.Compute(
            Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<double>(), Array.Empty<double>(),
            200, 100, 10, true, 0, 0);

        AssertClose(0, rect.Width);
        AssertClose(0, rect.Height);
    }

    [Fact]
    public void Compute_BarGrowsAndFollowsIcons_WithoutClamping()
    {
        // Bottom-dock simulation: BaseSize=60, reflection=18 (fullCross=78), element
        // top at 200, bottom-anchored (origin=1). A large window keeps the clamping
        // out of the way so we can observe the bar growing and following the icons.
        const double pad = 10;

        var rest = BarGeometryCalculator.Compute(
            new[] { 100.0 }, new[] { 160.0 },   // axis: icon at rest
            new[] { 200.0 }, new[] { 260.0 },   // cross: pedestal band at rest
            axisLength: 1000, thickness: 1000, padding: pad,
            dynamicHeight: true, restCrossStart: 200, restCrossEnd: 260);

        // Magnified 1.55x: axis span grows about the engine centre (130); the cross
        // band moves up and grows (CrossBandSpan(200, 60, 78, 1.55, 1.0)).
        var mag = BarGeometryCalculator.Compute(
            new[] { 83.5 }, new[] { 176.5 },
            new[] { 157.1 }, new[] { 250.1 },
            1000, 1000, pad, true, 200, 260);

        Assert.True(mag.Width > rest.Width, "magnified bar must be wider");
        Assert.True(mag.Height > rest.Height, "magnified bar must be taller");
        // The bar still contains the icons (padded union, no clamping involved).
        Assert.True(mag.Left <= 83.5, "bar must contain the magnified icons");
        Assert.True(mag.Top <= 157.1, "bar must contain the magnified icons");
    }
}