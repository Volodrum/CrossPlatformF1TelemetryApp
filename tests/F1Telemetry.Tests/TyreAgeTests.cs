using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Tests;

/// <summary>How many laps a lap's tyres had done before it.</summary>
public class TyreAgeTests
{
    private static readonly LapRecord[] Laps = [.. Enumerable.Range(3, 4).Select(n => new LapRecord { LapNumber = n, StintIndex = 1 })];

    private static TelemetrySample[] Samples(params int[] ages) => [.. ages.Select(a => new TelemetrySample { TyresAgeLaps = a })];

    [Fact]
    public void The_games_age_counts_for_a_set_used_before_the_recording() => Assert.Equal(7, TyreAge.Before(Laps, Laps[0], Samples(7, 7, 7)));

    [Fact]
    public void The_middle_of_the_lap_decides_not_the_set_taken_off_or_put_on_in_the_pits() => Assert.Equal(5, TyreAge.Before(Laps, Laps[0], Samples(11, 5, 5, 5, 0)));

    [Fact]
    public void Without_the_games_age_the_stints_laps_are_counted()
    {
        Assert.Equal(2, TyreAge.Before(Laps, Laps[2], []));
        Assert.Equal(2, TyreAge.Before(Laps, Laps[2], Samples(0, 0, 0))); // a recording made before the age was kept
        Assert.Equal(0, TyreAge.Before(Laps, Laps[0], Samples(0, 0, 0)));
        Assert.Null(TyreAge.Before(Laps, new LapRecord { LapNumber = 9, StintIndex = -1 }, Samples(0)));
    }
}
