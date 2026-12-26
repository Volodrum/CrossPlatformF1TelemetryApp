using System.Globalization;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Core.Analytics;

/// <summary>What a run (one set of tyres on one fill of fuel) was driven as.</summary>
public enum FuelRunKind
{
    /// <summary>Driven in a race.</summary>
    Race,

    /// <summary>A practice run driven as a race: a long run, or a few laps on a heavy tank.</summary>
    RaceSim,

    /// <summary>Driven in qualifying (or a sprint shootout).</summary>
    Qualifying,

    /// <summary>A practice run driven as qualifying: a short run on a light tank, or as fast as the session's best.</summary>
    QualiSim,

    /// <summary>A practice run that is neither: shown, not used.</summary>
    Other,
}

/// <summary>What a lap inside a run was.</summary>
public enum FuelLapKind
{
    /// <summary>A timed lap at the run's pace: race pace in a race or race simulation, a push lap in qualifying.</summary>
    Push,

    /// <summary>A timed lap well off the run's best (more than <see cref="FuelModel.CoolDownRatio"/>): a cool-down lap between pushes.</summary>
    CoolDown,

    /// <summary>The lap out of the pits or the garage.</summary>
    OutLap,

    /// <summary>The lap back into the pits.</summary>
    InLap,

    /// <summary>A lap behind a safety car or virtual safety car.</summary>
    SafetyCar,

    /// <summary>Anything else (a red flag, a lap without a time in the middle of a run): not used.</summary>
    Other,
}

/// <summary>One lap's fuel: what it burnt (kg; 0 when not measured) and what it was.</summary>
public sealed record FuelLap(int LapNumber, FuelLapKind Kind, double Kg, uint LapTimeMs);

/// <summary>A run of a session with what it was driven as, and why it was read so.</summary>
/// <param name="StartFuelKg">Fuel in the tank at the start of its first lap; 0 when not recorded.</param>
public sealed record FuelRun(
    RaceInput Session,
    int Number,
    int StartLap,
    int EndLap,
    string Compound,
    FuelRunKind Kind,
    string Why,
    double StartFuelKg,
    IReadOnlyList<FuelLap> Laps)
{
    public IEnumerable<FuelLap> Measured(FuelLapKind kind) => Laps.Where(l => l.Kind == kind && l.Kg > 0);

    /// <summary>Median burn of its push laps; 0 when none was measured.</summary>
    public double PushKgPerLap => Measured(FuelLapKind.Push).Select(l => l.Kg).ToList() is { Count: > 0 } kg ? PaceModel.Median(kg) : 0;

    public int PushLaps => Laps.Count(l => l.Kind == FuelLapKind.Push);

    public uint BestLapMs => Laps.Where(l => l.Kind is FuelLapKind.Push).Select(l => l.LapTimeMs).DefaultIfEmpty().Min();
}

/// <summary>What one kind of lap burns per lap at the track.</summary>
/// <param name="KgPerLap">Median burn, kg.</param>
/// <param name="Low">25th percentile, kg.</param>
/// <param name="High">75th percentile, kg.</param>
/// <param name="FromOtherLengths">No session at the race length planned for had one: taken from every length.</param>
public sealed record FuelBurn(double KgPerLap, double Low, double High, int Laps, int Runs, int Sessions, bool FromOtherLengths);

/// <summary>The fuel a race plan starts with.</summary>
/// <param name="OverLaps">Laps of fuel on top of what the race needs; below zero, laps' worth to save on the way.</param>
/// <param name="BurnKgPerLap">The race burn planned with.</param>
/// <param name="FromRaceSims">No race was recorded: the burn is the practice race simulations'.</param>
/// <param name="FromOtherLengths">No session at the race length planned for: the burn is the other lengths'.</param>
/// <param name="StopSavingKg">What one stop saves (see <see cref="FuelModel.StopSavingKg"/>).</param>
/// <param name="NeededKg">Fuel to the flag at race pace.</param>
public sealed record RaceFuelPlan(
    int Laps,
    int Stops,
    double OverLaps,
    double BurnKgPerLap,
    bool FromRaceSims,
    bool FromOtherLengths,
    double StopSavingKg,
    double NeededKg,
    double StartKg)
{
    /// <summary>The start fuel in laps at the race burn: what the game's fuel setting counts in.</summary>
    public double StartLaps => StartKg / BurnKgPerLap;

    /// <summary>What is left at the flag.</summary>
    public double SpareKg => Math.Max(0, StartKg - NeededKg);

    /// <summary>What to save every lap to see the flag.</summary>
    public double SaveKgPerLap => Math.Max(0, NeededKg - StartKg) / Laps;

    /// <summary>That saving against the race burn, %.</summary>
    public double SavePercent => 100 * SaveKgPerLap / BurnKgPerLap;
}

