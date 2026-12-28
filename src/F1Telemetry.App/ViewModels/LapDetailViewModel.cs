using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Controls;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Localization;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Tracks;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>A tab of the lap page: a stack of rows, or (<paramref name="isTrajectory"/>) the full-size track map.</summary>
public sealed partial class ChartTabViewModel(string name, bool isTrajectory = false) : ObservableObject
{
    public string Name { get; } = name;

    public bool IsTrajectory { get; } = isTrajectory;

    [ObservableProperty] public partial IReadOnlyList<TraceRow> Rows { get; set; } = [];

    public override string ToString() => Name;
}

/// <summary>A picked lap as the trajectory map draws it.</summary>
public sealed record MapLap(IReadOnlyList<TelemetrySample> Samples, string Color);

/// <summary>
/// Full telemetry of up to four picked laps as one stack of graphs, with the sectors, corners and map of the open
/// session. The first picked lap is the one the others are measured from; laps can come from any recording at the track.
/// </summary>
public sealed partial class LapDetailViewModel : ObservableObject
{
    private const string HelpFormat =
        "Click a box to compare that lap, up to four, and again to take it off. The gaps are measured from lap A, the white one: below 0 in DELTA is faster than it. Click a card to make its lap A. "
        + "Point at a graph to read every lap there. Ctrl + scroll zooms, drag pans, double-click shows the whole lap; the zoom stays when you change laps. On the trajectory the wheel zooms and a double-click resets. "
        + "← and → change the lap picked last, 1 to 5 the charts, Esc goes back. Corners (C1, C2…) are found from how the car turned, so their numbers can differ from the official ones. "
        + "Samples in lap A: {0}.";

    private readonly TelemetryRuntime _runtime;
    private readonly PickedLaps _picked;
    private readonly Dictionary<LapKey, IReadOnlyList<TelemetrySample>> _cache = [];
    private readonly Dictionary<long, TraceMarks> _marks = [];

    // The recordings the picked laps are from, with their laps; the open one among them.
    private readonly Dictionary<long, (RecordingInfo Recording, IReadOnlyList<LapRecord> Laps)> _sessions = [];
    private RecordingInfo? _open;
    private int _loadVersion;
    private IReadOnlyList<PickedLap> _laps = [];
    private TraceMarks _track = TraceMarks.None;

    public LapDetailViewModel(TelemetryRuntime runtime, PickedLaps picked)
    {
        (_runtime, _picked) = (runtime, picked);
        Strip = new LapStripViewModel(picked);
        Others = new OtherLapsViewModel(runtime, picked);
        SelectedTab = Tabs[0];
        ChartSync.CursorChanged += _ => ReadValues();
        picked.Changed += OnPicksChanged;
        runtime.SessionsChanged += (_, _) => Dispatcher.UIThread.Post(() => _ = DropDeletedAsync());
    }

    /// <summary>The picked laps' cards and the session's laps.</summary>
    public LapStripViewModel Strip { get; }

    /// <summary>Picking a lap of another session.</summary>
    public OtherLapsViewModel Others { get; }

    [ObservableProperty] public partial string Context { get; set; } = "";
    [ObservableProperty] public partial string Help { get; set; } = "";

    /// <summary>Raised when the page has nothing more to show, or by its back button: return to the lap list.</summary>
    public event Action? BackRequested;

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    [ObservableProperty] public partial bool IsLoading { get; set; }

    /// <summary>Lap A has telemetry: without it there is no x axis to draw anything on.</summary>
    [ObservableProperty] public partial bool HasData { get; set; }

    [ObservableProperty] public partial TrackOutline? Outline { get; set; }
    [ObservableProperty] public partial string TrackName { get; set; } = "";

    /// <summary>The picked laps on the trajectory map, lap A first.</summary>
    [ObservableProperty] public partial IReadOnlyList<MapLap> MapLaps { get; private set; } = [];

    [ObservableProperty] public partial bool ColorByInputs { get; set; } = true;
    [ObservableProperty] public partial ChartTabViewModel? SelectedTab { get; set; }

    public bool ShowTrajectory => SelectedTab?.IsTrajectory == true;
    public bool ShowCharts => !ShowTrajectory;

