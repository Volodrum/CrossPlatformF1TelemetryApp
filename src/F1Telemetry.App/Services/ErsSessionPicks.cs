using F1Telemetry.Core.Hub;
using F1Telemetry.Protocol;

namespace F1Telemetry.App.Services;

/// <summary>The ticks on the sessions the ERS plan is built on (see <see cref="ErsSessions"/>), kept in the settings. UI thread.</summary>
public sealed class ErsSessionPicks(SettingsService settings, TelemetryRuntime runtime)
{
    /// <summary>A tick changed at a track.</summary>
    public event Action<GameFormat, int>? Changed;

    /// <summary>What is unticked at a track. Sessions picked before there were ticks are carried over the first time.</summary>
    /// <param name="sessions">All the track's sessions.</param>
    public IReadOnlyCollection<string> Unticked(GameFormat format, int trackId, IReadOnlyList<TrackSession> sessions)
    {
        var key = AppSettings.EnergyPoolKey(format, trackId);
        if (settings.Current.EnergyPools.Remove(key, out var pool))
        {
            Keep(key, ErsSessions.CarryOver(pool, sessions, runtime.Recorder.ActiveRecordingId));
        }

        return settings.Current.ErsUnticked.GetValueOrDefault(key) ?? [];
    }

    /// <summary>Ticks or unticks a session. Nothing happens for the last ticked one.</summary>
    /// <param name="sessions">All the track's sessions.</param>
    public void Toggle(TrackSession session, IReadOnlyList<TrackSession> sessions)
    {
        var (format, trackId) = (session.Info.Format, session.Info.TrackId);
        var before = Unticked(format, trackId, sessions);
        var after = ErsSessions.Toggle(session, sessions, before, runtime.Recorder.ActiveRecordingId);
        if (after.ToHashSet().SetEquals(before))
        {
            return;
        }

        Keep(AppSettings.EnergyPoolKey(format, trackId), after);
        Changed?.Invoke(format, trackId);
    }

    private void Keep(string key, IReadOnlyList<string> unticked)
    {
        if (unticked.Count == 0)
        {
            settings.Current.ErsUnticked.Remove(key);
        }
        else
        {
            settings.Current.ErsUnticked[key] = [.. unticked];
        }

        settings.Save();
    }
}
