using DancingDock.Rendering;
using Xunit;

namespace DancingDock.Tests;

/// <summary>Tests for axis-length constraints in the dock animation layout.</summary>
public class DockAnimationEngineTests
{
    [Fact]
    public void Update_RestRowLongerThanAxis_IsFittedCoherently()
    {
        var engine = new DockAnimationEngine
        {
            AnchorWin = 40,
            AnchorCentered = true,
            DynamicRelayout = false
        };
        engine.Configure(2);

        double[] restCenters = { 50, 150 };
        double[] baseSizes = { 100, 100 };
        const double axisLength = 80;

        engine.Update(0.016, 40, active: false, restCenters, baseSizes, spacing: 0, axisLength);

        // The rest row is 200 wide, so the safe fallback fits it to 80.
        Assert.Equal(0.4, engine.Scales[0], 6);
        Assert.Equal(0.4, engine.Scales[1], 6);
        Assert.Equal(axisLength, engine.TotalWidth, 6);
        AssertCoherentWithinAxis(engine, baseSizes, axisLength);
    }

    [Fact]
    public void Update_MagnificationLongerThanAxis_IsConstrainedCoherently()
    {
        var engine = new DockAnimationEngine
        {
            MaxScale = 2,
            Radius = 1000,
            TrackTau = 0,
            ActivateTau = 0,
            DisplacementBudget = 1,
            AnchorWin = 60,
            AnchorCentered = true
        };
        engine.Configure(2);

        double[] restCenters = { 25, 75 };
        double[] baseSizes = { 50, 50 };
        const double axisLength = 120;

        engine.Update(0.016, 60, active: true, restCenters, baseSizes, spacing: 0, axisLength);

        // The unconstrained row would be almost 200 wide. The axis constraint
        // must reduce it without losing the scale/center relationship.
        Assert.True(engine.Scales[0] < 2.0);
        Assert.True(engine.TotalWidth <= axisLength + 1e-6);
        AssertCoherentWithinAxis(engine, baseSizes, axisLength);
    }

    [Fact]
    public void Update_SingleElement_HonorsDisplacementBudget()
    {
        // Regression (DD-03): with a single element the gap-compression stage
        // is impossible, but the scale-reduction stage must still apply, so
        // the lateral expansion stays inside the budget.
        var engine = new DockAnimationEngine
        {
            MaxScale = 2,
            Radius = 1000,
            TrackTau = 0,
            ActivateTau = 0,
            DisplacementBudget = 0.35,
            AnchorWin = 50,
            AnchorCentered = true
        };
        engine.Configure(1);

        double[] restCenters = { 50 };
        double[] baseSizes = { 64 };

        engine.Update(0.016, 50, active: true, restCenters, baseSizes, spacing: 0, axisLength: 400);

        // Unconstrained the element would double (excess 64). The budget allows
        // 0.35 * 64 = 22.4 of excess, so the published (rendered) scale must be
        // capped at 1.35 and the layout width at 86.4.
        Assert.True(engine.Scales[0] > 1.0, "magnification must still apply");
        Assert.Equal(1.35, engine.Scales[0], 6);
        Assert.Equal(86.4, engine.TotalWidth, 6);
    }

    private static void AssertCoherentWithinAxis(
        DockAnimationEngine engine, double[] baseSizes, double axisLength)
    {
        Assert.Equal(baseSizes.Length, engine.Scales.Count);
        Assert.Equal(baseSizes.Length, engine.Centers.Count);

        // Both tests use zero spacing, so the public scales and centers must
        // describe the same cumulative row geometry.
        double start = engine.Centers[0] - baseSizes[0] * engine.Scales[0] / 2.0;
        double cursor = start;
        for (int i = 0; i < baseSizes.Length; i++)
        {
            double width = baseSizes[i] * engine.Scales[i];
            Assert.Equal(cursor + width / 2.0, engine.Centers[i], 6);
            Assert.True(cursor >= -1e-6, $"row starts before the axis at slot {i}");
            Assert.True(cursor + width <= axisLength + 1e-6, $"row exceeds the axis at slot {i}");
            cursor += width;
        }

        Assert.Equal(cursor - start, engine.TotalWidth, 6);
    }
}
