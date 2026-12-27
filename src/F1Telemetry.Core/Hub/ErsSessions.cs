using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Hub;

/// <summary>Where the ERS plan's laps are from (see <see cref="TrackHubService.ErsPlanLapsAsync"/>).</summary>
public enum ErsLapsFrom
{
    /// <summary>The ticked sessions.</summary>
    Ticked,

    /// <summary>The session being driven: the ticked ones have too few.</summary>
    Driven,

    /// <summary>The ticked sessions, with fewer than <see cref="ErsSessions.MinLaps"/> typical laps.</summary>
    FewTicked,

    /// <summary>The session being driven, with fewer than that: no ticked one has a lap.</summary>
    FewDriven,

    None,
}

/// <summary>The laps the ERS plan is built on, for the hub's ENERGY page and the overlay alike.</summary>
/// <param name="Sessions">How many sessions they are from.</param>
/// <param name="DrivenLaps">Typical laps of the session being driven, when it was looked at: the ticked ones had too few.</param>
/// <param name="Unavailable">Why there are none.</param>
public sealed record ErsPlanLaps(HubPlanLaps? Laps, ErsLapsFrom From, int Sessions, int DrivenLaps, string Unavailable);

/// <summary>
/// Which of a track's sessions the ERS plan is built on. Every finished one is, a new one too, until it is unticked: so
/// what is kept is what was unticked. The session being driven has no tick.
/// </summary>
public static class ErsSessions
{
    /// <summary>Typical laps the plan needs.</summary>
    public const int MinLaps = 3;

    /// <summary>What a session is known by, the same unsaved, saved and once its recording is deleted.</summary>
    public static string Key(TrackSession session) => session.Recording is { } recording
        ? $"{recording.Id}/{recording.SessionUid}"
        : $"{session.Saved!.RecordingId}/{session.Saved.SessionUid}";

    /// <summary>The finished sessions not unticked; all finished ones when that leaves none.</summary>
    /// <param name="live">The recording being made.</param>
    public static IReadOnlyList<TrackSession> Ticked(IReadOnlyList<TrackSession> sessions, IReadOnlyCollection<string> unticked, long? live)
    {
        var finished = Finished(sessions, live);
        var ticked = finished.Where(s => !unticked.Contains(Key(s))).ToList();
        return ticked.Count > 0 ? ticked : finished;
    }

    /// <summary>What is unticked after a click on a session's tick. The last ticked one stays so.</summary>
    public static IReadOnlyList<string> Toggle(TrackSession session, IReadOnlyList<TrackSession> sessions, IReadOnlyCollection<string> unticked, long? live)
    {
        var key = Key(session);
        var finished = Finished(sessions, live).Select(Key).ToList();
        var ticked = Ticked(sessions, unticked, live).Select(Key).ToHashSet();
        if (!finished.Contains(key) || (ticked.Contains(key) && ticked.Count == 1))
        {
            return [.. unticked];
        }

        if (!ticked.Remove(key))
        {
            ticked.Add(key);
        }

        return [.. finished.Where(k => !ticked.Contains(k))];
    }

    /// <summary>
    /// What is unticked for a pick made when sessions had to be added one by one: the finished sessions that were not in
    /// it, or none when nothing of the pick is left.
    /// </summary>
    /// <param name="pool">The recordings that were picked.</param>
    public static IReadOnlyList<string> CarryOver(IReadOnlyList<long> pool, IReadOnlyList<TrackSession> sessions, long? live)
    {
        var picked = Finished(sessions, live).ToLookup(s => pool.Contains(s.Recording?.Id ?? s.Saved!.RecordingId), Key);
        return picked[true].Any() ? [.. picked[false]] : [];
    }

    private static List<TrackSession> Finished(IReadOnlyList<TrackSession> sessions, long? live) =>
        [.. sessions.Where(s => s.Recording is not { } recording || recording.Id != live)];
}
