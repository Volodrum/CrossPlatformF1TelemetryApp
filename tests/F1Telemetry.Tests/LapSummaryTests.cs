using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Recording;

namespace F1Telemetry.Tests;

/// <summary>Every recording's lap count and best lap in one query: the same laps the lap list times.</summary>
public sealed class LapSummaryTests : HubTestBase
{
    [Fact]
    public async Task Lap_summaries_count_the_laps_the_lap_list_times()
    {
        await using var store = await OpenAsync("laps.duckdb");
        var cutOff = await RecordAsync(store, 1, stopAt: TimeSpan.FromSeconds(5 * 86 + 40));
        var whole = await RecordAsync(store, 2);

        // A faster lap that doesn't count, and a lap time without any driving, as after a flashback.
        var laps = await store.GetLapsAsync(whole.Id, Ct);
        store.UpsertLap(whole.Id, laps[1] with { LapTimeMs = 60_000, IsValid = false });
        store.UpsertLap(whole.Id, laps[1] with { LapNumber = 40, LapTimeMs = 50_000 });
        await store.FlushAsync(Ct);

        var analysis = new SessionAnalysisService(store);
        var summaries = await store.GetLapSummariesAsync(Ct);
        Assert.Equal(6, (await analysis.GetClassifiedLapsAsync(cutOff, Ct)).Count);
        Assert.Equal(5, summaries[cutOff.Id].TimedLaps);
        foreach (var recording in new[] { cutOff, whole })
        {
            var timed = (await analysis.GetClassifiedLapsAsync(recording, Ct)).Where(l => l.HasTime).ToList();
            Assert.Equal(timed.Count, summaries[recording.Id].TimedLaps);
            Assert.Equal(timed.Where(l => l.IsValid).Min(l => l.LapTimeMs), summaries[recording.Id].BestLapMs);
            var result = SessionResult.Of(await analysis.GetClassifiedLapsAsync(recording, Ct));
            Assert.Equal(result, summaries[recording.Id].Result);
            Assert.True(result.Position > 0 && result.Tyres.Count == 2);
        }
    }
}
