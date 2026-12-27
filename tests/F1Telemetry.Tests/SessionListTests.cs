using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol;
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
        Assert.Equal(before.Result, after.Result);
        Assert.True(after.Position > 0 && after.Result.Tyres.Count == 2);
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

    private static SessionEntry At(int trackId, string track, int minutesAgo, GameFormat format = Format)
    {
        var start = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero).AddMinutes(-minutesAgo);
        return new SessionEntry(new RecordingInfo(minutesAgo, $"{minutesAgo}", "", trackId, track, 15, format, start, start.AddMinutes(5)), null, 5, 80_000, false);
    }

    [Fact]
    public void Tracks_come_by_their_newest_session_and_sessions_newest_first()
    {
        var groups = SessionList.GroupByTrack([At(10, "Spa", 20), At(11, "Monza", 30), At(10, "Spa", 40), At(11, "Monza", 10)]);

        Assert.Equal(["Monza", "Spa"], groups.Select(g => g.TrackName));
        Assert.Equal([10L, 30], groups[0].Entries.Select(e => e.Info.Id));
        Assert.Equal([20L, 40], groups[1].Entries.Select(e => e.Info.Id));
    }

    [Fact]
    public void A_track_in_two_game_formats_has_two_groups()
    {
        var groups = SessionList.GroupByTrack([At(11, "Monza", 10), At(11, "Monza", 20, GameFormat.F1_25), At(11, "Monza", 30)]);

        Assert.Equal([(GameFormat.F1_26, 2), (GameFormat.F1_25, 1)], groups.Select(g => (g.Format, g.Entries.Count)));
    }

    [Fact]
    public void Sessions_without_a_track_are_one_group()
    {
        var group = Assert.Single(SessionList.GroupByTrack([At(-1, "", 10), At(-1, "Unknown track", 20)]));

        Assert.Equal((-1, "Unknown", 2), (group.TrackId, group.TrackName, group.Entries.Count));
    }

    [Fact]
    public void An_entry_changed_in_place_has_the_changed_recording()
    {
        var entry = At(11, "Monza", 10);
        var changed = entry with { Recording = entry.Recording! with { SessionType = 5 }, TimedLaps = 7 };

        Assert.Equal((5, 7), (changed.Info.SessionType, changed.TimedLaps));
    }
}