    partial void OnSelectedTabChanged(ChartTabViewModel? value)
    {
        ReadValues();
        OnPropertyChanged(nameof(ShowTrajectory));
        OnPropertyChanged(nameof(ShowCharts));
    }

    /// <summary>The sectors above the rows.</summary>
    [ObservableProperty] public partial IReadOnlyList<BandSector> BandSectors { get; set; } = [];

    /// <summary>The corners above the rows.</summary>
    [ObservableProperty] public partial IReadOnlyList<BandCorner> BandCorners { get; set; } = [];

    /// <summary>What the graphs run along.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimeAxis), nameof(IsDistanceAxis))]
    public partial XAxisMode Axis { get; private set; } = XAxisMode.Distance;

    public bool IsTimeAxis => Axis == XAxisMode.LapTime;

    public bool IsDistanceAxis => Axis == XAxisMode.Distance;

    [RelayCommand]
    private void SetAxis(XAxisMode axis) => Axis = axis;

    partial void OnAxisChanged(XAxisMode value)
    {
        ChartSync.Reset();
        BuildCharts();
    }

    /// <summary>The same five for every lap, so the strip keeps its selection and focus while stepping.</summary>
    public IReadOnlyList<ChartTabViewModel> Tabs { get; } =
        [new("DRIVING"), new("TYRES"), new("ENERGY"), new("HEALTH"), new("TRAJECTORY", isTrajectory: true)];

    /// <summary>One zoom and cursor for every row, across the tabs. The zoom stays from lap to lap; opening the page or another x axis resets it.</summary>
    public ChartSync ChartSync { get; } = new();

    /// <summary>The lap picked last becomes the previous (−1) or next (1) one of its session that isn't picked.</summary>
    [RelayCommand]
    private void Step(int step)
    {
        // Picked at once and loaded after: holding the key moves on from the lap asked for, not the one on screen.
        if (_picked.Picks.Laps is [.., var last] && _sessions.TryGetValue(last.RecordingId, out var session))
        {
            _picked.Picks = _picked.Picks.Step([.. session.Laps.Select(l => new LapKey(last.RecordingId, l.LapNumber))], step);
        }
    }

    [RelayCommand]
    private void SelectTab(int index)
    {
        if (index >= 0 && index < Tabs.Count)
        {
            SelectedTab = Tabs[index];
        }
    }

    /// <summary>Lists the recordings another lap can come from.</summary>
    public Task ListOthersAsync() => _open is { } open ? Others.ListAsync(open) : Task.CompletedTask;

    /// <summary>Shows the picked laps, over the boxes of <paramref name="session"/>'s laps.</summary>
    public async Task OpenAsync(RecordingInfo session)
    {
        if (_open?.Id != session.Id)
        {
            _cache.Clear();
        }

        _open = session;
        _sessions.Clear();
        ChartSync.Reset();
        IsLoading = true;
        var laps = await _runtime.Analysis.GetClassifiedLapsAsync(session);
        if (_open != session)
        {
            return;
        }

        _sessions[session.Id] = (session, laps);
        Strip.ShowLaps(session.Id, laps, RegularLaps(laps));
        await ReloadAsync();
        Strip.RevealAll();

        // The bars' scale: which laps the pace is worked out from takes longer to find out.
        if (await _runtime.Analysis.AnalyzeAsync(session, laps) is { } analysis && _open == session)
        {
            Follow(session, _sessions[session.Id].Laps, analysis);
        }
    }

    /// <summary>The page is left: what is picked elsewhere isn't loaded until it is opened again.</summary>
    public void Close()
    {
        _open = null;
        _loadVersion++;
        IsLoading = false;
    }

    /// <summary>The open session was read again: new laps get their boxes, laps that are gone leave the picks.</summary>
    public void Follow(RecordingInfo session, IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis)
    {
        if (_open?.Id != session.Id || !_sessions.TryGetValue(session.Id, out var before))
        {
            return;
        }

        _sessions[session.Id] = (session, laps);
        Strip.ShowLaps(session.Id, laps, analysis is null ? RegularLaps(laps) : analysis.PaceLaps.Select(l => l.LapNumber).ToHashSet());
        var numbers = laps.Select(l => l.LapNumber).ToHashSet();
        var picks = _picked.Picks.Keep(l => l.RecordingId != session.Id || numbers.Contains(l.LapNumber));
        if (picks.Laps.Count < _picked.Picks.Laps.Count)
        {
            _picked.Picks = picks;
        }
        else if (picks.Laps.Any(p => p.RecordingId == session.Id && Of(before.Laps, p) != Of(laps, p)))
        {
            _ = ReloadAsync(); // the lap being driven got its time
        }
    }

