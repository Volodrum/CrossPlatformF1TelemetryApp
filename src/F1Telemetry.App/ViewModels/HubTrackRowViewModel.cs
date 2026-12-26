using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Tracks;

namespace F1Telemetry.App.ViewModels;

/// <summary>A row of the hub's track list: the track, how much was driven there and how much of it is measured.</summary>
public sealed partial class HubTrackRowViewModel(HubTrackOption track, HubTrack info, TrackOutline? outline) : ObservableObject
{
    private (int Done, int Total)? _score;

    public HubTrackOption Track { get; } = track;

    public HubTrack Info { get; private set; } = info;

    public TrackOutline? Outline { get; } = outline;

    public string Name => Track.Name;

    /// <summary>Its pages are on show.</summary>
    [ObservableProperty] public partial bool IsOpen { get; set; }

    /// <summary>The list has tracks of both games: the row says which one it is of.</summary>
    [ObservableProperty] public partial bool ShowsGame { get; set; }

    partial void OnShowsGameChanged(bool value) => OnPropertyChanged(nameof(Detail));

    /// <summary>"4 sessions · 2/7": the sessions there, and how many of the things the plans rest on are measured.</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string>();
            if (ShowsGame)
            {
                parts.Add(GameCatalog.FormatName(Track.Format));
            }

            parts.Add(Info.Sessions == 1 ? "1 session" : $"{Info.Sessions} sessions");
            if (_score is { Total: > 0 } score)
            {
                parts.Add($"{score.Done}/{score.Total}");
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>The track as the hub has it now.</summary>
    public void Update(HubTrack info)
    {
        Info = info;
        OnPropertyChanged(nameof(Detail));
    }

    public void SetScore(TrackGuides guides) => SetScore(guides.Done, guides.Total);

    public void SetScore(int done, int total)
    {
        _score = (done, total);
        OnPropertyChanged(nameof(Detail));
    }
}
