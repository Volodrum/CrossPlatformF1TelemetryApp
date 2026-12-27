using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Tests;

/// <summary>What a session added to its track's data guide.</summary>
public sealed class MeasuredHereTests : HubTestBase
{
    private static GuideItem Item(string title, GuideState state, double progress = 0) =>
        new(title, state, "", "", "", GuideSession.Practice, Progress: progress);

    private static TrackGuides Guides(GuideItem[] strategy, params GuideItem[] energy) => new(new DataGuide(strategy), new DataGuide(energy));

    private static string[] Titles(IEnumerable<GuideItem> items) => [.. items.Select(i => i.Title)];

    [Fact]
    public void A_run_finished_or_moved_forward_was_measured_here()
    {
        var with = Guides(
            [Item("moved", GuideState.Partial, 0.6), Item("finished", GuideState.Done, 1), Item("as before", GuideState.Partial, 0.5)],
            Item("known", GuideState.Done, 1), Item("begun", GuideState.Partial, 0.2));
        var without = Guides(
            [Item("moved", GuideState.Partial, 0.3), Item("finished", GuideState.Missing), Item("as before", GuideState.Partial, 0.495)],
            Item("known", GuideState.Done, 0.9), Item("begun", GuideState.Missing));

        Assert.Equal(["finished", "moved", "begun"], Titles(MeasuredHere.Of(with, without)));
    }

    [Fact]
    public void A_run_only_the_session_brought_up_counts()
    {
        var with = Guides([Item("part", GuideState.Partial, 0.3), Item("nothing yet", GuideState.Missing), Item("all", GuideState.Done, 1)]);

        Assert.Equal(["all", "part"], Titles(MeasuredHere.Of(with, Guides([]))));
    }

    [Fact]
    public async Task The_only_session_at_a_track_measured_all_there_is()
    {
        await using var store = await OpenAsync("only.duckdb");
        await RecordAsync(store, 1);
        var hub = new TrackHubService(store, new SessionAnalysisService(store));

        var measured = await hub.MeasuredByAsync((await hub.SessionsAsync(Format, Monza)).Single());

        var guides = await hub.GuidesAsync(Format, Monza);
        Assert.Equal(
            Titles(guides.Strategy.Items.Concat(guides.Energy.Items).Where(i => i.State != GuideState.Missing)).Order(),
            Titles(measured).Order());
        Assert.NotEmpty(measured);
    }

    [Fact]
    public async Task Both_guides_are_for_the_same_race_length()
    {
        await using var store = await OpenAsync("lengths.duckdb");
        await RecordAsync(store, 1);
        var longer = await RecordAsync(store, 2, laps: 9, length: RaceLengths.Long);
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        var sessions = await hub.SessionsAsync(Format, Monza);
        var others = sessions.Where(s => s.Recording!.Id != longer.Id).ToList();
        Assert.Equal((RaceLengths.Long, RaceLengths.Medium), (TrackHub.MostCommonLength(sessions), TrackHub.MostCommonLength(others)));

        var measured = await hub.MeasuredByAsync(sessions.Single(s => s.Recording!.Id == longer.Id));

        var with = await hub.GuidesAsync(Format, Monza, sessions, RaceLengths.Long);
        Assert.Equal(MeasuredHere.Of(with, await hub.GuidesAsync(Format, Monza, others, RaceLengths.Long)), measured);
        Assert.NotEmpty(measured);
    }

    [Fact]
    public async Task A_session_that_is_gone_measured_nothing()
    {
        var (store, race, _) = await OpenWeekendAsync("gone.duckdb");
        await using var _ = store;
        var hub = new TrackHubService(store, new SessionAnalysisService(store));
        var session = (await hub.SessionsAsync(Format, Monza)).Single(s => s.Recording!.Id == race.Id);
        await store.DeleteRecordingAsync(race.Id, Ct);

        Assert.Empty(await hub.MeasuredByAsync(session));
    }
}
