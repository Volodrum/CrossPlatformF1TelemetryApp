using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

/// <summary>Laps, stints beside the other sessions' and position history of one session (live or stored).</summary>
public sealed partial class SessionViewModel(TelemetryRuntime runtime, PickedLaps picked, LapTableViewModel table, ILogger<SessionViewModel> log) : ObservableObject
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

    [ObservableProperty] public partial ChartModel? PositionChart { get; set; }

    /// <summary>LAPS: the laps by stint, and the picks.</summary>
    public LapTableViewModel Table { get; } = table;

    public ObservableCollection<LapRowViewModel> Laps => Table.Rows;

    public StintsViewModel Stints { get; } = new();

    public IReadOnlyList<LapRecord> ClassifiedLaps { get; private set; } = [];

    /// <summary>How the open session was driven, worked out with <see cref="ClassifiedLaps"/>.</summary>
    public SessionAnalysis? Analysis { get; private set; }

    /// <summary>Raised when the open session's laps were read, also again while it is recorded.</summary>
    public event Action? LapsRead;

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
                Table.Show(Stints.Rows);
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
            Table.Show(Stints.Rows);
        }

        IsHubOnly = _saved is not null;
        Recording = session?.Info;
        if (session is null)
        {
            Header = "Select a recording";
            HeaderPlate = HeaderDetail = "";
            Table.Show(null, [], null, saved: false);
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
        Table.Show(recording, laps, analysis, IsHubOnly);
        CompareAgain();
        LapsRead?.Invoke();

        // A lap undone by a flashback leaves the picks, also while no lap is open.
        var numbers = laps.Select(l => l.LapNumber).ToHashSet();
        picked.Picks = picked.Picks.Keep(l => l.RecordingId != recording.Id || numbers.Contains(l.LapNumber));
    }

    private static ChartModel? Positions(double[] x, double[] positions, string label, bool isTime) =>
        x.Length == 0 ? null : new("Race position", [new ChartSeries("Position", Palette.TextHiHex, x, positions)], XLabel: label, InvertY: true, IntegerY: true, YPrefix: "P", XIsTime: isTime);
}
