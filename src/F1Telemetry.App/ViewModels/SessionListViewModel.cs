using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Tracks;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>A session in the sidebar.</summary>
/// <param name="hasDetails">Its laps and what the hub has of it are read; until then only its name and time show.</param>
public sealed partial class RecordingItemViewModel(SessionEntry entry, bool hasDetails = true) : ObservableObject
{
    /// <summary>The recording with what the hub has of it.</summary>
    public SessionEntry Entry { get; private set; } = entry;

    public bool HasDetails { get; private set; } = hasDetails;

    public RecordingInfo Info => Entry.Info;

    /// <summary>"Monza · Race".</summary>
    public string Title => $"{Info.TrackName} · {Type}";

    public string Subtitle => $"#{Info.Id} · {GameCatalog.FormatName(Info.Format)} · {Info.StartTime.LocalDateTime:g}";

    public string Type => SessionTypes.Name(Info.SessionType);

    /// <summary>"26 Dec 20:29", or "26 Dec 2025": there is no room for both.</summary>
    public string When
    {
        get
        {
            var start = Info.StartTime.LocalDateTime;
            return start.ToString(start.Year == DateTime.Now.Year ? "d MMM HH:mm" : "d MMM yyyy", CultureInfo.InvariantCulture);
        }
    }

    public string Laps => HasDetails ? SessionStatus.Laps(Entry.TimedLaps) : "";

    /// <summary>Its fastest valid lap; empty when there is none.</summary>
    public string BestLap => HasDetails && Entry.BestLapMs > 0 ? TimeFormat.Lap(Entry.BestLapMs) : "";

    public bool HasBestLap => BestLap.Length > 0;

    /// <summary>"P3" for a race and a qualifying.</summary>
    public string PositionText => HasDetails && Entry.Position is { } position ? $"P{position}" : "";

    public bool HasPosition => PositionText.Length > 0;

    public IReadOnlyList<TyreRun> Tyres => HasDetails ? Entry.Result.Tyres : [];

    public bool HasTyres => Tyres.Count > 0;

    /// <summary>"Medium 12 · Hard 13": the strip's colours alone aren't enough to tell the tyres.</summary>
    public string TyresTip => string.Join(" · ", Tyres.Select(t => $"{t.Compound} {t.Laps}"));

    /// <summary>The recording's number, its full date and its own description.</summary>
    public string Tip
    {
        get
        {
            var date = Info.StartTime.LocalDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
            var tip = IsHubOnly ? date : $"#{Info.Id} · {date}";
            return Description.Length > 0 ? $"{tip}\n{Description}" : tip;
        }
    }

    /// <summary>Being recorded right now. A missing end time doesn't tell: a recording cut off by a crash has none either.</summary>
    public bool IsLive => Entry.IsLive;

    /// <summary>Its recording was deleted; the hub keeps its laps.</summary>
    public bool IsHubOnly => Entry.Recording is null;

    public Chip Status => HubStatusChip.Of(Entry.Status);

    public string StatusTip => HubStatusChip.Tip(Entry.Status);

    /// <summary>The LIVE plate says it for the one being recorded.</summary>
    public bool ShowsStatus => HasDetails && !IsLive;

    public string Description => Info.Description;

    public string DeleteWarning => SessionStatus.DeleteWarning(Entry.Status, Entry.TimedLaps, Entry.Saved?.Laps ?? 0);

    /// <summary>Deleting it would lose laps the hub has never had.</summary>
    public bool CanSaveFirst => Entry is { Status: HubStatus.NotSaved, TimedLaps: > 0, Info.TrackId: >= 0 };

