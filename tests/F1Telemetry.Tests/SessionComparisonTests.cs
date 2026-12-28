using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Tests;

/// <summary>A session's stints, stops and fuel beside the other sessions' at its track (STINTS).</summary>
public sealed class SessionComparisonTests : HubTestBase
{
    private const int Race = 15;

    [Fact]
    public void A_stints_figures_are_the_hubs()
    {
        var session = Session(1, [("Medium", 9), ("Hard", 11)]);
        var library = CompoundLibraryBuilder.Build([session], null, null, session.RaceLength);

        var comparison = SessionComparison.Of(session, []);

        Assert.Equal(["Medium", "Hard"], comparison.Stints.Select(s => s.Stint.Compound));
        Assert.Equal(0, comparison.OtherSessions);
        foreach (var stint in comparison.Stints)
        {
            var model = library[stint.Stint.Compound]!;
            Assert.Equal(model.DegradationPerLap, stint.Own.SlowerPerLap!.Value, 1e-9);
            Assert.Equal(model.WearPerLap, stint.Own.WearPerLap!.Value, 1e-9);
            Assert.Equal(model.LifeLaps!.Value, stint.Own.LifeLaps!.Value, 1e-9);
            Assert.Equal(model.Laps, stint.CleanLaps);
            Assert.Null(stint.Others);
        }

        Assert.Equal(library.FuelPerLap, comparison.FuelPerLap!.Value, 1e-9);
        Assert.Null(comparison.OthersFuelPerLap);
        Assert.Equal(library.FuelEffect, comparison.FuelEffect);
    }

    [Fact]
    public void A_stints_figures_are_its_own_when_another_ran_the_same_tyre()
    {
        var comparison = SessionComparison.Of(Session(1, [("Medium", 9), ("Medium", 11)], wear: [2, 3]), []);

        Assert.Equal([2.0, 3.0], comparison.Stints.Select(s => Math.Round(s.Own.WearPerLap!.Value, 6)));
        Assert.NotEqual(comparison.Stints[0].Own.LifeLaps, comparison.Stints[1].Own.LifeLaps);
    }

    [Fact]
    public void Clean_pace_is_compared_like_for_like()
    {
        // The others ran the tyre half a second faster, with less fuel and for longer.
        var session = Session(1, [("Medium", 9), ("Hard", 11)]);
        RaceInput[] others = [Session(2, [("Medium", 14), ("Hard", 6)], pace: 84.5, startFuel: 60), Session(3, [("Hard", 8), ("Medium", 12)], pace: 84.5, startFuel: 45)];
        var library = CompoundLibraryBuilder.Build(others, null, null, session.RaceLength);

        var medium = SessionComparison.Of(session, others).Stints[0];

        var laps = session.Analysis.PaceLaps.Where(l => l.StintNumber == 1).ToList();
        Assert.Equal(laps.Average(l => l.LapSeconds), medium.Own.CleanPace!.Value, 1e-9);
        Assert.Equal(laps.Average(l => library["Medium"]!.LapSeconds(l.TyreAge) + library.FuelEffect.SecondsPerKg * l.FuelKg), medium.Others!.CleanPace!.Value, 1e-9);
        Assert.Equal(0.5, medium.Own.CleanPace.Value - medium.Others.CleanPace.Value, 2);
        Assert.Equal((2, 2), (medium.OtherSessions, SessionComparison.Of(session, others).OtherSessions));
    }

    [Fact]
    public async Task The_session_itself_is_not_among_the_others()
    {
        var (store, race, practice) = await OpenWeekendAsync("others.duckdb");
        await using var _ = store;
        var service = new SessionAnalysisService(store);
        async Task<int> Others(RecordingInfo session, Core.Hub.HubSession? saved = null) => (await service.CompareWithOthersAsync(session, saved, Ct))!.OtherSessions;
        Assert.Equal(1, await Others(race));

        // Saved to the hub, then kept only there.
        var hub = new Core.Hub.TrackHubService(store, service);
        await hub.SaveAsync([(await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording?.Id == race.Id)]);
        Assert.Equal(1, await Others(race));
        await store.DeleteRecordingAsync(race.Id, Ct);
        service.Forget(race.Id);
        var saved = Assert.Single(await store.GetHubSessionsAsync(cancellationToken: Ct));
        Assert.Equal(1, await Others(saved.AsRecording(), saved));
        Assert.Equal(1, await Others(practice));

        // On its own.
        await store.DeleteRecordingAsync(practice.Id, Ct);
        Assert.Equal(0, await Others(saved.AsRecording(), saved));
    }

    [Fact]
    public async Task A_session_without_laps_has_nothing_to_compare()
    {
        await using var store = await OpenAsync("empty.duckdb");
        var id = store.BeginRecording(new NewRecording("1", "Empty", Monza, "Monza", Race, Format));
        store.EndRecording(id);
        await store.FlushAsync(Ct);
        Assert.Null(await new SessionAnalysisService(store).CompareWithOthersAsync((await store.GetRecordingAsync(id, Ct))!, null, Ct));
    }

