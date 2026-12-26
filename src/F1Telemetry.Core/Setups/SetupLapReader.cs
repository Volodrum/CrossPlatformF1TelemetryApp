using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Core.Setups;

/// <summary>Picks the laps driven on a setup out of a track's sessions, for <see cref="SetupComparer"/>.</summary>
public static class SetupLapReader
{
    /// <summary>
    /// Every regular timed lap on the setup, slow and invalid ones included: they are part of what the setup does.
    /// </summary>
    /// <param name="runs">Where setups were driven; other setups' runs are passed over.</param>
    public static IReadOnlyList<SetupLap> Laps(long setupId, IReadOnlyList<SetupRun> runs, IReadOnlyList<(TrackSession Session, RaceInput Race)> sessions)
    {
        var laps = new List<SetupLap>();
        foreach (var (session, race) in sessions)
        {
            // The start time too: a recording's id can be handed out again once it is deleted.
            var recordingId = session.Recording?.Id ?? session.Saved!.RecordingId;
            var own = runs.Where(r => r.SetupId == setupId && r.RecordingId == recordingId && r.RecordingStart == session.StartTime).ToList();
            if (own.Count == 0)
            {
                continue;
            }

            var kind = Kind(session.SessionType);
            var aggregates = race.Aggregates.ToDictionary(a => a.LapNumber);
            foreach (var lap in race.Laps.Where(l => l.HasTime && l.LapType == LapType.Regular && (kind != TestKind.Race || l.LapNumber > 1)))
            {
                if (own.FirstOrDefault(r => lap.LapNumber >= r.FromLap && lap.LapNumber <= r.ToLap) is { } run
                    && aggregates.TryGetValue(lap.LapNumber, out var a)
                    && race.Analysis.Stints.FirstOrDefault(s => lap.LapNumber >= s.StartLap && lap.LapNumber <= s.EndLap) is { } stint)
                {
                    laps.Add(new SetupLap(
                        session.StartTime, lap.LapNumber, lap.Compound, run.Conditions is { } c ? SetupLibrary.Bucket(c.Weather) : WeatherFor(lap.Compound), kind,
                        lap.LapTimeMs / 1000.0, (a.MinFuel + a.MaxFuel) / 2,
                        kind == TestKind.TimeTrial ? 0 : lap.LapNumber - stint.StartLap, // the game keeps its tyres new
                        lap.IsValid, run.Conditions?.TrackTemperature,
                        new WheelValues(a.MaxWearFl - a.MinWearFl, a.MaxWearFr - a.MinWearFr, a.MaxWearRl - a.MinWearRl, a.MaxWearRr - a.MinWearRr)));
                }
            }
        }

        return laps;
    }

    /// <summary>What fuel and tyre age cost at the track. A degradation that wasn't measured there is left out.</summary>
    public static LapCorrection Correction(CompoundLibrary library) =>
        new(library.FuelEffect.SecondsPerKg, library.Compounds.Where(c => c.DegradationMeasured).ToDictionary(c => c.Compound, c => c.DegradationPerLap));

    /// <summary>A recording can lack the weather (an old one, or one whose setup came before the first session packet): the tyres tell it.</summary>
    private static WeatherBucket WeatherFor(string compound) => compound switch
    {
        "Inter" => WeatherBucket.Wet,
        "Wet" => WeatherBucket.VeryWet,
        _ => WeatherBucket.Dry,
    };

    public static TestKind Kind(int sessionType) =>
        sessionType == SessionTypes.TimeTrial ? TestKind.TimeTrial
        : SessionTypes.IsRace(sessionType) ? TestKind.Race
        : TestKind.PracticeOrQualifying;
}
