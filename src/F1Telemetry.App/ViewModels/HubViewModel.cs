using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Hub;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

public enum HubPage
{
    Sessions,
    Strategy,
    Energy,
    Guide,
    Tune,
    Library,
}

/// <summary>A track (in one game format) with sessions recorded or saved there.</summary>
public sealed record HubTrackOption(GameFormat Format, int TrackId, string Name)
{
    public string Game => Core.Games.GameCatalog.FormatName(Format);
}

/// <summary>A game session type (see <see cref="SessionTypes"/>), for the hub's session column.</summary>
public sealed record SessionTypeOption(int Type, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A session at the hub's track: a recording, saved or not, or a saved session whose recording was deleted.</summary>
public sealed partial class HubSessionRowViewModel : ObservableObject
{
    private readonly Action<HubSessionRowViewModel> _lengthChanged;
    private readonly Action<HubSessionRowViewModel> _typeChanged;
    private bool _loading = true;

    public HubSessionRowViewModel(TrackSession session, int lapsNow, bool isLive, Action<HubSessionRowViewModel> lengthChanged,
        Action<HubSessionRowViewModel> typeChanged)
    {
        Session = session;
        LapsNow = lapsNow;
        IsLive = isLive;
        _lengthChanged = lengthChanged;
        _typeChanged = typeChanged;
        Length = LengthOptions.FirstOrDefault(o => o.Length == session.RaceLength) ?? LengthOptions[0];
        Type = TypeOptions.FirstOrDefault(o => o.Type == session.SessionType) ?? new SessionTypeOption(session.SessionType, SessionTypes.Name(session.SessionType).ToUpperInvariant());
        _loading = false;
    }

    /// <summary>Any length, then each length the game offers.</summary>
    public static IReadOnlyList<RaceLengthOption> LengthOptions { get; } =
        [new(0, "ANY LENGTH"), .. RaceLengths.All.Select(l => new RaceLengthOption(l, RaceLengths.Name(l).ToUpperInvariant()))];

    /// <summary>Every session type the game sends (its <c>m_sessionType</c>), unknown first.</summary>
    public static IReadOnlyList<SessionTypeOption> TypeOptions { get; } =
        [.. Enumerable.Range(0, SessionTypes.TimeTrial + 1).Select(t => new SessionTypeOption(t, SessionTypes.Name(t).ToUpperInvariant()))];

    /// <summary>What kind of session it was: filled in from the game, and can be corrected (not while it is recorded).</summary>
    [ObservableProperty] public partial SessionTypeOption? Type { get; set; }

    partial void OnTypeChanged(SessionTypeOption? value)
    {
        if (!_loading && value is not null && value.Type != Session.SessionType)
        {
            _typeChanged(this);
        }
    }

    public bool CanChangeType => !IsLive;

    public bool IsRace => SessionTypes.IsRace(Type?.Type ?? Session.SessionType);

    public string TypeTip => IsLive
        ? "Read from the game while the session is recorded."
        : Session.SessionType == 0
            ? "The game sent no session type for this recording. Pick what it was: practice and qualifying count for their weekend's race, a race keeps its standing start out of its pace."
            : "Read from the game. Change it only if the game got it wrong: practice and qualifying count for their weekend's race, a race keeps its standing start out of its pace.";

    /// <summary>The race-length column explained for this row: the game sends a race's length, never a practice's.</summary>
    public string LengthTip => IsRace
        ? "The race length this race's tyre wear and fuel count for, read from the game."
        : RaceLengths.IsKnown(Session.RaceLength)
            ? "The race this session prepares for: its tyre wear and fuel count for that length. Filled in from the race of the same weekend."
            : "The race this session prepares for. The game doesn't send it in practice or qualifying: it is filled in once the race of the same weekend is recorded, or pick it here. ANY LENGTH counts it for every length.";

    public TrackSession Session { get; }

    /// <summary>Timed laps the recording has now (the saved copy's when it has none).</summary>
    public int LapsNow { get; }

    /// <summary>Being recorded right now: it can be saved, not deleted.</summary>
    public bool IsLive { get; }

    [ObservableProperty] public partial bool IsChecked { get; set; }

    [ObservableProperty] public partial RaceLengthOption? Length { get; set; }

    partial void OnLengthChanged(RaceLengthOption? value)
    {
        if (!_loading && value is not null)
        {
            _lengthChanged(this);
        }
    }

    public int RaceLength => Length?.Length ?? 0;

    /// <summary>Saved, but the recording has laps since (it was saved while being recorded).</summary>
    public bool Changed => Session is { Saved: { } saved, HasRecording: true } && LapsNow != saved.Laps;

    public bool CanSave => Session.HasRecording;

    public bool CanDeleteRecording => Session is { IsSaved: true, HasRecording: true } && !Changed && !IsLive;

    public string Title => $"{SessionTypes.Name(Session.SessionType)} · {When}";

    /// <summary>When it was driven, the row's heading (its type has its own column).</summary>
    public string When => Session.StartTime.LocalDateTime.ToString("d MMM yyyy · HH:mm", CultureInfo.InvariantCulture);

    public string Detail
    {
        get
        {
            var best = Session.Saved?.BestLapMs is > 0 and var ms && !Changed ? $" · best {TimeFormat.Lap(ms)}" : "";
            var laps = LapsNow == 1 ? "1 lap" : $"{LapsNow} laps";
            var id = Session.Recording is { } r ? $" · recording #{r.Id}" : "";
            return laps + best + id;
        }
    }

    public Chip Status => Session switch
    {
        { IsSaved: true, HasRecording: false } => Chip.Outlined("HUB ONLY", Palette.Faster),
        { IsSaved: true } when Changed => Chip.Outlined("CHANGED", Palette.Slower),
        { IsSaved: true } => Chip.Filled("SAVED", Palette.Faster),
        _ when IsLive => Chip.Outlined("RECORDING", Palette.Info),
        _ => Chip.Outlined("NOT SAVED", Palette.Slower),
    };

    public string StatusTip => Session switch
    {
        { IsSaved: true, HasRecording: false } => "Kept in the hub only: the recording was deleted, and the plans use what was saved.",
        { IsSaved: true } when Changed => "The recording has laps the hub copy doesn't. Save it again to update the hub.",
        { IsSaved: true } => "In the hub: the plans use the saved copy. The recording can be deleted without losing anything the plans use.",
        _ => "Not in the hub: the plans use the recording while it exists. Save it to keep what it taught after deleting it.",
    };
}

/// <summary>One thing the plans rest on at a track, as a line of the guide page: open, it shows how to measure it and why.</summary>
/// <param name="guide">The guide it is from ("RACE STRATEGY", "ENERGY").</param>
public sealed partial class HubTodoRow(string guide, GuideItem item) : ObservableObject
{
    public string Guide { get; } = guide;

    public GuideItem Item { get; } = item;

    public GuideRowViewModel Row { get; } = new(item);

    public string Session => Item.Session switch
    {
        GuideSession.Race => "RACE",
        GuideSession.Qualifying => "QUALIFYING",
        _ => "PRACTICE",
    };

    /// <summary>What to do in a few words, or what is recorded once it is measured.</summary>
    public string Line => Item.State == GuideState.Done ? Item.Have : Item.Short.Length > 0 ? Item.Short : Item.Do;

    [ObservableProperty] public partial bool IsOpen { get; set; }

    /// <summary>The details, only while the line is open: a closed one draws no picture.</summary>
    public HubTodoRow? Details => IsOpen ? this : null;

    partial void OnIsOpenChanged(bool value) => OnPropertyChanged(nameof(Details));

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}

/// <summary>One figure before and after a save, in the preview.</summary>
public sealed record HubCompareRow(string Group, string Label, string Before, string After)
{
    public bool IsChange => Before != After;

    public IBrush AfterBrush => IsChange ? Palette.TextHi : Palette.TextMid;
}

/// <summary>
/// The track hub: per track, the sessions saved (what the strategy, energy and setup views learned from them, kept
/// after their recordings are deleted) and those not yet saved; the strategy and ERS plans the hub gives; and the setup
/// library. Sessions are saved only on request, after a preview of what changes.
/// </summary>
public sealed partial class HubViewModel : ObservableObject
{
    private readonly TelemetryRuntime _runtime;
    private readonly ILogger _log;
    private readonly List<TrackSession> _pending = [];
    private int _version;
    private int _listVersion;
    private int _libraryVersion;

    /// <summary>The hub was opened or its recordings changed: the setups card needs reading again too.</summary>
    private bool _setupsDue;

    /// <summary>What was asked for at the open track: each page's data is loaded once, until that changes.</summary>
    private readonly Dictionary<HubPage, Task> _loaded = [];

    /// <summary>The open track's car model and planner laps, which the energy page and the data guide share.</summary>
    private Task<(ErsCarModel Model, PlanInputs? Inputs, string Unavailable)>? _energy;

    /// <summary>The energy half of the data guide; null until it is built for the open track.</summary>
    private DataGuide? _energyGuide;

    /// <summary>Where a click on a track leads from the setups pages.</summary>
    private HubPage _trackPage = HubPage.Sessions;

    public HubViewModel(TelemetryRuntime runtime, SettingsService settings, SetupsViewModel setups, TuneViewModel tune, ILogger<HubViewModel> log, ILogger<EnergyPlanViewModel> planLog)
    {
        _runtime = runtime;
        _log = log;
        Setups = setups;
        Tune = tune;
        Plans = new RacePlansViewModel(runtime, settings);
        EnergyPlan = new EnergyPlanViewModel(planLog) { Unit = EnergyUnit.Percent };
        Facts = new HubFactsViewModel(Plans, EnergyPlan);
        Plans.PropertyChanged += (_, e) =>
        {
            // Another race length has its own guide.
            if (e.PropertyName == nameof(RacePlansViewModel.GuideData) && _energyGuide is not null)
            {
                ShowGuides();
            }

            if (e.PropertyName == nameof(RacePlansViewModel.Basis) && IsStrategyPage)
            {
                OnPropertyChanged(nameof(PageHelp));
            }
        };
        Plans.Fuel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FuelViewModel.Basis) && IsStrategyPage)
            {
                OnPropertyChanged(nameof(PageHelp));
            }
        };
        EnergyPlan.PlanChanged += _ =>
        {
            if (IsEnergyPage)
            {
                OnPropertyChanged(nameof(PageHelp));
            }
        };
        setups.LibraryChanged += async () =>
        {
            // A name is saved at every key: read the setups again once the typing has stopped.
            var version = ++_libraryVersion;
            await Task.Delay(400);
            if (version == _libraryVersion)
            {
                await Tune.LoadAsync();
            }
        };
        runtime.Hub.Changed += (format, trackId) =>
        {
            if (Current is { Track: var track } && track.Format == format && track.TrackId == trackId && !_saving)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = LoadAsync());
            }
        };

        // A finished recording is a new session for the list, and brings a setup test its laps.
        runtime.Recorder.StateChanged += state => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (state.Change == Core.Recording.RecordingChange.Stopped && IsShown)
            {
                _ = LoadAsync();
            }
        });
    }

    private bool _saving;

    public SetupsViewModel Setups { get; }

    /// <summary>Changing a setup with four sliders, and testing the change.</summary>
    public TuneViewModel Tune { get; }

    /// <summary>The track's race plans, and the fuel of the one picked, from the hub and its unsaved recordings.</summary>
    public RacePlansViewModel Plans { get; }

    /// <summary>The track's ERS plan from the hub and its unsaved recordings.</summary>
    public EnergyPlanViewModel EnergyPlan { get; }

    /// <summary>Recordings were deleted here: the sidebar's list needs reading again.</summary>
    public event Action? RecordingsDeleted;

    [ObservableProperty] public partial HubPage Page { get; set; } = HubPage.Sessions;

    /// <summary>The track its pages show; it stays open behind the setups pages.</summary>
    [ObservableProperty] public partial HubTrackRowViewModel? Current { get; private set; }

    /// <summary>The hub is the page on screen (set by the window): the list's scores are filled in only then.</summary>
    public bool IsShown { get; set; }

    /// <summary>The key facts or the list's scores are still being worked out.</summary>
    [ObservableProperty] public partial bool IsFilling { get; private set; }

    /// <summary>"Last driven 26 Dec · 15:28".</summary>
    public string LastDriven => Current is { } track
        ? $"Last driven {track.Info.LastDriven.LocalDateTime.ToString("d MMM · HH:mm", CultureInfo.InvariantCulture)}"
        : "";

    public string TrackTitle => Current?.Name ?? "Track hub";

    /// <summary>The figures over the open track's pages.</summary>
    public HubFactsViewModel Facts { get; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial int CheckedCount { get; set; }
    [ObservableProperty] public partial bool RemoveArmed { get; set; }
    [ObservableProperty] public partial bool DeleteArmed { get; set; }

    /// <summary>A save is waiting for confirmation: <see cref="Preview"/> shows what it changes.</summary>
    [ObservableProperty] public partial bool IsPreviewing { get; set; }

    [ObservableProperty] public partial string PreviewTitle { get; set; } = "";
    [ObservableProperty] public partial string PreviewNote { get; set; } = "";
    [ObservableProperty] public partial string EnergyNote { get; set; } = "";

    /// <summary>Every item of both data guides still to measure, by session.</summary>
    public ObservableCollection<HubTodoRow> Todo { get; } = [];

    /// <summary>The run worth the most, shown large; null when everything is measured.</summary>
    [ObservableProperty] public partial HubTodoRow? NextRun { get; private set; }

    /// <summary><see cref="Todo"/> without <see cref="NextRun"/>: a line each.</summary>
    public ObservableCollection<HubTodoRow> TodoRest { get; } = [];

    /// <summary>Not measured, and not counted as left to drive.</summary>
    public ObservableCollection<HubTodoRow> Optional { get; } = [];

    public ObservableCollection<HubTodoRow> MeasuredRows { get; } = [];

    [ObservableProperty] public partial bool ShowMeasured { get; set; }

    [RelayCommand]
    private void ToggleMeasured() => ShowMeasured = !ShowMeasured;

    /// <summary>"9 LEFT TO DRIVE".</summary>
    [ObservableProperty] public partial string TodoTitle { get; private set; } = "";

    public bool HasTodoList => Todo.Count > 0 || Optional.Count > 0;

    public bool HasMeasured => MeasuredRows.Count > 0;

    /// <summary>Everything both plans use is measured: one line in place of the next run.</summary>
    [ObservableProperty] public partial bool IsAllMeasured { get; private set; }

    /// <summary>"8 / 17", as on the strip.</summary>
    [ObservableProperty] public partial string GuideScore { get; private set; } = "";
    [ObservableProperty] public partial double GuideProgress { get; private set; }
    [ObservableProperty] public partial bool GuideLoading { get; set; }

    /// <summary>The key to the energy page's map: the deploy modes, and the battery labels at each switch.</summary>
    public IReadOnlyList<LegendEntry> MapLegend { get; } =
    [
        .. new[] { DeployModes.Overtake, DeployModes.Hotlap, DeployModes.Medium, DeployModes.None }
            .Select(mode => new LegendEntry($"{DeployModes.Letter(mode)} · {DeployModes.Name(mode).ToUpperInvariant()}",
                mode == DeployModes.None ? Palette.DeployNoneLine : Palette.DeployMode(mode), Controls.DeployMap.Widths[mode])),
    ];

    public ObservableCollection<HubTrackRowViewModel> Tracks { get; } = [];
    public ObservableCollection<HubSessionRowViewModel> Sessions { get; } = [];
    public ObservableCollection<HubCompareRow> Preview { get; } = [];

    public bool HasTracks => Tracks.Count > 0;
    public bool HasSessions => Sessions.Count > 0;
    public bool IsSessionsPage => Page == HubPage.Sessions;
    public bool IsStrategyPage => Page == HubPage.Strategy;
    public bool IsEnergyPage => Page == HubPage.Energy;
    public bool IsGuidePage => Page == HubPage.Guide;
    public bool IsTunePage => Page == HubPage.Tune;
    public bool IsLibraryPage => Page == HubPage.Library;

    /// <summary>The setups pages, which belong to no track.</summary>
    public bool IsSetupsGroup => Page is HubPage.Tune or HubPage.Library;

    /// <summary>The pages of the open track.</summary>
    public bool IsTrackGroup => !IsSetupsGroup;

    public bool HasOpenTrack => Current is not null;

    public string SetupsTitle => IsLibraryPage ? "Setup library" : "Tune a setup";

    /// <summary>What a track page is, in its ⓘ.</summary>
    public string PageHelp => Page switch
    {
        HubPage.Sessions => "Save a session to keep what it taught the strategy and energy planners: its clean laps, tyre wear and fuel, its pit stops, its part of the ERS car model, its typical and fastest laps, and the setups it ran. A saved session stays in the plans after its recording is deleted, so recordings can be cleared out without losing progress. Saving the same recording again updates it. Each session counts for a race length: the game scales tyre wear and fuel to it, so the plans take those figures from the sessions run at the length planned for.",
        HubPage.Strategy => "The track's compound library and race plans from the sessions saved to the hub and every recording here not saved to it. Pick the race length to plan for: wear, degradation, cliff and fuel come from the sessions run at it."
                            + Paragraphs(Plans.Basis, Plans.Fuel.Basis),
        HubPage.Energy => "The ERS plan of the track: race plans on the typical laps of every session here (saved and unsaved) averaged, qualifying plans on the fastest of their laps, simulated on the car model learned from all of them."
                          + (EnergyPlan.HasPlan ? Paragraphs(EnergyNote, EnergyPlan.Basis, EnergyPlan.BatteryNote, EnergyPlan.EnergyNote) : ""),
        HubPage.Guide => "Everything the race plans and the ERS plans rest on at this track, measured from the sessions saved to the hub and every recording here not saved to it, and the runs still to drive to measure the rest. Save the sessions that filled it in: what they measured stays after their recordings are deleted.",
        _ => "",
    };

    private static string Paragraphs(params string[] texts) =>
        string.Concat(texts.Where(t => t.Length > 0).Select(t => Environment.NewLine + Environment.NewLine + t));

    public string SetupsHelp => IsLibraryPage
        ? "Every setup you drive in a recorded session lands here with its track, weather and lap times. Star favourites, tick setups to export them as a .f1setups file, or import one. Select a setup to rename it, add notes and compare it with another."
        : "Say what the car should do differently and get the setup values for it, then drive both setups and see which one suits you. The rules behind the sliders come from general setup guides, not from measurements of this game, and the limits are the values found in published setups. That is why the change is judged on your own laps. Time trial is the best place to test: the conditions are the same on every lap.";

    public string SaveText => Sessions.Where(s => s.IsChecked && s.CanSave).ToList() is { Count: > 0 } save
        ? save.All(s => s.Session.IsSaved) ? $"UPDATE {save.Count} IN THE HUB…" : $"SAVE {save.Count} TO THE HUB…"
        : "SAVE TO THE HUB…";

    public string RemoveText => RemoveArmed ? $"CLICK AGAIN TO REMOVE {ToRemove.Count}" : "REMOVE";

    public string DeleteText => DeleteArmed ? $"CLICK AGAIN TO DELETE {ToDelete.Count}" : "DELETE RECORDINGS";

    public string RemoveTip => ToRemove.Count(r => !r.Session.HasRecording) is > 0 and var gone
        ? $"Take the ticked sessions out of the hub. {gone} of them {(gone == 1 ? "has" : "have")} no recording left: what the hub kept of {(gone == 1 ? "it" : "them")} is gone for good."
        : "Take the ticked sessions out of the hub. Their recordings stay and count as unsaved.";

    public string DeleteTip =>
        "Delete the recordings of the ticked sessions that are saved to the hub (samples and raw captures). The plans keep what the hub saved. "
        + "Sessions changed since they were saved, and the one being recorded, are left alone.";

    private List<HubSessionRowViewModel> ToSave => [.. Sessions.Where(s => s.IsChecked && s.CanSave)];

    private List<HubSessionRowViewModel> ToRemove => [.. Sessions.Where(s => s.IsChecked && s.Session.IsSaved)];

    private List<HubSessionRowViewModel> ToDelete => [.. Sessions.Where(s => s.IsChecked && s.CanDeleteRecording)];

    partial void OnPageChanged(HubPage value)
    {
        OnPropertyChanged(nameof(IsSessionsPage));
        OnPropertyChanged(nameof(IsStrategyPage));
        OnPropertyChanged(nameof(IsEnergyPage));
        OnPropertyChanged(nameof(IsGuidePage));
        OnPropertyChanged(nameof(IsTunePage));
        OnPropertyChanged(nameof(IsLibraryPage));
        OnPropertyChanged(nameof(IsSetupsGroup));
        OnPropertyChanged(nameof(IsTrackGroup));
        OnPropertyChanged(nameof(PageHelp));
        OnPropertyChanged(nameof(SetupsTitle));
        OnPropertyChanged(nameof(SetupsHelp));
        if (IsTrackGroup)
        {
            _trackPage = value;
        }

        MarkOpen();
        _ = ShowPageAsync();
    }

    partial void OnCurrentChanged(HubTrackRowViewModel? value)
    {
        OnPropertyChanged(nameof(HasOpenTrack));
        MarkOpen();
        RaiseTrack();
    }

    /// <summary>The row of the track on show; none while the setups are.</summary>
    private void MarkOpen()
    {
        foreach (var row in Tracks)
        {
            row.IsOpen = IsTrackGroup && row == Current;
        }
    }

    private void RaiseTrack()
    {
        OnPropertyChanged(nameof(TrackTitle));
        OnPropertyChanged(nameof(LastDriven));
    }

    partial void OnRemoveArmedChanged(bool value)
    {
        OnPropertyChanged(nameof(RemoveText));
        OnPropertyChanged(nameof(RemoveTip));
    }

    partial void OnDeleteArmedChanged(bool value) => OnPropertyChanged(nameof(DeleteText));

    [RelayCommand]
    private void SetPage(HubPage page) => Page = page;

    /// <summary>Shows a track on the track page last open.</summary>
    [RelayCommand]
    private void OpenTrack(HubTrackRowViewModel row)
    {
        if (row != Current)
        {
            CancelPreview();
            Status = "";
            Current = row;
            _ = LoadTrackAsync();
        }

        if (IsSetupsGroup)
        {
            Page = _trackPage;
        }
    }

    /// <summary>Reads the tracks and shows the open one again (the newest track recorded at, on the first visit), and the setups card.</summary>
    public async Task LoadAsync()
    {
        var version = ++_listVersion;
        try
        {
            var tracks = await _runtime.Hub.TracksAsync();
            var newest = (await _runtime.Store.GetRecordingsAsync()).FirstOrDefault(r => r.TrackId >= 0);
            var outlines = await Task.Run(() => tracks.Select(t => t.TrackId).Distinct().ToDictionary(id => id, _runtime.Tracks.ForTrackId));
            if (version != _listVersion)
            {
                return;
            }

            var rows = tracks.Select(track =>
            {
                var option = new HubTrackOption(track.Format, track.TrackId, track.Name);
                var row = Tracks.FirstOrDefault(r => r.Track == option) ?? new HubTrackRowViewModel(option, track, outlines[track.TrackId]);
                row.Update(track);
                row.ShowsGame = tracks.Any(t => t.Format != tracks[0].Format);
                return row;
            }).ToList();
            if (!rows.SequenceEqual(Tracks))
            {
                Tracks.Clear();
                foreach (var row in rows)
                {
                    Tracks.Add(row);
                }
            }

            OnPropertyChanged(nameof(HasTracks));
            var before = Current;
            Current = rows.FirstOrDefault(r => r == Current)
                        ?? rows.FirstOrDefault(r => newest is not null && r.Track.Format == newest.Format && r.Track.TrackId == newest.TrackId)
                        ?? rows.FirstOrDefault();
            RaiseTrack();
            _setupsDue = true;
            await LoadTrackAsync(again: Current == before);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Hub load failed");
            Status = $"Could not read the hub: {ex.Message}";
        }
    }

    /// <summary>Reads the open track again: its sessions, then the page on show, and the rest of the hub behind them.</summary>
    private async Task LoadTrackAsync(bool again = false)
    {
        var version = ++_version;
        _loaded.Clear();
        _energy = null;
        _energyGuide = null;
        if (again)
        {
            Facts.Hold();
        }
        else
        {
            Facts.Clear();
        }

        IsFilling = true;
        if (Current is null)
        {
            Sessions.Clear();
            Summary = "Record a session to start: what it teaches the plans can be saved here.";
            OnPropertyChanged(nameof(HasSessions));
        }
        else
        {
            try
            {
                await EnsureAsync(HubPage.Sessions);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Reading the track's sessions failed");
                Status = $"Could not read the hub: {ex.Message}";
            }
        }

        if (version == _version)
        {
            await ShowPageAsync();
            _ = FillAsync(version);
        }
    }

    /// <summary>The setups card, the key facts (the slowest last), then the other tracks' scores, one after the other.</summary>
    private async Task FillAsync(int version)
    {
        try
        {
            if (_setupsDue && Page != HubPage.Tune)
            {
                await Tune.LoadAsync();
            }

            _setupsDue = false;

            foreach (var fact in Current is null ? [] : new[] { Facts.Plan, Facts.Fuel, Facts.Measured, Facts.Ers })
            {
                if (version != _version)
                {
                    return;
                }

                try
                {
                    await EnsureAsync(fact.Page);
                    if (version == _version)
                    {
                        Facts.Ready(fact);
                    }
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "The hub's {Page} figure failed", fact.Page);
                    if (version == _version)
                    {
                        Facts.Fail(fact, ex.Message);
                    }
                }
            }

            foreach (var row in Tracks.Where(r => r != Current).ToList())
            {
                if (version != _version || !IsShown || _runtime.Recorder.IsRecording)
                {
                    return;
                }

                row.SetScore(await _runtime.Hub.GuidesAsync(row.Track.Format, row.Track.TrackId));
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Filling the hub failed");
        }
        finally
        {
            if (version == _version)
            {
                IsFilling = false;
            }
        }
    }

    /// <summary>Loads what a track page shows, once for the open track as it is.</summary>
    private Task EnsureAsync(HubPage page)
    {
        if (_loaded.TryGetValue(page, out var loaded) && !loaded.IsFaulted)
        {
            return loaded;
        }

        return _loaded[page] = Current is not { Track: var track } ? Task.CompletedTask : page switch
        {
            HubPage.Sessions => LoadSessionsAsync(track, _version),
            HubPage.Strategy => Plans.LoadTrackAsync(track.Format, track.TrackId, track.Name),
            HubPage.Energy => LoadEnergyAsync(track, _version),
            HubPage.Guide => LoadGuidesAsync(track, _version),
            _ => Task.CompletedTask,
        };
    }

    private async Task LoadSessionsAsync(HubTrackOption track, int version)
    {
        var ticked = Sessions.Where(s => s.IsChecked).Select(Key).ToHashSet();
        var sessions = await _runtime.Hub.SessionsAsync(track.Format, track.TrackId);
        var rows = new List<HubSessionRowViewModel>();
        foreach (var session in sessions.OrderByDescending(s => s.StartTime))
        {
            var laps = session.Recording is { } recording
                ? (await _runtime.Analysis.GetClassifiedLapsAsync(recording)).Count(l => l.HasTime)
                : session.Saved!.Laps;
            var row = new HubSessionRowViewModel(session, laps, session.Recording?.Id == _runtime.Recorder.ActiveRecordingId && session.Recording?.EndTime is null,
                OnRowLengthChanged, OnRowTypeChanged) { IsChecked = ticked.Contains(Key(session)) };
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(HubSessionRowViewModel.IsChecked))
                {
                    OnTicksChanged();
                }
            };
            rows.Add(row);
        }

        if (version != _version)
        {
            return;
        }

        Sessions.Clear();
        foreach (var row in rows)
        {
            Sessions.Add(row);
        }

        var saved = sessions.Count(s => s.IsSaved);
        var kept = sessions.Count(s => s.IsSaved && !s.HasRecording);
        var unsaved = sessions.Count(s => !s.IsSaved);
        Summary = $"{Count(saved, "session")} saved{(kept > 0 ? $" ({kept} without a recording)" : "")} · {Count(unsaved, "recording")} not saved. "
                  + "The plans use the saved sessions as saved, and every recording not saved as it is.";
        OnPropertyChanged(nameof(HasSessions));
        OnTicksChanged();
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    // A recording keeps its key when it is saved (its hub id is new), so its tick stays across a save.
    private static (long?, long?) Key(TrackSession session) => session.Recording is { } recording ? (recording.Id, null) : (null, session.Saved?.Id);

    private static (long?, long?) Key(HubSessionRowViewModel row) => Key(row.Session);

    private void OnTicksChanged()
    {
        CheckedCount = Sessions.Count(s => s.IsChecked);
        RemoveArmed = DeleteArmed = false;
        OnPropertyChanged(nameof(SaveText));
        OnPropertyChanged(nameof(RemoveText));
        OnPropertyChanged(nameof(DeleteText));
        OnPropertyChanged(nameof(RemoveTip));
        SaveCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DeleteRecordingsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A saved session's race length is changed in the hub at once; an unsaved one's is used when it is saved.</summary>
    private async void OnRowLengthChanged(HubSessionRowViewModel row)
    {
        if (row.Session.Saved is not { } saved)
        {
            return;
        }

        try
        {
            _saving = true;
            await _runtime.Hub.SetRaceLengthAsync(saved, row.RaceLength);
            Status = $"{row.Title} now counts for {RaceLengths.Name(row.RaceLength).ToLowerInvariant()} races.";
        }
        catch (Exception ex)
        {
            Status = $"Could not change the race length: {ex.Message}";
        }
        finally
        {
            _saving = false;
        }
    }

    /// <summary>A corrected session type goes to the recording and the hub copy at once; the track is read again.</summary>
    private async void OnRowTypeChanged(HubSessionRowViewModel row)
    {
        if (row.Type is not { } type || row.IsLive)
        {
            return;
        }

        try
        {
            await _runtime.Hub.SetSessionTypeAsync(row.Session, type.Type);
            Status = $"{row.When} is now {SessionTypes.Name(type.Type)}.";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Changing the session type failed");
            Status = $"Could not change the session type: {ex.Message}";
        }
    }

    private async Task ShowPageAsync()
    {
        try
        {
            // Setups don't belong to the picked track: they open even when nothing is recorded anywhere.
            if (IsSetupsGroup)
            {
                await (Page == HubPage.Tune ? Tune.LoadAsync() : Setups.LoadAsync());
                return;
            }

            await EnsureAsync(Page);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Hub page {Page} failed", Page);
            Status = $"Could not build the {Page.ToString().ToLowerInvariant()} page: {ex.Message}";
        }
    }

    private Task<(ErsCarModel Model, PlanInputs? Inputs, string Unavailable)> EnergyAsync(HubTrackOption track)
    {
        return _energy is { IsFaulted: false } ? _energy : _energy = Read();

        async Task<(ErsCarModel, PlanInputs?, string)> Read()
        {
            var model = await _runtime.Hub.BuildErsModelAsync(track.Format, track.TrackId);
            var (inputs, unavailable) = await _runtime.Hub.PlanInputsAsync(track.Format, track.TrackId, model);
            return (model, inputs, unavailable);
        }
    }

    private async Task LoadEnergyAsync(HubTrackOption track, int version)
    {
        EnergyPlan.Clear(loading: true);
        EnergyPlan.Outline = Current?.Outline;
        var (model, inputs, unavailable) = await EnergyAsync(track);
        if (version == _version)
        {
            EnergyNote = $"Car model from {Count(model.PowerLaps, "lap")} with engine power at this track (the hub's and every unsaved recording's).";
            await EnergyPlan.SetSessionAsync(inputs, unavailable);
        }
    }

    /// <summary>
    /// The guide page: both data guides of the track (race strategy and energy) over the hub's sessions and every
    /// recording not saved, one score over the two, and everything still to drive, by the session to drive it in.
    /// </summary>
    private async Task LoadGuidesAsync(HubTrackOption track, int version)
    {
        GuideLoading = true;
        try
        {
            await EnsureAsync(HubPage.Strategy);
            var (model, inputs, _) = await EnergyAsync(track);
            var energy = await Task.Run(() => EnergyGuideBuilder.Build(model, inputs?.Race, inputs?.Qualifying));
            if (version == _version)
            {
                _energyGuide = energy;
                ShowGuides();
            }
        }
        finally
        {
            if (version == _version)
            {
                GuideLoading = false;
            }
        }
    }

    internal void ShowGuides()
    {
        if (_energyGuide is { } energy)
        {
            ShowGuides(Plans.GuideData, energy);
        }
    }

    internal void ShowGuides(DataGuide? strategy, DataGuide energy)
    {
        if (Current is not { } track)
        {
            return;
        }

        // A line stays open when the guide is built again.
        var open = Todo.Concat(Optional).Concat(MeasuredRows).Where(r => r.IsOpen).Select(r => (r.Guide, r.Item.Title)).ToHashSet();
        var rows = new[] { (Name: "RACE STRATEGY", Guide: strategy), (Name: "ENERGY", Guide: (DataGuide?)energy) }
            .Where(g => g.Guide is not null)
            .SelectMany(g => g.Guide!.Items.Select(i => new HubTodoRow(g.Name, i) { IsOpen = open.Contains((g.Name, i.Title)) }))
            .OrderBy(r => r.Item.Session).ToList();
        Fill(Todo, rows.Where(r => !r.Item.Optional && r.Item.State != GuideState.Done));
        var next = strategy?.Next ?? energy.Next;
        NextRun = Todo.FirstOrDefault(r => ReferenceEquals(r.Item, next));
        Fill(TodoRest, Todo.Where(r => r != NextRun));
        Fill(Optional, rows.Where(r => r.Item.Optional && r.Item.State != GuideState.Done));
        Fill(MeasuredRows, rows.Where(r => r.Item.State == GuideState.Done));

        var (done, total) = ((strategy?.Done ?? 0) + energy.Done, (strategy?.Total ?? 0) + energy.Total);
        GuideScore = $"{done} / {total}";
        GuideProgress = total > 0 ? (double)done / total : 0;
        TodoTitle = Todo.Count > 0 ? $"{Todo.Count} LEFT TO DRIVE" : "OPTIONAL RUNS";
        IsAllMeasured = Todo.Count == 0;
        OnPropertyChanged(nameof(HasTodoList));
        OnPropertyChanged(nameof(HasMeasured));
        track.SetScore(done, total);
        Facts.SetMeasured(done, total, Todo.Count);
    }

    private static void Fill(ObservableCollection<HubTodoRow> list, IEnumerable<HubTodoRow> rows)
    {
        var filled = rows.ToList();
        list.Clear();
        foreach (var row in filled)
        {
            list.Add(row);
        }
    }

    [RelayCommand]
    private void TickUnsaved()
    {
        foreach (var row in Sessions)
        {
            row.IsChecked = row.CanSave && !row.IsLive && (!row.Session.IsSaved || row.Changed);
        }
    }

    [RelayCommand]
    private void TickSaved()
    {
        foreach (var row in Sessions)
        {
            row.IsChecked = row.CanDeleteRecording;
        }
    }

    private bool CanSave() => !IsBusy && ToSave.Count > 0;

    /// <summary>Builds the preview of saving the ticked sessions: the plans' figures before and after.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (Current is not { Track: var track })
        {
            return;
        }

        var rows = ToSave;
        IsBusy = true;
        Status = "Working out what the save changes…";
        try
        {
            var all = await _runtime.Hub.SessionsAsync(track.Format, track.TrackId);
            var keys = rows.Select(Key).ToHashSet();
            var before = all.Where(s => s.IsSaved).ToList();

            // After: the hub as it is, with the ticked sessions as their recordings are now.
            var after = all.Where(s => s.IsSaved && !keys.Contains(Key(s))).ToList();
            var fresh = rows.Select(r => r.Session with { Saved = null, RaceLength = r.RaceLength }).ToList();
            after.AddRange(fresh);
            var length = TrackHub.MostCommonLength(after);

            Preview.Clear();
            foreach (var row in await CompareStrategyAsync(before, after, length))
            {
                Preview.Add(row);
            }

            foreach (var row in await CompareEnergyAsync(track, before, after))
            {
                Preview.Add(row);
            }

            _pending.Clear();
            _pending.AddRange(fresh);
            var updates = rows.Count(r => r.Session.IsSaved);
            PreviewTitle = (updates == rows.Count ? $"UPDATE {rows.Count} IN THE HUB" : $"SAVE {rows.Count} TO THE HUB")
                           + $" · {Count(before.Count, "SESSION").ToUpperInvariant()} SAVED NOW";
            PreviewNote = (length == 0
                              ? "Strategy figures pooled over every race length."
                              : $"Strategy figures for {RaceLengths.Name(length).ToLowerInvariant()} races, the length most sessions here count for.")
                          + " Nothing is saved until you confirm.";
            IsPreviewing = true;
            Status = "";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Hub preview failed");
            Status = $"Could not work out the save: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<List<HubCompareRow>> CompareStrategyAsync(IReadOnlyList<TrackSession> before, IReadOnlyList<TrackSession> after, int length)
    {
        async Task<(CompoundLibrary, FuelModel)> Library(IReadOnlyList<TrackSession> sessions)
        {
            var races = new List<RaceInput>();
            foreach (var session in sessions)
            {
                if (await _runtime.Analysis.LoadRaceAsync(session) is { } race)
                {
                    races.Add(race);
                }
            }

            var knowledge = _runtime.Analysis.BuildTrackKnowledge(races, null, length);
            return (knowledge.Library, knowledge.Fuel);
        }

        var ((a, fuelA), (b, fuelB)) = (await Library(before), await Library(after));
        var raceLaps = b.RaceLaps ?? a.RaceLaps ?? Plans.RaceLaps;
        var rows = new List<HubCompareRow>
        {
            new("STRATEGY", "SESSIONS", $"{before.Count}", $"{after.Count}"),
            new("STRATEGY", "CLEAN LAPS", $"{a.Compounds.Sum(c => c.Laps)}", $"{b.Compounds.Sum(c => c.Laps)}"),
        };

        foreach (var compound in a.Compounds.Concat(b.Compounds).Select(c => c.Compound).Distinct().OrderBy(CompoundLibraryBuilder.CompoundOrder))
        {
            var (x, y) = (a[compound], b[compound]);
            var name = compound.ToUpperInvariant();
            rows.Add(new("STRATEGY", $"{name} PACE", Pace(x), Pace(y)));
            rows.Add(new("STRATEGY", $"{name} DEGRADATION", Format(x, c => Inv($"{c.DegradationPerLap:+0.000} s/lap")), Format(y, c => Inv($"{c.DegradationPerLap:+0.000} s/lap"))));
            rows.Add(new("STRATEGY", $"{name} WEAR", Format(x, c => c.WearPerLap > 0 ? Inv($"{c.WearPerLap:0.0} %/lap") : "—"), Format(y, c => c.WearPerLap > 0 ? Inv($"{c.WearPerLap:0.0} %/lap") : "—")));
        }

        rows.Add(new("STRATEGY", "PIT STOP", Pit(a), Pit(b)));
        rows.Add(new("FUEL", "RACE PACE", Burn(fuelA.RaceBurn), Burn(fuelB.RaceBurn)));
        rows.Add(new("STRATEGY", $"BEST PLAN · {raceLaps} LAPS", BestPlan(a, raceLaps), BestPlan(b, raceLaps)));
        return rows;

        static string Pace(CompoundModel? c) => c is null ? "—" : TimeFormat.Lap(c.BaseLapSeconds * 1000);
        static string Burn(FuelBurn? f) => f is { KgPerLap: > 0 } ? Inv($"{f.KgPerLap:0.00} kg/lap") : "—";
        static string Pit(CompoundLibrary l) => l.Sessions == 0 ? "—" : Inv($"{l.PitLossSeconds:0.0} s{(l.PitLossStops == 0 ? " (default)" : "")}");
        static string Format(CompoundModel? c, Func<CompoundModel, string> text) => c is null ? "—" : text(c);
    }

    private static string BestPlan(CompoundLibrary library, int raceLaps)
    {
        if (library.Compounds.Count == 0)
        {
            return "—";
        }

        var plan = StrategyPlanner.Plan(library, raceLaps).Plans.FirstOrDefault();
        if (plan is null)
        {
            return "—";
        }

        var stints = string.Join(" · ", plan.Stints.Select(s => $"{Palette.CompoundLetter(s.Compound)} {s.Laps}"));
        var time = TimeSpan.FromSeconds(plan.RaceSeconds);
        return $"{stints} · {(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
    }

    private async Task<List<HubCompareRow>> CompareEnergyAsync(HubTrackOption track, IReadOnlyList<TrackSession> before, IReadOnlyList<TrackSession> after)
    {
        var (a, b) = (await _runtime.Hub.BuildErsModelAsync(track.Format, track.TrackId, before), await _runtime.Hub.BuildErsModelAsync(track.Format, track.TrackId, after));
        var (x, y) = ((await _runtime.Hub.PlanInputsAsync(a, before)).Inputs, (await _runtime.Hub.PlanInputsAsync(b, after)).Inputs);
        return
        [
            new("ENERGY", "CAR MODEL · LAPS WITH POWER", $"{a.PowerLaps}", $"{b.PowerLaps}"),
            new("ENERGY", "DEPLOY MODES MAPPED", $"{a.Deploy.Curves.Count}", $"{b.Deploy.Curves.Count}"),
            new("ENERGY", "RACE PLAN · TYPICAL LAPS", x is null ? "—" : $"{x.RaceLaps}", y is null ? "—" : $"{y.RaceLaps}"),
            new("ENERGY", "QUALIFYING PLAN · LAP", x is null ? "—" : TimeFormat.Lap(x.Qualifying.ActualSeconds * 1000),
                y is null ? "—" : TimeFormat.Lap(y.Qualifying.ActualSeconds * 1000)),
        ];
    }

    [RelayCommand]
    private void CancelPreview()
    {
        IsPreviewing = false;
        _pending.Clear();
        Preview.Clear();
    }

    [RelayCommand]
    private async Task ConfirmSaveAsync()
    {
        if (_pending.Count == 0)
        {
            CancelPreview();
            return;
        }

        var sessions = _pending.ToList();
        CancelPreview();
        IsBusy = true;
        Status = "Saving to the hub…";
        try
        {
            _saving = true;
            var saved = await _runtime.Hub.SaveAsync(sessions);
            _saving = false;
            await LoadAsync();
            var deletable = Sessions.Count(s => s.IsChecked && s.CanDeleteRecording);
            Status = $"Saved {Count(saved, "session")} to the hub."
                     + (deletable > 0 ? $" Their recordings can now be deleted without losing what the plans use: DELETE RECORDINGS." : "");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Hub save failed");
            Status = $"Could not save to the hub: {ex.Message}";
        }
        finally
        {
            _saving = false;
            IsBusy = false;
        }
    }

    private bool CanRemove() => !IsBusy && ToRemove.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        if (!RemoveArmed)
        {
            RemoveArmed = true;
            return;
        }

        var rows = ToRemove;
        RemoveArmed = false;
        try
        {
            _saving = true;
            await _runtime.Hub.RemoveAsync([.. rows.Select(r => r.Session.Saved!)]);
            _saving = false;
            await LoadAsync();
            Status = $"Took {Count(rows.Count, "session")} out of the hub.";
        }
        catch (Exception ex)
        {
            Status = $"Could not remove from the hub: {ex.Message}";
        }
        finally
        {
            _saving = false;
        }
    }

    private bool CanDeleteRecordings() => !IsBusy && ToDelete.Count > 0;

    /// <summary>Deletes the recordings of the ticked saved sessions (asks for a second click first).</summary>
    [RelayCommand(CanExecute = nameof(CanDeleteRecordings))]
    private async Task DeleteRecordingsAsync()
    {
        if (!DeleteArmed)
        {
            DeleteArmed = true;
            return;
        }

        var rows = ToDelete;
        DeleteArmed = false;
        IsBusy = true;
        long bytes = 0;
        var failed = new List<string>();
        var deleted = 0;
        try
        {
            foreach (var row in rows)
            {
                if (row.Session.Recording is not { } recording || recording.Id == _runtime.Recorder.ActiveRecordingId)
                {
                    continue;
                }

                var captures = await _runtime.DeleteRecordingAsync(recording);
                bytes += captures.Bytes;
                failed.AddRange(captures.Failed.Select(Path.GetFileName).OfType<string>());
                deleted++;
            }

            RecordingsDeleted?.Invoke();
            await LoadAsync();
            var mb = (bytes / 1_000_000.0).ToString("0", CultureInfo.InvariantCulture);
            Status = $"Deleted {Count(deleted, "recording")}{(bytes > 0 ? $" and {mb} MB of raw captures" : "")}. The hub keeps what the plans use."
                     + (failed.Count > 0 ? $" Could not delete {string.Join(", ", failed)}: in use." : "");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Deleting saved recordings failed");
            Status = $"Could not delete every recording: {ex.Message}";
            RecordingsDeleted?.Invoke();
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnIsBusyChanged(bool value)
    {
        SaveCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DeleteRecordingsCommand.NotifyCanExecuteChanged();
    }
}