/// <summary>
/// The fuel a track's sessions burn, split by what each run was driven as: a race, a practice race simulation, a
/// qualifying run or a practice qualifying simulation (see <see cref="FuelModelBuilder"/>). The race fuel uses only the
/// laps driven at race pace, so a light, flat-out qualifying simulation doesn't skew it.
/// </summary>
public sealed record FuelModel(IReadOnlyList<FuelRun> Runs, int RaceLength)
{
    /// <summary>A timed lap slower than the run's best by more than this ratio is a cool-down lap.</summary>
    public const double CoolDownRatio = 1.05;

    public FuelBurn? Race { get; init; }
    public FuelBurn? RaceSim { get; init; }
    public FuelBurn? SafetyCar { get; init; }

    /// <summary>A race's lap into the pits and its lap out of them, at racing speed: no safety car, no first or last lap.</summary>
    public FuelBurn? RaceInLap { get; init; }

    public FuelBurn? RaceOutLap { get; init; }

    /// <summary>
    /// What a stop saves: how much less its two pit laps burn than two laps at race pace; 0 until a race with a stop is
    /// recorded, and when they burnt more. Taken as a share of its own race's lap, as the burn differs from race to race.
    /// </summary>
    public double StopSavingKg { get; init; }

    /// <summary>The race burn to plan with: the races', else the race simulations'.</summary>
    public FuelBurn? RaceBurn => Race ?? RaceSim;

    public bool HasData => Runs.Count > 0;

    /// <summary>
    /// The fuel to start a race of <paramref name="laps"/> laps with: every lap at the race burn, less what the
    /// <paramref name="stops"/> save, and <paramref name="overLaps"/> laps' more or less (the game burns no fuel on the
    /// formation lap). Null when no race or race simulation was measured.
    /// </summary>
    public RaceFuelPlan? PlanRace(int laps, int stops, double overLaps)
    {
        if (RaceBurn is not { KgPerLap: > 0 } burn || laps <= 0)
        {
            return null;
        }

        var needed = laps * burn.KgPerLap - stops * StopSavingKg;
        return new RaceFuelPlan(laps, stops, overLaps, burn.KgPerLap, Race is null, burn.FromOtherLengths, StopSavingKg, needed,
            Math.Max(0, needed + overLaps * burn.KgPerLap));
    }
}

/// <summary>
/// Reads every run of a track's sessions as a race, a race simulation, a qualifying run, a qualifying simulation or
/// neither, and what each of its laps burnt.
/// <list type="bullet">
/// <item>A race's runs are race runs; a qualifying session's are qualifying runs. Time trial is left out.</item>
/// <item>A practice run (or a session of unknown type) is a race simulation with <see cref="RaceSimLaps"/>+ push laps,
/// or <see cref="HeavyRunLaps"/>+ on a tank holding <see cref="HeavyExtraLaps"/> laps more than it ran; a qualifying
/// simulation on a tank holding at most <see cref="LightExtraLaps"/> laps more than the run, or with a best lap within
/// <see cref="QualiSimPace"/> of the session's best; otherwise neither.</item>
/// <item>In a run, the laps before its first timed lap are out-laps and those after its last are in-laps (in a race,
/// its pit laps); a timed lap over <see cref="FuelModel.CoolDownRatio"/> of the run's best is a cool-down lap.</item>
/// </list>
/// A lap's burn is its fuel at the start less at the end; out- and in-laps burning more than 1.5 times the run's push
/// laps (the session's, for a run without any) had fuel changed in the garage and aren't used.
/// </summary>
public static class FuelModelBuilder
{
    /// <summary>Push laps from which a practice run is a race simulation, whatever its fuel.</summary>
    public const int RaceSimLaps = 5;