    public void Update(SessionEntry entry, bool hasDetails = true)
    {
        if (entry == Entry && hasDetails == HasDetails)
        {
            return;
        }

        (Entry, HasDetails) = (entry, hasDetails);
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A track in the sidebar, with its sessions under it when it is open.</summary>
public sealed partial class SessionGroupViewModel(SessionGroup group, Action changed) : ObservableObject
{
    public (GameFormat Format, int TrackId) Key { get; } = (group.Format, group.TrackId);

    /// <summary>"MONZA · F1 26".</summary>
    public string Title { get; } = $"{group.TrackName.ToUpperInvariant()} · {GameCatalog.FormatName(group.Format)}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    public partial IReadOnlyList<RecordingItemViewModel> Rows { get; set; } = [];

    public int Count => Rows.Count;

    /// <summary>The track's shape; null until it is read, and for a track without a map.</summary>
    [ObservableProperty] public partial TrackOutline? Outline { get; set; }

    [ObservableProperty] public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => changed();

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}

/// <summary>The sidebar: the current game's sessions under their tracks, which fold.</summary>
public sealed partial class SessionListViewModel(TelemetryRuntime runtime) : ObservableObject
{
    private Task _reading = Task.CompletedTask;
    private bool _readAgain;
    private (long RecordingId, string SessionUid)? _select;

    public ObservableCollection<SessionGroupViewModel> Groups { get; } = [];

    /// <summary>All sessions, as listed, those of folded tracks too.</summary>
    public IEnumerable<RecordingItemViewModel> Rows => Groups.SelectMany(g => g.Rows);

    /// <summary>What the list shows: the tracks, each open one followed by its sessions.</summary>
    public ObservableCollection<object> Items { get; } = [];

    /// <summary>The open session; its track may be folded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedItem))]
    public partial RecordingItemViewModel? Selected { get; set; }

    /// <summary>The selection as the list control has it: it drops it when a track is folded or moved, which closes no session.</summary>
    public object? SelectedItem
    {
        get => Selected is { } row && Items.Contains(row) ? row : null;
        set
        {
            if (value is RecordingItemViewModel row)
            {
                Selected = row;
            }
        }
    }

    [ObservableProperty] public partial bool IsEmpty { get; private set; } = true;

    /// <summary>The list was read, with laps and what the hub has.</summary>
    public event Action? Read;

    /// <summary>
    /// Reads the sessions again, one read at a time: asked for while one runs, it reads once more after it. The selection
    /// stays on its session unless another one is asked for. New recordings show at once, their details once they are read.
    /// </summary>
    public Task RefreshAsync((long RecordingId, string SessionUid)? select = null)
    {
        _select = select ?? _select;
        _readAgain = true;
        return _reading.IsCompleted ? _reading = ReadAsync() : _reading;
    }

    private async Task ReadAsync()
    {
        while (_readAgain)
        {
            _readAgain = false;
            var store = runtime.Store;
            var recordings = await store.GetRecordingsAsync();
            var live = runtime.Recorder.ActiveRecordingId;
            var known = Rows.Select(r => r.Entry.Key).ToHashSet();
            var running = Rows.FirstOrDefault(r => r.IsLive)?.Info.Id;
            var added = recordings.Where(r => !known.Contains((r.Id, r.SessionUid)) && (r.Id != live || r.Id != running)).Select(r => new SessionEntry(r, null, 0, 0, r.Id == live)).ToList();
            if (added.Count > 0)
            {
                var withoutDetails = added.Select(e => e.Key).Concat(Rows.Where(r => !r.HasDetails).Select(r => r.Entry.Key)).ToHashSet();
                Show([.. Rows.Select(r => r.Entry), .. added], withoutDetails);
            }

            Show(SessionList.Of(recordings, await store.GetHubSessionsAsync(), await store.GetLapSummariesAsync(), runtime.Recorder.ActiveRecordingId), []);
            if (!_readAgain)
            {
                _select = null;
                if (Selected is { } gone && !Rows.Contains(gone))
                {
                    Selected = null;
                }
            }

            Read?.Invoke();
            await ReadOutlinesAsync();
        }
    }

    private async Task ReadOutlinesAsync()
    {
        foreach (var track in Groups.Where(g => g is { Outline: null, Key.TrackId: >= 0 }).ToList())
        {
            track.Outline = await Task.Run(() => runtime.Tracks.ForTrackId(track.Key.TrackId));
        }
    }

    /// <summary>
    /// Brings the list up to date in place: a session keeps its row and a track its place open or folded, so nothing jumps
    /// and an open lap stays.
    /// </summary>
    private void Show(IReadOnlyList<SessionEntry> sessions, HashSet<(long RecordingId, string SessionUid)> withoutDetails)
    {
        // The sidebar lists the current game's sessions: a session or a setup never mixes games.
        var shown = sessions.Where(s => GameCatalog.ForFormat(s.Info.Format).Id == runtime.Game.Id).ToList();
        var rows = Rows.ToDictionary(r => r.Entry.Key);
        var running = Rows.FirstOrDefault(r => r.IsLive);
        var before = Selected is { } open ? Groups.FirstOrDefault(g => g.Rows.Contains(open)) : null;
        var tracks = Groups.ToDictionary(g => g.Key);
        var groups = new List<SessionGroupViewModel>();
        foreach (var group in SessionList.GroupByTrack(shown))
        {
            var track = tracks.GetValueOrDefault((group.Format, group.TrackId)) ?? new SessionGroupViewModel(group, ShowItems);
            var its = new List<RecordingItemViewModel>();
            foreach (var entry in group.Entries)
            {
                var hasDetails = !withoutDetails.Contains(entry.Key);

                // A recording started before the game had a session gets its session, and its track, while it runs.
                if (rows.TryGetValue(entry.Key, out var row) || (entry.IsLive && (row = running)?.Info.Id == entry.Info.Id))
                {
                    row.Update(entry, hasDetails);
                }
                else
                {
                    row = new RecordingItemViewModel(entry, hasDetails);
                }

                its.Add(row);
            }

            if (!its.SequenceEqual(track.Rows))
            {
                track.Rows = its;
            }

            groups.Add(track);
        }

        // A list shown for the first time, or for another game: only the newest track is open.
        if (groups.Count > 0 && !groups.Any(g => tracks.ContainsKey(g.Key)))
        {
            groups[0].IsOpen = true;
        }

        Sync(Groups, groups);
        IsEmpty = groups.Count == 0;
        if (_select is { } key && Rows.FirstOrDefault(r => r.Entry.Key == key) is { } asked)
        {
            Selected = asked;
        }

        // The open session moved to another track: it stays in sight.
        if (before is { IsOpen: true } && Selected is { } moved && Groups.FirstOrDefault(g => g.Rows.Contains(moved)) is { } now && now != before)
        {
            now.IsOpen = true;
        }

        ShowItems();
    }

    partial void OnSelectedChanged(RecordingItemViewModel? value)
    {
        if (value is not null && Groups.FirstOrDefault(g => g.Rows.Contains(value)) is { } track)
        {
            track.IsOpen = true;
        }
    }

    private void ShowItems()
    {
        Sync(Items, [.. Groups.SelectMany(g => g.IsOpen ? g.Rows.Prepend<object>(g) : [g])]);
        OnPropertyChanged(nameof(SelectedItem));
    }

    /// <summary>Makes a list the same as another with as few changes as it takes.</summary>
    private static void Sync<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted) where T : class
    {
        var keep = wanted.ToHashSet();
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(list[i]))
            {
                list.RemoveAt(i);
            }
        }

        var listed = list.ToHashSet();
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && ReferenceEquals(list[i], wanted[i]))
            {
                continue;
            }

            if (listed.Contains(wanted[i]))
            {
                list.Move(list.IndexOf(wanted[i]), i);
            }
            else
            {
                list.Insert(i, wanted[i]);
            }
        }
    }
}
