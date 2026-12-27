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

    [Theory]
    [InlineData(HubStatus.Saved, 12, 12, "Telemetry and raw captures go. The hub keeps its laps, setups and what the plans use.")]
    [InlineData(HubStatus.Changed, 12, 8, "The hub keeps the 8 laps it was saved with. The 4 laps since then go.")]
    [InlineData(HubStatus.Changed, 9, 8, "The hub keeps the 8 laps it was saved with. The 1 lap since then goes.")]
    [InlineData(HubStatus.Changed, 7, 8, "The hub keeps the 8 laps it was saved with.")] // a flashback after the save
    [InlineData(HubStatus.NotSaved, 12, 0, "Not in the hub: the plans lose its 12 laps, and its runs leave the setup library.")]
    [InlineData(HubStatus.NotSaved, 1, 0, "Not in the hub: the plans lose its 1 lap, and its runs leave the setup library.")]
    [InlineData(HubStatus.NotSaved, 0, 0, "Not in the hub, and it has no timed lap: the plans lose nothing.")]
    public void What_deleting_a_recording_loses(HubStatus status, int lapsNow, int savedLaps, string expected) =>
        Assert.Equal(expected, SessionStatus.DeleteWarning(status, lapsNow, savedLaps));
}
