using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Storage;

namespace F1Telemetry.Tests;

/// <summary>Which of a track's sessions the ERS plan is built on: the same for the hub's page and the overlay.</summary>
public sealed class ErsSessionsTests : HubTestBase
{
    [Fact]
    public void Every_session_is_ticked_until_it_is_unticked()
    {
        IReadOnlyList<TrackSession> sessions = [Session(1), Session(2), Session(3)];
        Assert.Equal(sessions, ErsSessions.Ticked(sessions, [], live: null));

        IReadOnlyList<string> unticked = ErsSessions.Toggle(sessions[1], sessions, [], live: null);
        Assert.Equal([ErsSessions.Key(sessions[1])], unticked);
        Assert.Equal([sessions[0], sessions[2]], ErsSessions.Ticked(sessions, unticked, live: null));

        IReadOnlyList<TrackSession> later = [.. sessions, Session(4)];
        Assert.Equal([1L, 3L, 4L], Ids(ErsSessions.Ticked(later, unticked, live: null)));
        Assert.Equal([1L, 3L], Ids(ErsSessions.Ticked(later, unticked, live: 4)));
        Assert.Empty(ErsSessions.Toggle(sessions[1], later, unticked, live: null));
    }

    [Fact]
    public void The_last_ticked_session_stays_ticked()
    {
        IReadOnlyList<TrackSession> sessions = [Session(1), Session(2), Session(3)];
        var unticked = ErsSessions.Toggle(sessions[0], sessions, [], live: 3);
        Assert.Equal(unticked, ErsSessions.Toggle(sessions[1], sessions, unticked, live: 3));
        Assert.Equal([2L], Ids(ErsSessions.Ticked(sessions, unticked, live: 3)));

        // The one being driven has no tick to take away.
        Assert.Equal(unticked, ErsSessions.Toggle(sessions[2], sessions, unticked, live: 3));
    }

    [Fact]
    public async Task A_tick_stays_through_saving_and_deleting()
    {
        var (store, race, _) = await OpenWeekendAsync("ticks.duckdb");
        await using var _store = store;
        var analysis = new SessionAnalysisService(store);
        var hub = new TrackHubService(store, analysis);
        async Task<TrackSession> RaceAsync() => (await hub.SessionsAsync(Format, Monza)).Single(s => s.SessionType == race.SessionType);

        var unsaved = ErsSessions.Key(await RaceAsync());
        await hub.SaveAsync([await RaceAsync()]);
        Assert.True((await RaceAsync()) is { IsSaved: true, HasRecording: true });
        Assert.Equal(unsaved, ErsSessions.Key(await RaceAsync()));

        await store.DeleteRecordingAsync(race.Id, Ct);
        Assert.False((await RaceAsync()).HasRecording);
        Assert.Equal(unsaved, ErsSessions.Key(await RaceAsync()));
    }

    [Fact]
    public void With_every_ticked_session_gone_all_that_is_left_counts()
    {
        IReadOnlyList<TrackSession> sessions = [Session(1), Session(2), Session(3)];
        string[] unticked = [ErsSessions.Key(sessions[0]), ErsSessions.Key(sessions[1])];
        Assert.Equal([3L], Ids(ErsSessions.Ticked(sessions, unticked, live: null)));

        IReadOnlyList<TrackSession> left = [sessions[0], sessions[1]];
        Assert.Equal(left, ErsSessions.Ticked(left, unticked, live: null));

        // They are all shown ticked then, so a click unticks.
        Assert.Equal([ErsSessions.Key(left[0])], ErsSessions.Toggle(left[0], left, unticked, live: null));
        Assert.Empty(ErsSessions.Ticked([], unticked, live: null));
    }

    [Fact]
    public void Sessions_picked_before_stay_ticked_and_the_others_start_unticked()
    {
        IReadOnlyList<TrackSession> sessions = [Session(1), Session(2), Session(3), Session(4)];
        var unticked = ErsSessions.CarryOver([1, 3, 99], sessions, live: 4);
        Assert.Equal([ErsSessions.Key(sessions[1])], unticked);
        Assert.Equal([1L, 3L], Ids(ErsSessions.Ticked(sessions, unticked, live: 4)));
    }

    [Fact]
    public void A_pick_with_nothing_left_of_it_unticks_nothing()
    {
        IReadOnlyList<TrackSession> sessions = [Session(1), Session(2)];
        Assert.Empty(ErsSessions.CarryOver([98, 99], sessions, live: null));
        Assert.Empty(ErsSessions.CarryOver([2], sessions, live: 2));
        Assert.Empty(ErsSessions.CarryOver([], sessions, live: null));
    }

