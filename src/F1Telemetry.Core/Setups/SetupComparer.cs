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
/// <param name="Weather">Null when the recording didn't keep it.</param>
/// <param name="Wear">Tyre wear the lap cost, % per wheel.</param>
public sealed record SetupLap(
    DateTimeOffset SessionStart,
    int LapNumber,
    string Compound,
    WeatherBucket? Weather,
    TestKind Kind,
    double Seconds,
    double FuelKg,
    int TyreAge,
    bool IsValid,
    int? TrackTemperature,
    WheelValues Wear);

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
/// <param name="Laps">Laps that count.</param>
/// <param name="SlowLaps">Laps over 5 % off the setup's best: spins, traffic, cool-down laps.</param>
/// <param name="TypicalSeconds">Median lap, at the fuel and tyre age both setups were driven around.</param>
/// <param name="SpreadSeconds">How far a lap usually lies from it (1.4826 × the median distance).</param>
public sealed record SetupSide(int Laps, int SlowLaps, int InvalidLaps, double? TypicalSeconds, double? SpreadSeconds, WheelValues? WearPerLap);

/// <param name="Difference">Tested minus starting setup, s: negative is faster. Null without laps to compare.</param>
/// <param name="Margin">How far off <paramref name="Difference"/> may be, s (two standard errors).</param>
/// <param name="MoreBefore">Laps still to drive on the starting setup, <paramref name="MoreAfter"/> on the tested one.</param>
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
    bool LearnedTheTrack,
    double? TemperatureGap);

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

    /// <summary>A setup's laps in one group: those that count with their corrected times, and how many didn't.</summary>
    private sealed record Part(IReadOnlyList<(SetupLap Lap, double Seconds)> Laps, int Slow, int Invalid)
    {
        public double Typical { get; } = Laps.Count > 0 ? PaceModel.Median(Laps.Select(l => l.Seconds)) : 0;

        public double Spread => Math.Max(MinSpreadSeconds, 1.4826 * PaceModel.Median(Laps.Select(l => Math.Abs(l.Seconds - Typical))));

        /// <summary>Of the median, squared.</summary>
        public double Variance => Math.Pow(1.253 * Spread, 2) / Laps.Count;
    }

    private sealed record Group(Part Before, Part After)
    {
        public int Fewest => Math.Min(Before.Laps.Count, After.Laps.Count);
    }

    /// <param name="before">Laps on the starting setup.</param>
    /// <param name="after">Laps on the tested setup.</param>
    public static SetupComparison Compare(IReadOnlyList<SetupLap> before, IReadOnlyList<SetupLap> after, LapCorrection correction)
    {
        var all = before.Select(l => (Lap: l, Tested: false)).Concat(after.Select(l => (Lap: l, Tested: true)))
            .GroupBy(l => (l.Lap.Compound, l.Lap.Weather, l.Lap.Kind))
            .Select(g => Correct([.. g], correction))
            .ToList();
        var used = all.Where(g => g.Fewest >= MinGroupLaps).ToList();
        if (used.Count == 0)
        {
            var (first, second) = (Side(all.Select(g => g.Before)), Side(all.Select(g => g.After)));
            var apart = first.Laps >= MinGroupLaps && second.Laps >= MinGroupLaps;
            return new SetupComparison(apart ? SetupVerdict.NothingComparable : SetupVerdict.NeedLaps, first, second, null, null,
                Missing(first), Missing(second), false, null);
        }

        var main = used.MaxBy(g => g.Fewest)!;
        var (start, tested) = (Side(used.Select(g => g.Before), main.Before), Side(used.Select(g => g.After), main.After));

        // Each group's difference counts by how certain it is.
        var weights = used.Select(g => 1 / (g.Before.Variance + g.After.Variance)).ToList();
        var difference = used.Zip(weights, (g, w) => w * (g.After.Typical - g.Before.Typical)).Sum() / weights.Sum();
        var margin = 2 / Math.Sqrt(weights.Sum());

        var (verdict, more) = Judge(main, start, tested, difference, margin);
        return new SetupComparison(verdict, start, tested, difference, margin,
            verdict == SetupVerdict.NeedLaps ? Missing(start) : more, verdict == SetupVerdict.NeedLaps ? Missing(tested) : more,
            CameFirst(used), TemperatureGap(used));
    }

    private static (SetupVerdict Verdict, int More) Judge(Group main, SetupSide start, SetupSide tested, double difference, double margin)
    {
        var fewest = Math.Min(start.Laps, tested.Laps);
        if (fewest < MinLaps)
        {
            return (SetupVerdict.NeedLaps, 0);
        }

        if (Math.Abs(difference) > margin)
        {
            return (difference < 0 ? SetupVerdict.Faster : SetupVerdict.Slower, 0);
        }

        if (main.Fewest >= MinLapsForSpread && main.After.Spread <= main.Before.Spread / 2)
        {
            return (SetupVerdict.Steadier, 0);
        }

        if (Math.Abs(difference) + margin <= SmallSeconds)
        {
            return (SetupVerdict.NoBigDifference, 0);
        }

        // The margin shrinks with the square root of the laps: how many until it settles the difference one way or the other?
        var gap = Math.Abs(difference);
        var target = gap >= SmallSeconds ? gap : Math.Max(gap, SmallSeconds - gap);
        var more = Math.Max(1, (int)Math.Ceiling(fewest * Math.Pow(margin / target, 2)) - fewest);
        return more > MaxMoreLaps ? (SetupVerdict.TooClose, 0) : (SetupVerdict.NeedMoreLaps, more);
    }

    private static int Missing(SetupSide side) => Math.Max(0, MinLaps - side.Laps);

    /// <summary>Takes every lap to the fuel and tyre age in the middle of the group, so its times stay near real ones.</summary>
    private static Group Correct(IReadOnlyList<(SetupLap Lap, bool Tested)> laps, LapCorrection correction)
    {
        var valid = laps.Where(l => l.Lap.IsValid).ToList();
        if (valid.Count == 0)
        {
            return new Group(new Part([], 0, laps.Count(l => !l.Tested)), new Part([], 0, laps.Count(l => l.Tested)));
        }

        var fuel = PaceModel.Median(valid.Select(l => l.Lap.FuelKg));
        var age = PaceModel.Median(valid.Select(l => (double)l.Lap.TyreAge));
        var degradation = correction.DegradationPerLap.GetValueOrDefault(valid[0].Lap.Compound);

        Part Of(bool tested)
        {
            var timed = valid.Where(l => l.Tested == tested)
                .Select(l => (l.Lap, Seconds: l.Lap.Seconds - correction.FuelSecondsPerKg * (l.Lap.FuelKg - fuel) - degradation * (l.Lap.TyreAge - age)))
                .ToList();
            var slowest = timed.Count > 0 ? SlowFactor * timed.Min(l => l.Seconds) : 0;
            var regular = timed.Where(l => l.Seconds <= slowest).ToList();
            return new Part(regular, timed.Count - regular.Count, laps.Count(l => l.Tested == tested && !l.Lap.IsValid));
        }

        return new Group(Of(false), Of(true));
    }

    /// <param name="main">The group the typical lap and spread come from: groups can't be mixed there. The largest by default.</param>
    private static SetupSide Side(IEnumerable<Part> parts, Part? main = null)
    {
        var list = parts.ToList();
        var laps = list.SelectMany(p => p.Laps).ToList();
        main ??= list.MaxBy(p => p.Laps.Count);
        return laps.Count == 0
            ? new SetupSide(0, list.Sum(p => p.Slow), list.Sum(p => p.Invalid), null, null, null)
            : new SetupSide(laps.Count, list.Sum(p => p.Slow), list.Sum(p => p.Invalid), main!.Typical, main.Spread, new WheelValues(
                laps.Average(l => l.Lap.Wear.Fl), laps.Average(l => l.Lap.Wear.Fr), laps.Average(l => l.Lap.Wear.Rl), laps.Average(l => l.Lap.Wear.Rr)));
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