    /// <summary>Push laps from which a run on a heavy tank is a race simulation.</summary>
    public const int HeavyRunLaps = 3;

    /// <summary>A tank holding this many laps more than the run drove is heavy.</summary>
    public const double HeavyExtraLaps = 6;

    /// <summary>A tank holding at most this many laps more than the run drove is light.</summary>
    public const double LightExtraLaps = 3;

    /// <summary>A short run whose best lap is within this share of the session's best is a qualifying simulation.</summary>
    public const double QualiSimPace = 0.01;

    /// <summary>
    /// A pit lap burning less than this share of its race's lap at race pace was driven behind a safety car, whatever the
    /// recording says: those from before v0.6 don't tell.
    /// </summary>
    public const double RacingPitLapShare = 0.8;

    /// <param name="sessions">Every analysed session at the track, in one game format.</param>
    /// <param name="raceLength">
    /// The race length planned for: each burn comes from the sessions counted for it, and from every length when none of
    /// them had that kind of lap. 0 pools every length.
    /// </param>
    public static FuelModel Build(IReadOnlyList<RaceInput> sessions, int raceLength = 0, StrategyOptions? options = null)
    {
        options ??= new StrategyOptions();
        var target = RaceLengths.IsKnown(raceLength) ? raceLength : 0;
        var runs = sessions.Where(s => s.Recording.SessionType != SessionTypes.TimeTrial).SelectMany(s => Runs(s, options)).ToList();

        FuelBurn? Burn(Func<FuelRun, IEnumerable<FuelLap>> laps)
        {
            var picked = runs.SelectMany(r => laps(r).Select(l => (Run: r, l.Kg))).ToList();
            var atTarget = target == 0 ? picked : picked.Where(l => l.Run.Session.RaceLength == target).ToList();
            return Stats(atTarget, false) ?? (target == 0 ? null : Stats(picked, true));
        }

        IEnumerable<FuelLap> Pushes(FuelRun run, FuelRunKind kind) => run.Kind == kind ? run.Measured(FuelLapKind.Push) : [];
        // A pit lap against the laps at race pace of its own race.
        var pace = runs.Where(r => r.Kind == FuelRunKind.Race).GroupBy(r => r.Session)
            .Select(g => (Session: g.Key, Kg: g.SelectMany(r => r.Measured(FuelLapKind.Push)).Select(l => l.Kg).ToList()))
            .Where(p => p.Kg.Count > 0).ToDictionary(p => p.Session, p => PaceModel.Median(p.Kg));
        var (into, outOf) = PitLaps(runs, pace);
        IEnumerable<FuelLap> Of(IReadOnlyDictionary<FuelRun, FuelLap> pits, FuelRun run) => pits.TryGetValue(run, out var lap) ? [lap] : [];
        double? Share(IReadOnlyDictionary<FuelRun, FuelLap> pits)
        {
            var atTarget = pits.Where(p => target != 0 && p.Key.Session.RaceLength == target).ToList();
            var shares = (atTarget.Count > 0 ? atTarget : [.. pits]).Select(p => p.Value.Kg / pace[p.Key.Session]).ToList();
            return shares.Count > 0 ? PaceModel.Median(shares) : null;
        }

        var model = new FuelModel(runs, target)
        {
            Race = Burn(r => Pushes(r, FuelRunKind.Race)),
            RaceSim = Burn(r => Pushes(r, FuelRunKind.RaceSim)),
            SafetyCar = Burn(r => r.Measured(FuelLapKind.SafetyCar)),
            RaceInLap = Burn(r => Of(into, r)),
            RaceOutLap = Burn(r => Of(outOf, r)),
        };
        return Share(into) is { } inShare && Share(outOf) is { } outShare && model.RaceBurn is { } race
            ? model with { StopSavingKg = Math.Max(0, 2 - inShare - outShare) * race.KgPerLap }
            : model;
    }

