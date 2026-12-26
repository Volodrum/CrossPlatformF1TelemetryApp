using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Core.Setups;
using F1Telemetry.Core.Tracks;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Simulation;
using F1Telemetry.Storage;

namespace F1Telemetry.Tests;

public sealed class SetupLapReaderTests
{
    private const int Race = 15;
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Six laps on Mediums burning 2 kg and 1 % (rears 2 %) each, from 20 kg.</summary>
    private static (TrackSession, RaceInput) Session(int type = Race, long id = 1, DateTimeOffset? start = null, Func<LapRecord, LapRecord>? change = null)
    {
        var laps = Enumerable.Range(1, 6)
            .Select(n => new LapRecord { LapNumber = n, LapTimeMs = (uint)(85_000 + n), Compound = "Medium", StintIndex = 0 })
            .Select(l => change?.Invoke(l) ?? l).ToList();
        var aggregates = laps.Select(l => new LapAggregate(l.LapNumber, 20 - 2 * l.LapNumber, 22 - 2 * l.LapNumber,
            l.LapNumber - 1, l.LapNumber, l.LapNumber - 1, l.LapNumber, 2 * l.LapNumber - 2, 2 * l.LapNumber, 2 * l.LapNumber - 2, 2 * l.LapNumber)).ToList();
        var recording = new RecordingInfo(id, "1", "Test", 11, "Monza", type, GameFormat.F1_26, start ?? Start, Start.AddHours(1));
        return (new TrackSession(recording, null, 0), new RaceInput(recording, laps, aggregates, StintAnalyzer.Analyze(laps, aggregates, default, type)!));
    }

    private static SetupRun Run(long setup, int from, int to, long recording = 1) =>
        new(setup, recording, Start, Race, from, to, new SessionConditions(1, 32, 24), to - from + 1, 85_000, 320);

    [Fact]
    public void Laps_come_from_the_setups_runs()
    {
        SetupRun[] runs = [Run(7, 1, 2), Run(8, 3, 5)];

        var first = Assert.Single(SetupLapReader.Laps(7, runs, [Session()])); // not lap 1: a standing start in traffic
        Assert.Equal((2, "Medium", WeatherBucket.Dry, TestKind.Race), (first.LapNumber, first.Compound, first.Weather, first.Kind));
        Assert.Equal((85.002, 17.0, 1, 32), (first.Seconds, first.FuelKg, first.TyreAge, first.TrackTemperature));
        Assert.Equal(new WheelValues(1, 1, 2, 2), first.Wear);
        Assert.Equal(Start, first.SessionStart);
        Assert.True(first.IsValid);

        Assert.Equal([3, 4, 5], SetupLapReader.Laps(8, runs, [Session()]).Select(l => l.LapNumber));
        Assert.Empty(SetupLapReader.Laps(9, runs, [Session()]));
    }

    [Fact]
    public void Pit_and_safety_car_laps_and_laps_without_a_time_stay_out()
    {
        var session = Session(change: l => l.LapNumber switch
        {
            2 => l with { LapType = LapType.Pit },
            3 => l with { LapType = LapType.VirtualSafetyCar },
            4 => l with { LapTimeMs = 0 },
            5 => l with { IsValid = false },
            _ => l,
        });

        var laps = SetupLapReader.Laps(7, [Run(7, 1, 6)], [session]);
        Assert.Equal([(5, false), (6, true)], laps.Select(l => (l.LapNumber, l.IsValid)));
    }

    [Fact]
    public void A_run_that_ends_before_it_starts_has_no_laps() => Assert.Empty(SetupLapReader.Laps(7, [Run(7, 4, 3)], [Session()]));

    [Fact]
    public void Two_runs_over_one_lap_count_it_once() => Assert.Equal(2, SetupLapReader.Laps(7, [Run(7, 2, 3), Run(7, 3, 3)], [Session()]).Count);

    [Fact]
    public void A_reused_recording_id_is_not_mixed_up() =>
        Assert.Empty(SetupLapReader.Laps(7, [Run(7, 1, 6)], [Session(start: Start.AddDays(1))]));

