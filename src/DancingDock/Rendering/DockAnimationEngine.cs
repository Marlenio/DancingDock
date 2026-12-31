using System.Diagnostics;

namespace DancingDock.Rendering;

/// <summary>
/// Centralized animation engine for the dock magnification wave. Owns the
/// pointer state (physical and logical), the activation factor and the per-element
/// scale factors. All time-based interpolation uses monotonic deltas in seconds,
/// so the motion is frame-rate independent.
///
/// Geometric stability model (spec sections 2-4, 8-9): the row is placed by a
/// purely deterministic function of the current scales and a FIXED anchor point
/// that never depends on the pointer, the previous frame or the animated
/// bounding box. The pointer only selects the peak of the influence curve (in
/// the stable rest frame); it never translates the dock. Because the layout is
/// recomputed from scratch every frame (never from the previous frame's
/// position), offsets cannot accumulate and the row returns exactly to its rest
/// geometry when the activation reaches zero. The optional axis clamp only
/// keeps an overlong row inside the available window.
/// </summary>
public sealed class DockAnimationEngine
{
    // --- Parameters (set by the dock window from settings) ---
    public double MaxScale = 1.55;
    public double Radius = 100;
    public MagnificationCurve Curve = MagnificationCurve.RaisedCosine;
    public double TrackTau = 0.030;      // seconds, pointer follow
    public double ActivateTau = 0.050;   // seconds, effect fade-in
    public double DeactivateTau = 0.075; // seconds, effect fade-out
    public bool DynamicRelayout = true;

    // --- Fixed anchor (window coordinates). Never pointer-dependent. ---
    /// <summary>The anchor coordinate the row is pinned to (window space).</summary>
    public double AnchorWin;
    /// <summary>True when the anchor is the row center (centered alignment).</summary>
    public bool AnchorCentered = true;
    /// <summary>True when the anchor is the row's far edge (end alignment).</summary>
    public bool AnchorRight;
    /// <summary>0..1 fraction of the maximum lateral expansion that is allowed.</summary>
    public double DisplacementBudget = 1.0;

    // --- State ---
    private double _logical = double.NaN;  // smoothed logical pointer (rest-frame coords)
    private double _activation;
    // _desiredScales: smoothed magnification targets (before the displacement
    // budget). _scales: the effective scales actually used for layout AND
    // rendering, so centers and drawn sizes can never disagree.
    private double[] _desiredScales = Array.Empty<double>();
    private double[] _scales = Array.Empty<double>();
    private double[] _centers = Array.Empty<double>();   // window coords
    private double[] _rowCenters = Array.Empty<double>(); // row coords (0-based)
    private double _totalWidth;
    private double _animatedCenter = double.NaN;

    public IReadOnlyList<double> Scales => _scales;
    public IReadOnlyList<double> Centers => _centers;
    public double TotalWidth => _totalWidth;
    public double Activation => _activation;
    public double LogicalPos => double.IsNaN(_logical) ? 0 : _logical;
    public double AnimatedCenter => _animatedCenter;
    public bool IsSettled { get; private set; }

    // --- Diagnostics ---
    public double Fps;
    public double AvgFrameMs;
    public double MaxFrameMs;
    public double LayoutMs;

    private readonly Stopwatch _layoutWatch = new();

    /// <summary>(Re)allocates state for the given element count.</summary>
    public void Configure(int count)
    {
        _desiredScales = new double[count];
        _scales = new double[count];
        _centers = new double[count];
        _rowCenters = new double[count];
        for (int i = 0; i < count; i++) { _desiredScales[i] = 1.0; _scales[i] = 1.0; }
        _logical = double.NaN;
        _activation = 0;
        _animatedCenter = double.NaN;
        IsSettled = true;
    }

    /// <summary>Resets to the rest state without reallocating.</summary>
    public void Reset()
    {
        for (int i = 0; i < _scales.Length; i++) { _desiredScales[i] = 1.0; _scales[i] = 1.0; }
        _logical = double.NaN;
        _activation = 0;
        _animatedCenter = double.NaN;
        IsSettled = true;
    }

