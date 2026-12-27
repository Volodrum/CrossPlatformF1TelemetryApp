using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Packets;
using F1Telemetry.Core.Setups;

namespace F1Telemetry.Core.Recording;

/// <summary>
/// Persistence port. Write methods are non-blocking (enqueue onto a single background writer, preserving
/// order) so they can be called from the 60 Hz ingest thread; reads are asynchronous.
/// </summary>
public interface ITelemetryStore : IAsyncDisposable
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// A write failed and what it carried is lost (the store carries on with the next one). Raised on the writer thread.
    /// </summary>
    event Action<Exception>? WriteFailed;

    /// <summary>Allocates an id synchronously and enqueues the insert.</summary>
    long BeginRecording(NewRecording recording);

    void EndRecording(long recordingId);

    void UpdateRecording(long recordingId, string? sessionUid = null, int? trackId = null, string? trackName = null, int? sessionType = null,
        DateTimeOffset? startTime = null, DateTimeOffset? endTime = null, GameFormat? format = null, int? sessionLength = null, long? weekendId = null);

    void AppendSample(TelemetrySample sample);

    void UpsertLap(long recordingId, LapRecord lap);

    /// <summary>
    /// <paramref name="lapNumber"/> really starts at <paramref name="sessionTime"/>: its samples from before then move to
    /// lap 0, driving that belongs to no lap (see <see cref="LapRestarts"/>).
    /// </summary>
    void RestartLap(long recordingId, int lapNumber, double sessionTime);

    /// <summary>
    /// A flashback took the session back to <paramref name="sessionTime"/> on <paramref name="lapNumber"/>: the samples
    /// stored from then on, and the summaries of later laps, belong to driving the game has undone.
    /// </summary>
    void DiscardFrom(long recordingId, double sessionTime, int lapNumber);

    /// <summary>Records that the player drove <paramref name="setup"/> from its lap and session time on.</summary>
    void AppendSetup(long recordingId, SetupChange setup);

    /// <summary>Records the player's tyre sets from their lap and session time on.</summary>
    void AppendTyreSets(long recordingId, TyreSetsChange sets);

    /// <summary>Completes once every write enqueued so far is durable.</summary>
    Task FlushAsync(CancellationToken cancellationToken = default);

    Task DeleteRecordingAsync(long recordingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecordingInfo>> GetRecordingsAsync(CancellationToken cancellationToken = default);

    Task<RecordingInfo?> GetRecordingAsync(long recordingId, CancellationToken cancellationToken = default);

    /// <summary>Laps that have telemetry and/or a summary, ascending, with stored (unclassified) lap types.</summary>
    Task<IReadOnlyList<LapRecord>> GetLapsAsync(long recordingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TelemetrySample>> GetLapSamplesAsync(long recordingId, int lapNumber, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every sample of a recording in session-time order, with only lap, time, distance, speed, pedals and the energy
    /// fields (battery, deploy mode, per-lap harvest and deploy counters, harvest limit, MGU-K power) filled in.
    /// </summary>
    Task<IReadOnlyList<TelemetrySample>> GetEnergySamplesAsync(long recordingId, CancellationToken cancellationToken = default);

    /// <summary>Every sample of every recording at a track in one game format, for the ERS car model; by recording, then time.</summary>
    Task<IReadOnlyList<ModelSample>> GetModelSamplesAsync(GameFormat format, int trackId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LapAggregate>> GetLapAggregatesAsync(long recordingId, CancellationToken cancellationToken = default);

    Task<WheelValues> GetLatestWearAsync(long recordingId, CancellationToken cancellationToken = default);

    /// <summary>Every recording's <see cref="LapSummary"/>, by recording id; recordings without a timed lap are left out.</summary>
    Task<IReadOnlyDictionary<long, LapSummary>> GetLapSummariesAsync(CancellationToken cancellationToken = default);

    /// <summary>The setups driven in a recording, in the order they arrived.</summary>
    Task<IReadOnlyList<SetupChange>> GetSetupsAsync(long recordingId, CancellationToken cancellationToken = default);

    /// <summary>The player's tyre sets in a recording, each snapshot in the order it arrived.</summary>
    Task<IReadOnlyList<TyreSetsChange>> GetTyreSetsAsync(long recordingId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The setup library, after adding every setup driven in a recording that it doesn't have yet (one entry per track,
    /// game format and setup, fuel load aside; setups loaded in the garage but never driven are left out).
    /// </summary>
    Task<IReadOnlyList<SetupEntry>> GetSetupLibraryAsync(CancellationToken cancellationToken = default);

    /// <summary>Where each library setup was driven, newest recording first.</summary>
    Task<IReadOnlyList<SetupRun>> GetSetupRunsAsync(CancellationToken cancellationToken = default);

    /// <summary>Renames (an empty name goes back to the automatic one), annotates, stars or removes a library setup.</summary>
    void UpdateSetup(long setupId, string? name = null, string? notes = null, bool? favourite = null, bool? removed = null);

    /// <summary>Adds setups from a file to the library; ones it already has (removed ones come back) aren't added twice.</summary>
    Task<SetupImportResult> ImportSetupsAsync(IReadOnlyList<NewSetup> setups, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds <paramref name="setup"/> to the library at the starting setup's track (one already there is used, a removed
    /// one comes back) and links the two as a test. Starting the same test again renews its date and positions.
    /// </summary>
    /// <exception cref="ArgumentException">The starting setup isn't in the library, or the two are the same setup.</exception>
    Task<SetupTest> StartSetupTestAsync(long startSetupId, CarSetup setup, TunePositions positions, CancellationToken cancellationToken = default);

    /// <summary>The tests whose two setups are both still in the library, last started first.</summary>
    Task<IReadOnlyList<SetupTest>> GetSetupTestsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PositionPoint>> GetPositionHistoryAsync(long recordingId, int maxPoints = 500, CancellationToken cancellationToken = default);

    /// <summary>Sessions saved to the track hub, oldest first; only those at one track and game format when both are given.</summary>
    Task<IReadOnlyList<HubSession>> GetHubSessionsAsync(GameFormat? format = null, int? trackId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves sessions to the track hub, each replacing what was saved before from the same recording (same recording and
    /// game session). Their <see cref="HubSession.Id"/> is ignored; the ids given are returned in order.
    /// </summary>
    Task<IReadOnlyList<long>> SaveHubSessionsAsync(IReadOnlyList<HubSession> sessions, CancellationToken cancellationToken = default);

    /// <summary>Takes sessions out of the track hub. Their recordings, where there still are any, are left alone.</summary>
    Task RemoveHubSessionsAsync(IReadOnlyList<long> hubIds, CancellationToken cancellationToken = default);

    /// <summary>Keeps the race length picked for a recording (see <see cref="RecordingInfo.PickedRaceLength"/>).</summary>
    Task SetPickedRaceLengthAsync(long recordingId, int raceLength, CancellationToken cancellationToken = default);

    /// <summary>Sets the race length a hub session counts for (see <see cref="Protocol.Lookups.RaceLengths"/>).</summary>
    Task SetHubRaceLengthAsync(long hubId, int raceLength, CancellationToken cancellationToken = default);

    /// <summary>Sets the session type of a hub session (see <see cref="Protocol.Lookups.SessionTypes"/>).</summary>
    Task SetHubSessionTypeAsync(long hubId, int sessionType, CancellationToken cancellationToken = default);
}
