using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Setups;

/// <summary>Kinds of session whose laps can be compared with each other.</summary>
public enum TestKind
{
    TimeTrial,
    PracticeOrQualifying,
    Race,
}

/// <summary>One regular timed lap on a setup.</summary>
/// <param name="Wear">Tyre wear the lap cost, % per wheel.</param>
public sealed record SetupLap(
    DateTimeOffset SessionStart,
    int LapNumber,
    string Compound,
    WeatherBucket Weather,
    TestKind Kind,
    double Seconds,
    double FuelKg,
    int TyreAge,
    bool IsValid,
    int? TrackTemperature,
    WheelValues Wear);

/// <summary>What laps have to share to be compared.</summary>
public readonly record struct LapGroup(string Compound, WeatherBucket Weather, TestKind Kind);

/// <summary>What fuel and tyre age cost, to take them out of a comparison.</summary>
/// <param name="DegradationPerLap">Seconds per lap by compound. A compound that isn't there gets no correction.</param>
public sealed record LapCorrection(double FuelSecondsPerKg, IReadOnlyDictionary<string, double> DegradationPerLap);

public enum SetupVerdict
{
    /// <summary>Fewer than <see cref="SetupComparer.MinLaps"/> laps that count on either setup.</summary>
    NeedLaps,

    /// <summary>Both setups were driven, but never on the same tyres, in the same weather and kind of session.</summary>
    NothingComparable,

    Faster,
    Slower,

    /// <summary>Not faster, but the lap times lie at least twice as close together.</summary>
    Steadier,

    /// <summary>Whatever difference there is, it is under <see cref="SetupComparer.SmallSeconds"/>.</summary>
    NoBigDifference,

    /// <summary>A few more laps should settle it.</summary>
    NeedMoreLaps,

    /// <summary>It would take too many laps to settle.</summary>
    TooClose,
}

/// <summary>What a setup's laps look like. The figures are null when no lap counts.</summary>
/// <param name="Laps">Laps that count: driven where the other setup has laps too, or where they are asked for.</param>
/// <param name="OtherLaps">Valid laps that don't: on other tyres, in other weather or another kind of session.</param>
/// <param name="SlowLaps">Laps over 5 % off the setup's best: spins, traffic, cool-down laps.</param>
/// <param name="TypicalSeconds">Median lap, at the fuel and tyre age both setups were driven around.</param>
/// <param name="SpreadSeconds">How far a lap usually lies from its group's median (1.4826 × the median distance).</param>
public sealed record SetupSide(int Laps, int OtherLaps, int SlowLaps, int InvalidLaps, double? TypicalSeconds, double? SpreadSeconds, WheelValues? WearPerLap);

/// <summary>How far a setup test is: laps that count on the setup driven next, and how many it needs.</summary>
/// <param name="OnTested">The laps are to be driven on the tested setup, not on the starting one.</param>
public sealed record SetupTestProgress(bool OnTested, int Done, int Needed);

/// <param name="Difference">Tested minus starting setup, s: negative is faster. Null without laps to compare.</param>
/// <param name="Margin">How far off <paramref name="Difference"/> may be, s (two standard errors).</param>
/// <param name="MoreBefore">Laps still to drive on the starting setup, <paramref name="MoreAfter"/> on the tested one.</param>
/// <param name="Where">Where more laps count soonest, or the main place the laps were compared. Null without any lap.</param>
/// <param name="Apart">With nothing comparable: where the setup without laps in <paramref name="Where"/> has most of its own.</param>
/// <param name="LearnedTheTrack">Every lap on the starting setup came before every lap on the tested one.</param>
/// <param name="TemperatureGap">How much hotter the track was for the tested setup, °C, when it is over 10 either way.</param>
public sealed record SetupComparison(
    SetupVerdict Verdict,
    SetupSide Before,
    SetupSide After,
    double? Difference,
    double? Margin,
    int MoreBefore,
    int MoreAfter,
    LapGroup? Where,
    LapGroup? Apart,
    bool LearnedTheTrack,
    double? TemperatureGap)
{
    /// <summary>The laps still to drive, on the tested setup first; null once there is a verdict.</summary>
    public SetupTestProgress? Progress =>
        MoreAfter > 0 ? new SetupTestProgress(true, After.Laps, After.Laps + MoreAfter)
        : MoreBefore > 0 ? new SetupTestProgress(false, Before.Laps, Before.Laps + MoreBefore)
        : null;
}

/// <summary>
/// Which of two setups the driver is quicker or steadier on, from their own laps. Laps are only compared on the same
/// compound, in the same weather and kind of session, with fuel and tyre age taken out.
/// </summary>
public static class SetupComparer
{
    /// <summary>Laps each setup needs before anything is said.</summary>
    public const int MinLaps = 8;

    /// <summary>Laps each setup needs before their spreads are compared: with fewer, chance alone often halves one.</summary>
    public const int MinLapsForSpread = 15;

    /// <summary>A difference below this is not worth chasing, s.</summary>
    public const double SmallSeconds = 0.4;

    /// <summary>More laps than this on each setup is too much to ask for.</summary>
    public const int MaxMoreLaps = 20;

