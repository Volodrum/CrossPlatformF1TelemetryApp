using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Tests;

/// <summary>The key facts over a session's pages.</summary>
public sealed class SessionFactsTests
{
    private const int Race = 15;
    private const int Practice = 1;

    [Fact]
    public void A_race_has_its_best_lap_clean_pace_positions_and_stops()
    {
        var facts = Of(Race, Stopped());

        Assert.Equal(3, facts.Best!.LapNumber); // lap 5 is faster and doesn't count
        Assert.Equal((3, 5), (facts.Position, facts.FirstLapPosition));

        // Laps 1-3 and 7-10 are clean, 4 is the in-lap, 5 the out-lap and 6 didn't end.
        var stints = Analysis(Race, Stopped())!.Stints;
        Assert.Equal(stints.Sum(s => s.RegularLapCount), facts.CleanLaps);
        Assert.Equal(stints.Sum(s => s.AverageLapMs * s.RegularLapCount) / facts.CleanLaps, facts.CleanPaceMs, 6);
        Assert.NotEqual(stints.Average(s => s.AverageLapMs), facts.CleanPaceMs, 6);

        var stop = Assert.Single(Analysis(Race, Stopped())!.PitStops);
        Assert.Equal(1, facts.Stops);
        Assert.Equal(stop.LossSeconds, facts.StopLossSeconds);
    }

    [Fact]
    public void The_longest_run_has_the_most_timed_laps_and_the_earlier_of_two_as_long()
    {
        // Runs of four laps and of six, one of them without a time.
        var facts = Of(Practice, Stopped());
        Assert.Equal((2, 5), (facts.LongestRun!.StintNumber, facts.LongestRunLaps));

        var even = Of(Practice, [.. Stopped().Where(l => l.LapNumber <= 9)]);
        Assert.Equal((1, 4), (even.LongestRun!.StintNumber, even.LongestRunLaps));
    }

    [Fact]
    public void Tyre_wear_is_that_of_the_longest_runs_worst_wheel()
    {
        var facts = Of(Practice, Stopped());
        Assert.Equal((2, 2.5), (facts.WorstWheel, Math.Round(facts.WorstWearPerLap, 6)));
    }

    [Fact]
    public void A_stop_whose_cost_cannot_be_measured_is_still_a_stop()
    {
        // The out-lap has no time yet.
        var laps = Stopped().Where(l => l.LapNumber <= 5).Select(l => l.LapNumber == 5 ? l with { LapTimeMs = 0 } : l).ToList();
        var facts = Of(Race, laps);
        Assert.Equal((1, null), (facts.Stops, facts.StopLossSeconds));

        // Tyres changed while the race was stopped are no pit stop.
        var stopped = Stopped().Select(l => l.LapNumber is 4 or 5 ? l with { LapType = LapType.RedFlag } : l).ToList();
        Assert.Equal((0, null), (Of(Race, stopped).Stops, Of(Race, stopped).StopLossSeconds));
    }

    [Fact]
    public void Without_a_timed_lap_there_is_nothing_to_say()
    {
        var none = new SessionFacts(null, 0, 0, null, null, null, null, null, 0, 0, 0); // not "0 pit stops" either
        Assert.Equal(none, SessionFacts.Of([], null));

        var untimed = Of(Race, [new LapRecord { LapNumber = 1, Compound = "Soft", StintIndex = 0 }]);
        Assert.Equal(none, untimed);
    }

    /// <summary>Ten laps with a stop at the end of lap 4: Medium, then Hard.</summary>
    private static List<LapRecord> Stopped() => [.. Enumerable.Range(1, 10).Select(n => new LapRecord
    {
        LapNumber = n,
        LapTimeMs = n switch { 3 => 84_000, 4 => 92_000, 5 => 83_000, 6 => 0, _ => (uint)(85_000 + 100 * n) },
        IsValid = n != 5,
        Compound = n <= 4 ? "Medium" : "Hard",
        StintIndex = n <= 4 ? 0 : 1,
        CarPosition = n switch { 1 => 5, 10 => null, _ => 3 },
        LapType = n is 4 or 5 ? LapType.Pit : LapType.Regular,
    })];

    private static SessionFacts Of(int sessionType, IReadOnlyList<LapRecord> laps) => SessionFacts.Of(laps, Analysis(sessionType, laps));

    // The rear left wears the most: 2.5 % a lap.
    private static SessionAnalysis? Analysis(int sessionType, IReadOnlyList<LapRecord> laps) => StintAnalyzer.Analyze(laps, [.. laps.Select(l =>
    {
        var age = l.LapNumber <= 4 ? l.LapNumber - 1 : l.LapNumber - 5;
        var fuel = 30 - 1.5 * l.LapNumber;
        return new LapAggregate(l.LapNumber, fuel - 1.5, fuel, age * 1.0, age * 1.0 + 1.0, age * 1.5, age * 1.5 + 1.5, age * 2.5, age * 2.5 + 2.5, age * 2.0, age * 2.0 + 2.0);
    })], default, sessionType);
}
