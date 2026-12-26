using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Tests;

/// <summary>Fuel by kind of lap: each run read as a race, race sim, qualifying run or quali sim, and the fuel of a race plan.</summary>
public sealed class FuelModelTests
{
    private const int Practice = 1;
    private const int Qualifying = 5;
    private const int Race = 15;

    /// <summary>One lap: its time (0 = untimed: an out- or in-lap) and what it burnt; a lap may be under a safety car, a pit lap too.</summary>
    private sealed record L(double Seconds, double Kg, bool SafetyCar = false, Neutralisation Out = Neutralisation.None);

    /// <summary>A session of runs, each a set on a fill of fuel: its start fuel and its laps.</summary>
    private static RaceInput Session(long id, int sessionType, int length, params (string Compound, double StartKg, L[] Laps)[] runs)
    {
        var laps = new List<LapRecord>();
        var aggregates = new List<LapAggregate>();
        var number = 0;
        for (var r = 0; r < runs.Length; r++)
        {
            var fuel = runs[r].StartKg;
            var age = 0;
            foreach (var lap in runs[r].Laps)
            {
                number++;
                laps.Add(new LapRecord
                {
                    LapNumber = number,
                    LapTimeMs = (uint)Math.Round(lap.Seconds * 1000),
                    Compound = runs[r].Compound,
                    StintIndex = r,
                    LapType = lap.SafetyCar ? LapType.SafetyCar : LapType.Regular,
                    Neutralisation = lap.Out,
                });
                var w = age++ * 1.0;
                aggregates.Add(new LapAggregate(number, fuel - lap.Kg, fuel, w, w + 1, w, w + 1, w, w + 1, w, w + 1));
                fuel -= lap.Kg;
            }
        }

        var classified = LapClassifier.Classify(laps, sessionType).ToList();
        var analysis = StintAnalyzer.Analyze(classified, aggregates, default, sessionType, new StrategyOptions())!;
        return new RaceInput(new RecordingInfo(id, "", "", 11, "Monza", sessionType, GameFormat.F1_25, DateTimeOffset.UnixEpoch.AddHours(id), null),
            classified, aggregates, analysis) { RaceLength = length };
    }

    private static L[] Repeat(int count, double seconds, double kg) => [.. Enumerable.Range(0, count).Select(i => new L(seconds + 0.05 * i, kg))];

    /// <summary>Practice: a qualifying simulation on a light tank, then a race simulation on a heavy one.</summary>
    private static RaceInput PracticeWithBothSims(long id = 1, int length = RaceLengths.Medium) => Session(id, Practice, length,
        ("Soft", 9.0, [new L(0, 1.0), new L(80.0, 2.0), new L(92.0, 1.1), new L(80.1, 2.0), new L(0, 0.9)]),
        ("Medium", 40.0, [new L(0, 1.0), .. Repeat(8, 82.0, 1.6), new L(0, 1.0)]));

    [Fact]
    public void Practice_runs_are_split_into_a_quali_sim_and_a_race_sim()
    {
        var runs = FuelModelBuilder.Runs(PracticeWithBothSims());

        Assert.Equal(2, runs.Count);
        Assert.Equal(FuelRunKind.QualiSim, runs[0].Kind);
        Assert.Equal(FuelRunKind.RaceSim, runs[1].Kind);
        Assert.Equal([FuelLapKind.OutLap, FuelLapKind.Push, FuelLapKind.CoolDown, FuelLapKind.Push, FuelLapKind.InLap], runs[0].Laps.Select(l => l.Kind));
        Assert.Equal(2.0, runs[0].PushKgPerLap, 6);
        Assert.Equal(1.6, runs[1].PushKgPerLap, 6);
        Assert.Equal(40.0, runs[1].StartFuelKg, 6);
        Assert.Contains("light tank", runs[0].Why);
        Assert.Contains("long run", runs[1].Why);
    }

    [Fact]
    public void Race_fuel_uses_race_pace_and_leaves_qualifying_laps_out()
    {
        var model = FuelModelBuilder.Build([PracticeWithBothSims()], RaceLengths.Medium);

        Assert.Null(model.Race);
        Assert.Equal(1.6, model.RaceBurn!.KgPerLap, 6); // the race sim's, not pooled with the quali sim's 2.0
        Assert.Null(model.RaceInLap); // practice in- and out-laps are no pit stop
        Assert.Null(model.RaceOutLap);

        // A race at that length takes over from the race sim; its safety car lap stays out of race pace.
        var race = Session(2, Race, RaceLengths.Medium, ("Medium", 30.0, [.. Repeat(10, 81.0, 1.5), new L(110.0, 0.7, SafetyCar: true), .. Repeat(4, 81.5, 1.5)]));
        model = FuelModelBuilder.Build([PracticeWithBothSims(), race], RaceLengths.Medium);
        Assert.Equal(FuelRunKind.Race, model.Runs.Last().Kind);
        Assert.Equal(1.5, model.RaceBurn!.KgPerLap, 6);
        Assert.Equal(1.6, model.RaceSim!.KgPerLap, 6);
        Assert.Equal(0.7, model.SafetyCar!.KgPerLap, 6);
    }

