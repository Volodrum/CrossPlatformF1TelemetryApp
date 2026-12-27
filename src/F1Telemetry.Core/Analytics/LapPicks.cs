namespace F1Telemetry.Core.Analytics;

/// <summary>One lap of one recording: a lap number alone repeats across recordings.</summary>
public readonly record struct LapKey(long RecordingId, int LapNumber);

/// <summary>The laps picked to compare, in the order they were picked: A, B, C, D. A is the one the others are measured from.</summary>
public sealed class LapPicks
{
    public const int Max = 4;

    private LapPicks(IEnumerable<LapKey> laps) => Laps = [.. laps.Distinct().Take(Max)];

    public static LapPicks None { get; } = new([]);

    public static LapPicks Of(params IReadOnlyList<LapKey> laps) => new(laps);

    public IReadOnlyList<LapKey> Laps { get; }

    public bool IsFull => Laps.Count == Max;

    /// <summary>0 is A; −1: not picked.</summary>
    public int IndexOf(LapKey lap)
    {
        for (var i = 0; i < Laps.Count; i++)
        {
            if (Laps[i] == lap)
            {
                return i;
            }
        }

        return -1;
    }

    public LapPicks Add(LapKey lap) => new(Laps.Append(lap));

    /// <summary>The laps after it move up.</summary>
    public LapPicks Remove(LapKey lap) => Keep(l => l != lap);

    /// <summary>Makes a picked lap A; the others keep their order.</summary>
    public LapPicks MakeReference(LapKey lap) => IndexOf(lap) < 0 ? this : new(Laps.Where(l => l != lap).Prepend(lap));

    /// <summary>Moves the lap picked last to the next one of its session, over those already picked; past either end nothing moves.</summary>
    /// <param name="lapsOfItsSession">In the order they were driven.</param>
    public LapPicks Step(IReadOnlyList<LapKey> lapsOfItsSession, int step)
    {
        if (Laps.Count == 0)
        {
            return this;
        }

        var at = lapsOfItsSession.ToList().IndexOf(Laps[^1]);
        if (at < 0)
        {
            return this;
        }

        do
        {
            at += step;
        }
        while (at >= 0 && at < lapsOfItsSession.Count && IndexOf(lapsOfItsSession[at]) >= 0);

        return at < 0 || at >= lapsOfItsSession.Count ? this : new(Laps.SkipLast(1).Append(lapsOfItsSession[at]));
    }

    public LapPicks Keep(Func<LapKey, bool> stillThere) => new(Laps.Where(stillThere));
}
