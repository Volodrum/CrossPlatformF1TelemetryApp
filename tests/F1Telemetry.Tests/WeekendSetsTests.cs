using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Protocol.Packets;
using F1Telemetry.Storage;

namespace F1Telemetry.Tests;

/// <summary>Whose tyre sets a race at a track is planned on: those of the weekend under way.</summary>
public sealed class WeekendSetsTests : HubTestBase
{
    private const int Practice = 1;
    private const int Qualifying = 5;
    private const int Race = 15;

    private static readonly DateTimeOffset Friday = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A session at Monza with a snapshot of the sets for each wear given: a set fitted, and a new hard.</summary>
    private static long Add(DuckDbTelemetryStore store, int type, int hour, bool ended = true, params byte[] wear)
    {
        var id = store.BeginRecording(new NewRecording($"s{hour}", "Weekend", Monza, "Monza", type, Format));
        store.UpdateRecording(id, startTime: Friday.AddHours(hour));
        for (var i = 0; i < wear.Length; i++)
        {
            store.AppendTyreSets(id, new TyreSetsChange(i, i * 90, [Set(16, wear[i], fitted: true), Set(18, 0)], 0));
        }

        if (ended)
        {
            store.EndRecording(id);
            store.UpdateRecording(id, endTime: Friday.AddHours(hour + 0.5));
        }

        return id;

        static TyreSet Set(byte visual, byte wear, bool fitted = false) => new(0, visual, wear, true, 0, 20, 20, 0, fitted);
    }

    private static async Task<(long Id, byte Wear)?> LoadAsync(DuckDbTelemetryStore store, long? live = null)
    {
        await store.FlushAsync(Ct);
        return await new SessionAnalysisService(store).LoadWeekendSetsAsync(Format, Monza, live, Ct) is { } found
            ? (found.Recording.Id, found.Sets.Sets[0].Wear)
            : null;
    }

    [Fact]
    public async Task The_newest_session_before_the_race_gives_the_sets_left_at_its_end()
    {
        await using var store = await OpenAsync("end.duckdb");
        Assert.Null(await LoadAsync(store));
        Add(store, Practice, 1, wear: [0, 40]);
        var qualifying = Add(store, Qualifying, 5, wear: [0, 7, 12]);
        Assert.Equal((qualifying, (byte)12), await LoadAsync(store));

        // Sessions that say nothing about the weekend's sets.
        Add(store, Practice, 6);
        Add(store, SessionTypes.TimeTrial, 7, wear: [30]);
        Add(store, 0, 8, wear: [31]);
        Assert.Equal((qualifying, (byte)12), await LoadAsync(store));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Once_the_race_is_recorded_no_sets_are_left_to_plan_on(bool raceHasSets)
    {
        await using var store = await OpenAsync($"raced-{raceHasSets}.duckdb");
        Add(store, Qualifying, 5, wear: [12]);
        Add(store, Race, 6, wear: raceHasSets ? [12, 20] : []);
        Assert.Null(await LoadAsync(store));

        var next = Add(store, Practice, 24, wear: [3]);
        Assert.Equal((next, (byte)3), await LoadAsync(store));
    }

    [Fact]
    public async Task The_race_being_recorded_is_planned_on_the_sets_it_started_with()
    {
        await using var store = await OpenAsync("live.duckdb");
        var qualifying = Add(store, Qualifying, 5, wear: [12]);
        var race = Add(store, Race, 6, ended: false);
        Assert.Equal((qualifying, (byte)12), await LoadAsync(store, race)); // the game hasn't sent its sets yet

        store.AppendTyreSets(race, new TyreSetsChange(1, 0, [new(0, 17, 0, true, 0, 20, 20, 0, true)], 0));
        store.AppendTyreSets(race, new TyreSetsChange(2, 90, [new(0, 17, 9, true, 0, 20, 20, 0, true)], 0));
        Assert.Equal((race, (byte)0), await LoadAsync(store, race));

        // A crash cut it off: it is a race that was run, though it never ended.
        Assert.Null(await LoadAsync(store));
    }

    [Fact]
    public async Task Deleting_the_recording_takes_its_sets_away()
    {
        await using var store = await OpenAsync("deleted.duckdb");
        var qualifying = Add(store, Qualifying, 5, wear: [12]);
        Assert.NotNull(await LoadAsync(store));
        await store.DeleteRecordingAsync(qualifying, Ct);
        Assert.Null(await LoadAsync(store));
    }

    [Fact]
    public async Task A_race_kept_only_in_the_hub_was_raced_too()
    {
        await using var store = await OpenAsync("hub-only.duckdb");
        var race = await RecordAsync(store, 1);
        store.UpdateRecording(race.Id, startTime: Friday.AddHours(6));
        Add(store, Qualifying, 5, wear: [12]);
        await store.FlushAsync(Ct);
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        await hub.SaveAsync([.. (await hub.SessionsAsync(Format, Monza)).Where(s => SessionTypes.IsRace(s.SessionType))]);
        await store.DeleteRecordingAsync(race.Id, Ct);
        Assert.Null(await LoadAsync(store));
    }

    [Fact]
    public async Task Another_track_or_game_has_its_own_weekend()
    {
        await using var store = await OpenAsync("elsewhere.duckdb");
        Add(store, Qualifying, 5, wear: [12]);
        await store.FlushAsync(Ct);
        var analysis = new SessionAnalysisService(store);
        Assert.Null(await analysis.LoadWeekendSetsAsync(Format, Monza + 1, null, Ct));
        Assert.Null(await analysis.LoadWeekendSetsAsync(Protocol.GameFormat.F1_25, Monza, null, Ct));
    }
}