    /// <summary>
    /// The laps into the pits (the last of a race's run that another follows) and out of them (the first of a race's later
    /// runs), as far as they were measured at racing speed.
    /// </summary>
    private static (Dictionary<FuelRun, FuelLap> Into, Dictionary<FuelRun, FuelLap> OutOf) PitLaps(
        IReadOnlyList<FuelRun> runs, IReadOnlyDictionary<RaceInput, double> pace)
    {
        var (into, outOf) = (new Dictionary<FuelRun, FuelLap>(), new Dictionary<FuelRun, FuelLap>());
        foreach (var race in runs.Where(r => r.Kind == FuelRunKind.Race && pace.ContainsKey(r.Session)).GroupBy(r => r.Session))
        {
            var least = RacingPitLapShare * pace[race.Key];
            var stops = race.Key.Laps.Where(l => l.LapType == LapType.Pit && l.Neutralisation == Neutralisation.None).Select(l => l.LapNumber).ToHashSet();
            var ordered = race.OrderBy(r => r.StartLap).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var laps = ordered[i].Laps;
                if (laps.Count < 2)
                {
                    continue; // both out of the pits and back into them
                }

                if (i < ordered.Count - 1 && laps[^1] is var last && last.Kg >= least && stops.Contains(last.LapNumber))
                {
                    into[ordered[i]] = last;
                }

                if (i > 0 && laps[0] is var first && first.Kg >= least && stops.Contains(first.LapNumber))
                {
                    outOf[ordered[i]] = first;
                }
            }
        }

