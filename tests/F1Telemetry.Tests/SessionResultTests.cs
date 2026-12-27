using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;

namespace F1Telemetry.Tests;

/// <summary>What the sessions list tells sessions apart by: the position and the tyres.</summary>
public sealed class SessionResultTests
{
    private static LapRecord L(int lap, string compound, int stint, int? position = null) =>
        new() { LapNumber = lap, LapTimeMs = 90_000, Compound = compound, StintIndex = stint, CarPosition = position };

    [Fact]
    public void The_position_is_the_one_FINISHED_shows()
    {
        LapRecord[] laps = [L(1, "Medium", 0, 5), L(2, "Medium", 0, 3), L(3, "Medium", 0)];
        Assert.Equal(3, SessionResult.Of(laps).Position);
        Assert.Equal(SessionFacts.Of(laps, null).Position, SessionResult.Of(laps).Position);
        Assert.Null(SessionResult.Of([L(1, "Medium", 0)]).Position);
    }

    [Fact]
    public void Tyres_are_runs_of_one_set()
    {
        LapRecord[] laps =
        [
            L(1, "Medium", 0), L(2, "Unknown", -1), L(3, "Medium", 0), L(4, "Medium", 1), L(5, "Medium", 1),
            L(6, "Hard", 2), L(7, "Hard", 2), L(8, "Hard", 2), L(9, "Unknown", -1),
        ];
        Assert.Equal([new TyreRun("Medium", 3), new TyreRun("Medium", 2), new TyreRun("Hard", 4)], SessionResult.Of(laps).Tyres);
        Assert.Empty(SessionResult.Of([L(1, "Unknown", -1)]).Tyres);
        Assert.Equal(SessionResult.None, SessionResult.Of([]));
    }

    [Fact]
    public void Two_readings_of_the_same_laps_are_equal() =>
        Assert.Equal(SessionResult.Of([L(1, "Soft", 0, 2)]), SessionResult.Of([L(1, "Soft", 0, 2)]));

    [Theory]
    [InlineData(15, 3)]
    [InlineData(5, 3)]
    [InlineData(1, null)]
    [InlineData(18, null)]
    public void Only_a_race_and_a_qualifying_have_a_position(int type, int? expected)
    {
        var recording = new RecordingInfo(1, "1", "", 11, "Monza", type, GameFormat.F1_26, DateTimeOffset.UtcNow, null);
        Assert.Equal(expected, new SessionEntry(recording, null, 1, 90_000, false) { Result = SessionResult.Of([L(1, "Soft", 0, 3)]) }.Position);
    }
}