    [Fact]
    public void No_default_is_shown_as_the_others()
    {
        (string, int)[] twoStints = [("Medium", 9), ("Hard", 11)];
        double? OthersLoss(Neutralisation own, params RaceInput[] others) => Assert.Single(SessionComparison.Of(Session(1, twoStints, under: own), others).Stops).OthersLoss;
        var green = Session(2, twoStints, loss: 21);
        var safetyCar = Session(3, twoStints, loss: 11, under: Neutralisation.SafetyCar);
        var virtualSafetyCar = Session(4, twoStints, loss: 14, under: Neutralisation.VirtualSafetyCar);
        var noStop = Session(5, [("Medium", 9)]);

        Assert.Null(OthersLoss(Neutralisation.None, noStop, safetyCar, virtualSafetyCar));
        Assert.Null(OthersLoss(Neutralisation.SafetyCar, noStop, green, virtualSafetyCar));
        Assert.Null(OthersLoss(Neutralisation.VirtualSafetyCar, noStop, green, safetyCar));
        Assert.Equal(21, OthersLoss(Neutralisation.None, green, safetyCar, virtualSafetyCar)!.Value, 1);
        Assert.Equal(11, OthersLoss(Neutralisation.SafetyCar, green, safetyCar, virtualSafetyCar)!.Value, 1);
        Assert.Equal(14, OthersLoss(Neutralisation.VirtualSafetyCar, green, safetyCar, virtualSafetyCar)!.Value, 1);
        Assert.Equal(1, SessionComparison.Of(green, [safetyCar, Session(6, twoStints)]).Stops[0].OthersStops);

        // One clean lap on the Medium: a wear and a pace, no slope of its own.
        var oneLap = SessionComparison.Of(Session(1, twoStints), [Session(2, [("Medium", 3), ("Hard", 11)])]).Stints[0];
        Assert.NotNull(oneLap.Others!.WearPerLap);
        Assert.Null(oneLap.Others.SlowerPerLap);
    }

    [Fact]
    public void A_tyre_nobody_else_ran_has_no_others()
    {
        var comparison = SessionComparison.Of(Session(1, [("Medium", 3), ("Hard", 11)]), [Session(2, [("Hard", 12)])]);

        var (medium, hard) = (comparison.Stints[0], comparison.Stints[1]);
        Assert.Equal((null, 0, 1), (medium.Others, medium.OtherSessions, medium.CleanLaps));
        Assert.NotNull(medium.Own.CleanPace);
        Assert.Null(medium.Own.SlowerPerLap); // one clean lap
        Assert.Equal((1, 1), (hard.OtherSessions, comparison.OtherSessions));
        Assert.NotNull(hard.Others);
    }

    [Fact]
    public void A_tyre_run_only_at_another_race_length_says_so()
    {
        var session = Session(1, [("Medium", 9), ("Hard", 11)]);
        var stints = SessionComparison.Of(session, [Session(2, [("Medium", 9)]), Session(3, [("Hard", 9)], length: RaceLengths.Long)]).Stints;
        Assert.Equal([false, true], stints.Select(s => s.FromOtherLengths));
    }

    /// <summary>
    /// A race: every tyre 0.1 s slower a lap and 2 % more worn on its front right. The laps of a stop share its loss; under
    /// a safety car the lap before and the one after the stop are run behind it too.
    /// </summary>
    private static RaceInput Session(long id, (string Compound, int Laps)[] stints, double pace = 85, double startFuel = 40, double[]? wear = null, double loss = 20,
        Neutralisation under = Neutralisation.None, int length = RaceLengths.Medium)
    {
        var laps = new List<LapRecord>();
        var aggregates = new List<LapAggregate>();
        var total = stints.Sum(s => s.Laps);
        for (var s = 0; s < stints.Length; s++)
        {
            var worn = wear?[s] ?? 2;
            for (var age = 0; age < stints[s].Laps; age++)
            {
                var n = laps.Count + 1;
                var fuel = startFuel - 1.5 * n;
                var stops = (age == 0 && s > 0) || (age == stints[s].Laps - 1 && n < total);
                var behind = under != Neutralisation.None && (stops || (age == 1 && s > 0) || (age == stints[s].Laps - 2 && s < stints.Length - 1));
                var seconds = behind ? 115 : pace + 0.1 * age + new StrategyOptions().FuelEffectSecondsPerKg * (fuel + 0.75);
                laps.Add(new LapRecord
                {
                    LapNumber = n, LapTimeMs = (uint)Math.Round(1000 * (seconds + (stops ? loss / 2 : 0))), Compound = stints[s].Compound, StintIndex = s,
                    LapType = stops ? LapType.Pit : !behind ? LapType.Regular : under == Neutralisation.SafetyCar ? LapType.SafetyCar : LapType.VirtualSafetyCar,
                    Neutralisation = behind ? under : Neutralisation.None,
                });
                aggregates.Add(new LapAggregate(n, fuel, fuel + 1.5, age, age + 1, age * worn, (age + 1) * worn, age, age + 1, age, age + 1));
            }
        }

        var recording = new RecordingInfo(id, $"{id}", "", Monza, "Monza", Race, GameFormat.F1_26, DateTimeOffset.UnixEpoch.AddDays(id), DateTimeOffset.UnixEpoch.AddDays(id).AddHours(1));
        return new RaceInput(recording, laps, aggregates, StintAnalyzer.Analyze(laps, aggregates, default, Race)!) { RaceLength = length };
    }
}