    /// <summary>
    /// Advances the animation by <paramref name="dt"/> seconds.
    /// </summary>
    /// <param name="dt">Monotonic delta in seconds.</param>
    /// <param name="pointerWin">Pointer position along the dock axis, in window coordinates.</param>
    /// <param name="active">True while the pointer is over the dock.</param>
    /// <param name="restCentersWin">Rest centers in window coordinates.</param>
    /// <param name="baseSizes">Rest extent of each element along the dock axis (width for horizontal docks, full height for vertical docks).</param>
    /// <param name="spacing">Gap between elements.</param>
    /// <param name="axisLength">Window length along the axis (DIP).</param>
    /// <returns>True while the geometry is still changing.</returns>
    public bool Update(
        double dt, double pointerWin, bool active,
        double[] restCentersWin, double[] baseSizes, double spacing, double axisLength)
    {
        // Callers normally supply a Stopwatch delta. Clamp invalid or backward
        // wall-clock deltas here as a second line of defence.
        if (double.IsNaN(dt) || dt < 0) dt = 0;

        int n = baseSizes.Length;
        if (n == 0) return false;
        if (_scales.Length != n) Configure(n);

        _layoutWatch.Restart();

        // Row origin in window coordinates (rest frame). This is a stable
        // reference: it does not depend on the pointer or the previous frame.
        double restOrigin = restCentersWin[0] - baseSizes[0] / 2.0;
        // A fixed-relayout row that is already too long must use the same safe
        // axis fallback instead of being copied outside the window.
        bool restOverflowsAxis = false;
        if (!double.IsNaN(axisLength) && !double.IsInfinity(axisLength) && axisLength > 0)
        {
            double restWidth = Math.Max(0, spacing) * (n - 1);
            for (int i = 0; i < n; i++) restWidth += baseSizes[i];
            restOverflowsAxis = restWidth > axisLength;
        }

        // 1. Logical influence point in the stable REST frame. The pointer only
        //    selects the peak of the curve; it never moves the dock. No inverse
        //    mapping of the deformed geometry is used, so there is no feedback
        //    loop between the layout and the influence computation.
        double rawLogical = pointerWin - restOrigin;

        // 2. Smooth the logical influence point (fast follow).
        if (double.IsNaN(_logical)) _logical = rawLogical;
        else _logical = MagnificationEngine.Smooth(_logical, rawLogical, dt, TrackTau);

        // 3. Smooth the activation factor (slower fade-out than fade-in).
        double actTarget = active ? 1.0 : 0.0;
        _activation = MagnificationEngine.Smooth(_activation, actTarget, dt, active ? ActivateTau : DeactivateTau);

        // 4. Fully faded out: snap to the exact rest geometry and stop.
        if (!active && _activation < 0.002)
        {
            _activation = 0;
            _logical = double.NaN;
            for (int i = 0; i < n; i++) _desiredScales[i] = 1.0;
            LayoutRow(baseSizes, spacing, _desiredScales, axisLength);
            IsSettled = true;
            _layoutWatch.Stop();
            LayoutMs = _layoutWatch.Elapsed.TotalMilliseconds;
            return false;
        }

        // 5. Scales derived from the smoothed state only (rest-frame distances).
        double maxDelta = 0;
        for (int i = 0; i < n; i++)
        {
            double restCenterRow = restCentersWin[i] - restOrigin;
            double target = MagnificationEngine.CalculateScale(
                Math.Abs(restCenterRow - _logical), Radius, MaxScale, _activation, Curve);
            maxDelta = Math.Max(maxDelta, Math.Abs(target - _desiredScales[i]));
            _desiredScales[i] = target;
        }
        ConstrainScalesToAxis(baseSizes, spacing, axisLength);

        // 6. Deterministic anchored layout (no accumulation, no pointer shift).
        if (DynamicRelayout || restOverflowsAxis)
            LayoutRow(baseSizes, spacing, _desiredScales, axisLength);
        else
        {
            // No repositioning: elements scale in place at their rest centers.
            Array.Copy(restCentersWin, _centers, n);
            Array.Copy(_desiredScales, _scales, n);
            _totalWidth = restCentersWin[n - 1] + baseSizes[n - 1] / 2.0
                        - (restCentersWin[0] - baseSizes[0] / 2.0);
            _animatedCenter = (restCentersWin[0] + restCentersWin[n - 1]) / 2.0;
        }

        // 7. Settle detection: snap when everything is within epsilon.
        bool settled = maxDelta < 0.002
            && Math.Abs(_activation - actTarget) < 0.002
            && Math.Abs(rawLogical - _logical) < 0.05;
        if (settled)
        {
            _activation = actTarget;
            if (!active) _logical = double.NaN;
            else _logical = rawLogical;
            for (int i = 0; i < n; i++)
            {
                double restCenterRow = restCentersWin[i] - restOrigin;
                _desiredScales[i] = MagnificationEngine.CalculateScale(
                    Math.Abs(restCenterRow - _logical), Radius, MaxScale, _activation, Curve);
            }
            ConstrainScalesToAxis(baseSizes, spacing, axisLength);
            if (DynamicRelayout || restOverflowsAxis) LayoutRow(baseSizes, spacing, _desiredScales, axisLength);
            else { Array.Copy(restCentersWin, _centers, n); Array.Copy(_desiredScales, _scales, n); }
        }
        IsSettled = settled;

        _layoutWatch.Stop();
        LayoutMs = _layoutWatch.Elapsed.TotalMilliseconds;
        return !settled;
    }