        return (into, outOf);
    }

    private static FuelBurn? Stats(IReadOnlyList<(FuelRun Run, double Kg)> laps, bool fromOtherLengths)
    {
        if (laps.Count == 0)
        {
            return null;
        }

        var kg = laps.Select(l => l.Kg).Order().ToList();
        return new FuelBurn(PaceModel.Median(kg), Quantile(kg, 0.25), Quantile(kg, 0.75), laps.Count, laps.Select(l => l.Run).Distinct().Count(),
            laps.Select(l => l.Run.Session).Distinct().Count(), fromOtherLengths);
    }

    private static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        var position = q * (sorted.Count - 1);
        var low = (int)Math.Floor(position);
        var high = Math.Min(sorted.Count - 1, low + 1);
        return sorted[low] + (sorted[high] - sorted[low]) * (position - low);
    }

    /// <summary>The runs of one session, each read as what it was driven as.</summary>
    public static IReadOnlyList<FuelRun> Runs(RaceInput session, StrategyOptions? options = null)
    {
        options ??= new StrategyOptions();
        var type = session.Recording.SessionType;
        var aggregates = session.Aggregates.GroupBy(a => a.LapNumber).ToDictionary(g => g.Key, g => g.First());
        var race = SessionTypes.IsRace(type);

        double Burnt(int lap) => aggregates.TryGetValue(lap, out var a) && a.MaxFuel - a.MinFuel is var used && used > 0 && used < options.MaxPlausibleFuelPerLap
            ? used
            : 0;

        var runs = new List<(StintAnalysis Stint, List<FuelLap> Laps, double StartFuel)>();
        foreach (var stint in session.Analysis.Stints)
        {
            var laps = session.Laps.Where(l => l.LapNumber >= stint.StartLap && l.LapNumber <= stint.EndLap).ToList();
            if (laps.Count == 0)
            {
                continue;
            }

            var timed = laps.Where(l => l.HasTime && l.LapType is LapType.Regular).ToList();
            var best = timed.Count > 0 ? timed.Min(l => l.LapTimeMs) : 0u;
            var firstTimed = timed.Count > 0 ? timed[0].LapNumber : int.MaxValue;
            var lastTimed = timed.Count > 0 ? timed[^1].LapNumber : int.MinValue;
            var fuelLaps = laps.Select(l => new FuelLap(l.LapNumber, Kind(l, race, laps[0].LapNumber, firstTimed, lastTimed, best), Burnt(l.LapNumber), l.LapTimeMs)).ToList();
            runs.Add((stint, fuelLaps, aggregates.TryGetValue(laps[0].LapNumber, out var first) ? first.MaxFuel : 0));
        }

        static List<double> PushKg(IEnumerable<FuelLap> laps) => [.. laps.Where(l => l.Kind == FuelLapKind.Push && l.Kg > 0).Select(l => l.Kg)];
        var sessionPush = PushKg(runs.SelectMany(r => r.Laps));
        var sessionBurn = sessionPush.Count > 0 ? PaceModel.Median(sessionPush) : 0;

        // Out- and in-laps with fuel changed in the garage on them: burning more than 1.5 times the run's push laps, or the
        // session's when the run has none (a run of garage time alone, its tank set and set again, has no push lap).
        for (var i = 0; i < runs.Count; i++)
        {
            var push = PushKg(runs[i].Laps);
            var reference = push.Count > 0 ? PaceModel.Median(push) : sessionBurn;
            if (reference > 0)
            {
                var cap = 1.5 * reference;
                runs[i] = runs[i] with { Laps = [.. runs[i].Laps.Select(l => l.Kind is FuelLapKind.OutLap or FuelLapKind.InLap && l.Kg > cap ? l with { Kg = 0 } : l)] };
            }
        }

        var sessionBest = runs.SelectMany(r => r.Laps).Where(l => l.Kind == FuelLapKind.Push).Select(l => l.LapTimeMs).DefaultIfEmpty().Min();

        return
        [
            .. runs.Select((r, i) =>
            {
                var (kind, why) = race ? (FuelRunKind.Race, "Driven in the race.")
                    : SessionTypes.IsQualifying(type) ? (FuelRunKind.Qualifying, "Driven in qualifying.")
                    : Classify(r.Laps, r.StartFuel, sessionBurn, sessionBest);
                return new FuelRun(session, i + 1, r.Stint.StartLap, r.Stint.EndLap, r.Stint.Compound, kind, why, r.StartFuel, r.Laps);
            }),
        ];
    }

    private static FuelLapKind Kind(LapRecord lap, bool race, int firstLap, int firstTimed, int lastTimed, uint best)
    {
        if (lap.LapType == LapType.RedFlag)
        {
            return FuelLapKind.Other;
        }

        if (lap.LapType is LapType.SafetyCar or LapType.VirtualSafetyCar)
        {
            return FuelLapKind.SafetyCar;
        }

        if (lap.LapType == LapType.Pit || !lap.HasTime)
        {
            return lap.LapNumber < firstTimed || (race && lap.LapNumber == firstLap) ? FuelLapKind.OutLap
                : lap.LapNumber > lastTimed || race ? FuelLapKind.InLap
                : FuelLapKind.Other;
        }

        return !race && best > 0 && lap.LapTimeMs > best * FuelModel.CoolDownRatio ? FuelLapKind.CoolDown : FuelLapKind.Push;
    }

    /// <summary>What a practice run was driven as, and why.</summary>
    private static (FuelRunKind, string) Classify(IReadOnlyList<FuelLap> laps, double startFuel, double sessionBurn, uint sessionBest)
    {
        var push = laps.Where(l => l.Kind == FuelLapKind.Push).ToList();
        var measured = push.Where(l => l.Kg > 0).Select(l => l.Kg).ToList();
        var burn = measured.Count > 0 ? PaceModel.Median(measured) : sessionBurn;
        double? tankLaps = startFuel > 0 && burn > 0 ? startFuel / burn : null;
        var best = push.Count > 0 ? push.Min(l => l.LapTimeMs) : 0u;
        var gap = sessionBest > 0 && best > 0 ? (double)best / sessionBest - 1 : double.NaN;
        string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        var fuel = tankLaps is { } t ? Inv($"{startFuel:0.0} kg in the tank, about {t:0} laps' worth") : "";

        if (push.Count == 0)
        {
            return (FuelRunKind.Other, "No timed lap at its pace.");
        }

        if (push.Count >= RaceSimLaps)
        {
            return (FuelRunKind.RaceSim, Inv($"{push.Count} laps at a steady pace: a long run."));
        }

        if (tankLaps is { } light && light <= laps.Count + LightExtraLaps)
        {
            return (FuelRunKind.QualiSim, $"A short run on a light tank ({fuel}).");
        }

        if (push.Count >= HeavyRunLaps && tankLaps is { } heavy && heavy >= push.Count + HeavyExtraLaps)
        {
            return (FuelRunKind.RaceSim, Inv($"{push.Count} laps on a heavy tank ({fuel}): a short race run."));
        }

        if (gap <= QualiSimPace)
        {
            return (FuelRunKind.QualiSim, gap < 0.0005
                ? "A short run with the session's fastest lap."
                : Inv($"A short run with a lap within {gap * 100:0.0} % of the session's fastest."));
        }

        return (FuelRunKind.Other, Inv($"{push.Count} {(push.Count == 1 ? "lap" : "laps")}, neither long nor on a light tank, and off the session's best pace."));
    }
}
