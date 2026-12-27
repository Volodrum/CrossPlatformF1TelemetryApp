using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>How far a session's laps are off its best one.</summary>
/// <param name="BestMs">Its fastest valid lap; 0 without one.</param>
/// <param name="ScaleMs">What fills a bar.</param>
public sealed record LapGaps(uint BestMs, double ScaleMs)
{
    /// <summary>A bar never makes more of a gap than this: laps within a few hundredths should look alike.</summary>
    private const double LeastScaleMs = 1000;

    /// <param name="paceLaps">The numbers of the laps the pace is worked out from: the slowest of them fills the bar, so one lap behind the safety car doesn't flatten the rest.</param>
    public static LapGaps Of(IReadOnlyList<LapRecord> laps, IReadOnlySet<int> paceLaps)
    {
        var best = laps.Where(l => l is { HasTime: true, IsValid: true }).Select(l => l.LapTimeMs).DefaultIfEmpty().Min();
        var slowest = laps.Where(l => l.HasTime && paceLaps.Contains(l.LapNumber)).Select(l => (double)l.LapTimeMs).DefaultIfEmpty(best).Max();
        return new LapGaps(best, Math.Max(LeastScaleMs, slowest - best));
    }

    /// <summary>Null without a best lap or a time; negative for an invalid lap faster than the best.</summary>
    public double? GapMs(LapRecord lap) => BestMs > 0 && lap.HasTime ? (double)lap.LapTimeMs - BestMs : null;

    /// <summary>The bar's length, from 0 to 1.</summary>
    public double Share(LapRecord lap) => Math.Clamp((GapMs(lap) ?? 0) / ScaleMs, 0, 1);
}
