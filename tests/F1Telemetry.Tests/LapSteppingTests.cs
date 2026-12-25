using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Tests;

public class LapSteppingTests
{
    private static LapKey L(int lap, long recording = 3) => new(recording, lap);

    [Fact]
    public void Stepping_stops_at_both_ends()
    {
        LapKey[] laps = [L(1), L(2), L(4)];
        Assert.Equal(L(4), LapStepping.Neighbour(laps, L(2), 1));
        Assert.Equal(L(1), LapStepping.Neighbour(laps, L(2), -1));
        Assert.Null(LapStepping.Neighbour(laps, L(4), 1));
        Assert.Null(LapStepping.Neighbour(laps, L(1), -1));
        Assert.Null(LapStepping.Neighbour([L(1)], L(1), 1));
    }

    [Fact]
    public void The_best_lap_is_compared_until_another_is_picked()
    {
        Assert.Equal(L(1), LapStepping.Reference(L(2), new CompareChoice(), L(1)));
        Assert.Equal(L(5), LapStepping.Reference(L(2), new CompareChoice(L(5)), L(1)));
        Assert.Null(LapStepping.Reference(L(2), new CompareChoice(None: true), L(1)));
        Assert.Null(LapStepping.Reference(L(2), new CompareChoice(), null));
    }

    [Fact]
    public void Stepping_onto_the_compared_lap_and_off_it_keeps_the_choice()
    {
        var picked = new CompareChoice(L(5));
        Assert.Null(LapStepping.Reference(L(5), picked, L(1)));
        Assert.Equal(L(5), LapStepping.Reference(L(6), picked, L(1)));
        Assert.Null(LapStepping.Reference(L(1), new CompareChoice(), L(1)));      // the best lap opened first
        Assert.Equal(L(1), LapStepping.Reference(L(2), new CompareChoice(), L(1)));
    }

    [Fact]
    public void The_same_lap_number_in_another_recording_is_another_lap() =>
        Assert.Equal(L(2, 1), LapStepping.Reference(L(2, 3), new CompareChoice(L(2, 1)), L(1)));

    [Fact]
    public void The_lap_the_picker_shows_is_the_lap_compared_with()
    {
        LapKey opened = new(1, 2), best = new(1, 5), other = new(3, 4);
        Assert.Equal(best, LapStepping.Reference(opened, LapStepping.Shown(best, best), best));
        Assert.Equal(other, LapStepping.Reference(opened, LapStepping.Shown(other, best), best));
        Assert.Null(LapStepping.Reference(opened, LapStepping.Shown(null, best), best));

        // No lap is the session's best (its time was set before the recording): the fastest one is shown instead.
        Assert.Equal(new LapKey(1, 6), LapStepping.Reference(opened, LapStepping.Shown(new LapKey(1, 6), null), null));
    }
}
