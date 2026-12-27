using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

public sealed record LapRowViewModel(
    LapRecord Lap,
    int Index,
    Chip LapTime,
    Chip S1,
    Chip S2,
    Chip S3,
    string Delta,
    IBrush DeltaBrush,
    string Position)
{
    public string Label => $"L{Lap.LapNumber}";
    public string Compound => Lap.Compound;
    public string TyreText => Lap.LapType == LapType.Regular ? $"{Lap.Compound.ToUpperInvariant()} {Lap.ActualCompound}" : Lap.LapType switch { LapType.Pit => "PIT", LapType.SafetyCar => "SC", LapType.RedFlag => "RED", _ => "VSC" };
    public IBrush TyreBrush => Lap.LapType == LapType.Regular ? Palette.TextMid : Palette.Slower;
}

public sealed record WheelRate(string Label, string Rate, IBrush Background, IBrush Foreground, IBrush Border);

public sealed record LapBar(string Label, double Height, IBrush Fill);

public sealed record PitStopRowViewModel(PitStopAnalysis Stop)
{
    public string Laps => $"L{Stop.InLap}–{Stop.OutLap}";
    public string FromCompound => Stop.FromCompound;
    public string ToCompound => Stop.ToCompound;
    public string Loss => $"{Stop.LossSeconds:0.0}";
    public string Detail => Stop.PitLaneSeconds is { } lane
        ? $"Pit lane {lane:0.0} s · stationary {Stop.StationarySeconds ?? 0:0.0} s"
        : "Pit-lane timer not recorded (older recording)";
}

public sealed record StintViewModel(StintAnalysis Stint, IReadOnlyList<LapBar> Bars, FuelEffect FuelEffect)
{
    public string Header => $"Stint {Stint.StintNumber} · {Stint.Compound}";
    public string Laps => $"L{Stint.StartLap}–{Stint.EndLap} · {Stint.RegularLapCount} clean";
    public string Compound => Stint.Compound;
    public bool HasData => Stint.RegularLapCount > 0;
    public bool HasPace => Stint.PaceLapCount >= 2;

    public string Lifespan => HasData ? $"{Stint.TyreLifespanLaps:0.0}" : "—";
    public string LifespanNote => HasData ? $"{Stint.AverageWearCombined:0.00}% wear per lap combined, to the wear limit" : "Drive one clean flying lap to build projections";
    public IReadOnlyList<WheelRate> Wheels { get; } = Enumerable.Range(0, 4).Select(i =>
    {
        var limiting = Stint.LimitingTyre?.Name == WheelValues.Names[i];
        var (bg, fg, border) = limiting ? (Palette.Raised, Palette.Slower, Palette.Slower) : (Palette.Raised, Palette.TextHi, Palette.Raised);
        return new WheelRate($"{WheelValues.ShortNames[i]} · {Stint.EndWear[i]:0.0}%", $"+{Stint.AverageWearPerLap[i]:0.00}", bg, fg, border);
    }).ToList();
    public bool HasLimiting => Stint.LimitingTyre is not null;
    public string LimitingName => Stint.LimitingTyre is { } t ? $"LIMITING TYRE · {WheelValues.ShortNames[Array.IndexOf(WheelValues.Names, t.Name)]}" : "";
    public string LimitingLaps => Stint.LimitingTyre is { } t ? $"{Math.Max(0, Math.Floor(t.LapsRemaining)):0} LAPS" : "";

    public string Pace => HasPace ? $"{Stint.FuelCorrectedDegradationPerLap:+0.000;−0.000}" : "—";
    public IBrush PaceBrush => !HasPace ? Palette.TextLo : Stint.FuelCorrectedDegradationPerLap > 0 ? Palette.Slower : Palette.Faster;
    public string PaceNote => HasPace ? $"{Stint.TotalStintTimeLoss:+0.00;−0.00} s over {Stint.PaceLapCount} clean laps, with the fuel burn taken out" : "Needs 2+ clean laps for the pace regression";
    /// <summary>Everything behind the degradation figure, for its tooltip.</summary>
    public string PaceTip => HasPace ? $"{PaceNote}. {RawPaceNote}" : PaceNote;

    public string RawPaceNote => HasPace
        ? $"Raw lap times {Stint.PaceDegradationPerLap:+0.000;−0.000} s/lap. Fuel effect {FuelEffect.SecondsPerKg:0.000} s/kg, {FuelEffect.Basis}."
        : "";
    public string Best => Stint.BestLapFormatted;
    public string Average => Stint.AverageLapFormatted;

    public string Fuel => HasData ? $"{Stint.AverageFuelPerLap:0.00}" : "—";
    public string FuelNote => HasData ? $"{Stint.TotalFuelUsed:0.0} kg used on clean laps this stint" : "-";
}

/// <summary>The strategy tab's pages.</summary>
public enum StrategyPage
{
    /// <summary>What happened in this session: stints, pit stops, positions, the fuel calculator.</summary>
    Session,

    /// <summary>What to do in the race: the track's compound library and the ranked plans.</summary>
    Plans,

