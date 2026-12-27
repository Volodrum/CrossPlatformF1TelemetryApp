using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Tests;

/// <summary>How far each lap is off the session's best, as a number and as a bar.</summary>
public class LapGapsTests
{
    private static LapRecord L(int lap, uint ms, bool valid = true) => new() { LapNumber = lap, LapTimeMs = ms, IsValid = valid };

    private static double[] Shares(IReadOnlyList<LapRecord> laps, params int[] paceLaps)
    {
        var gaps = LapGaps.Of(laps, paceLaps.ToHashSet());
        return [.. laps.Select(l => Math.Round(gaps.Share(l), 6))];
    }

    [Fact]
    public void Bars_are_scaled_to_the_slowest_lap_the_pace_uses()
    {
        LapRecord[] laps = [L(1, 90_000), L(2, 90_400), L(3, 93_000)];
        Assert.Equal((90_000u, 1000.0), (LapGaps.Of(laps, new HashSet<int> { 1, 2 }).BestMs, LapGaps.Of(laps, new HashSet<int> { 1, 2 }).ScaleMs));
        Assert.Equal([0, 0.4, 1], Shares(laps, 1, 2));
        Assert.Equal(2500, LapGaps.Of([L(1, 90_000), L(2, 92_500)], new HashSet<int> { 1, 2 }).ScaleMs);
    }

    [Fact]
    public void An_invalid_lap_is_never_the_best_and_can_be_faster()
    {
        LapRecord[] laps = [L(1, 89_000, valid: false), L(2, 90_000), L(3, 0)];
        var gaps = LapGaps.Of(laps, new HashSet<int> { 2 });
        Assert.Equal([-1000, 0, null], laps.Select(gaps.GapMs));
        Assert.Equal([0, 0, 0], Shares(laps, 2));
    }

    [Fact]
    public void Without_a_valid_lap_there_are_no_gaps()
    {
        LapRecord[] laps = [L(1, 89_000, valid: false), L(2, 0)];
        var gaps = LapGaps.Of(laps, new HashSet<int>());
        Assert.All(laps, l => Assert.Null(gaps.GapMs(l)));
        Assert.Equal([0, 0], Shares(laps));
    }
}
