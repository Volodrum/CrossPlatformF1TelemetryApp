using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Tests;

public class LapTraceTests
{
    /// <summary>50 m/s from 5 m past the line, a sample every 0.1 s.</summary>
    private static List<TelemetrySample> Lap(double metres = 3000) =>
        [.. Enumerable.Range(0, (int)((metres - 5) / 5) + 1).Select(i => new TelemetrySample { LapDistance = 5 + i * 5, SessionTime = 100 + i * 0.1, Speed = 180 })];

    [Fact]
    public void Time_and_distance_convert_both_ways()
    {
        var trace = new LapTrace(Lap());
        Assert.Equal(10, trace.TimeAt(500), 3);
        Assert.Equal(500, trace.DistanceAt(10), 3);
        Assert.Equal(3000, trace.DistanceAt(999), 3);
        Assert.Equal(3000, trace.Length, 3);
    }

    [Fact]
    public void After_a_flashback_a_place_keeps_its_first_time()
    {
        var lap = Lap(1000);
        lap.AddRange(Lap(1500).Where(s => s.LapDistance >= 800).Select(s => new TelemetrySample
        {
            LapDistance = s.LapDistance, SessionTime = s.SessionTime + 30, Speed = 180,
        }));
        Assert.Equal(18, new LapTrace(lap).TimeAt(900), 3);
    }

    [Fact]
    public void Sectors_come_from_the_sector_times()
    {
        var sectors = new LapTrace(Lap()).Sectors(new LapRecord { LapNumber = 2, Sector1Ms = 10_000, Sector2Ms = 20_000, Sector3Ms = 30_000 });
        Assert.Equal([1, 2, 3], sectors.Select(s => s.Number));
        Assert.Equal([0, 500, 1500], sectors.Select(s => Math.Round(s.Start)));
        Assert.Equal([500, 1500, 3000], sectors.Select(s => Math.Round(s.End)));
    }

    [Fact]
    public void A_lap_being_driven_has_only_its_finished_sectors()
    {
        var trace = new LapTrace(Lap());
        Assert.Empty(trace.Sectors(new LapRecord { LapNumber = 2 }));
        Assert.Equal([1], trace.Sectors(new LapRecord { LapNumber = 2, Sector1Ms = 10_000 }).Select(s => s.Number));
        Assert.Empty(new LapTrace([]).Sectors(new LapRecord { LapNumber = 2, Sector1Ms = 10_000 }));
    }

    [Fact]
    public void A_lap_recorded_from_part_way_round_has_its_sectors_in_the_same_places()
    {
        // Joined at 1000 m, in sector 2: the sector times still count from the line.
        var joined = Lap().Where(s => s.LapDistance >= 1000).ToList();
        var sectors = new LapTrace(joined).Sectors(new LapRecord { LapNumber = 2, Sector1Ms = 10_000, Sector2Ms = 20_000, Sector3Ms = 30_000 });
        Assert.Equal([1, 2, 3], sectors.Select(s => s.Number));
        Assert.Equal(1500, sectors[1].End, 3);
        Assert.Equal(3000, sectors[2].End, 3);
    }

    [Fact]
    public void Standing_on_the_grid_does_not_move_the_sectors()
    {
        // 6 s still, 150 m before the line; the first sector's time starts at lights out.
        var start = Enumerable.Range(0, 60).Select(i => new TelemetrySample { LapDistance = -150, SessionTime = 91 + i * 0.1 })
            .Concat(Enumerable.Range(0, 31).Select(i => new TelemetrySample { LapDistance = -150 + i * 5, SessionTime = 96.9 + i * 0.1, Speed = 180 }));
        var trace = new LapTrace([.. start, .. Lap()]);
        var sectors = trace.Sectors(new LapRecord { LapNumber = 1, Sector1Ms = 13_000, Sector2Ms = 20_000, Sector3Ms = 30_000 });
        Assert.Equal([500, 1500, 3000], sectors.Select(s => Math.Round(s.End)));
        Assert.Equal(-150, sectors[0].Start, 3);
    }

    [Fact]
    public void An_unfinished_lap_not_recorded_from_the_line_has_no_sectors() =>
        Assert.Empty(new LapTrace([.. Lap().Where(s => s.LapDistance >= 1000)]).Sectors(new LapRecord { LapNumber = 2, Sector1Ms = 10_000 }));

    [Theory]
    [InlineData(-150, true), InlineData(5, true), InlineData(299, true), InlineData(2006, false)]
    public void A_lap_is_whole_when_its_recording_starts_by_the_line(double first, bool whole) =>
        Assert.Equal(whole, LapTrace.StartsByTheLine([new TelemetrySample { LapDistance = first }, new TelemetrySample { LapDistance = first + 5 }]));

    [Fact]
    public void A_lap_without_samples_is_not_whole() => Assert.False(LapTrace.StartsByTheLine([]));

    [Theory]
    [InlineData(-150, -150), InlineData(5, 0), InlineData(2006, 0)]
    public void The_lap_starts_at_the_line_or_on_the_grid_behind_it(double first, double start) =>
        Assert.Equal(start, new LapTrace([new TelemetrySample { LapDistance = first }, new TelemetrySample { LapDistance = first + 5 }]).Start);

    [Theory]
    [InlineData(-1, -1), InlineData(0, 0), InlineData(14, 1), InlineData(16, 2), InlineData(20, 2), InlineData(21, -1)]
    public void The_nearest_point_is_found_only_inside_the_data(double at, int expected) =>
        Assert.Equal(expected, LapTrace.NearestIndex([0, 10, 20], at));

    [Fact]
    public void The_delta_is_cut_where_it_crosses_zero()
    {
        var runs = LapTrace.DeltaRuns([0, 1, 2], [-1, 1, 1]);
        Assert.Equal([false, true], runs.Select(r => r.Behind));
        Assert.Equal([0, 0.5], runs[0].X);
        Assert.Equal([-1, 0], runs[0].Y);
        Assert.Equal([0.5, 1, 2], runs[1].X);
        Assert.Equal([0, 1, 1], runs[1].Y);
    }

    [Fact]
    public void Level_laps_are_one_run_that_is_not_behind() =>
        Assert.False(Assert.Single(LapTrace.DeltaRuns([0, 1, 2], [0, 0, 0])).Behind);

    [Fact]
    public void Values_are_looked_up_on_the_first_pass_after_a_jump_back()
    {
        var (x, y) = LapTrace.FirstPass([0, 10, 20, 5, 15, 25], [1, 2, 3, 4, 5, 6]);
        Assert.Equal([0, 10, 20, 25], x);
        Assert.Equal([1, 2, 3, 6], y);
    }
}
