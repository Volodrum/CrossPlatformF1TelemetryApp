using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Setups;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.Core.Hub;

/// <summary>
/// What the strategy planner learns from a session, kept small: its classified laps, their fuel and wear, and the wear
/// at the end. The stint analysis is run on them again when the hub is read, so the hub's strategy is fitted from the
/// same laps as the recording's was.
/// </summary>
public sealed record HubStrategyData(IReadOnlyList<LapRecord> Laps, IReadOnlyList<LapAggregate> Aggregates, WheelValues LatestWear);

/// <summary>What the energy planner learns from a session: the car model's sums, its typical lap and its fastest lap.</summary>
/// <param name="Model">The session's part of the ERS car model; null when it recorded no ERS data.</param>
/// <param name="Typical">The session's typical laps averaged (the race plan's lap); null when none could be profiled.</param>
/// <param name="Fastest">The session's fastest lap (the qualifying plan's lap); null when none could be profiled.</param>
public sealed record HubEnergyData(ErsModelStats? Model, LapProfileData? Typical, LapProfileData? Fastest, int FastestLapNumber, uint FastestLapMs);

/// <summary>
/// A session saved to the track hub: what the strategy, energy and setup views learned from it, which outlives its
/// recording. A session is identified by its recording and game session; saving it again replaces it.
/// </summary>
/// <param name="Id">The hub's id for it (not a recording id).</param>
/// <param name="RecordingId">The recording it was saved from; the recording may since have been deleted.</param>
/// <param name="RaceLength">
/// The race length it counts for (see <see cref="RaceLengths"/>); 0 when not known, <see cref="RaceLengths.Any"/> when any
/// length was picked. The views read <see cref="TrackSession.RaceLength"/>.
/// </param>
/// <param name="Laps">Timed laps in the session.</param>
/// <param name="BestLapMs">Its fastest valid lap; 0 when there is none.</param>
/// <param name="SetupRuns">Where it drove which setups, kept for the setup library.</param>
public sealed record HubSession(
    long Id,
    GameFormat Format,
    int TrackId,
    string TrackName,
    string SessionUid,
    long RecordingId,
    int SessionType,
    int RaceLength,
    DateTimeOffset StartTime,
    DateTimeOffset SavedAt,
    int Laps,
    uint BestLapMs,
    HubStrategyData Strategy,
    HubEnergyData Energy,
    IReadOnlyList<SetupRun> SetupRuns)
{
    /// <summary>Whether this is the saved copy of <paramref name="recording"/>.</summary>
    /// <summary>The game's weekend link identifier of the session (see <see cref="RecordingInfo.WeekendId"/>); 0 when not known.</summary>
    public long WeekendId { get; init; }

    public bool IsOf(RecordingInfo recording) => RecordingId == recording.Id && SessionUid == recording.SessionUid;

    /// <summary>
    /// The session as a recording for the analyses, with the negative of its hub id (never a recording's id) and the
    /// race length it counts for.
    /// </summary>
    public RecordingInfo AsRecording() =>
        new(-Id, SessionUid, $"Saved in the hub {SavedAt.LocalDateTime:d MMM yyyy}", TrackId, TrackName, SessionType, Format, StartTime, StartTime)
        {
            SessionLength = RaceLength == RaceLengths.Any ? RaceLengths.Unknown : RaceLength,
            WeekendId = WeekendId,
        };
}

/// <summary>The laps the ERS planner is given from a track's sessions: their typical laps averaged, and the fastest lap.</summary>
/// <param name="RaceLaps">How many typical laps <paramref name="Race"/> averages.</param>
public sealed record HubPlanLaps(LapProfile Race, int RaceLaps, string RaceBasis, LapProfile Qualifying, string QualifyingBasis);

/// <summary>
/// A session at a track for the strategy and energy views: a recording not saved to the hub, a recording and its hub
/// copy, or a hub session whose recording was deleted.
/// </summary>
/// <param name="RaceLength">
/// The race length it counts for: the hub copy's or the one picked, else inferred (see <see cref="TrackHub.RaceLengthOf"/>);
/// 0 for any length and when not known.
/// </param>
public sealed record TrackSession(RecordingInfo? Recording, HubSession? Saved, int RaceLength)
{
    public bool IsSaved => Saved is not null;

