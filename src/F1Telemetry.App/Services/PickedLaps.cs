using F1Telemetry.Core.Analytics;

namespace F1Telemetry.App.Services;

/// <summary>The laps picked to compare: the lap page and LAPS show the same ones. UI thread only.</summary>
public sealed class PickedLaps
{
    public LapPicks Picks
    {
        get;
        set
        {
            if (!field.Laps.SequenceEqual(value.Laps))
            {
                field = value;
                Changed?.Invoke();
            }
        }
    } = LapPicks.None;

    public event Action? Changed;
}
