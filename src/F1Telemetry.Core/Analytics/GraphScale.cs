namespace F1Telemetry.Core.Analytics;

/// <summary>
/// The numbers beside a graph, round and evenly spaced, and the range they stand in: half a step beyond the outer ones, so
/// that each is at the middle of its share of the height.
/// </summary>
public sealed record GraphScale(IReadOnlyList<double> Marks, double Low, double High)
{
    /// <summary>Three numbers around the data, as close together as it allows.</summary>
    /// <param name="leastStep">The least between two numbers, so that noise doesn't fill the graph.</param>
    /// <param name="withZero">Zero is one of them.</param>
    public static GraphScale Fit(double min, double max, double leastStep, bool withZero = false)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max))
        {
            (min, max) = (0, 0);
        }

        for (var power = (int)Math.Floor(Math.Log10(leastStep)); ; power++)
        {
            foreach (var digit in new[] { 1, 2, 2.5, 5 })
            {
                var step = digit * Math.Pow(10, power);
                if (step < leastStep * (1 - 1e-9))
                {
                    continue;
                }

                var middle = Math.Round((min + max) / 2 / step);
                if (withZero)
                {
                    middle = Math.Clamp(middle, -1, 1);
                }

                if (Around(middle, step) is var scale && scale.Low <= min && scale.High >= max)
                {
                    return scale;
                }
            }
        }
    }

    /// <summary>Three given numbers; rounder ones further apart when the data goes beyond them.</summary>
    public static GraphScale Fixed(double first, double step, double min, double max)
    {
        var scale = Around(first / step + 1, step);
        return min < scale.Low || max > scale.High ? Fit(min, max, step) : scale;
    }

    /// <summary>0, 1, 2 …: one number for each thing it can be.</summary>
    public static GraphScale Categories(int count) => new([.. Enumerable.Range(0, count).Select(i => (double)i)], -0.5, count - 0.5);

    /// <param name="middle">The middle number, in steps.</param>
    private static GraphScale Around(double middle, double step) =>
        new([Clean((middle - 1) * step), Clean(middle * step), Clean((middle + 1) * step)], Clean((middle - 1.5) * step), Clean((middle + 1.5) * step));

    /// <summary>Without the last digits' noise (0.30000000000000004), and no −0.</summary>
    private static double Clean(double value) => Math.Round(value, 9) + 0.0;
}
