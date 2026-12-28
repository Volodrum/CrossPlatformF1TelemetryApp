using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>What a stint says about its tyre. A figure is null when it wasn't measured: never a default.</summary>
/// <param name="CleanPace">The average clean lap, s.</param>
/// <param name="SlowerPerLap">What each lap of tyre age adds, s, fuel taken out.</param>
/// <param name="WearPerLap">Of the most worn tyre, %.</param>
/// <param name="LifeLaps">Laps from a fresh set until that tyre reaches the wear limit.</param>
public sealed record StintFigures(double? CleanPace, double? SlowerPerLap, double? WearPerLap, double? LifeLaps);

/// <param name="Others">What the other sessions say about the tyre; null when none ran it. Their clean pace is for this stint's laps: the same tyre ages and fuel.</param>
/// <param name="OtherSessions">How many of them ran it.</param>
/// <param name="FromOtherLengths">They ran it only at other race lengths.</param>
public sealed record StintComparison(StintAnalysis Stint, int CleanLaps, StintFigures Own, StintFigures? Others, int OtherSessions, bool FromOtherLengths);

/// <param name="OthersLoss">The others' stops under the same safety car, or under none; null without one.</param>
public sealed record StopComparison(PitStopAnalysis Stop, double? OthersLoss, int OthersStops);

/// <summary>
/// A session beside the other sessions at its track. Both sides are the hub's own figures (<see cref="CompoundLibraryBuilder"/>):
/// a stint's from that stint alone, the others' from all of them together, for this session's race length.
/// </summary>
public sealed record SessionComparison(IReadOnlyList<StintComparison> Stints, IReadOnlyList<StopComparison> Stops,
    double? FuelPerLap, double? OthersFuelPerLap, FuelEffect FuelEffect, int OtherSessions)
{
    public static SessionComparison Of(RaceInput session, IReadOnlyList<RaceInput> others, StrategyOptions? options = null)
    {
        var analysis = session.Analysis;
        CompoundLibrary Library(IReadOnlyList<RaceInput> sessions) => CompoundLibraryBuilder.Build(sessions, null, options, session.RaceLength);
        var own = Library([session]);
        var theirs = others.Count > 0 ? Library(others) : null;

        StintComparison Compare(StintAnalysis stint)
        {
            var laps = analysis.PaceLaps.Where(l => l.StintNumber == stint.StintNumber).ToList();
            var alone = Library([session with { Analysis = analysis with { Stints = [stint], PaceLaps = laps } }])[stint.Compound];
            var other = theirs?[stint.Compound];
            return new StintComparison(
                stint,
                laps.Count,
                Figures(alone, laps.Count > 0 ? laps.Average(l => l.LapSeconds) : null),
                other is null ? null : Figures(other, laps.Count > 0 ? laps.Average(l => other.LapSeconds(l.TyreAge) + theirs!.FuelEffect.SecondsPerKg * l.FuelKg) : null),
                other?.Sessions ?? 0,
                other?.FromOtherLengths ?? false);
        }

        StopComparison CompareStop(PitStopAnalysis stop)
        {
            var (loss, stops) = theirs is null ? (null, 0) : stop.Neutralisation switch
            {
                Neutralisation.SafetyCar => (theirs.SafetyCarPitLossSeconds, theirs.SafetyCarPitLossStops),
                Neutralisation.VirtualSafetyCar => (theirs.VirtualSafetyCarPitLossSeconds, theirs.VirtualSafetyCarPitLossStops),
                _ => ((double?)theirs.PitLossSeconds, theirs.PitLossStops),
            };
            return new StopComparison(stop, stops > 0 ? loss : null, stops);
        }

        return new SessionComparison(
            [.. analysis.Stints.Select(Compare)],
            [.. analysis.PitStops.Select(CompareStop)],
            Measured(own.FuelPerLap),
            Measured(theirs?.FuelPerLap),
            own.FuelEffect,
            others.Count);
    }

    private static StintFigures Figures(CompoundModel? model, double? pace) =>
        new(pace, model is { DegradationMeasured: true } ? model.DegradationPerLap : null, Measured(model?.WearPerLap), model?.LifeLaps);

    private static double? Measured(double? value) => value > 0 ? value : null;
}