    [Fact]
    public void Burns_come_from_the_race_length_planned_for_else_from_the_others()
    {
        var medium = PracticeWithBothSims(1, RaceLengths.Medium);
        var full = Session(2, Practice, RaceLengths.Full, ("Medium", 60.0, [new L(0, 1.0), .. Repeat(8, 82.0, 1.2), new L(0, 1.0)]));

        var atFull = FuelModelBuilder.Build([medium, full], RaceLengths.Full);
        Assert.Equal(1.2, atFull.RaceBurn!.KgPerLap, 6);
        Assert.False(atFull.RaceBurn.FromOtherLengths);

        var atLong = FuelModelBuilder.Build([medium, full], RaceLengths.Long);
        Assert.True(atLong.RaceBurn!.FromOtherLengths);
        Assert.Equal(1.4, atLong.RaceBurn.KgPerLap, 6);
    }

    [Fact]
    public void Qualifying_sessions_and_a_fast_short_run_on_a_heavy_tank_count_as_qualifying()
    {
        var quali = Session(1, Qualifying, RaceLengths.Medium, ("Soft", 30.0, [new L(0, 1.0), new L(79.0, 2.1), new L(0, 0.9)]));
        Assert.Equal(FuelRunKind.Qualifying, FuelModelBuilder.Runs(quali).Single().Kind);

        // No fuel change in the garage: the quali sim is told by its pace, a slow short run is neither.
        var practice = Session(2, Practice, RaceLengths.Medium,
            ("Medium", 50.0, [new L(0, 1.0), .. Repeat(6, 82.0, 1.6), new L(0, 1.0)]),
            ("Soft", 50.0, [new L(0, 1.0), new L(80.0, 2.0), new L(0, 1.0)]),
            ("Hard", 50.0, [new L(0, 1.0), new L(83.5, 1.6), new L(0, 1.0)]));
        var runs = FuelModelBuilder.Runs(practice);
        Assert.Equal([FuelRunKind.RaceSim, FuelRunKind.QualiSim, FuelRunKind.Other], runs.Select(r => r.Kind));
    }

    [Fact]
    public void A_garage_fuel_change_on_a_run_without_timed_laps_is_not_an_out_lap_burn()
    {
        // As in a real Austria practice: a long run, then the tank set to 9 kg in the garage and changed again before
        // the session ended, read as one untimed lap "burning" 7 kg. It must not count as an out-lap's burn.
        var practice = Session(1, Practice, RaceLengths.Medium,
            ("Hard", 20.0, Repeat(17, 68.0, 1.0)),
            ("Medium", 9.0, [new L(0, 6.96)]));

        var runs = FuelModelBuilder.Runs(practice);
        Assert.Equal(0, runs[^1].Laps.Single().Kg);

    }

    /// <summary>Six laps on Medium, the last into the pits, and six on Hard, the first out of them.</summary>
    private static RaceInput RaceWithAStop(double inKg = 1.4, double outKg = 1.3, Neutralisation stop = Neutralisation.None, int length = RaceLengths.Medium) =>
        Session(1, Race, length,
            ("Medium", 20.0, [.. Repeat(5, 81.0, 1.5), new L(84.0, inKg, Out: stop)]),
            ("Hard", 11.1, [new L(98.0, outKg, Out: stop), .. Repeat(5, 81.5, 1.5)]));

    [Fact]
    public void A_plan_from_practice_takes_the_race_runs_burn()
    {
        var plan = FuelModelBuilder.Build([PracticeWithBothSims()]).PlanRace(20, 0, 1)!;

        // The race sim's 1.6 kg, not the quali sim's 2.0 nor its out-lap; no formation lap (the game burns none on it).
        Assert.True(plan.FromRaceSims);
        Assert.Equal(20 * 1.6, plan.NeededKg, 6);
        Assert.Equal(21 * 1.6, plan.StartKg, 6);
        Assert.Equal(21, plan.StartLaps, 6);
    }

    [Fact]
    public void A_stop_saves_what_its_pit_laps_burn_less()
    {
        var model = FuelModelBuilder.Build([RaceWithAStop()], RaceLengths.Medium);

        Assert.Equal(1.4, model.RaceInLap!.KgPerLap, 6);
        Assert.Equal(1.3, model.RaceOutLap!.KgPerLap, 6);
        Assert.Equal(0.3, model.StopSavingKg, 6); // 2 × 1.5 − (1.4 + 1.3)
        Assert.Equal(12 * 1.5 - 0.3, model.PlanRace(12, 1, 0)!.NeededKg, 6);
        Assert.Equal(12 * 1.5 - 0.6, model.PlanRace(12, 2, 0)!.NeededKg, 6);
        Assert.Equal(12 - 0.2 + 1, model.PlanRace(12, 1, 1)!.StartLaps, 6);
    }

