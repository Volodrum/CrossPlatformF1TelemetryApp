using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Tests;

/// <summary>The race length a session counts for: picked by hand, saved to the hub or not, or taken from its weekend.</summary>
public sealed class RaceLengthPickTests : HubTestBase
{
    /// <summary>The session of a recording as the app finds it after it was closed and opened again.</summary>
    private async Task<TrackSession> ReopenedAsync(string name, long recordingId)
    {
        await using var store = await OpenAsync(name);
        return (await new SessionAnalysisService(store).LoadTrackSessionsAsync(Format, Monza, Ct))
            .Single(s => (s.Recording?.Id ?? s.Saved!.RecordingId) == recordingId);
    }

    [Fact]
    public async Task A_picked_race_length_is_kept_with_a_recording_not_saved()
    {
        long id;
        var (store, _, practice) = await OpenWeekendAsync("pick.duckdb");
        await using (store)
        {
            id = practice.Id;
            var analysis = new SessionAnalysisService(store);
            var hub = new TrackHubService(store, analysis);
            var session = (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == id);
            Assert.Equal(RaceLengths.Medium, session.RaceLength);

            var changed = 0;
            hub.Changed += (_, _) => changed++;
            await hub.SetRaceLengthAsync(session, RaceLengths.Long);
            Assert.Equal(1, changed);

            // The plans count it for that length at once.
            Assert.Equal(RaceLengths.Long, (await analysis.LoadTrackAsync(Format, Monza, ct: Ct)).Single(r => r.Recording.Id == id).RaceLength);
        }

        var reopened = await ReopenedAsync("pick.duckdb", id);
        Assert.False(reopened.IsSaved);
        Assert.Equal(RaceLengths.Long, reopened.RaceLength);
    }

    [Fact]
    public async Task Any_length_can_be_picked_for_practice()
    {
        long id;
        var (first, _, practice) = await OpenWeekendAsync("any.duckdb");
        await using (first)
        {
            id = practice.Id;
            var hub = new TrackHubService(first, new SessionAnalysisService(first));
            await hub.SetRaceLengthAsync((await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == id), 0);
        }

        Assert.Equal(0, (await ReopenedAsync("any.duckdb", id)).RaceLength);

        await using (var store = await OpenAsync("any.duckdb"))
        {
            var hub = new TrackHubService(store, new SessionAnalysisService(store));
            await hub.SaveAsync([(await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == id)]);
        }

        Assert.True(await ReopenedAsync("any.duckdb", id) is { IsSaved: true, HasRecording: true, RaceLength: 0 });

        await using (var store = await OpenAsync("any.duckdb"))
        {
            await store.DeleteRecordingAsync(id, Ct);
        }

        var hubOnly = await ReopenedAsync("any.duckdb", id);
        Assert.True(hubOnly is { IsSaved: true, HasRecording: false, RaceLength: 0 });
        Assert.Equal(0, hubOnly.Info.SessionLength);
    }

    [Fact]
    public async Task Any_length_picked_in_the_hub_goes_with_the_saved_copy_and_its_recording()
    {
        var (store, _, practice) = await OpenWeekendAsync("anysaved.duckdb");
        await using var _store = store;
        var id = practice.Id;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        async Task<TrackSession> Practice() => (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == id);

        await hub.SaveAsync([await Practice()]);
        Assert.Equal(RaceLengths.Medium, (await Practice()).RaceLength);
        await hub.SetRaceLengthAsync(await Practice(), 0);
        Assert.Equal(0, (await Practice()).RaceLength);

        await hub.RemoveAsync([(await Practice()).Saved!]);
        Assert.True(await Practice() is { IsSaved: false, RaceLength: 0 });
    }

    [Fact]
    public async Task A_length_nobody_picked_still_follows_the_weekend()
    {
        await using var store = await OpenAsync("weekend.duckdb");
        var practice = await RecordAsync(store, 2);
        store.UpdateRecording(practice.Id, sessionType: 1, sessionLength: 0);
        await store.FlushAsync(Ct);
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        await hub.SaveAsync(await hub.SessionsAsync(Format, Monza));
        Assert.Equal(0, Assert.Single(await hub.SessionsAsync(Format, Monza)).RaceLength);

        await RecordAsync(store, 1);
        Assert.Equal(RaceLengths.Medium, (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == practice.Id).RaceLength);
    }

    [Fact]
    public async Task A_race_corrected_to_another_length_gives_it_to_its_weekend()
    {
        var (store, race, practice) = await OpenWeekendAsync("corrected.duckdb");
        await using var _store = store;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        await hub.SetRaceLengthAsync((await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == race.Id), RaceLengths.Long);
        Assert.All(await hub.SessionsAsync(Format, Monza), s => Assert.Equal(RaceLengths.Long, s.RaceLength));
        Assert.Contains(await hub.SessionsAsync(Format, Monza), s => s.Recording!.Id == practice.Id);
    }
}
