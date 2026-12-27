using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Controls;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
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

/// <summary>One entry of the lap pickers. <see cref="Lap"/> is null for the "no comparison" entry.</summary>
public sealed record LapOption(RecordingInfo? Recording, LapRecord? Lap, string Label)
{
    public static LapOption None { get; } = new(null, null, "NO COMPARISON");

    /// <summary>Which lap of which recording; null for "no comparison".</summary>
    public LapKey? Key => Recording is { } recording && Lap is { } lap ? new LapKey(recording.Id, lap.LapNumber) : null;

    public static LapOption For(RecordingInfo recording, LapRecord lap)
    {
        var tags = new List<string>();
        if (lap.IsBestLap)
        {
            tags.Add("BEST");
        }

        if (!lap.IsValid)
        {
            tags.Add("INVALID");
        }

        if (lap.LapType != LapType.Regular)
        {
            tags.Add(lap.LapType switch { LapType.Pit => "PIT", LapType.SafetyCar => "SC", LapType.RedFlag => "RED", _ => "VSC" });
        }

        var time = lap.HasTime ? TimeFormat.Lap(lap.LapTimeMs) : "no time";
        return new LapOption(recording, lap, $"L{lap.LapNumber}  {time}" + (tags.Count > 0 ? "  · " + string.Join(" · ", tags) : ""));
    }

    public override string ToString() => Label;
}

public sealed record RecordingOption(RecordingInfo Recording, string Label)
{
    public override string ToString() => Label;
}

