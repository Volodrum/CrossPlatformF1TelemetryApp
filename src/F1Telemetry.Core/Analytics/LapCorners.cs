using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>A corner of a lap, <paramref name="Start"/>–<paramref name="End"/> metres from the line, numbered from 1.</summary>
public sealed record LapCorner(int Number, double Start, double End);

/// <summary>
/// Finds a lap's corners from how the car turned: the game sends no corner positions. A corner is a stretch that keeps
/// turning one way, so a chicane counts as two, and the numbers can differ from the track's official ones.
/// </summary>
public static class LapCorners
{
    // Starting values, to be tuned on real laps.
    private const double MinLateralG = 1.0;
    private const double SmoothingSeconds = 0.3;
    private const double MinLength = 20;
    private const double MaxGap = 30;

    public static IReadOnlyList<LapCorner> Find(IReadOnlyList<TelemetrySample> lap)
    {
        // Only samples further round than any before: after a flashback the first pass counts.
        TelemetrySample[] points = [.. LapTrace.Advancing(lap).Select(i => lap[i])];

        var runs = new List<(int Sign, double Start, double End)>();
        var previous = 0;
        var (from, to, sum) = (0, 0, 0.0);
        foreach (var point in points)
        {
            // Lateral g averaged over the window centred on this point.
            for (; to < points.Length && points[to].SessionTime <= point.SessionTime + SmoothingSeconds / 2; to++)
            {
                sum += points[to].GForceLat;
            }

            for (; from < to - 1 && points[from].SessionTime < point.SessionTime - SmoothingSeconds / 2; from++)
            {
                sum -= points[from].GForceLat;
            }

            var g = sum / (to - from);
            var sign = Math.Abs(g) >= MinLateralG ? Math.Sign(g) : 0;
            if (sign != 0)
            {
                if (sign == previous)
                {
                    runs[^1] = runs[^1] with { End = point.LapDistance };
                }
                else
                {
                    runs.Add((sign, point.LapDistance, point.LapDistance));
                }
            }

            previous = sign;
        }

        var joined = new List<(int Sign, double Start, double End)>();
        foreach (var run in runs)
        {
            if (joined.Count > 0 && joined[^1].Sign == run.Sign && run.Start - joined[^1].End < MaxGap)
            {
                joined[^1] = joined[^1] with { End = run.End };
            }
            else
            {
                joined.Add(run);
            }
        }

        return [.. joined.Where(r => r.End - r.Start >= MinLength).Select((r, i) => new LapCorner(i + 1, r.Start, r.End))];
    }
}
