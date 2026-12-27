using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Packets;

namespace F1Telemetry.Core.Models;

public enum LapType
{
    Regular,
    Pit,
    SafetyCar,
    VirtualSafetyCar,

    /// <summary>
    /// A lap the race was stopped on or restarted from: the field goes to the pit lane, tyres can be changed for free and
    /// the race restarts from the grid. Not a pit stop, and never a clean lap.
    /// </summary>
    RedFlag,
}

/// <summary>The strongest safety car out at any point of a lap.</summary>
public enum Neutralisation
{
    None,
    VirtualSafetyCar,
    SafetyCar,
}

/// <summary>Summary of one lap: timing from the session-history packet plus engine-derived context.</summary>
public sealed record LapRecord
{
    public required int LapNumber { get; init; }
    public uint LapTimeMs { get; init; }
    public uint Sector1Ms { get; init; }
    public uint Sector2Ms { get; init; }
    public uint Sector3Ms { get; init; }
    public bool IsValid { get; init; } = true;
    public bool IsBestLap { get; init; }
    public bool IsBestSector1 { get; init; }
    public bool IsBestSector2 { get; init; }
    public bool IsBestSector3 { get; init; }

    /// <summary>Visual compound name (Soft/Medium/Hard/Inter/Wet/Unknown).</summary>
    public string Compound { get; init; } = "Unknown";

    public string ActualCompound { get; init; } = "Unknown";

    /// <summary>0-based tyre stint index from the game's stint history, or -1 when unknown.</summary>
    public int StintIndex { get; init; } = -1;

    public int? CarPosition { get; init; }
    public LapType LapType { get; init; } = LapType.Regular;

    /// <summary>
    /// The safety car out on this lap, whatever else the lap was: unlike <see cref="LapType"/>, a pit stop under a safety
    /// car keeps it.
    /// </summary>
    public Neutralisation Neutralisation { get; init; }

    /// <summary>Time in the pit lane (entry to exit) of a visit that started on this lap; 0 = none or not recorded.</summary>
    public uint PitLaneTimeMs { get; init; }

    /// <summary>Time stationary in the box during that visit; 0 = none or not recorded.</summary>
    public uint PitStopTimeMs { get; init; }

    public bool HasTime => LapTimeMs > 0;
}

public sealed record RecordingInfo(
    long Id,
    string SessionUid,
    string Description,
    int TrackId,
    string TrackName,
    int SessionType,
    GameFormat Format,
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime)
{
    /// <summary>The game's session length setting (see <see cref="Protocol.Lookups.RaceLengths"/>); 0 when not recorded.</summary>
    public int SessionLength { get; init; }

    /// <summary>The race length picked for it by hand: 0 when none was, <see cref="Protocol.Lookups.RaceLengths.Any"/> for any length.</summary>
    public int PickedRaceLength { get; init; }

    /// <summary>The race length a race counts for: the one picked, else the game's; 0 for any length or when not known.</summary>
    public int CountsForLength => PickedRaceLength switch
    {
        Protocol.Lookups.RaceLengths.Unknown => SessionLength,
        Protocol.Lookups.RaceLengths.Any => Protocol.Lookups.RaceLengths.Unknown,
        var picked => picked,
    };

    /// <summary>The game's weekend link identifier (session packet <c>m_weekendLinkIdentifier</c>, kept across saves); 0 when not recorded.</summary>
    public long WeekendId { get; init; }
}

/// <summary>A recording's laps in short.</summary>
/// <param name="TimedLaps">Laps driven and timed.</param>
/// <param name="BestLapMs">The fastest valid one; 0 when there is none.</param>
public sealed record LapSummary(int TimedLaps, uint BestLapMs)
{
    public Analytics.SessionResult Result { get; init; } = Analytics.SessionResult.None;
}

/// <summary>Weather (see <see cref="Protocol.Lookups.WeatherTypes"/>) and temperatures in °C.</summary>
public readonly record struct SessionConditions(byte Weather, sbyte TrackTemperature, sbyte AirTemperature);

/// <summary>
/// The setup the player drove from a point in the session on.
/// </summary>
/// <param name="LapNumber">Lap the car was on when the setup arrived; 0 before the first lap (garage, formation).</param>
/// <param name="Conditions">Weather and temperatures when it arrived; null if the session packet hadn't come yet.</param>
public sealed record SetupChange(int LapNumber, double SessionTime, CarSetup Setup, SessionConditions? Conditions = null);

/// <summary>
/// The player's tyre sets (packet 12) from a point in the session on: the weekend allocation with each set's wear and
/// whether it can still be used.
/// </summary>
/// <param name="LapNumber">Lap the car was on when the sets arrived; 0 before the first lap.</param>
/// <param name="FittedIndex">Index into <paramref name="Sets"/> of the set on the car.</param>
public sealed record TyreSetsChange(int LapNumber, double SessionTime, IReadOnlyList<TyreSet> Sets, int FittedIndex)
{
    public TyreSet? Fitted => FittedIndex >= 0 && FittedIndex < Sets.Count ? Sets[FittedIndex] : null;

    /// <summary>
    /// Whether two snapshots hold the same sets. The lap deltas are left out: they are against the fitted set and move
    /// with it, not with the sets.
    /// </summary>
    public bool SameSets(TyreSetsChange other) =>
        FittedIndex == other.FittedIndex && Sets.Count == other.Sets.Count
        && Sets.Zip(other.Sets).All(p => p.First with { LapDeltaMs = 0 } == p.Second with { LapDeltaMs = 0 });
}

public sealed record NewRecording(
    string SessionUid,
    string Description,
    int TrackId,
    string TrackName,
    int SessionType,
    GameFormat Format,
    int SessionLength = 0,
    long WeekendId = 0);

/// <summary>Per-lap min/max of fuel and wear, used to derive consumption rates after the fact.</summary>
public sealed record LapAggregate(
    int LapNumber,
    double MinFuel,
    double MaxFuel,
    double MinWearFl,
    double MaxWearFl,
    double MinWearFr,
    double MaxWearFr,
    double MinWearRl,
    double MaxWearRl,
    double MinWearRr,
    double MaxWearRr);

public readonly record struct PositionPoint(double SessionTime, int Position, int LapNumber);

public readonly record struct WheelValues(double Fl, double Fr, double Rl, double Rr)
{
    public double Average => (Fl + Fr + Rl + Rr) / 4.0;

    public double this[int index] => index switch { 0 => Fl, 1 => Fr, 2 => Rl, 3 => Rr, _ => throw new ArgumentOutOfRangeException(nameof(index)) };

    public static readonly string[] Names = ["Front Left", "Front Right", "Rear Left", "Rear Right"];
    public static readonly string[] ShortNames = ["FL", "FR", "RL", "RR"];
}