    /// <summary>What the plans rest on at this track, and what to drive to measure the rest.</summary>
    Guide,
}

/// <summary>Laps list, race-strategy post-mortem and position history for one recording (live or stored).</summary>
public sealed partial class SessionViewModel(TelemetryRuntime runtime, SettingsService settings) : ObservableObject
{
    private CancellationTokenSource? _loadCts;

    [ObservableProperty] public partial StrategyPage StrategyPage { get; set; }
    public bool IsSessionPage => StrategyPage == StrategyPage.Session;
    public bool IsPlansPage => StrategyPage == StrategyPage.Plans;
    public bool IsGuidePage => StrategyPage == StrategyPage.Guide;

    partial void OnStrategyPageChanged(StrategyPage value)
    {
        OnPropertyChanged(nameof(IsSessionPage));
        OnPropertyChanged(nameof(IsPlansPage));
        OnPropertyChanged(nameof(IsGuidePage));
    }

    [RelayCommand]
    private void SetStrategyPage(StrategyPage page) => StrategyPage = page;

    /// <summary>The open session's recording; for one kept only in the hub, its hub copy as one (see <see cref="HubSession.AsRecording"/>).</summary>
    [ObservableProperty] public partial RecordingInfo? Recording { get; set; }

    /// <summary>Its recording was deleted: the laps, stints, pit stops and positions are the hub's, and there is no telemetry to open.</summary>
    [ObservableProperty] public partial bool IsHubOnly { get; private set; }

    // The hub copy it is read from when it has no recording.
    private HubSession? _saved;

    [ObservableProperty] public partial string Header { get; set; } = "Select a recording";

    /// <summary>The session's type, on the plate over the title, and its laps beside it (empty with no recording).</summary>
    [ObservableProperty] public partial string HeaderPlate { get; set; } = "";

    [ObservableProperty] public partial string HeaderDetail { get; set; } = "";

    /// <summary>The four figures over the tabs.</summary>
    public SessionFactsViewModel Facts { get; } = new();

    [ObservableProperty] public partial LapRowViewModel? SelectedLap { get; set; }
    [ObservableProperty] public partial StintViewModel? SelectedStint { get; set; }
    [ObservableProperty] public partial ChartModel? PositionChart { get; set; }
    [ObservableProperty] public partial int TargetLaps { get; set; } = 10;
    [ObservableProperty] public partial string FuelForTarget { get; set; } = "—";

    public ObservableCollection<LapRowViewModel> Laps { get; } = [];
    public ObservableCollection<StintViewModel> Stints { get; } = [];
    public ObservableCollection<PitStopRowViewModel> PitStops { get; } = [];

    /// <summary>The strategy optimiser: compound library of the track and race plans.</summary>
    public RacePlansViewModel Plans { get; } = new(runtime, settings);

    [ObservableProperty] public partial bool HasPitStops { get; set; }

    public IReadOnlyList<LapRecord> ClassifiedLaps { get; private set; } = [];

    /// <summary>Raised when the user picks a lap to open in the lap-detail view.</summary>
    public event Action<RecordingInfo, LapRecord>? LapOpened;

    partial void OnSelectedLapChanged(LapRowViewModel? value)
    {
        if (value is null || Recording is not { } recording)
        {
            return;
        }

        if (IsHubOnly)
        {
            Dispatcher.UIThread.Post(() => SelectedLap = null); // once the list has taken the click
            return;
        }

        LapOpened?.Invoke(recording, value.Lap);
    }

    partial void OnSelectedStintChanged(StintViewModel? value) => UpdateFuelCalculator();

    partial void OnTargetLapsChanged(int value) => UpdateFuelCalculator();

    private void UpdateFuelCalculator() =>
        FuelForTarget = SelectedStint is { HasData: true } s ? $"{s.Stint.FuelForLaps(TargetLaps):0.00}" : "—";