    /// <summary>Limits magnification to the available window axis.</summary>
    private void ConstrainScalesToAxis(double[] baseSizes, double spacing, double axisLength)
    {
        if (double.IsNaN(axisLength) || double.IsInfinity(axisLength) || axisLength <= 0) return;
        int n = baseSizes.Length;
        double restWidth = Math.Max(0, spacing) * (n - 1);
        double excess = 0;
        for (int i = 0; i < n; i++)
        {
            restWidth += baseSizes[i];
            excess += baseSizes[i] * Math.Max(0, _desiredScales[i] - 1.0);
        }
        if (restWidth + excess <= axisLength) return;

        double factor = excess > 0
            ? Math.Clamp((axisLength - restWidth) / excess, 0.0, 1.0)
            : 0.0;
        for (int i = 0; i < n; i++)
            _desiredScales[i] = 1.0 + (_desiredScales[i] - 1.0) * factor;
    }

    /// <summary>
    /// Recomputes the row layout from scratch for the given scales: applies the
    /// displacement budget (compress gaps, then reduce magnification if needed),
    /// lays the elements out cumulatively from a deterministic start position
    /// derived from the fixed anchor, and writes window-coordinate centers.
    /// </summary>
    private void LayoutRow(double[] baseSizes, double spacing, double[] desiredScales, double axisLength)
    {
        int n = baseSizes.Length;
        double maxScale = Math.Max(1.0, MaxScale);

        // _scales is the effective scale published to the renderer. It starts
        // as the desired scale and may be reduced by the displacement budget
        // or the exceptional axis fit, so the centers computed below and the
        // sizes the window draws can never disagree.
        Array.Copy(desiredScales, _scales, n);

        double maxExcess = 0;
        double desiredExcess = 0;
        for (int i = 0; i < n; i++)
        {
            maxExcess += baseSizes[i] * (maxScale - 1.0);
            desiredExcess += baseSizes[i] * (desiredScales[i] - 1.0);
        }

        double effSpacing = Math.Max(0, spacing);

        // Displacement budget: cap the lateral expansion. Compress gaps first
        // (only possible with two or more elements), then — if still over
        // budget — reduce the magnification excess. With a single element the
        // gap stage is skipped but the scale reduction still applies, so the
        // budget is honored for any element count.
        double budgetExcess = Math.Max(0, DisplacementBudget) * maxExcess;
        if (desiredExcess > budgetExcess)
        {
            double over = desiredExcess - budgetExcess;
            if (n > 1)
            {
                double minSpacing = Math.Min(effSpacing, 2.0);
                double gapRoom = (effSpacing - minSpacing) * (n - 1);
                double gapCut = Math.Min(gapRoom, over);
                effSpacing -= gapCut / (n - 1);
                over -= gapCut;
            }
            if (over > 1e-6 && desiredExcess > 1e-6)
            {
                double factor = Math.Max(0.0, 1.0 - over / desiredExcess);
                for (int i = 0; i < n; i++) _scales[i] = 1.0 + (desiredScales[i] - 1.0) * factor;
            }
        }

        MagnificationEngine.ComputeVisualCenters(baseSizes, effSpacing, _scales, _rowCenters, out _totalWidth);
        bool hasAxisLength = !double.IsNaN(axisLength) && !double.IsInfinity(axisLength) && axisLength > 0;

        // Reducing only the magnification excess cannot fit a row whose rest
        // width already exceeds the window. In that exceptional case, uniformly
        // fit elements and gaps, and publish the same scales used for the centers
        // so the window does not apply a different transform to the visuals.
        if (hasAxisLength && double.IsFinite(_totalWidth) && _totalWidth > axisLength && _totalWidth > 0)
        {
            double fit = axisLength / _totalWidth;
            effSpacing *= fit;
            for (int i = 0; i < n; i++) _scales[i] *= fit;
            MagnificationEngine.ComputeVisualCenters(baseSizes, effSpacing, _scales, _rowCenters, out _totalWidth);
        }

        // Deterministic start from the FIXED anchor (never from the previous frame).
        double start = AnchorCentered
            ? AnchorWin - _totalWidth / 2.0
            : (AnchorRight ? AnchorWin - _totalWidth : AnchorWin);
        if (hasAxisLength && double.IsFinite(_totalWidth))
        {
            double maxStart = Math.Max(0, axisLength - _totalWidth);
            start = Math.Clamp(start, 0, maxStart);
        }

        for (int i = 0; i < n; i++) _centers[i] = start + _rowCenters[i];
        _animatedCenter = start + _totalWidth / 2.0;
    }
}