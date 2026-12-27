using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Tests;

/// <summary>Picking laps to compare: A to D, A the one the others are measured from.</summary>
public class LapPicksTests
{
    private static LapKey K(int lap, long recording = 1) => new(recording, lap);

    private static LapPicks P(params int[] laps) => LapPicks.Of([.. laps.Select(l => K(l))]);

    private static int[] Numbers(LapPicks picks) => [.. picks.Laps.Select(l => l.LapNumber)];

    [Fact]
    public void Laps_are_picked_in_order_up_to_four()
    {
        var picks = LapPicks.None.Add(K(5)).Add(K(2)).Add(K(5)).Add(K(9)).Add(K(1));
        Assert.Equal([5, 2, 9, 1], Numbers(picks));
        Assert.True(picks.IsFull);
        Assert.Equal([5, 2, 9, 1], Numbers(picks.Add(K(3))));
        Assert.Equal((0, 3, -1), (picks.IndexOf(K(5)), picks.IndexOf(K(1)), picks.IndexOf(K(3))));
        Assert.Equal([5, 2], Numbers(P(5, 2, 5)));
    }

    [Fact]
    public void The_laps_after_one_taken_off_move_up() => Assert.Equal([5, 9], Numbers(P(5, 2, 9).Remove(K(2)).Remove(K(4))));

    [Fact]
    public void Another_lap_becomes_the_reference() => Assert.Equal([3, 1, 2, 4], Numbers(P(1, 2, 3, 4).MakeReference(K(3)).MakeReference(K(7))));

    [Fact]
    public void Laps_that_are_gone_leave_the_picks() => Assert.Equal([1, 4], Numbers(P(1, 2, 4).Keep(l => l.LapNumber != 2)));

    [Fact]
    public void The_same_number_of_another_recording_is_another_lap()
    {
        var picks = P(1).Add(K(1, 4));
        Assert.Equal(2, picks.Laps.Count);
        Assert.Equal([K(1, 4)], picks.Remove(K(1)).Laps);
    }

    [Theory]
    [InlineData(new[] { 2, 3 }, 1, new[] { 2, 4 })]
    [InlineData(new[] { 4, 3 }, 1, new[] { 4, 5 })]
    [InlineData(new[] { 1, 5 }, 1, new[] { 1, 5 })]
    [InlineData(new[] { 2 }, -1, new[] { 1 })]
    [InlineData(new[] { 1, 2 }, -1, new[] { 1, 2 })]
    [InlineData(new int[0], 1, new int[0])]
    public void Stepping_moves_the_last_lap_past_the_picked_ones(int[] picks, int step, int[] after) =>
        Assert.Equal(after, Numbers(P(picks).Step([.. Enumerable.Range(1, 5).Select(l => K(l))], step)));

    [Fact]
    public void Stepping_goes_over_the_laps_of_another_session()
    {
        var picks = P(1, 3).Add(K(2, 4)).Step([K(1, 4), K(2, 4), K(3, 4)], 1);
        Assert.Equal([K(1), K(3), K(3, 4)], picks.Laps);
    }
}
