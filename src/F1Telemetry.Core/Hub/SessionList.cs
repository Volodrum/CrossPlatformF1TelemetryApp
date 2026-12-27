using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Core.Hub;

/// <summary>A session of SESSION's list: a recording, a recording with its hub copy, or a hub copy whose recording was deleted.</summary>
/// <param name="TimedLaps">Timed laps of the recording; the copy's when it has none.</param>
/// <param name="BestLapMs">Its fastest valid lap; 0 when there is none.</param>
/// <param name="IsLive">Being recorded right now.</param>
public sealed record SessionEntry(RecordingInfo? Recording, HubSession? Saved, int TimedLaps, uint BestLapMs, bool IsLive)
{
    public SessionResult Result { get; init; } = SessionResult.None;

    /// <summary>Where it finished: a race or a qualifying, the others are about something else.</summary>
    public int? Position => SessionTypes.IsRace(Info.SessionType) || SessionTypes.IsQualifying(Info.SessionType) ? Result.Position : null;

    public HubStatus Status => SessionStatus.Of(Recording is not null, Saved?.Laps, TimedLaps, IsLive);

    /// <summary>The recording, else the hub copy as one (with a negative id, see <see cref="HubSession.AsRecording"/>).</summary>
    public RecordingInfo Info => Recording ?? Saved!.AsRecording();

    /// <summary>What it is known by: the same before and after its recording is deleted.</summary>
    public (long RecordingId, string SessionUid) Key => Recording is { } r ? (r.Id, r.SessionUid) : (Saved!.RecordingId, Saved.SessionUid);
}

/// <summary>A track's sessions in one game format; those without a track are together.</summary>
public sealed record SessionGroup(GameFormat Format, int TrackId, string TrackName, IReadOnlyList<SessionEntry> Entries);

public static class SessionList
{
    /// <summary>The sessions under their tracks: the track driven last first, the newest session of each first.</summary>
    public static IReadOnlyList<SessionGroup> GroupByTrack(IReadOnlyList<SessionEntry> entries) =>
    [
        .. entries.OrderByDescending(e => e.Info.StartTime)
            .GroupBy(e => (e.Info.Format, TrackId: Math.Max(e.Info.TrackId, -1)))
            .Select(g => new SessionGroup(g.Key.Format, g.Key.TrackId, g.Key.TrackId < 0 ? "Unknown" : g.First().Info.TrackName, [.. g])),
    ];

    /// <summary>Every session once, the newest first.</summary>
    /// <param name="laps">See <see cref="Recording.ITelemetryStore.GetLapSummariesAsync"/>.</param>
    /// <param name="live">The recording running now.</param>
    public static IReadOnlyList<SessionEntry> Of(IReadOnlyList<RecordingInfo> recordings, IReadOnlyList<HubSession> saved,
        IReadOnlyDictionary<long, LapSummary> laps, long? live)
    {
        // A recording id can come back after its recording was deleted: the game's session has to match as well.
        var copies = new Dictionary<(long, string), HubSession>();
        foreach (var session in saved)
        {
            copies[(session.RecordingId, session.SessionUid)] = session;
        }

        var entries = new List<SessionEntry>();
        foreach (var recording in recordings)
        {
            copies.Remove((recording.Id, recording.SessionUid), out var copy);
            var summary = laps.GetValueOrDefault(recording.Id);
            entries.Add(new SessionEntry(recording, copy, summary?.TimedLaps ?? 0, summary?.BestLapMs ?? 0, recording.Id == live) { Result = summary?.Result ?? SessionResult.None });
        }

        entries.AddRange(copies.Values.Select(copy => new SessionEntry(null, copy, copy.Laps, copy.BestLapMs, false) { Result = SessionResult.Of(copy.Strategy.Laps) }));
        return [.. entries.OrderByDescending(e => e.Info.StartTime)];
    }
}