    private const int MinGroupLaps = 3;
    private const double SlowFactor = 1.05;
    private const double MinSpreadSeconds = 0.05; // a handful of near-identical laps is luck, not certainty
    private const double MaxTemperatureGap = 10;

    /// <summary>A setup's laps in one group: the regular ones with their corrected times, and how many weren't.</summary>
    private sealed record Part(IReadOnlyList<(SetupLap Lap, double Seconds)> Laps, int Slow, int Invalid)
    {
        public double Typical { get; } = Laps.Count > 0 ? PaceModel.Median(Laps.Select(l => l.Seconds)) : 0;

        /// <summary>How far each lap lies from the median, nearest first.</summary>
        public IEnumerable<double> Distances => Laps.Select(l => Math.Abs(l.Seconds - Typical)).Order();
    }

    private sealed record Group(LapGroup Key, Part Before, Part After)
    {
        public int Fewest => Math.Min(Before.Laps.Count, After.Laps.Count);
    }

    /// <param name="before">Laps on the starting setup.</param>
    /// <param name="after">Laps on the tested setup.</param>
    public static SetupComparison Compare(IReadOnlyList<SetupLap> before, IReadOnlyList<SetupLap> after, LapCorrection correction)
    {
        var all = before.Select(l => (Lap: l, Tested: false)).Concat(after.Select(l => (Lap: l, Tested: true)))
            .GroupBy(l => new LapGroup(l.Lap.Compound, l.Lap.Weather, l.Lap.Kind))
            .Select(g => Correct(g.Key, [.. g], correction))
            .ToList();
        var used = all.Where(g => g.Fewest >= MinGroupLaps).ToList();
        if (Math.Min(used.Sum(g => g.Before.Laps.Count), used.Sum(g => g.After.Laps.Count)) < MinLaps)
        {
            return AskForLaps(all, used);
        }

        var main = used.MaxBy(g => g.Fewest)!;
        var (start, tested) = (Side(all, used, main, g => g.Before), Side(all, used, main, g => g.After));

        // Each group's difference counts by its laps. The spread is one per setup over all of them: on its own, a group of
        // three laps often looks far more certain than it is.
        var (spreadBefore, spreadAfter) = (Math.Pow(1.253 * start.SpreadSeconds!.Value, 2), Math.Pow(1.253 * tested.SpreadSeconds!.Value, 2));
        var weights = used.Select(g => 1 / (spreadBefore / g.Before.Laps.Count + spreadAfter / g.After.Laps.Count)).ToList();
        var difference = used.Zip(weights, (g, w) => w * (g.After.Typical - g.Before.Typical)).Sum() / weights.Sum();
        var margin = 2 / Math.Sqrt(weights.Sum());

        var (verdict, more) = Judge(main, start, tested, difference, margin);
        return new SetupComparison(verdict, start, tested, difference, margin, more, more, main.Key, null, CameFirst(used), TemperatureGap(used));
    }

    /// <summary>Not enough to judge yet: how many laps are missing, and where the fewest would do.</summary>
    private static SetupComparison AskForLaps(IReadOnlyList<Group> all, IReadOnlyList<Group> used)
    {
        // What a group lacks to be compared, and to bring all compared laps to the minimum.
        int Missing(Group target, Func<Group, Part> side)
        {
            var there = side(target).Laps.Count;
            var elsewhere = used.Where(g => g != target).Sum(g => side(g).Laps.Count);
            return Math.Max(0, Math.Max(MinGroupLaps - there, MinLaps - elsewhere - there));
        }

        var target = all.Where(g => g.Before.Laps.Count + g.After.Laps.Count > 0)
            .OrderBy(g => Missing(g, x => x.Before) + Missing(g, x => x.After)).ThenByDescending(g => g.Before.Laps.Count).FirstOrDefault();
        if (target is null)
        {
            var none = all.Select(g => (g.Before.Invalid, After: g.After.Invalid)).ToList();
            return new SetupComparison(SetupVerdict.NeedLaps, new SetupSide(0, 0, 0, none.Sum(n => n.Invalid), null, null, null),
                new SetupSide(0, 0, 0, none.Sum(n => n.After), null, null, null), null, null, MinLaps, MinLaps, null, null, false, null);
        }

        var counted = used.Contains(target) ? used : [.. used, target];
        var (start, tested) = (Side(all, counted, target, g => g.Before), Side(all, counted, target, g => g.After));
        var apart = all.All(g => g.Fewest == 0) && all.Any(g => g.Before.Laps.Count > 0) && all.Any(g => g.After.Laps.Count > 0);
        var other = !apart ? null : all.Where(g => g != target).MaxBy(g => target.Before.Laps.Count == 0 ? g.Before.Laps.Count : g.After.Laps.Count);
        return new SetupComparison(apart ? SetupVerdict.NothingComparable : SetupVerdict.NeedLaps, start, tested, null, null,
            Missing(target, g => g.Before), Missing(target, g => g.After), target.Key, other?.Key, false, null);
    }