    [Fact]
    public async Task The_plan_takes_the_ticked_sessions_laps_then_the_one_being_driven()
    {
        var (store, race, practice) = await OpenWeekendAsync("plan.duckdb");
        await using var _store = store;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        var sessions = await hub.SessionsAsync(Format, Monza);
        var model = await hub.BuildErsModelAsync(Format, Monza, sessions);
        var both = await hub.PlanLapsAsync(model, sessions);
        var (first, second) = (sessions.Single(s => s.Recording!.Id == race.Id), sessions.Single(s => s.Recording!.Id == practice.Id));

        var all = await hub.ErsPlanLapsAsync(model, sessions, [], live: null);
        Assert.Equal((ErsLapsFrom.Ticked, 2, both.Laps!.RaceLaps), (all.From, all.Sessions, all.Laps!.RaceLaps));

        // While another is driven, the ticked ones still count; the one driven is not in them.
        var driving = await hub.ErsPlanLapsAsync(model, sessions, [], live: practice.Id);
        var alone = (await hub.PlanLapsAsync(model, [first])).Laps!;
        Assert.True(alone.RaceLaps >= ErsSessions.MinLaps);
        Assert.Equal((ErsLapsFrom.Ticked, 1, alone.RaceLaps), (driving.From, driving.Sessions, driving.Laps!.RaceLaps));

        // Too few ticked laps: the one driven, on its own laps.
        var few = await FewLapsAsync(hub, model, first);
        var driven = await hub.ErsPlanLapsAsync(model, [few, second], [], live: practice.Id);
        var own = (await hub.PlanLapsAsync(model, [second])).Laps!;
        Assert.Equal((ErsLapsFrom.Driven, 1, own.RaceLaps, own.RaceLaps), (driven.From, driven.Sessions, driven.Laps!.RaceLaps, driven.DrivenLaps));

        // Few everywhere: the ticked ones, or the one driven when no other has a lap.
        var fewTicked = await hub.ErsPlanLapsAsync(model, [few], [], live: practice.Id);
        Assert.Equal((ErsLapsFrom.FewTicked, 1, 1), (fewTicked.From, fewTicked.Sessions, fewTicked.Laps!.RaceLaps));
    }

    [Fact]
    public async Task With_no_lap_to_plan_on_there_is_a_reason()
    {
        var (store, race, _) = await OpenWeekendAsync("none.duckdb");
        await using var _store = store;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        var sessions = await hub.SessionsAsync(Format, Monza);
        var model = await hub.BuildErsModelAsync(Format, Monza, sessions);

        // Being driven, two laps in: one of them typical.
        var started = await RecordAsync(store, 5, stopAt: TimeSpan.FromSeconds(2 * 86 + 30));
        var driven = new TrackSession(started, null, 0);
        var few = await hub.ErsPlanLapsAsync(model, [driven], [], live: started.Id);
        Assert.Equal((ErsLapsFrom.FewDriven, 1, few.DrivenLaps), (few.From, few.Sessions, few.Laps!.RaceLaps));
        Assert.InRange(few.DrivenLaps, 1, ErsSessions.MinLaps - 1);

        var none = await hub.ErsPlanLapsAsync(model, [], [], live: null);
        Assert.Equal((ErsLapsFrom.None, null, 0, 0), (none.From, none.Laps, none.Sessions, none.DrivenLaps));
        Assert.NotEmpty(none.Unavailable);

        var noModel = await hub.ErsPlanLapsAsync(await hub.BuildErsModelAsync(Format, Monza, []), sessions, [], live: race.Id);
        Assert.Equal((ErsLapsFrom.None, null), (noModel.From, noModel.Laps));
        Assert.NotEmpty(noModel.Unavailable);
    }

    [Fact]
    public async Task A_session_saved_while_it_is_driven_counts_with_the_laps_it_has_now()
    {
        var (store, race, _) = await OpenWeekendAsync("driven.duckdb");
        await using var _store = store;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        var session = (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == race.Id);
        var model = await hub.BuildErsModelAsync(Format, Monza);

        // Its copy was saved with one typical lap.
        var early = await FewLapsAsync(hub, model, session);
        var plan = await hub.ErsPlanLapsAsync(model, [early], [], live: race.Id);
        var now = (await hub.PlanLapsAsync(model, [session])).Laps!;
        Assert.Equal((ErsLapsFrom.Driven, now.RaceLaps), (plan.From, plan.Laps!.RaceLaps));
        Assert.True(now.RaceLaps > 1);
    }

    /// <summary>The session with a hub copy that kept one typical lap.</summary>
    private static async Task<TrackSession> FewLapsAsync(TrackHubService hub, ErsCarModel model, TrackSession session)
    {
        await hub.SaveAsync([session]);
        var saved = (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording?.Id == session.Recording!.Id);
        var few = saved with { Saved = saved.Saved! with { Energy = saved.Saved.Energy with { Typical = saved.Saved.Energy.Typical! with { LapCount = 1 } } } };
        Assert.Equal(1, (await hub.PlanLapsAsync(model, [few])).Laps!.RaceLaps);
        return few;
    }

    private static TrackSession Session(long id) =>
        new(new RecordingInfo(id, $"{100 + id}", "", Monza, "Monza", 15, Format, DateTimeOffset.UnixEpoch.AddDays(id), DateTimeOffset.UnixEpoch.AddDays(id + 1)), null, 0);

    private static IEnumerable<long> Ids(IEnumerable<TrackSession> sessions) => sessions.Select(s => s.Recording!.Id);
}