    public async Task LoadAsync(SessionEntry? session)
    {
        _loadCts?.Cancel(); // a session still being read must not show over this one
        _saved = session is { Recording: null } ? session.Saved : null;
        IsHubOnly = _saved is not null;
        Recording = session?.Info;
        if (session is null)
        {
            Header = "Select a recording";
            HeaderPlate = HeaderDetail = "";
            Laps.Clear();
            Stints.Clear();
            PitStops.Clear();
            HasPitStops = false;
            PositionChart = null;
            Plans.Clear();
            return;
        }

        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (Recording is not { } recording)
        {
            return;
        }

        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        if (_saved is { } saved)
        {
            await ShowSavedAsync(saved, recording);
            return;
        }

        try
        {
            var fresh = await runtime.Store.GetRecordingAsync(recording.Id, cts.Token) ?? recording;
            var laps = await runtime.Analysis.GetClassifiedLapsAsync(fresh, cts.Token);
            var analysis = await runtime.Analysis.AnalyzeAsync(fresh, laps, cts.Token);
            var positions = await runtime.Store.GetPositionHistoryAsync(fresh.Id, 500, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Recording = fresh;
            Show(fresh, laps, analysis);
            PositionChart = Positions([.. positions.Select(p => p.SessionTime)], [.. positions.Select(p => (double)p.Position)], "Session time", isTime: true);
            await Plans.LoadAsync(fresh, laps.Count > 0 ? laps[^1].LapNumber : 0);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>A session kept only in the hub: the laps it was saved with, analysed again as its recording was.</summary>
    private async Task ShowSavedAsync(HubSession saved, RecordingInfo recording)
    {
        var race = runtime.Analysis.Restore(saved);
        var laps = race?.Laps ?? [];
        Show(recording, laps, race?.Analysis);

        // The hub keeps no trace of the positions, only the one at the end of each lap.
        var placed = laps.Where(l => l.CarPosition is not null).ToList();
        PositionChart = Positions([.. placed.Select(l => (double)l.LapNumber)], [.. placed.Select(l => (double)l.CarPosition!.Value)], "Lap", isTime: false);
        await Plans.LoadTrackAsync(recording.Format, recording.TrackId, recording.TrackName);
    }

    private void Show(RecordingInfo recording, IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis)
    {
        ClassifiedLaps = laps;
        Header = recording.TrackName;
        HeaderPlate = SessionTypes.Name(recording.SessionType);
        HeaderDetail = SessionStatus.Laps(laps.Count(l => l.HasTime));
        Facts.Show(SessionFacts.Of(laps, analysis), recording.SessionType, recording.Id == runtime.Recorder.ActiveRecordingId);
        FillLaps(laps);
        FillStints(analysis);
    }

    private static ChartModel Positions(double[] x, double[] positions, string label, bool isTime) =>
        new("Race position", [new ChartSeries("Position", "#C77DFF", x, positions)], XLabel: label, InvertY: true, IntegerY: true, YPrefix: "P", XIsTime: isTime);

    private void FillLaps(IReadOnlyList<LapRecord> laps)
    {
        var bestMs = laps.Where(l => l.HasTime).Select(l => l.LapTimeMs).DefaultIfEmpty().Min();
        Laps.Clear();
        for (var i = 0; i < laps.Count; i++)
        {
            var lap = laps[i];
            var delta = lap.HasTime && bestMs > 0 ? (int)lap.LapTimeMs - (int)bestMs : (int?)null;
            var time = TimeFormat.Lap(lap.LapTimeMs);
            Laps.Add(new LapRowViewModel(
                lap, i + 1,
                !lap.HasTime ? Chip.Empty : lap.IsBestLap ? Chip.Filled(time, Palette.SessionBest) : lap.IsValid ? Chip.Plain(time, Palette.TextHi) : Chip.Outlined(time, Palette.Danger),
                SectorChip(lap.Sector1Ms, lap.IsBestSector1),
                SectorChip(lap.Sector2Ms, lap.IsBestSector2),
                SectorChip(lap.Sector3Ms, lap.IsBestSector3),
                delta switch { null => "—", 0 => "BEST", _ => TimeFormat.Delta(delta.Value) },
                delta switch { null => Palette.TextLo, 0 => Palette.SessionBest, _ => Palette.Slower },
                lap.CarPosition is { } p ? $"P{p}" : "—"));
        }
    }

    private static Chip SectorChip(uint ms, bool best) =>
        ms == 0 ? Chip.Empty : best ? Chip.Filled(TimeFormat.Sector(ms), Palette.SessionBest) : Chip.Plain(TimeFormat.Sector(ms), Palette.TextHi);

    private void FillStints(SessionAnalysis? analysis)
    {
        var selected = SelectedStint?.Stint.StintNumber;
        Stints.Clear();
        foreach (var stint in analysis?.Stints ?? [])
        {
            Stints.Add(new StintViewModel(stint, BuildBars(stint), analysis!.FuelEffect));
        }

        PitStops.Clear();
        foreach (var stop in analysis?.PitStops ?? [])
        {
            PitStops.Add(new PitStopRowViewModel(stop));
        }

        HasPitStops = PitStops.Count > 0;

        SelectedStint = Stints.FirstOrDefault(s => s.Stint.StintNumber == selected) ?? Stints.LastOrDefault();
    }

    /// <summary>Lap-time bars for the pace card: clean laps of the stint, scaled between the fastest and slowest.</summary>
    private List<LapBar> BuildBars(StintAnalysis stint)
    {
        var laps = ClassifiedLaps.Where(l => l.LapNumber >= stint.StartLap && l.LapNumber <= stint.EndLap && l.LapType == LapType.Regular && l.HasTime).ToList();
        if (laps.Count == 0)
        {
            return [];
        }

        double min = laps.Min(l => l.LapTimeMs), max = laps.Max(l => l.LapTimeMs);
        var span = Math.Max(1, max - min);
        return laps.Select(l => new LapBar($"L{l.LapNumber}", 24 + (l.LapTimeMs - min) / span * 76, l.LapTimeMs == min ? Palette.SessionBest : Palette.LineStrong)).ToList();
    }
}
