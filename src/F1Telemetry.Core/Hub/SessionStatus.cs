namespace F1Telemetry.Core.Hub;

/// <summary>What the hub has of a session.</summary>
public enum HubStatus
{
    /// <summary>Being recorded, and not in the hub.</summary>
    Recording,

    NotSaved,

    /// <summary>In the hub, but the recording has laps the hub copy doesn't.</summary>
    Changed,

    Saved,

    /// <summary>In the hub, its recording deleted.</summary>
    HubOnly,
}

/// <summary>A session's <see cref="HubStatus"/>, the same in every list, and the texts that follow from it.</summary>
public static class SessionStatus
{
    /// <param name="savedLaps">Laps of the hub copy; null when there is none.</param>
    /// <param name="lapsNow">Timed laps of the recording.</param>
    /// <param name="isLive">It is the recording running now (a missing end time is not enough: a crash leaves one too).</param>
    public static HubStatus Of(bool hasRecording, int? savedLaps, int lapsNow, bool isLive) => (hasRecording, savedLaps) switch
    {
        (false, _) => HubStatus.HubOnly,
        (_, { } saved) => saved == lapsNow ? HubStatus.Saved : HubStatus.Changed,
        _ => isLive ? HubStatus.Recording : HubStatus.NotSaved,
    };

    /// <summary>What deleting a session's recording loses, for the question before it.</summary>
    /// <param name="lapsNow">Timed laps of the recording.</param>
    /// <param name="savedLaps">Laps of its hub copy; 0 when there is none.</param>
    public static string DeleteWarning(HubStatus status, int lapsNow, int savedLaps)
    {
        var kept = $"The hub keeps the {Laps(savedLaps)} it was saved with.";
        return status switch
        {
            HubStatus.Saved => "Telemetry and raw captures go. The hub keeps its laps, setups and what the plans use.",
            HubStatus.Changed => (lapsNow - savedLaps) switch
            {
                <= 0 => kept, // a flashback after it was saved
                1 => $"{kept} The 1 lap since then goes.",
                var since => $"{kept} The {since} laps since then go.",
            },
            _ when lapsNow == 0 => "Not in the hub, and it has no timed lap: the plans lose nothing.",
            _ => $"Not in the hub: the plans lose its {Laps(lapsNow)}, and its runs leave the setup library.",
        };
    }

    /// <summary>"1 lap", "12 laps".</summary>
    public static string Laps(int laps) => laps == 1 ? "1 lap" : $"{laps} laps";

    /// <summary>The status bar's line when a recording ends.</summary>
    public static string Finished(long recordingId, HubStatus status, int laps) =>
        $"Recording #{recordingId} finished · {Laps(laps)} · " + status switch
        {
            HubStatus.Saved or HubStatus.HubOnly => "saved to the hub",
            HubStatus.Changed => "has laps the hub doesn't",
            _ => "not saved to the hub",
        };
}
