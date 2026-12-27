using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Hub;
using F1Telemetry.Protocol;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

/// <summary>A <see cref="HubStatus"/> as it is shown: the same chip and words in the hub, the sessions list and on a session.</summary>
public static class HubStatusChip
{
    public static Chip Of(HubStatus status) => status switch
    {
        HubStatus.HubOnly => Chip.Outlined("HUB ONLY", Palette.Faster),
        HubStatus.Changed => Chip.Outlined("CHANGED", Palette.Slower),
        HubStatus.Saved => Chip.Filled("SAVED", Palette.Faster),
        HubStatus.Recording => Chip.Outlined("RECORDING", Palette.Info),
        _ => Chip.Outlined("NOT SAVED", Palette.Slower),
    };

    public static string Tip(HubStatus status) => status switch
    {
        HubStatus.HubOnly => "Kept in the hub only: the recording was deleted, and the plans use what was saved.",
        HubStatus.Changed => "The recording has laps the hub copy doesn't. Save it again to update the hub.",
        HubStatus.Saved => "In the hub: the plans use the saved copy. The recording can be deleted without losing anything the plans use.",
        _ => "Not in the hub: the plans use the recording while it exists. Save it to keep what it taught after deleting it.",
    };
}

/// <summary>The strip under an open session's title: what the hub has of it, and the ways into the hub.</summary>
public sealed partial class SessionStripViewModel : ObservableObject
{
    private readonly TelemetryRuntime _runtime;
    private readonly ILogger _log;
    private SessionEntry? _entry;

    // What the session measured is to be worked out once the strip is on screen, and which working out is the newest.
    private bool _due;
    private int _version;

    public SessionStripViewModel(TelemetryRuntime runtime, ILogger log)
    {
        (_runtime, _log) = (runtime, log);
        runtime.SessionsChanged += (format, trackId) => Dispatcher.UIThread.Post(() => OnSessionsChanged(format, trackId));
    }

    [ObservableProperty] public partial bool HasSession { get; private set; }

    [ObservableProperty] public partial Chip Status { get; private set; } = Chip.Empty;

    [ObservableProperty] public partial string StatusTip { get; private set; } = "";

    /// <summary>"MONZA IN THE HUB".</summary>
    [ObservableProperty] public partial string HubText { get; private set; } = "";

    /// <summary>The session's track is known, so the hub has a page for it.</summary>
    [ObservableProperty] public partial bool HasHub { get; private set; }

    [ObservableProperty] public partial string SaveText { get; private set; } = "";

    /// <summary>The hub hasn't got all its laps. Not while it is recorded: it would be out of date a lap later.</summary>
    [ObservableProperty] public partial bool CanSave { get; private set; }

    /// <summary>The data guide's runs the session completed or moved forward, all of them (see <see cref="MeasuredHere"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMeasured), nameof(FirstMeasured), nameof(SecondMeasured), nameof(HasSecondMeasured), nameof(MoreMeasured), nameof(HasMoreMeasured))]
    public partial IReadOnlyList<GuideItem> Measured { get; private set; } = [];

    public bool HasMeasured => Measured.Count > 0;

    public string FirstMeasured => Measured.Count > 0 ? Measured[0].Title : "";

    public string SecondMeasured => HasSecondMeasured ? Measured[1].Title : "";

    public bool HasSecondMeasured => Measured.Count > 1;

    /// <summary>"+3": how many more than the two named.</summary>
    public string MoreMeasured => $"+{Measured.Count - 2}";

    public bool HasMoreMeasured => Measured.Count > 2;

    [ObservableProperty] public partial bool IsMeasuring { get; private set; }

    /// <summary>The strip can be seen: only then is what the session measured worked out, which takes reading the whole track.</summary>
    public bool IsOnScreen
    {
        get;
        set
        {
            field = value;
            _ = MeasureAsync();
        }
    }

    private void OnSessionsChanged(GameFormat format, int trackId)
    {
        if (_entry is { } entry && entry.Info.Format == format && entry.Info.TrackId == trackId)
        {
            _due = true;
            _ = MeasureAsync();
        }
    }

    private async Task MeasureAsync()
    {
        if (!IsOnScreen || !_due || _entry is not { IsLive: false, TimedLaps: > 0, Info.TrackId: >= 0 } entry)
        {
            return;
        }

        _due = false;
        var version = ++_version;
        IsMeasuring = true;
        IReadOnlyList<GuideItem> measured = [];
        try
        {
            measured = await Task.Run(() => _runtime.Hub.MeasuredByAsync(new TrackSession(entry.Recording, entry.Saved, 0)));
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Working out what session {Key} measured failed", entry.Key);
        }

        if (version == _version)
        {
            Measured = measured;
            IsMeasuring = false;
        }
    }

    public void Show(SessionEntry? entry)
    {
        var before = _entry;
        _entry = entry;
        if (entry?.Key != before?.Key || entry?.IsLive != before?.IsLive)
        {
            _version++;
            _due = true;
            Measured = [];
            IsMeasuring = false;
            _ = MeasureAsync();
        }

        HasSession = entry is not null;
        if (entry is null)
        {
            HasHub = CanSave = false;
            return;
        }

        Status = HubStatusChip.Of(entry.Status);
        StatusTip = HubStatusChip.Tip(entry.Status);
        HubText = $"{entry.Info.TrackName.ToUpperInvariant()} IN THE HUB";
        HasHub = entry.Info.TrackId >= 0;
        SaveText = entry.Status == HubStatus.Changed ? "UPDATE IN THE HUB…" : "SAVE TO THE HUB…";
        CanSave = HasHub && entry is { IsLive: false, TimedLaps: > 0, Status: HubStatus.NotSaved or HubStatus.Changed };
    }
}
