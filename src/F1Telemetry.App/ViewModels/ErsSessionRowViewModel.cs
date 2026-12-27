using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Hub;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>A session in the list of those the ERS plan is built on, with its tick; the one being recorded has none.</summary>
/// <param name="laps">Typical laps it brings to the plan.</param>
/// <param name="toggle">Changes its tick; <see cref="Show"/> says what became of it.</param>
public sealed class ErsSessionRowViewModel(TrackSession session, int laps, bool isLive, Action<TrackSession> toggle) : ObservableObject
{
    private bool _ticked;
    private bool _last;

    public TrackSession Session { get; } = session;

    public bool IsLive { get; } = isLive;

    public bool HasTick => !IsLive;

    public string Title { get; } = $"{SessionTypes.Name(session.SessionType)} · {session.StartTime.LocalDateTime.ToString("d MMM yyyy · HH:mm", CultureInfo.InvariantCulture)}";

    public string Detail { get; } = isLive ? "joins when it ends" : laps switch
    {
        0 => "no lap to plan on",
        1 => "1 typical lap",
        _ => $"{laps} typical laps",
    };

    public bool IsTicked
    {
        get => _ticked;
        set
        {
            if (value != _ticked)
            {
                toggle(Session);
            }
        }
    }

    /// <summary>Its tick can be changed: it isn't the last one.</summary>
    public bool CanTick => HasTick && !(_ticked && _last);

    public string? Tip => HasTick && !CanTick ? "The plan needs at least one session." : null;

    /// <param name="last">It is the only one ticked.</param>
    public void Show(bool ticked, bool last)
    {
        (_ticked, _last) = (ticked, last);
        OnPropertyChanged(nameof(IsTicked));
        OnPropertyChanged(nameof(CanTick));
        OnPropertyChanged(nameof(Tip));
    }
}
