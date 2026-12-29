namespace WinNotch.Core;

/// <summary>Damped spring from 0 to 1 over normalized time, exact at both ends.</summary>
public static class Spring
{
    /// <param name="t">Normalized time, 0 to 1.</param>
    /// <param name="damping">1 does not overshoot; lower values bounce more.</param>
    public static double Value(double t, double damping)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        const double omega = 11;
        var raw = Raw(t);
        // Spread the tiny error left at t = 1 over the curve so the end does not jump.
        return raw + (1 - Raw(1)) * t;

        double Raw(double x)
        {
            if (damping >= 1) return 1 - Math.Exp(-omega * x) * (1 + omega * x);
            var wd = omega * Math.Sqrt(1 - damping * damping);
            return 1 - Math.Exp(-damping * omega * x) * (Math.Cos(wd * x) + damping * omega / wd * Math.Sin(wd * x));
        }
    }
}
