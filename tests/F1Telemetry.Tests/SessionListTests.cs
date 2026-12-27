using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Storage;

namespace F1Telemetry.Tests;

/// <summary>The sessions of SESSION's list: recordings, recordings with their hub copy, and hub copies alone.</summary>
public sealed class SessionListTests : HubTestBase
{
    /// <summary>The weekend's sessions, the race saved to the hub.</summary>
    private async Task<(DuckDbTelemetryStore Store, RecordingInfo Race)> SavedRaceAsync(string name)
    {
        var (store, race, _) = await OpenWeekendAsync(name);
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        await hub.SaveAsync([.. (await hub.SessionsAsync(Format, Monza)).Where(s => s.Recording!.Id == race.Id)]);
        return (store, race);
    }

    private static async Task<IReadOnlyList<SessionEntry>> ListAsync(ITelemetryStore store, long? live = null) =>
        SessionList.Of(await store.GetRecordingsAsync(Ct), await store.GetHubSessionsAsync(cancellationToken: Ct), await store.GetLapSummariesAsync(Ct), live);

    [Fact]
    public async Task A_session_and_its_hub_copy_are_one_entry()
    {
        var (store, race) = await SavedRaceAsync("one.duckdb");
        await using var _store = store;
        var entries = await ListAsync(store);
        Assert.Equal(2, entries.Count);
        var entry = entries.Single(e => e.Recording?.Id == race.Id);
        Assert.NotNull(entry.Saved);
        Assert.Equal((race.Id, HubStatus.Saved, 6), (entry.Info.Id, entry.Status, entry.TimedLaps));
        Assert.Equal(HubStatus.NotSaved, entries.Single(e => e != entry).Status);

        // The laps are the recording's, not the copy's.
        var laps = new Dictionary<long, LapSummary> { [race.Id] = new(9, 80_000) };
        var grown = SessionList.Of([race], [entry.Saved!], laps, null).Single();
        Assert.Equal((9, 80_000u, HubStatus.Changed), (grown.TimedLaps, grown.BestLapMs, grown.Status));
    }

    [Fact]
    public async Task A_hub_session_without_a_recording_is_an_entry_of_its_own()
    {
        var (store, race) = await SavedRaceAsync("alone.duckdb");
        await using var _store = store;
        var before = (await ListAsync(store)).Single(e => e.Recording?.Id == race.Id);
        await store.DeleteRecordingAsync(race.Id, Ct);

        var after = (await ListAsync(store)).Single(e => e.Recording is null);
        Assert.Equal((HubStatus.HubOnly, 6, before.BestLapMs), (after.Status, after.TimedLaps, after.BestLapMs));
        Assert.True(after.BestLapMs > 0 && after.Info.Id < 0);
        Assert.Equal(before.Key, after.Key);
    }

    [Fact]
    public async Task Another_session_with_a_reused_recording_id_is_not_its_copy()
    {
        var (store, race) = await SavedRaceAsync("reused.duckdb");
        await using var _store = store;
        var saved = await store.GetHubSessionsAsync(cancellationToken: Ct);
        var entries = SessionList.Of([race with { SessionUid = "another" }], saved, new Dictionary<long, LapSummary>(), null);
        Assert.Equal([HubStatus.HubOnly, HubStatus.NotSaved], entries.Select(e => e.Status).Order().Reverse());
    }

    [Fact]
    public async Task Only_the_recording_running_now_is_live()
    {
        var (store, race, practice) = await OpenWeekendAsync("live.duckdb");
        await using var _store = store;
        var entries = await ListAsync(store, live: practice.Id);
        Assert.Equal(HubStatus.Recording, entries.Single(e => e.Recording!.Id == practice.Id).Status);
        Assert.Equal(HubStatus.NotSaved, entries.Single(e => e.Recording!.Id == race.Id).Status);
    }
}
