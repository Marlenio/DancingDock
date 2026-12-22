using DancingDock.Rendering;
using Xunit;

namespace DancingDock.Tests;

/// <summary>
/// Tests for the pure magnification math: influence curves, scale factors,
/// frame-rate independent smoothing and the monotonic logical &lt;-&gt; visual
/// coordinate mapping.
/// </summary>
public class MagnificationEngineTests
{
    // ------------------------------------------------------------------
    // Influence
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    public void Influence_DisabledRadius_ReturnsZero(double radius)
    {
        Assert.Equal(0.0, MagnificationEngine.Influence(0, radius, MagnificationCurve.RaisedCosine));
    }

    [Fact]
    public void Influence_BeyondRadius_ReturnsZero()
    {
        Assert.Equal(0.0, MagnificationEngine.Influence(140, 140, MagnificationCurve.Gaussian));
        Assert.Equal(0.0, MagnificationEngine.Influence(200, 140, MagnificationCurve.Smoothstep));
    }

    [Theory]
    [InlineData(MagnificationCurve.RaisedCosine)]
    [InlineData(MagnificationCurve.Gaussian)]
    [InlineData(MagnificationCurve.Smoothstep)]
    public void Influence_AtPointer_IsOne(MagnificationCurve curve)
    {
        Assert.Equal(1.0, MagnificationEngine.Influence(0, 140, curve), 6);
    }

    [Fact]
    public void Influence_DecreasesWithDistance()
    {
        double near = MagnificationEngine.Influence(10, 140, MagnificationCurve.RaisedCosine);
        double far = MagnificationEngine.Influence(100, 140, MagnificationCurve.RaisedCosine);
        Assert.True(near > far);
        Assert.True(far > 0.0);
    }

    // ------------------------------------------------------------------
    // CalculateScale
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    public void CalculateScale_DisabledRadius_ReturnsOne(double radius)
    {
        Assert.Equal(1.0, MagnificationEngine.CalculateScale(0, radius, 2.0, 1.0, MagnificationCurve.RaisedCosine));
    }

    [Fact]
    public void CalculateScale_ZeroActivation_ReturnsOne()
    {
        Assert.Equal(1.0, MagnificationEngine.CalculateScale(0, 140, 2.0, 0.0, MagnificationCurve.RaisedCosine));
    }

    [Fact]
    public void CalculateScale_MaxScaleAtOrBelowOne_ReturnsOne()
    {
        Assert.Equal(1.0, MagnificationEngine.CalculateScale(0, 140, 1.0, 1.0, MagnificationCurve.RaisedCosine));
    }

    [Fact]
    public void CalculateScale_AtPointer_ReachesFullScale()
    {
        // distance 0 => influence 1 => scale = 1 + activation * (max - 1).
        double scale = MagnificationEngine.CalculateScale(0, 140, 2.0, 1.0, MagnificationCurve.RaisedCosine);
        Assert.Equal(2.0, scale, 6);
    }

    [Fact]
    public void CalculateScale_DecreasesWithDistance()
    {
        double near = MagnificationEngine.CalculateScale(10, 140, 2.0, 1.0, MagnificationCurve.RaisedCosine);
        double far = MagnificationEngine.CalculateScale(100, 140, 2.0, 1.0, MagnificationCurve.RaisedCosine);
        Assert.True(near > far);
        Assert.True(far > 1.0);
    }

    [Fact]
    public void CalculateScale_FarDistance_ApproachesOne()
    {
        double scale = MagnificationEngine.CalculateScale(10_000, 140, 2.0, 1.0, MagnificationCurve.RaisedCosine);
        Assert.True(scale < 1.0001);
        Assert.True(scale >= 1.0);
    }

    [Fact]
    public void CalculateScale_ActivationClampedToUnitRange()
    {
        double clamped = MagnificationEngine.CalculateScale(0, 140, 2.0, 5.0, MagnificationCurve.RaisedCosine);
        double unit = MagnificationEngine.CalculateScale(0, 140, 2.0, 1.0, MagnificationCurve.RaisedCosine);
        Assert.Equal(unit, clamped, 6);
    }

    // ------------------------------------------------------------------
    // Smooth
    // ------------------------------------------------------------------

    [Fact]
    public void Smooth_ZeroTimeConstant_SnapsToTarget()
    {
        Assert.Equal(10.0, MagnificationEngine.Smooth(0, 10, 0.016, 0.0));
    }