    [Fact]
    public void Tyres_dont_age_in_a_time_trial()
    {
        var laps = SetupLapReader.Laps(7, [Run(7, 1, 6)], [Session(SessionTypes.TimeTrial)]);

        Assert.Equal(6, laps.Count); // lap 1 is a flying lap there
        Assert.All(laps, l => Assert.Equal((TestKind.TimeTrial, 0), (l.Kind, l.TyreAge)));
        Assert.All(SetupLapReader.Laps(7, [Run(7, 1, 6)], [Session(1)]), l => Assert.Equal(TestKind.PracticeOrQualifying, l.Kind));
    }

    [Theory]
    [InlineData("Soft", WeatherBucket.Dry)]
    [InlineData("Inter", WeatherBucket.Wet)]
    [InlineData("Wet", WeatherBucket.VeryWet)]
    public void Weather_that_wasnt_recorded_is_read_from_the_tyres(string compound, WeatherBucket expected)
    {
        var laps = SetupLapReader.Laps(7, [Run(7, 1, 6) with { Conditions = null }], [Session(change: l => l with { Compound = compound })]);

        Assert.All(laps, l => Assert.Equal((expected, null), (l.Weather, l.TrackTemperature)));
        Assert.NotEmpty(laps);
    }

    [Fact]
    public void Unmeasured_degradation_is_not_corrected()
    {
        CompoundModel Model(string compound, bool measured) => new(compound, 10, 1, 1, 85, 0.05, measured, 2, 20, true);
        var library = new CompoundLibrary([Model("Soft", true), Model("Medium", false)], new FuelEffect(0.03, FuelEffectSource.Default, ""), 20, 0, 2, 1, null);

        var correction = SetupLapReader.Correction(library);
        Assert.Equal(0.03, correction.FuelSecondsPerKg);
        Assert.Equal(new Dictionary<string, double> { ["Soft"] = 0.05 }, correction.DegradationPerLap);
    }

    [Fact]
    public async Task Laps_kept_in_the_hub_still_count()
    {
        var ct = TestContext.Current.CancellationToken;
        var dir = Directory.CreateTempSubdirectory("f1tel-tests-").FullName;
        try
        {
            await using var store = new DuckDbTelemetryStore(Path.Combine(dir, "laps.duckdb"));
            await store.InitializeAsync(ct);
            var analysis = new SessionAnalysisService(store);
            Assert.Equal(SetupVerdict.NeedLaps, (await analysis.CompareSetupsAsync(GameFormat.F1_26, 11, 1, 2, ct)).Verdict); // nothing recorded yet

            var engine = new SessionEngine();
            using var coordinator = new RecordingCoordinator(engine, store);
            var track = new TrackLibrary(Path.Combine(AppContext.BaseDirectory, "track_maps")).Get("Monza");
            foreach (var datagram in new SessionSimulator(new SimulationOptions { Format = GameFormat.F1_26, Track = track, Laps = 9, PitOnLap = 5, TickRateHz = 20 }).Generate(ct))
            {
                engine.Process(PacketParser.Parse(datagram.Data).Packet!);
                if (!coordinator.IsRecording && engine.Session is { TrackId: >= 0 })
                {
                    coordinator.Start("Laps");
                }
            }

            coordinator.Stop();
            await store.FlushAsync(ct);
            var setups = await store.GetSetupLibraryAsync(ct);
            Task<SetupComparison> Compare() => analysis.CompareSetupsAsync(GameFormat.F1_26, 11, setups[0].Id, setups[1].Id, ct);

            var recorded = await Compare();
            Assert.Equal(SetupVerdict.NothingComparable, recorded.Verdict); // the stop changed the tyres along with the wing
            Assert.Equal(3, recorded.Before.Laps + recorded.Before.OtherLaps); // laps 2–4: not the start, not the stop
            Assert.InRange(recorded.After.Laps + recorded.After.OtherLaps, 3, 4);

            var hub = new TrackHubService(store, analysis);
            Assert.Equal(1, await hub.SaveAsync(await hub.SessionsAsync(GameFormat.F1_26, 11)));
            Assert.Equal(recorded, await Compare());

            var recording = Assert.Single(await store.GetRecordingsAsync(ct));
            await store.DeleteRecordingAsync(recording.Id, ct);
            analysis.Forget(recording.Id);
            hub.Forget(recording.Id);
            Assert.Equal(recorded, await Compare());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
