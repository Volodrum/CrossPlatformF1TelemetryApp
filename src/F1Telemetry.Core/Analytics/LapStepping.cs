namespace F1Telemetry.Core.Analytics;

/// <summary>One lap of one recording: a lap number alone repeats across recordings.</summary>
public readonly record struct LapKey(long RecordingId, int LapNumber);

/// <summary>What the opened lap is compared with.</summary>
/// <param name="Lap">The lap picked by hand; null = the best lap of the opened lap's session.</param>
/// <param name="None">"No comparison" was picked by hand.</param>
public sealed record CompareChoice(LapKey? Lap = null, bool None = false);

/// <summary>Going from lap to lap on the lap page while the comparison stays put.</summary>
public static class LapStepping
{
    /// <summary>The lap <paramref name="step"/> places along; null past either end.</summary>
    public static LapKey? Neighbour(IReadOnlyList<LapKey> laps, LapKey current, int step)
    {
        for (var i = 0; i < laps.Count; i++)
        {
            if (laps[i] == current)
            {
                return i + step >= 0 && i + step < laps.Count ? laps[i + step] : null;
            }
        }

        return null;
    }

    /// <summary>The choice that compares with the lap the picker shows; null = it shows "no comparison".</summary>
    public static CompareChoice Shown(LapKey? shown, LapKey? best) =>
        shown is null ? new CompareChoice(None: true) : shown == best ? new CompareChoice() : new CompareChoice(shown);

    /// <summary>The lap to compare <paramref name="a"/> with; null when there is none, or it is that same lap.</summary>
    public static LapKey? Reference(LapKey a, CompareChoice choice, LapKey? best)
    {
        var reference = choice.None ? null : choice.Lap ?? best;
        return reference == a ? null : reference;
    }
}
