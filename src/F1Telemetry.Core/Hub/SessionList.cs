using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Hub;

/// <summary>A session of SESSION's list: a recording, a recording with its hub copy, or a hub copy whose recording was deleted.</summary>
/// <param name="TimedLaps">Timed laps of the recording; the copy's when it has none.</param>
/// <param name="BestLapMs">Its fastest valid lap; 0 when there is none.</param>
/// <param name="IsLive">Being recorded right now.</param>
public sealed record SessionEntry(RecordingInfo? Recording, HubSession? Saved, int TimedLaps, uint BestLapMs, bool IsLive)
{
    public HubStatus Status { get; } = SessionStatus.Of(Recording is not null, Saved?.Laps, TimedLaps, IsLive);

    /// <summary>The recording, else the hub copy as one (with a negative id, see <see cref="HubSession.AsRecording"/>).</summary>
    public RecordingInfo Info { get; } = Recording ?? Saved!.AsRecording();

    /// <summary>What it is known by: the same before and after its recording is deleted.</summary>
    public (long RecordingId, string SessionUid) Key => Recording is { } r ? (r.Id, r.SessionUid) : (Saved!.RecordingId, Saved.SessionUid);
}

public static class SessionList
{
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
            entries.Add(new SessionEntry(recording, copy, summary?.TimedLaps ?? 0, summary?.BestLapMs ?? 0, recording.Id == live));
        }

        entries.AddRange(copies.Values.Select(copy => new SessionEntry(null, copy, copy.Laps, copy.BestLapMs, false)));
        return [.. entries.OrderByDescending(e => e.Info.StartTime)];
    }
}