    [Fact]
    public void Smooth_MovesTowardTarget_WithoutOvershooting()
    {
        double current = 0;
        double target = 100;
        double previous = current;

        for (int i = 0; i < 400; i++)
        {
            current = MagnificationEngine.Smooth(current, target, 0.016, 0.05);
            Assert.True(current >= previous - 1e-9, "smoothed value went backwards");
            Assert.True(current <= target + 1e-9, "smoothed value overshot target");
            previous = current;
        }

        Assert.True(current > 99.0, $"expected convergence near target, got {current}");
    }

    [Fact]
    public void Smooth_SmallerTimeConstant_IsFaster()
    {
        double fast = MagnificationEngine.Smooth(0, 100, 0.016, 0.02);
        double slow = MagnificationEngine.Smooth(0, 100, 0.016, 0.5);
        Assert.True(fast > slow);
    }

    // ------------------------------------------------------------------
    // ComputeVisualCenters
    // ------------------------------------------------------------------

    [Fact]
    public void ComputeVisualCenters_Empty_ReturnsZeroWidth()
    {
        MagnificationEngine.ComputeVisualCenters(
            Array.Empty<double>(), 8, Array.Empty<double>(),
            Array.Empty<double>(), out double total);
        Assert.Equal(0.0, total);
    }

    [Fact]
    public void ComputeVisualCenters_NoMagnification_MatchesRestLayout()
    {
        double[] sizes = { 48, 48, 48 };
        double[] scales = { 1.0, 1.0, 1.0 };
        double[] centers = new double[3];

        MagnificationEngine.ComputeVisualCenters(sizes, 8, scales, centers, out double total);

        // Rest layout: centers at 24, 80, 136 (48 wide + 8 spacing).
        Assert.Equal(24, centers[0], 3);
        Assert.Equal(80, centers[1], 3);
        Assert.Equal(136, centers[2], 3);
        Assert.Equal(160, total, 3); // 3*48 + 2*8
    }

    [Fact]
    public void ComputeVisualCenters_CentersAreMonotonicallyIncreasing()
    {
        double[] sizes = { 48, 48, 48, 48 };
        double[] scales = { 1.0, 1.5, 2.0, 1.2 };
        double[] centers = new double[4];

        MagnificationEngine.ComputeVisualCenters(sizes, 8, scales, centers, out _);

        for (int i = 1; i < centers.Length; i++)
            Assert.True(centers[i] > centers[i - 1], $"center {i} not greater than {i - 1}");
    }

    // ------------------------------------------------------------------
    // Logical <-> Visual mapping
    // ------------------------------------------------------------------

    [Fact]
    public void LogicalToVisual_AtRest_IsIdentity()
    {
        double[] sizes = { 48, 48, 48 };
        double[] scales = { 1.0, 1.0, 1.0 };
        double[] restCenters = { 24, 80, 136 };

        Assert.Equal(24, MagnificationEngine.LogicalToVisual(24, restCenters, sizes, 8, scales), 6);
        Assert.Equal(100, MagnificationEngine.LogicalToVisual(100, restCenters, sizes, 8, scales), 6);
    }

    [Fact]
    public void LogicalToVisual_VisualToLogical_RoundTrips()
    {
        double[] sizes = { 48, 48, 48 };
        double[] scales = { 1.0, 1.5, 2.0 };
        double[] restCenters = { 24, 80, 136 };

        for (double logical = 0; logical <= 176; logical += 7)
        {
            double visual = MagnificationEngine.LogicalToVisual(logical, restCenters, sizes, 8, scales);
            double back = MagnificationEngine.VisualToLogical(visual, restCenters, sizes, 8, scales);
            Assert.Equal(logical, back, 6);
        }
    }

    [Fact]
    public void LogicalToVisual_IsMonotonic()
    {
        double[] sizes = { 48, 48, 48 };
        double[] scales = { 1.0, 1.5, 2.0 };
        double[] restCenters = { 24, 80, 136 };

        double previous = double.NegativeInfinity;
        for (double logical = 0; logical <= 176; logical += 3)
        {
            double visual = MagnificationEngine.LogicalToVisual(logical, restCenters, sizes, 8, scales);
            Assert.True(visual > previous, "mapping is not monotonic");
            previous = visual;
        }
    }
}