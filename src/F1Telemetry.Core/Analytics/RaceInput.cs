using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>A recording's (or a track hub session's) classified laps, their fuel/wear aggregates and its analysis.</summary>
public sealed record RaceInput(RecordingInfo Recording, IReadOnlyList<LapRecord> Laps, IReadOnlyList<LapAggregate> Aggregates, SessionAnalysis Analysis)
{
    /// <summary>The race length the session counts for (see <see cref="Protocol.Lookups.RaceLengths"/>); 0 when not known.</summary>
    public int RaceLength { get; init; }
}