    [Fact]
    public void Without_a_measured_stop_every_plan_needs_the_same()
    {
        var model = FuelModelBuilder.Build([Session(1, Race, RaceLengths.Medium, ("Medium", 30.0, Repeat(10, 81.0, 1.5)))]);

        Assert.Equal(0, model.StopSavingKg);
        Assert.Equal(12 * 1.5, model.PlanRace(12, 1, 0)!.NeededKg, 6);
        Assert.Equal(12 * 1.5, model.PlanRace(12, 2, 0)!.NeededKg, 6);
    }

    [Fact]
    public void A_stop_never_adds_fuel()
    {
        var model = FuelModelBuilder.Build([RaceWithAStop(inKg: 1.7, outKg: 1.6)]);

        Assert.Equal(1.7, model.RaceInLap!.KgPerLap, 6);
        Assert.Equal(0, model.StopSavingKg);
        Assert.Equal(12 * 1.5, model.PlanRace(12, 1, 0)!.NeededKg, 6);
    }

    [Fact]
    public void Fuel_over_and_under_the_distance()
    {
        var model = FuelModelBuilder.Build([RaceWithAStop()]);

        var over = model.PlanRace(12, 0, 1)!;
        Assert.Equal((1.5, 0.0, 0.0), (Math.Round(over.SpareKg, 6), over.SaveKgPerLap, over.SavePercent));

        var level = model.PlanRace(12, 0, 0)!;
        Assert.Equal((0.0, 0.0), (level.SpareKg, level.SaveKgPerLap));
        Assert.Equal(level.NeededKg, level.StartKg, 6);

        var under = model.PlanRace(12, 0, -1)!;
        Assert.Equal(0, under.SpareKg);
        Assert.Equal(1.5 / 12, under.SaveKgPerLap, 6);
        Assert.Equal(100.0 / 12, under.SavePercent, 6);
        Assert.Equal(11, under.StartLaps, 6);

        // Nothing to plan with, or no fuel left to start on.
        Assert.Null(FuelModelBuilder.Build([]).PlanRace(12, 0, 0));
        Assert.Null(model.PlanRace(0, 0, 0));
    }

    [Fact]
    public void Safety_car_stops_the_first_lap_and_an_abandoned_last_lap_are_no_pit_laps()
    {
        var race = Session(1, Race, RaceLengths.Medium,
            ("Medium", 30.0, [new L(0, 2.0), .. Repeat(5, 81.0, 1.5), new L(110.0, 0.7, Out: Neutralisation.SafetyCar)]),
            ("Hard", 20.0, [new L(120.0, 0.7, Out: Neutralisation.VirtualSafetyCar), .. Repeat(5, 81.5, 1.5), new L(0, 0.4)]));

        var model = FuelModelBuilder.Build([race]);

        Assert.Equal(LapType.Pit, race.Laps[6].LapType); // the stop is one, only not at racing speed
        Assert.Null(model.RaceInLap);
        Assert.Null(model.RaceOutLap);
        Assert.Equal(1.5, model.RaceBurn!.KgPerLap, 6);
    }

    [Fact]
    public void A_stop_far_below_racing_pace_is_no_measure_of_one()
    {
        // Recordings from before v0.6 don't say a stop was under a safety car: its laps burn half a racing lap's fuel.
        var model = FuelModelBuilder.Build([RaceWithAStop(inKg: 0.75, outKg: 0.75)]);

        Assert.Null(model.RaceInLap);
        Assert.Null(model.RaceOutLap);
        Assert.Equal(0, model.StopSavingKg);
        Assert.Equal(12 * 1.5, model.PlanRace(12, 2, 0)!.NeededKg, 6);
    }

    [Fact]
    public void A_stop_measured_at_another_race_length_saves_the_same_share_of_a_lap()
    {
        // The game scales the burn to the race length: 1.5 kg a lap in the full race, 3.0 in the medium one.
        var model = FuelModelBuilder.Build([RaceWithAStop(length: RaceLengths.Full), Session(2, Race, RaceLengths.Medium, ("Medium", 40.0, Repeat(10, 81.0, 3.0)))], RaceLengths.Medium);

        Assert.False(model.RaceBurn!.FromOtherLengths);
        Assert.True(model.RaceInLap!.FromOtherLengths);
        Assert.Equal(0.6, model.StopSavingKg, 6); // 0.2 of a lap, not 2 × 3.0 − 2.7
    }

    [Fact]
    public void The_compound_library_plans_with_the_race_pace_burn()
    {
        var library = CompoundLibraryBuilder.Build([PracticeWithBothSims()], null);

        Assert.Equal(1.6, library.FuelPerLap, 6);
    }
}
