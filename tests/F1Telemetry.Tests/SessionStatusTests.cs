using F1Telemetry.Core.Hub;

namespace F1Telemetry.Tests;

/// <summary>What the hub has of a session, and the texts that follow from it.</summary>
public sealed class SessionStatusTests
{
    [Theory]
    [InlineData(false, 12, 12, false, HubStatus.HubOnly)]
    [InlineData(true, 12, 12, false, HubStatus.Saved)]
    [InlineData(true, 8, 12, true, HubStatus.Changed)]
    [InlineData(true, null, 12, true, HubStatus.Recording)]
    [InlineData(true, null, 12, false, HubStatus.NotSaved)]
    public void A_sessions_status(bool hasRecording, int? savedLaps, int lapsNow, bool isLive, HubStatus expected) =>
        Assert.Equal(expected, SessionStatus.Of(hasRecording, savedLaps, lapsNow, isLive));

    [Fact]
    public void The_message_after_a_recording()
    {
        Assert.Equal("Recording #3 finished · 12 laps · not saved to the hub", SessionStatus.Finished(3, HubStatus.NotSaved, 12));
        Assert.Equal("Recording #3 finished · 12 laps · has laps the hub doesn't", SessionStatus.Finished(3, HubStatus.Changed, 12));
        Assert.Equal("Recording #3 finished · 12 laps · saved to the hub", SessionStatus.Finished(3, HubStatus.Saved, 12));
        Assert.Equal("Recording #3 finished · 1 lap · not saved to the hub", SessionStatus.Finished(3, HubStatus.NotSaved, 1));
    }
}