public sealed record XAxisOption(XAxisMode Mode, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Full telemetry of one lap as one stack of traces, with its sectors, corners and map, compared against any other lap —
/// from the same session or another recording on the same track (the session's best lap until another is picked).
/// </summary>
public sealed partial class LapDetailViewModel : ObservableObject
{
    private const string HelpFormat =
        "Lap A is the solid line, lap B the dashed one: B can be any lap of any recording on the same track. The delta is amber where A is behind and green where it is ahead. "
        + "Point at a row to read both laps there. Ctrl + scroll zooms, drag pans, double-click shows the whole lap; the zoom stays when you change laps. On the trajectory the wheel zooms and a double-click resets. "
        + "← and → change the lap, 1 to 5 the charts, Esc goes back. Corners (C1, C2…) are found from how the car turned, so their numbers can differ from the official ones. "
        + "Samples in this lap: {0}.";

    private readonly TelemetryRuntime _runtime;
    private readonly Dictionary<LapKey, IReadOnlyList<TelemetrySample>> _cache = [];
    private readonly Dictionary<long, IReadOnlyList<LapCorner>> _corners = [];
    private RecordingInfo? _recording;
    private CompareChoice _choice = new();
    private bool _suppress;
    private int _loadVersion;
    private LapRecord? _lap;
    private LapOption? _reference;
    private IReadOnlyList<LapCorner> _lapCorners = [];

    public LapDetailViewModel(TelemetryRuntime runtime)
    {
        _runtime = runtime;
        SelectedTab = Tabs[0];
        ChartSync.CursorChanged += _ => ReadValues();
    }

    [ObservableProperty] public partial string Context { get; set; } = "";
    [ObservableProperty] public partial string Help { get; set; } = "";

    /// <summary>Raised by the back button: return to the lap list.</summary>
    public event Action? BackRequested;

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    /// <summary>The pickers show once a lap is open.</summary>
    public bool ShowPickers => HasLapOptions;
    [ObservableProperty] public partial string LapTime { get; set; } = "";
    [ObservableProperty] public partial Chip? DeltaChip { get; set; }
    [ObservableProperty] public partial string Compound { get; set; } = "Unknown";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial bool HasReference { get; set; }
    [ObservableProperty] public partial string ReferenceLegend { get; set; } = "";
    [ObservableProperty] public partial TrackOutline? Outline { get; set; }
    [ObservableProperty] public partial string TrackName { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<TelemetrySample>? Samples { get; set; }
    [ObservableProperty] public partial IReadOnlyList<TelemetrySample>? ReferenceSamples { get; set; }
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

    /// <summary>The sectors above the rows, with their times and deltas.</summary>
    [ObservableProperty] public partial IReadOnlyList<BandSector> BandSectors { get; set; } = [];

    /// <summary>The corners above the rows.</summary>
    [ObservableProperty] public partial IReadOnlyList<BandCorner> BandCorners { get; set; } = [];

    public bool IsTimeAxis => SelectedXAxis.Mode == XAxisMode.LapTime;

    public string XAxisLabel => LapAxis.Label(SelectedXAxis.Mode);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StepCommand))]
    public partial LapOption? SelectedLap { get; set; }

    [ObservableProperty] public partial RecordingOption? SelectedCompareRecording { get; set; }
    [ObservableProperty] public partial LapOption? SelectedCompareLap { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimeAxis), nameof(XAxisLabel))]
    public partial XAxisOption SelectedXAxis { get; set; } = XAxisOptions[0];

    public static IReadOnlyList<XAxisOption> XAxisOptions { get; } =
    [
        new(XAxisMode.Distance, "DISTANCE"),
        new(XAxisMode.LapTime, "LAP TIME"),
    ];

    /// <summary>The same five for every lap, so the strip keeps its selection and focus while stepping.</summary>
    public IReadOnlyList<ChartTabViewModel> Tabs { get; } =
        [new("DRIVING"), new("TYRES"), new("ENERGY"), new("HEALTH"), new("TRAJECTORY", isTrajectory: true)];

    /// <summary>One zoom and cursor for every row, across the tabs. The zoom stays from lap to lap; opening a lap from the list or another x axis resets it.</summary>
    public ChartSync ChartSync { get; } = new();

    /// <summary>Laps of the opened recording (primary lap picker).</summary>
    public ObservableCollection<LapOption> LapOptions { get; } = [];

    /// <summary>Recordings on the same track that a comparison lap can come from.</summary>
    public ObservableCollection<RecordingOption> CompareRecordings { get; } = [];

    /// <summary>Laps of <see cref="SelectedCompareRecording"/>, preceded by "no comparison".</summary>
    public ObservableCollection<LapOption> CompareLaps { get; } = [];

    public bool HasLapOptions => LapOptions.Count > 0;

    /// <summary>The previous (−1) or next (1) lap of the recording, against the same comparison lap.</summary>
    [RelayCommand(CanExecute = nameof(CanStep))]
    private void Step(int step)
    {
        // Selected at once and loaded after: holding the key moves on from the lap asked for, not the one on screen.
        if (Neighbour(step) is { } lap)
        {
            SelectedLap = LapOptions.First(o => o.Key == lap);
        }
    }

    private bool CanStep(int step) => Neighbour(step) is not null;

    private LapKey? Neighbour(int step) =>
        SelectedLap?.Key is { } current ? LapStepping.Neighbour([.. LapOptions.Select(o => o.Key!.Value)], current, step) : null;

    [RelayCommand]
    private void SelectTab(int index)
    {
        if (index >= 0 && index < Tabs.Count)
        {
            SelectedTab = Tabs[index];
        }
    }

    /// <summary>Opens a lap from the Laps tab, compared with the best lap of its recording.</summary>
    public async Task LoadAsync(RecordingInfo recording, LapRecord lap)
    {
        IsLoading = true;
        _suppress = true;
        try
        {
            if (_recording?.Id != recording.Id)
            {
                _cache.Clear();
            }

            _recording = recording;
            _choice = new CompareChoice();
            ChartSync.Reset();
            var laps = await _runtime.Analysis.GetClassifiedLapsAsync(recording);
            if (!laps.Any(l => l.LapNumber == lap.LapNumber))
            {
                laps = [.. laps, lap];
            }

            Fill(LapOptions, laps.Select(l => LapOption.For(recording, l)));
            OnPropertyChanged(nameof(HasLapOptions));
            OnPropertyChanged(nameof(ShowPickers));
            SelectedLap = LapOptions.First(o => o.Lap!.LapNumber == lap.LapNumber);

            var own = $"THIS SESSION · #{recording.Id}";
            var recordings = await _runtime.Store.GetRecordingsAsync();
            Fill(CompareRecordings, recordings
                .Where(r => r.TrackId == recording.TrackId)
                .Select(r => new RecordingOption(r, r.Id == recording.Id
                    ? own
                    : $"#{r.Id} · {SessionTypes.Name(r.SessionType)} · {r.StartTime.LocalDateTime:g}")));
            if (CompareRecordings.All(r => r.Recording.Id != recording.Id))
            {
                CompareRecordings.Insert(0, new RecordingOption(recording, own));
            }

            SelectedCompareRecording = CompareRecordings.First(r => r.Recording.Id == recording.Id);
            Fill(CompareLaps, [LapOption.None, .. LapOptions]);
            SelectedCompareLap = BestLap ?? LapOption.None;
        }
        finally
        {
            _suppress = false;
        }

        await ReloadAsync();
    }

    /// <summary>What the lap is compared with until another is picked.</summary>
    private LapOption? BestLap => LapOptions.FirstOrDefault(o => o.Lap!.IsBestLap);

    partial void OnSelectedLapChanged(LapOption? value)
    {
        if (!_suppress)
        {
            _ = ReloadAsync();
        }
    }

    partial void OnSelectedCompareLapChanged(LapOption? value)
    {
        if (!_suppress && value is not null)
        {
            _choice = value.Key is { } key ? new CompareChoice(key) : new CompareChoice(None: true);
            _ = ReloadAsync();
        }
    }

    partial void OnSelectedXAxisChanged(XAxisOption value)
    {
        ChartSync.Reset();
        if (Samples is { } samples)
        {
            BuildCharts(samples, ReferenceSamples);
        }
    }

    partial void OnSelectedCompareRecordingChanged(RecordingOption? value)
    {
        if (!_suppress && value is not null)
        {
            _ = SwitchCompareRecordingAsync(value.Recording);
        }
    }

    /// <summary>Lists the laps of another recording and preselects its best lap.</summary>
    private async Task SwitchCompareRecordingAsync(RecordingInfo recording)
    {
        IReadOnlyList<LapOption> options;
        if (recording.Id == _recording?.Id)
        {
            options = LapOptions.ToList();
        }
        else
        {
            var laps = await _runtime.Analysis.GetClassifiedLapsAsync(recording);
            options = laps.Select(l => LapOption.For(recording, l)).ToList();
        }

        if (SelectedCompareRecording?.Recording.Id != recording.Id)
        {
            return;
        }

        _suppress = true;
        try
        {
            Fill(CompareLaps, [LapOption.None, .. options]);
            var best = options.FirstOrDefault(o => o.Lap!.IsBestLap) ?? options.Where(o => o.Lap!.HasTime).MinBy(o => o.Lap!.LapTimeMs);
            SelectedCompareLap = best ?? LapOption.None;
            _choice = LapStepping.Shown(best?.Key, BestLap?.Key);
        }
        finally
        {
            _suppress = false;
        }

        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        if (_recording is not { } recording || SelectedLap?.Lap is not { } lap)
        {
            return;
        }

        var compared = LapStepping.Reference(SelectedLap.Key!.Value, _choice, BestLap?.Key);
        var reference = compared is null ? null : CompareLaps.Concat(LapOptions).FirstOrDefault(o => o.Key == compared);
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var samples = await GetSamplesAsync(new LapKey(recording.Id, lap.LapNumber));
            var referenceSamples = reference?.Key is { } key ? await GetSamplesAsync(key) : null;
            var corners = await GetCornersAsync(recording, samples);
            if (version != _loadVersion)
            {
                return;
            }

            (_lap, _reference, _lapCorners) = (lap, reference, corners);
            Show(recording, lap, reference, samples, referenceSamples);
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Laps of a live recording keep growing, so only finished recordings are cached.</summary>
    private bool IsLive(long recordingId) => recordingId == _runtime.Recorder.ActiveRecordingId;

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

    /// <summary>The recording's corners, from its fastest valid lap recorded all the way round, so that stepping never renumbers them; without one, from <paramref name="lap"/>.</summary>
    private async Task<IReadOnlyList<LapCorner>> GetCornersAsync(RecordingInfo recording, IReadOnlyList<TelemetrySample> lap)
    {
        if (_corners.TryGetValue(recording.Id, out var known))
        {
            return known;
        }

        var fastestFirst = LapOptions.Where(o => o.Lap is { IsValid: true, HasTime: true } && o.Key!.Value.RecordingId == recording.Id)
            .OrderBy(o => o.Lap!.LapTimeMs).Select(o => o.Key!.Value).ToList();
        foreach (var key in fastestFirst)
        {
            // The lap the recording was started on has no corners before that place.
            var samples = await GetSamplesAsync(key);
            if (!LapTrace.StartsByTheLine(samples))
            {
                continue;
            }

            var corners = LapCorners.Find(samples);
            if (!IsLive(recording.Id))
            {
                _corners[recording.Id] = corners;
            }

            return corners;
        }

        return LapCorners.Find(lap);
    }

    private string ReferenceLabel(LapOption reference) =>
        reference.Recording!.Id == _recording?.Id ? $"L{reference.Lap!.LapNumber}" : $"L{reference.Lap!.LapNumber} #{reference.Recording.Id}";

    private void Show(RecordingInfo recording, LapRecord lap, LapOption? reference, IReadOnlyList<TelemetrySample> samples, IReadOnlyList<TelemetrySample>? referenceSamples)
    {
        var referenceLap = reference?.Lap;
        Context = $"{recording.TrackName} · {SessionTypes.Name(recording.SessionType)} · #{recording.Id}".ToUpperInvariant();
        Help = Loc.F(HelpFormat, samples.Count);
        LapTime = TimeFormat.Lap(lap.LapTimeMs);
        Compound = lap.Compound;
        TrackName = recording.TrackName.ToUpperInvariant();
        HasReference = referenceSamples is { Count: > 0 };
        ReferenceLegend = reference is null ? "" : ReferenceLabel(reference).ToUpperInvariant();

        DeltaChip = referenceLap is { HasTime: true } && lap.HasTime ? DeltaTo(lap.LapTimeMs, referenceLap.LapTimeMs)
            : lap.IsBestLap ? Chip.Filled("BEST", Palette.SessionBest)
            : null;
        Outline = _runtime.Tracks.ForTrackId(recording.TrackId);
        Samples = samples;
        ReferenceSamples = referenceSamples;
        HasData = samples.Count > 0;
        BuildCharts(samples, referenceSamples);
    }

    private static Chip DeltaTo(uint ms, uint referenceMs) => (int)ms - (int)referenceMs is var delta && delta <= 0
        ? Chip.Filled("▼ " + TimeFormat.Delta(delta).Replace('-', '−'), Palette.Faster)
        : Chip.Outlined("▲ " + TimeFormat.Delta(delta), Palette.Slower);

    private void BuildCharts(IReadOnlyList<TelemetrySample> samples, IReadOnlyList<TelemetrySample>? reference)
    {
        if (_lap is not { } lap)
        {
            return;
        }

        var mode = SelectedXAxis.Mode;
        var trace = new LapTrace(samples);

        // On the time axis a corner driven before the recording started has no place.
        var corners = mode == XAxisMode.LapTime && samples.Count > 0 ? [.. _lapCorners.Where(c => c.End > samples[0].LapDistance)] : _lapCorners;
        var marks = new TraceMarks(corners, trace.Sectors(lap));
        double At(double metres) => mode == XAxisMode.LapTime ? trace.TimeAt(metres) : metres;

        var (left, right) = TraceCatalog.FullRange(samples, mode);
        ChartSync.SetFullRange(left, right);
        BandCorners = [.. marks.Corners.Where(c => c.Start < trace.Length).Select(c => new BandCorner(At(c.Start), At(c.End), c.Number))];
        BandSectors = [.. marks.Sectors.Select(s => SectorOf(s, At(s.Start), At(s.End), lap, _reference?.Lap))];

        List<TraceLap> laps = [new($"L{lap.LapNumber}", Palette.LapHex[0], samples)];
        if (_reference is not null && reference is { Count: > 0 })
        {
            laps.Add(new TraceLap(ReferenceLabel(_reference), Palette.LapHex[1], reference));
        }

        var rows = TraceCatalog.Build(laps, mode, marks);
        for (var i = 0; i < rows.Count; i++)
        {
            Tabs[i].Rows = rows[i].Rows;
        }

        ReadValues();
    }

    private static BandSector SectorOf(LapSector sector, double x0, double x1, LapRecord lap, LapRecord? reference)
    {
        static uint Time(LapRecord of, int number) => number switch { 1 => of.Sector1Ms, 2 => of.Sector2Ms, _ => of.Sector3Ms };
        var ms = Time(lap, sector.Number);
        return new BandSector(x0, x1, $"S{sector.Number}", TimeFormat.Sector(ms),
            reference is not null && Time(reference, sector.Number) is > 0 and var other ? DeltaTo(ms, other) : Chip.Empty);
    }

    /// <summary>The value column at the cursor; only the tab on screen needs it.</summary>
    private void ReadValues()
    {
        foreach (var row in SelectedTab?.Rows ?? [])
        {
            row.ReadAt(ChartSync.CursorX);
        }
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
