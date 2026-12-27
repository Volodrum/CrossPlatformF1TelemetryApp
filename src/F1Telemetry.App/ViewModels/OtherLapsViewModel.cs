using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>A recording a lap can be picked from.</summary>
public sealed record OtherSession(RecordingInfo Recording, LapSummary? Laps)
{
    public string Title => $"{SessionTypes.Name(Recording.SessionType)} · #{Recording.Id}";

    public string Date => Recording.StartTime.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);

    public string Best => TimeFormat.Lap(Laps?.BestLapMs ?? 0);

    public string Count => (Laps?.TimedLaps ?? 0) is 1 ? "1 lap" : $"{Laps?.TimedLaps ?? 0} laps";
}

/// <summary>Picking a lap of another session at the same track: first its recording, then the lap.</summary>
public sealed partial class OtherLapsViewModel : ObservableObject
{
    private readonly TelemetryRuntime _runtime;
    private readonly PickedLaps _picked;

    public OtherLapsViewModel(TelemetryRuntime runtime, PickedLaps picked)
    {
        (_runtime, _picked) = (runtime, picked);
        picked.Changed += () =>
        {
            OnPropertyChanged(nameof(CanAdd));
            OnPropertyChanged(nameof(Tip));
            ShowPicks();
        };
    }

    /// <summary>The recordings at the track in the same game, newest first, without the open one.</summary>
    public ObservableCollection<OtherSession> Sessions { get; } = [];

    /// <summary>The laps of <see cref="Open"/>, as boxes.</summary>
    public ObservableCollection<LapBoxViewModel> Laps { get; } = [];

    /// <summary>The recording clicked; null while they are listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing), nameof(HasOpen))]
    public partial OtherSession? Open { get; private set; }

    public bool HasOpen => Open is not null;

    public bool IsListing => Open is null;

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public bool CanAdd => !_picked.Picks.IsFull;

    public string Tip => CanAdd ? "Compare a lap of another recording at this track" : "Take a lap off first: up to four can be compared.";

    /// <summary>Raised when a lap was picked: there is nothing more to do in the list.</summary>
    public event Action? Picked;

    /// <summary>Lists the recordings again.</summary>
    public async Task ListAsync(RecordingInfo openSession)
    {
        Open = null;
        var recordings = await _runtime.Store.GetRecordingsAsync();
        var summaries = await _runtime.Store.GetLapSummariesAsync();
        Sessions.Clear();
        foreach (var recording in recordings.Where(r => r.TrackId == openSession.TrackId && r.Format == openSession.Format && r.Id != openSession.Id).OrderByDescending(r => r.StartTime))
        {
            Sessions.Add(new OtherSession(recording, summaries.GetValueOrDefault(recording.Id)));
        }

        IsEmpty = Sessions.Count == 0;
    }

    [RelayCommand]
    private async Task OpenAsync(OtherSession session)
    {
        var laps = await _runtime.Analysis.GetClassifiedLapsAsync(session.Recording);
        var gaps = LapGaps.Of(laps, laps.Where(l => l.LapType == LapType.Regular).Select(l => l.LapNumber).ToHashSet());
        Laps.Clear();
        foreach (var lap in laps)
        {
            var box = new LapBoxViewModel(new LapKey(session.Recording.Id, lap.LapNumber));
            box.Show(lap, gaps);
            Laps.Add(box);
        }

        ShowPicks();
        Open = session;
    }

    [RelayCommand]
    private void Back() => Open = null;

    [RelayCommand]
    private void Pick(LapBoxViewModel lap)
    {
        if (_picked.Picks.IndexOf(lap.Key) < 0)
        {
            _picked.Picks = _picked.Picks.Add(lap.Key);
        }
        else if (_picked.Picks.Laps.Count > 1)
        {
            _picked.Picks = _picked.Picks.Remove(lap.Key);
        }

        Picked?.Invoke();
    }

    private void ShowPicks()
    {
        foreach (var lap in Laps)
        {
            lap.Show(_picked.Picks);
        }
    }
}