    /// <summary>The recording running went on while a lap of another session is open: picked laps of it get their times, ← and → its new ones.</summary>
    public async Task FollowLiveAsync()
    {
        if (_open is not { } open || _runtime.Recorder.ActiveRecordingId is not { } live || live == open.Id || !_sessions.TryGetValue(live, out var before)
            || await GetSessionAsync(live) is not { } now || _open?.Id != open.Id)
        {
            return;
        }

        if (_picked.Picks.Laps.Any(p => p.RecordingId == live && Of(before.Laps, p) != Of(now.Laps, p)))
        {
            await ReloadAsync();
        }
    }

    private static LapRecord? Of(IReadOnlyList<LapRecord> laps, LapKey key) => laps.FirstOrDefault(l => l.LapNumber == key.LapNumber);

    private static HashSet<int> RegularLaps(IReadOnlyList<LapRecord> laps) => [.. laps.Where(l => l.LapType == LapType.Regular).Select(l => l.LapNumber)];

    private void OnPicksChanged()
    {
        Strip.ShowPicks();
        if (_open is null)
        {
            return;
        }

        if (_picked.Picks.Laps.Count == 0)
        {
            Close();
            BackRequested?.Invoke();
            return;
        }

        _ = ReloadAsync();
    }

    /// <summary>Recordings were deleted: their laps leave the picks.</summary>
    private async Task DropDeletedAsync()
    {
        foreach (var id in _picked.Picks.Laps.Select(l => l.RecordingId).Distinct().ToList())
        {
            if (await _runtime.Store.GetRecordingAsync(id) is null)
            {
                _sessions.Remove(id);
                _picked.Picks = _picked.Picks.Keep(l => l.RecordingId != id);
            }
        }
    }

