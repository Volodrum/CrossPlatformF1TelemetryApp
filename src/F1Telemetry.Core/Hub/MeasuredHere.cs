using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Core.Hub;

/// <summary>What a session added to its track's data guide: the runs it completed or moved forward.</summary>
public static class MeasuredHere
{
    // Less than this is a figure that shifted a little, not a run driven.
    private const double Step = 0.01;

    /// <summary>The track's guides with the session against those without it: what is better with it, those now done first.</summary>
    public static IReadOnlyList<GuideItem> Of(TrackGuides with, TrackGuides without) =>
        [.. Moved(with.Strategy, without.Strategy).Concat(Moved(with.Energy, without.Energy)).OrderByDescending(i => i.State == GuideState.Done)];

    private static IEnumerable<GuideItem> Moved(DataGuide with, DataGuide without)
    {
        var before = without.Items.GroupBy(i => i.Title).ToDictionary(g => g.Key, g => g.First());
        return with.Items.Where(item => item.State != GuideState.Missing
            && (!before.TryGetValue(item.Title, out var was) || item.State > was.State
                || (item.State == was.State && item.State != GuideState.Done && item.Progress >= was.Progress + Step)));
    }
}
