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
using Microsoft.Extensions.Logging;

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

/// <summary>Laps, stints beside the other sessions' and position history of one session (live or stored).</summary>
public sealed partial class SessionViewModel(TelemetryRuntime runtime, PickedLaps picked, ILogger<SessionViewModel> log) : ObservableObject
{
    private CancellationTokenSource? _loadCts;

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
    [ObservableProperty] public partial ChartModel? PositionChart { get; set; }

    public ObservableCollection<LapRowViewModel> Laps { get; } = [];

    public StintsViewModel Stints { get; } = new();

    public IReadOnlyList<LapRecord> ClassifiedLaps { get; private set; } = [];

    /// <summary>How the open session was driven, worked out with <see cref="ClassifiedLaps"/>.</summary>
    public SessionAnalysis? Analysis { get; private set; }

    /// <summary>Raised to open the lap page with the picked laps.</summary>
    public event Action<RecordingInfo>? LapsOpened;

    /// <summary>Raised when the open session's laps were read, also again while it is recorded.</summary>
    public event Action? LapsRead;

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

        picked.Picks = LapPicks.Of(new LapKey(recording.Id, value.Lap.LapNumber));
        LapsOpened?.Invoke(recording);
    }

    // The comparison is to be worked out once a page that shows it is on screen, and which working out is the newest.
    private bool _compareDue;
    private int _compareVersion;

    /// <summary>A page with the comparison is on screen: only then is it worked out, which takes reading the whole track.</summary>
    public bool ShowsComparison
    {
        get;
        set
        {
            field = value;
            _ = CompareAsync();
        }
    }

    /// <summary>The session's laps, or the other sessions at its track, changed.</summary>
    public void CompareAgain()
    {
        _compareDue = true;
        _ = CompareAsync();
    }

    private async Task CompareAsync()
    {
        if (!ShowsComparison || !_compareDue || Recording is not { } recording)
        {
            return;
        }

        _compareDue = false;
        var (version, saved, laps) = (++_compareVersion, _saved, ClassifiedLaps);
        try
        {
            var comparison = await Task.Run(() => runtime.Analysis.CompareWithOthersAsync(recording, saved));
            if (version == _compareVersion)
            {
                Stints.Show(comparison, laps);
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Comparing session {Id} with the others at its track failed", recording.Id);
        }
    }

    public async Task LoadAsync(SessionEntry? session)
    {
        _loadCts?.Cancel(); // a session still being read must not show over this one
        _saved = session is { Recording: null } ? session.Saved : null;
        if (session?.Info.Id != Recording?.Id)
        {
            // Nothing of the session before stays on show.
            _compareVersion++;
            Stints.Show(null, []);
        }

        IsHubOnly = _saved is not null;
        Recording = session?.Info;
        if (session is null)
        {
            Header = "Select a recording";
            HeaderPlate = HeaderDetail = "";
            Laps.Clear();
            PositionChart = null;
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
            ShowSaved(saved, recording);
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
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>A session kept only in the hub: the laps it was saved with, analysed again as its recording was.</summary>
    private void ShowSaved(HubSession saved, RecordingInfo recording)
    {
        var race = runtime.Analysis.Restore(saved);
        var laps = race?.Laps ?? [];
        Show(recording, laps, race?.Analysis);

        // The hub keeps no trace of the positions, only the one at the end of each lap.
        var placed = laps.Where(l => l.CarPosition is not null).ToList();
        PositionChart = Positions([.. placed.Select(l => (double)l.LapNumber)], [.. placed.Select(l => (double)l.CarPosition!.Value)], "Lap", isTime: false);
    }

    private void Show(RecordingInfo recording, IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis)
    {
        (ClassifiedLaps, Analysis) = (laps, analysis);
        Header = recording.TrackName;
        HeaderPlate = SessionTypes.Name(recording.SessionType);
        HeaderDetail = SessionStatus.Laps(laps.Count(l => l.HasTime));
        Facts.Show(SessionFacts.Of(laps, analysis), recording.SessionType, recording.Id == runtime.Recorder.ActiveRecordingId);
        FillLaps(laps);
        CompareAgain();
        LapsRead?.Invoke();
    }

    private static ChartModel? Positions(double[] x, double[] positions, string label, bool isTime) =>
        x.Length == 0 ? null : new("Race position", [new ChartSeries("Position", Palette.TextHiHex, x, positions)], XLabel: label, InvertY: true, IntegerY: true, YPrefix: "P", XIsTime: isTime);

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
}
