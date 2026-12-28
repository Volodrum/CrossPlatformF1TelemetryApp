using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>How worn in a lap's tyres were.</summary>
public static class TyreAge
{
    /// <summary>
    /// Laps the tyres of <paramref name="lap"/> had done before it, as the game counts them, so that a set used in another
    /// session isn't taken for a new one. Without the game's count (no samples, or a recording made before it was kept) the
    /// stint's laps are counted; null when the game didn't say which set it was either.
    /// </summary>
    public static int? Before(IReadOnlyList<LapRecord> laps, LapRecord lap, IReadOnlyList<TelemetrySample> samples)
    {
        // The middle of the lap: the game counts up a moment after the line, and a stop is at one of the lap's ends.
        if (samples.Count > 0 && samples[samples.Count / 2].TyresAgeLaps is > 0 and var age)
        {
            return age;
        }

        return lap.StintIndex < 0 ? null : lap.LapNumber - laps.Where(l => l.StintIndex == lap.StintIndex).Min(l => l.LapNumber);
    }
}
