namespace DancingDock.Rendering;

/// <summary>Shape of the magnification influence curve.</summary>
public enum MagnificationCurve
{
    /// <summary>0.5 * (1 + cos(pi * d / r)): soft, compact support.</summary>
    RaisedCosine,
    /// <summary>exp(-4 * (d/r)^2): smooth tail, reaches ~0 at the radius.</summary>
    Gaussian,
    /// <summary>1 - t^2 * (3 - 2t) with t = d/r: smoothstep falloff.</summary>
    Smoothstep
}

/// <summary>
/// Pure magnification math for the continuous wave (fisheye) effect:
/// influence curves, scale factors, frame-rate independent smoothing and the
/// monotonic logical &lt;-&gt; visual coordinate mapping used to keep the layout
/// stable while it deforms. No WPF dependencies so it can be unit-tested.
/// </summary>
public static class MagnificationEngine
{
    /// <summary>
    /// Influence weight in [0,1] for a pointer distance. Returns 0 outside the
    /// radius so the effect has a compact, limited support.
    /// </summary>
    public static double Influence(double distance, double radius, MagnificationCurve curve)
    {
        if (double.IsNaN(distance) || double.IsInfinity(distance) ||
            double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0)
            return 0.0;

        // Distances are magnitudes. Treat a negative value as its absolute
        // value rather than allowing Smoothstep to produce a weight above 1.
        distance = Math.Abs(distance);
        if (distance >= radius) return 0.0;
        double t = distance / radius;
        return curve switch
        {
            MagnificationCurve.Gaussian => Math.Exp(-4.0 * t * t),
            MagnificationCurve.Smoothstep => 1.0 - t * t * (3.0 - 2.0 * t),
            _ => 0.5 * (1.0 + Math.Cos(Math.PI * t)),
        };
    }

    /// <summary>
    /// Scale factor for an element at the given distance from the influence
    /// point. <paramref name="activation"/> (0..1) fades the whole wave in/out.
    /// </summary>
    public static double CalculateScale(
        double distance,
        double radius,
        double maxScale,
        double activation,
        MagnificationCurve curve)
    {
        if (double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0 ||
            double.IsNaN(maxScale) || double.IsInfinity(maxScale) || maxScale <= 1.0)
            return 1.0;
        double a = double.IsNaN(activation) ? 0.0 : Math.Clamp(activation, 0.0, 1.0);
        return 1.0 + a * (maxScale - 1.0) * Influence(distance, radius, curve);
    }

    /// <summary>
    /// Frame-rate independent exponential smoothing. <paramref name="dtSeconds"/>
    /// and <paramref name="timeConstantSeconds"/> are in seconds; the result
    /// reaches ~95% of the target in ~3 time constants.
    /// </summary>
    public static double Smooth(double current, double target, double dtSeconds, double timeConstantSeconds)
    {
        // A wall-clock adjustment must never run the animation backwards.
        if (double.IsNaN(dtSeconds) || dtSeconds <= 0) return current;
        if (double.IsPositiveInfinity(dtSeconds)) return target;
        if (double.IsNaN(timeConstantSeconds)) return current;
        if (double.IsPositiveInfinity(timeConstantSeconds)) return current;
        if (timeConstantSeconds <= 0) return target;
        double alpha = 1.0 - Math.Exp(-dtSeconds / timeConstantSeconds);
        return current + (target - current) * alpha;
    }

    /// <summary>
    /// Converts a pair of <see cref="System.Diagnostics.Stopwatch"/> timestamps
    /// to a nonnegative elapsed time in seconds. This is the timing primitive
    /// callers should use instead of subtracting DateTime.UtcNow values.
    /// </summary>
    public static double MonotonicElapsedSeconds(long startTimestamp, long endTimestamp)
    {
        if (endTimestamp <= startTimestamp) return 0;
        double ticks = (double)endTimestamp - startTimestamp;
        return ticks / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>
    /// Computes visual centers (row coordinates starting at 0) for a row of
    /// elements whose widths are scaled by <paramref name="scales"/>.
    /// </summary>
    public static void ComputeVisualCenters(
        double[] baseSizes, double spacing, double[] scales,
        double[] centers, out double totalWidth)
    {
        int n = baseSizes.Length;
        if (n == 0) { totalWidth = 0; return; }

        double x = 0;
        for (int i = 0; i < n; i++)
        {
            double w = baseSizes[i] * scales[i];
            centers[i] = x + w / 2.0;
            x += w + spacing;
        }
        totalWidth = x - spacing;
    }

    /// <summary>
    /// Maps a logical (rest-layout) row coordinate to the visual row
    /// coordinate. The mapping is piecewise linear and monotonic: inside an
    /// element the logical span is stretched by its scale factor, gaps keep
    /// their width. Order of elements is preserved.
    /// </summary>
    public static double LogicalToVisual(
        double logicalX,
        double[] restCenters, double[] baseSizes, double spacing, double[] scales)
    {
        int n = baseSizes.Length;
        if (n == 0) return logicalX;

        double rl = 0;   // logical cursor
        double vl = 0;   // visual cursor
        for (int i = 0; i < n; i++)
        {
            double b = baseSizes[i];
            double s = scales[i];
            if (logicalX <= rl + b)
                return vl + (logicalX - rl) * s;
            rl += b;
            vl += b * s;
            if (i < n - 1)
            {
                if (logicalX <= rl + spacing)
                    return vl + (logicalX - rl); // gap: identity
                rl += spacing;
                vl += spacing;
            }
        }
        return vl + (logicalX - rl);
    }

    /// <summary>
    /// Inverse of <see cref="LogicalToVisual"/>: recovers the logical row
    /// coordinate of a visual row coordinate. Exact and monotonic.
    /// </summary>
    public static double VisualToLogical(
        double visualX,
        double[] restCenters, double[] baseSizes, double spacing, double[] scales)
    {
        int n = baseSizes.Length;
        if (n == 0) return visualX;

        double rl = 0;
        double vl = 0;
        for (int i = 0; i < n; i++)
        {
            double b = baseSizes[i];
            double s = scales[i];
            double w = b * s;
            if (visualX <= vl + w)
                return rl + (visualX - vl) / s;
            vl += w;
            if (i < n - 1)
            {
                if (visualX <= vl + spacing)
                    return rl + b + (visualX - vl);
                vl += spacing;
                rl += b + spacing;
            }
            else
            {
                rl += b;
            }
        }
        return rl + (visualX - vl);
    }
}