    private static (SetupVerdict Verdict, int More) Judge(Group main, SetupSide start, SetupSide tested, double difference, double margin)
    {
        if (Math.Abs(difference) > margin)
        {
            return (difference < 0 ? SetupVerdict.Faster : SetupVerdict.Slower, 0);
        }

        if (main.Fewest >= MinLapsForSpread && tested.SpreadSeconds <= start.SpreadSeconds / 2)
        {
            return (SetupVerdict.Steadier, 0);
        }

        if (Math.Abs(difference) + margin <= SmallSeconds)
        {
            return (SetupVerdict.NoBigDifference, 0);
        }

        // The margin shrinks with the square root of the laps: how many until it settles the difference one way or the other?
        var fewest = Math.Min(start.Laps, tested.Laps);
        var gap = Math.Abs(difference);
        var target = gap >= SmallSeconds ? gap : Math.Max(gap, SmallSeconds - gap);
        var more = Math.Max(1, (int)Math.Ceiling(fewest * Math.Pow(margin / target, 2)) - fewest);
        return more > MaxMoreLaps ? (SetupVerdict.TooClose, 0) : (SetupVerdict.NeedMoreLaps, more);
    }

    /// <summary>Takes every lap to the fuel and tyre age in the middle of the group, so its times stay near real ones.</summary>
    private static Group Correct(LapGroup key, IReadOnlyList<(SetupLap Lap, bool Tested)> laps, LapCorrection correction)
    {
        var valid = laps.Where(l => l.Lap.IsValid).ToList();
        if (valid.Count == 0)
        {
            return new Group(key, new Part([], 0, laps.Count(l => !l.Tested)), new Part([], 0, laps.Count(l => l.Tested)));
        }

        var fuel = PaceModel.Median(valid.Select(l => l.Lap.FuelKg));
        var age = PaceModel.Median(valid.Select(l => (double)l.Lap.TyreAge));
        var degradation = correction.DegradationPerLap.GetValueOrDefault(key.Compound);

        Part Of(bool tested)
        {
            var timed = valid.Where(l => l.Tested == tested)
                .Select(l => (l.Lap, Seconds: l.Lap.Seconds - correction.FuelSecondsPerKg * (l.Lap.FuelKg - fuel) - degradation * (l.Lap.TyreAge - age)))
                .ToList();
            var slowest = timed.Count > 0 ? SlowFactor * timed.Min(l => l.Seconds) : 0;
            var regular = timed.Where(l => l.Seconds <= slowest).ToList();
            return new Part(regular, timed.Count - regular.Count, laps.Count(l => l.Tested == tested && !l.Lap.IsValid));
        }

        return new Group(key, Of(false), Of(true));
    }

    /// <param name="counted">The groups whose laps count.</param>
    /// <param name="main">The one the typical lap comes from: groups can't be mixed there.</param>
    private static SetupSide Side(IReadOnlyList<Group> all, IReadOnlyList<Group> counted, Group main, Func<Group, Part> side)
    {
        var parts = counted.Select(side).ToList();
        var laps = parts.SelectMany(p => p.Laps).ToList();
        var others = all.Except(counted).Select(side).Sum(p => p.Laps.Count + p.Slow);
        var (slow, invalid) = (parts.Sum(p => p.Slow), all.Select(side).Sum(p => p.Invalid));
        return laps.Count == 0
            ? new SetupSide(0, others, slow, invalid, null, null, null)
            : new SetupSide(laps.Count, others, slow, invalid, side(main).Laps.Count > 0 ? side(main).Typical : null, Spread(parts), new WheelValues(
                laps.Average(l => l.Lap.Wear.Fl), laps.Average(l => l.Lap.Wear.Fr), laps.Average(l => l.Lap.Wear.Rl), laps.Average(l => l.Lap.Wear.Rr)));
    }

    /// <summary>How far a lap usually lies from its group's median.</summary>
    private static double Spread(IReadOnlyList<Part> parts)
    {
        // Every group's median is itself one of its laps, or right between two: over several small groups those near-zero
        // distances would make the spread look smaller than it is.
        var driven = parts.Where(p => p.Laps.Count > 0).ToList();
        var distances = driven.SelectMany(p => p.Distances.Skip(driven.Count > 1 && p.Laps.Count > 1 ? 1 : 0));
        return Math.Max(MinSpreadSeconds, 1.4826 * PaceModel.Median(distances));
    }

    private static bool CameFirst(IReadOnlyList<Group> groups)
    {
        static (DateTimeOffset, int) When((SetupLap Lap, double) l) => (l.Lap.SessionStart, l.Lap.LapNumber);
        return groups.SelectMany(g => g.Before.Laps).Max(When).CompareTo(groups.SelectMany(g => g.After.Laps).Min(When)) < 0;
    }

    private static double? TemperatureGap(IReadOnlyList<Group> groups)
    {
        static double? Mean(IEnumerable<Part> parts) => parts.SelectMany(p => p.Laps).Average(l => (double?)l.Lap.TrackTemperature);
        var gap = Mean(groups.Select(g => g.After)) - Mean(groups.Select(g => g.Before));
        return gap is { } g && Math.Abs(g) > MaxTemperatureGap ? g : null;
    }
}