    public bool HasRecording => Recording is not null;

    public int SessionType => Recording?.SessionType ?? Saved!.SessionType;

    public DateTimeOffset StartTime => Recording?.StartTime ?? Saved!.StartTime;

    /// <summary>What the analyses know it by: the hub copy when there is one (see <see cref="HubSession.AsRecording"/>).</summary>
    public RecordingInfo Info => Saved?.AsRecording() ?? Recording!;

    /// <summary>The same session, read at another time: the same recording or the same hub copy.</summary>
    public bool IsSameAs(TrackSession other) =>
        (Recording is not null && Recording.Id == other.Recording?.Id) || (Saved is not null && Saved.Id == other.Saved?.Id);
}

/// <summary>A track with a session saved to the hub or a recording.</summary>
/// <param name="Sessions">How many sessions it has: a recording and its hub copy are one.</param>
/// <param name="LastDriven">When the latest of them started.</param>
public sealed record HubTrack(GameFormat Format, int TrackId, string Name, int Sessions, DateTimeOffset LastDriven);

/// <summary>What is measured at a track and what is left to drive: the race strategy's guide and the energy plan's.</summary>
public sealed record TrackGuides(DataGuide Strategy, DataGuide Energy)
{
    public int Done => Strategy.Done + Energy.Done;

    public int Total => Strategy.Total + Energy.Total;

    public int Left => Total - Done;
}

/// <summary>Rules the track hub shares between its views.</summary>
public static class TrackHub
{
    /// <summary>A practice or qualifying session counts for a race at the track recorded within this long of it.</summary>
    public static readonly TimeSpan WeekendWindow = TimeSpan.FromHours(12);

    /// <summary>The race length most of these sessions count for, the longer of two as common; 0 when none is known.</summary>
    public static int MostCommonLength(IEnumerable<TrackSession> sessions) =>
        sessions.Where(s => RaceLengths.IsKnown(s.RaceLength)).GroupBy(s => s.RaceLength)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).Select(g => g.Key).FirstOrDefault();

    /// <summary>
    /// The race length a recording counts for: a race's own; for practice and qualifying (which the game sends no race
    /// length in: <c>m_sessionLength</c> is 0 there), that of the race of the same weekend, since the game scales wear to
    /// the race. The weekend is the game's weekend link identifier when both sessions have one (it is kept across saves,
    /// so a weekend driven over several days still matches); otherwise the nearest race at the same track and format
    /// within <see cref="WeekendWindow"/>. 0 when not known.
    /// </summary>
    /// <param name="atTrack">Recordings and hub sessions (<see cref="HubSession.AsRecording"/>) to look for the race in.</param>
    public static int RaceLengthOf(RecordingInfo recording, IEnumerable<RecordingInfo> atTrack)
    {
        if (SessionTypes.IsRace(recording.SessionType))
        {
            return RaceLengths.IsKnown(recording.CountsForLength) ? recording.CountsForLength : RaceLengths.Unknown;
        }

        var races = atTrack
            .Where(r => r.Id != recording.Id && r.Format == recording.Format && r.TrackId == recording.TrackId
                        && SessionTypes.IsRace(r.SessionType) && RaceLengths.IsKnown(r.CountsForLength))
            .Select(r => (Race: r, Gap: (r.StartTime - recording.StartTime).Duration()))
            .ToList();
        var sameWeekend = recording.WeekendId != 0
            ? races.Where(r => r.Race.WeekendId == recording.WeekendId).OrderBy(r => r.Gap).Select(r => r.Race).FirstOrDefault()
            : null;
        var race = sameWeekend ?? races
            .Where(r => r.Gap <= WeekendWindow && (recording.WeekendId == 0 || r.Race.WeekendId == 0))
            .OrderBy(r => r.Gap)
            .Select(r => r.Race)
            .FirstOrDefault();
        return race?.CountsForLength ?? RaceLengths.Unknown;
    }
}