    /// <summary>Reads the picked laps that aren't known yet, then shows them all at once: no label ever stands beside another lap's values.</summary>
    private async Task ReloadAsync()
    {
        if (_open is not { } open)
        {
            return;
        }

        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var laps = new List<PickedLap>();
            foreach (var key in _picked.Picks.Laps)
            {
                if (await GetSessionAsync(key.RecordingId) is { } session && session.Laps.FirstOrDefault(l => l.LapNumber == key.LapNumber) is { } lap)
                {
                    var samples = await GetSamplesAsync(key);
                    laps.Add(new PickedLap(key, LabelOf(key, open), session.Recording, lap, TyreAge.Before(session.Laps, lap, samples), samples));
                }

                if (version != _loadVersion)
                {
                    return;
                }
            }

            if (laps.Count < _picked.Picks.Laps.Count)
            {
                _picked.Picks = _picked.Picks.Keep(l => laps.Any(shown => shown.Key == l)); // comes back here with the rest
                return;
            }

            if (laps.Count == 0)
            {
                return;
            }

            var track = await GetTrackAsync(open, laps[0]);
            if (version == _loadVersion)
            {
                Show(open, laps, track);
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private static string LabelOf(LapKey lap, RecordingInfo open) => lap.RecordingId == open.Id ? $"L{lap.LapNumber}" : $"L{lap.LapNumber} #{lap.RecordingId}";

    /// <summary>Laps of a live recording keep growing, so only finished recordings are cached.</summary>
    private bool IsLive(long recordingId) => recordingId == _runtime.Recorder.ActiveRecordingId;

    /// <summary>A recording's laps. The open session's are kept up by <see cref="Follow"/>; another one still running is read again each time.</summary>
    private async Task<(RecordingInfo Recording, IReadOnlyList<LapRecord> Laps)?> GetSessionAsync(long recordingId)
    {
        if (_sessions.TryGetValue(recordingId, out var known) && (recordingId == _open?.Id || known.Recording.EndTime is not null))
        {
            return known;
        }

        if (await _runtime.Store.GetRecordingAsync(recordingId) is not { } recording)
        {
            return null;
        }

        return _sessions[recordingId] = (recording, await _runtime.Analysis.GetClassifiedLapsAsync(recording));
    }

    private async Task<IReadOnlyList<TelemetrySample>> GetSamplesAsync(LapKey lap)
    {
        if (_cache.TryGetValue(lap, out var cached))
        {
            return cached;
        }

        var samples = await _runtime.Store.GetLapSamplesAsync(lap.RecordingId, lap.LapNumber);
        if (!IsLive(lap.RecordingId))
        {
            if (_cache.Count > 16)
            {
                _cache.Clear();
            }

            _cache[lap] = samples;
        }

        return samples;
    }

    /// <summary>
    /// The open session's corners and sectors, from its fastest valid lap recorded all the way round, so that picking other
    /// laps never moves or renumbers them; without one, from <paramref name="first"/>.
    /// </summary>
    private async Task<TraceMarks> GetTrackAsync(RecordingInfo open, PickedLap first)
    {
        if (_marks.TryGetValue(open.Id, out var known))
        {
            return known;
        }

        foreach (var lap in _sessions[open.Id].Laps.Where(l => l is { IsValid: true, HasTime: true }).OrderBy(l => l.LapTimeMs).ToList())
        {
            // The lap the recording was started on has no corners before that place.
            var samples = await GetSamplesAsync(new LapKey(open.Id, lap.LapNumber));
            if (!LapTrace.StartsByTheLine(samples))
            {
                continue;
            }

            var marks = new TraceMarks(LapCorners.Find(samples), new LapTrace(samples).Sectors(lap));
            if (!IsLive(open.Id))
            {
                _marks[open.Id] = marks;
            }

            return marks;
        }

        return new TraceMarks(LapCorners.Find(first.Samples), new LapTrace(first.Samples).Sectors(first.Lap));
    }

    private void Show(RecordingInfo open, IReadOnlyList<PickedLap> laps, TraceMarks track)
    {
        (_laps, _track) = (laps, track);
        Context = $"{open.TrackName} · {SessionTypes.Name(open.SessionType)} · #{open.Id}".ToUpperInvariant();
        Help = Loc.F(HelpFormat, laps[0].Samples.Count);
        TrackName = open.TrackName.ToUpperInvariant();
        Outline = _runtime.Tracks.ForTrackId(open.TrackId);
        MapLaps = [.. laps.Select((lap, i) => new MapLap(lap.Samples, Palette.LapHex[i]))];
        Strip.ShowCards(laps);
        HasData = laps[0].Samples.Count > 0;
        BuildCharts();
    }

    private void BuildCharts()
    {
        if (_laps.Count == 0)
        {
            return;
        }

        // On the time axis a corner driven before the recording started has no place, nor on any axis one lap A didn't get to.
        var samples = _laps[0].Samples;
        var trace = new LapTrace(samples);
        var from = IsTimeAxis && samples.Count > 0 ? samples[0].LapDistance : double.MinValue;
        var marks = new TraceMarks(
            [.. _track.Corners.Where(c => c.End > from && c.Start < trace.Length)],
            [.. _track.Sectors.Where(s => s.End > from && s.Start < trace.Length).Select(s => s with { End = Math.Min(s.End, trace.Length) })]);
        double At(double metres) => IsTimeAxis ? trace.TimeAt(metres) : metres;

        var (left, right) = TraceCatalog.FullRange(samples, Axis);
        ChartSync.SetFullRange(left, right);
        BandCorners = [.. marks.Corners.Select(c => new BandCorner(At(c.Start), At(c.End), c.Number))];
        BandSectors = [.. marks.Sectors.Select(s => new BandSector(At(s.Start), At(s.End), $"S{s.Number}"))];

        var rows = TraceCatalog.Build([.. _laps.Select((lap, i) => new TraceLap(lap.Label, Palette.LapHex[i], lap.Samples))], Axis, marks);
        for (var i = 0; i < rows.Count; i++)
        {
            Tabs[i].Rows = rows[i].Rows;
        }

        ReadValues();
    }

    /// <summary>The value column and the cards at the cursor; only the tab on screen needs its values.</summary>
    private void ReadValues()
    {
        Strip.Read(Tabs[0].Rows, ChartSync.CursorX);
        foreach (var row in SelectedTab?.Rows ?? [])
        {
            row.ReadAt(ChartSync.CursorX);
        }
    }
}
