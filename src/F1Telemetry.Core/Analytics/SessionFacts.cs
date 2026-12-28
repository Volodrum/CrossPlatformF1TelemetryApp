using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>A session in a few figures: those over its pages. Null and 0 where there is nothing to say.</summary>
/// <param name="Best">The fastest lap that counts.</param>
/// <param name="CleanPaceMs">The average of the laps the pace figures use (<see cref="SessionAnalysis.PaceLaps"/>), as on STINTS and in the hub.</param>
/// <param name="CleanLaps">How many laps <paramref name="CleanPaceMs"/> averages.</param>
/// <param name="Position">At the end of the last lap that has one.</param>
/// <param name="Stops">Sets changed between two laps, other than under a red flag; null without a timed lap.</param>
/// <param name="StopLossSeconds">What the stops cost together; null unless each of them could be measured (see <see cref="PitStopAnalyzer"/>).</param>
/// <param name="LongestRun">The stint with the most timed laps, the first of those as long.</param>
/// <param name="WorstWearPerLap">Of the longest run's most worn wheel, in % (<paramref name="WorstWheel"/>, see <see cref="WheelValues"/>).</param>
public sealed record SessionFacts(LapRecord? Best, double CleanPaceMs, int CleanLaps, int? Position, int? FirstLapPosition,
    int? Stops, double? StopLossSeconds, StintAnalysis? LongestRun, int LongestRunLaps, double WorstWearPerLap, int WorstWheel)
{
    public static SessionFacts Of(IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis)
    {
        var stints = analysis?.Stints ?? [];
        var clean = analysis?.PaceLaps ?? [];
        int? stops = laps.Any(l => l.HasTime)
            ? laps.Zip(laps.Skip(1)).Count(pair => LapClassifier.StintChanged(pair.First, pair.Second) && !LapClassifier.UnderRedFlag(pair.First, pair.Second))
            : null;
        var measured = analysis?.PitStops ?? [];

        var (longest, timed) = stints.Select(s => (Stint: s, Laps: laps.Count(l => l.HasTime && l.LapNumber >= s.StartLap && l.LapNumber <= s.EndLap)))
            .Where(s => s.Laps > 0).OrderByDescending(s => s.Laps).FirstOrDefault();
        var wear = longest?.AverageWearPerLap ?? default;
        var worst = Enumerable.Range(0, WheelValues.Names.Length).MaxBy(i => wear[i]);

        return new SessionFacts(
            laps.Where(l => l is { HasTime: true, IsValid: true }).MinBy(l => l.LapTimeMs),
            clean.Count > 0 ? clean.Average(l => l.LapSeconds) * 1000 : 0,
            clean.Count,
            laps.LastOrDefault(l => l.CarPosition is not null)?.CarPosition,
            laps.FirstOrDefault(l => l.LapNumber == 1)?.CarPosition,
            stops,
            stops > 0 && measured.Count == stops ? measured.Sum(s => s.LossSeconds) : null,
            longest,
            timed,
            wear[worst],
            worst);
    }
}
