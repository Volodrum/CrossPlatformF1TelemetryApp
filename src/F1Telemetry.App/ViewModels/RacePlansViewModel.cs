using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>One compound of the track's library.</summary>
public sealed record CompoundRowViewModel(CompoundModel Model, double FastestBase)
{
    public string Compound => Model.Compound;
    public string Name => Model.Compound.ToUpperInvariant();
    public string Data => $"{Model.Laps} clean laps · {Model.Stints} {(Model.Stints == 1 ? "stint" : "stints")} · {Model.Sessions} {(Model.Sessions == 1 ? "session" : "sessions")}";
    public string Pace => Model.BaseLapSeconds - FastestBase is var gap && gap < 0.0005 ? "FASTEST" : $"+{gap:0.000}";
    public IBrush PaceBrush => Pace == "FASTEST" ? Palette.SessionBest : Palette.TextHi;
    public string Degradation => $"{Model.DegradationPerLap:+0.000}";
    public string Wear => Model.WearPerLap > 0 ? $"{Model.WearPerLap:0.0}" : "—";
    public string Life => Model.LifeLaps is { } life ? $"{Math.Floor(life):0}" : "—";

    /// <summary>Tyre age where the cliff starts, and what each lap past it adds.</summary>
    public string Cliff => Model.CliffAge is { } age ? string.Create(CultureInfo.InvariantCulture, $"L{Math.Floor(age):0} +{Model.CliffSecondsPerLap:0.00}") : "—";

    public IBrush CliffBrush => Model.CliffMeasured ? Palette.TextHi : Palette.TextMid;

    public string CliffTip => Model.CliffMeasured
        ? "Measured from the laps run past the cliff wear."
        : string.Create(CultureInfo.InvariantCulture, $"Assumed: no clean lap was run past {new StrategyOptions().TyreCliffWearPercent:0} % wear, so each lap past it adds the default {Model.CliffSecondsPerLap:0.00} s.");

    public string Note => string.Join(" ", new[]
    {
        Model.DegradationMeasured ? "" : "Degradation assumed: no stint had two clean laps to measure it.",
        Model.Linked ? "" : "Pace as recorded: never run in a session linked to this one, so the conditions aren't corrected.",
        Model.FromOtherLengths ? "Wear, degradation and cliff from other race lengths: never run at the length planned for." : "",
        Model.IsDry ? "" : "Wet compound: left out of the dry plans.",
    }.Where(n => n.Length > 0));

    public bool HasNote => Note.Length > 0;
}

/// <summary>A stint on a plan's bar.</summary>
/// <param name="Share">Its laps: the part of the bar it takes.</param>
public sealed record PlanSegmentViewModel(string Compound, double Share, string Laps, string Tip)
{
    public IBrush Brush => Palette.Compound(Compound);

    /// <summary>The bar's inside: the compound's colour, faint enough to read white text on.</summary>
    public IBrush Tint => new SolidColorBrush(((ISolidColorBrush)Brush).Color, 0.2);
}

public sealed record PlanStopViewModel(PlannedStop Stop)
{
    public string Pit => $"PIT L{Stop.InLap}";

    /// <summary>"  L4–7": the in-laps that cost at most the window more; empty when there is no choice.</summary>
    public string Window => Stop.WindowFirst == Stop.WindowLast ? "" : $"  L{Stop.WindowFirst}–{Stop.WindowLast}";

    /// <summary>The window, the undercut and the safety-car windows in full, for the tooltip.</summary>
    public string Tip => string.Join(" ", new[]
    {
        Stop.WindowFirst == Stop.WindowLast ? "No pit window: one lap either side costs more than 1 s." : $"Pit window L{Stop.WindowFirst}–{Stop.WindowLast}: within 1 s of the best in-lap.",
        Stop.UndercutSeconds >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"Undercut: pitting a lap before a car on the same plan gains {Stop.UndercutSeconds:0.00} s.")
            : string.Create(CultureInfo.InvariantCulture, $"Overcut: staying out a lap longer than a car on the same plan gains {-Stop.UndercutSeconds:0.00} s."),
        Stop.SafetyCar is null && Stop.VirtualSafetyCar is null ? "" : SafetyCarTip,
    }.Where(t => t.Length > 0));

    /// <summary>Laps on which a safety car (SC) or virtual safety car (VSC) makes pitting under it pay.</summary>
    public string SafetyCar => string.Join(" · ", new[] { LapRange("SC", Stop.SafetyCar), LapRange("VSC", Stop.VirtualSafetyCar) }.Where(w => w.Length > 0)) is { Length: > 0 } text
        ? $"   {text}"
        : "";

    public string SafetyCarTip =>
        "If a safety car (SC) or virtual safety car (VSC) comes out on one of these laps, pit under it: the stop costs less, "
        + "and with the later stints re-planned for the laps left that beats staying out to the planned in-lap. "
        + (Stop.SafetyCar is { } sc ? string.Create(CultureInfo.InvariantCulture, $"Under an SC it gains up to {sc.GainSeconds:0.0} s.") : "");

    private static string LapRange(string name, SafetyCarWindow? window) => window switch
    {
        null => "",
        { FirstLap: var first, LastLap: var last } when first == last => $"{name} L{first}",
        { FirstLap: var first, LastLap: var last } => $"{name} L{first}–{last}",
    };
}

public sealed partial class PlanRowViewModel(int rank, RacePlan plan, IReadOnlyList<PlanSegmentViewModel> segments) : ObservableObject
{
    public int Rank { get; } = rank;
    public RacePlan Plan { get; } = plan;
    public IReadOnlyList<PlanSegmentViewModel> Segments { get; } = segments;

    /// <summary>The plan the page, its fuel and the strip on top are about: drawn open, with its stops.</summary>
    [ObservableProperty] public partial bool IsPicked { get; internal set; }

    public string RankText => $"#{Rank}";

    public string Mix => string.Join(" → ", Plan.Stints.Select(s => $"{Palette.CompoundLetter(s.Compound)}{s.Laps}{(s.StartWear > 0 ? $" ({s.StartWear:0} %)" : "")}"));
    public string Time => RaceTime(Plan.RaceSeconds);
    public string Gap => Plan.GapSeconds < 0.05 ? "BEST" : $"+{Plan.GapSeconds:0.0} s";
    public IBrush GapBrush => Plan.GapSeconds < 0.05 ? Palette.SessionBest : Palette.Slower;
    public IReadOnlyList<PlanStopViewModel> Stops { get; } = plan.Stops.Select(s => new PlanStopViewModel(s)).ToList();

    private static string RaceTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 100}")
            : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes}:{t.Seconds:00}.{t.Milliseconds / 100}");
    }
}

/// <summary>One line of the data guide: something the plans rest on, and how to measure it.</summary>
public sealed record GuideRowViewModel(GuideItem Item)
{
    public string Title => Item.Title.ToUpperInvariant();
    public string Have => Item.Have;
    public string Do => Item.Do;
    public bool HasDo => Item.Do.Length > 0;
    public string Why => Item.Why;

    public string State => Item switch
    {
        { State: GuideState.Done } => "MEASURED",
        { Optional: true } => "OPTIONAL",
        { State: GuideState.Partial } => "THIN",
        _ => "TO DO",
    };

    /// <summary>Filled when measured, outlined otherwise: the state reads without relying on the colour.</summary>
    public IBrush StateBackground => Item.State == GuideState.Done ? Palette.Faster : Palette.Transparent;

    public IBrush StateBorder => Item switch
    {
        { State: GuideState.Done } => Palette.Faster,
        { Optional: true } => Palette.LineStrong,
        { State: GuideState.Partial } => Palette.Slower,
        _ => Palette.Danger,
    };

    public IBrush StateForeground => Item switch
    {
        { State: GuideState.Done } => Palette.OnColor,
        { Optional: true } => Palette.TextMid,
        { State: GuideState.Partial } => Palette.Slower,
        _ => Palette.Danger,
    };

    public string Session => Item.Session.ToString().ToUpperInvariant();

    // The picture and the progress under it.
    public GuideKind Kind => Item.Kind;
    public string? Compound => Item.Compound;
    public int? Mode => Item.Mode;
    public string Short => Item.Short.ToUpperInvariant();
    public double Progress => Item.Progress;
    public string Count => Item.Count;
    public bool HasCount => Item.Count.Length > 0 && !IsDone;
    public bool IsDone => Item.State == GuideState.Done;
    public bool IsOpen => !IsDone;

    /// <summary>A measured item steps back: its picture fades, so the open ones stand out.</summary>
    public double PictureOpacity => IsDone ? 0.4 : 1;

    public IBrush ProgressBrush => IsDone ? Palette.Faster : Item.State == GuideState.Partial ? Palette.Slower : Palette.Info;

    /// <summary>Everything in words, for the card's tooltip: what is recorded, what to do, why it matters.</summary>
    public string Tip => string.Join(Environment.NewLine + Environment.NewLine, new[] { $"Recorded: {Item.Have}.", Item.Do, Item.Why }.Where(t => t.Length > 0));
}

/// <summary>A choice of the set the race starts on.</summary>
/// <param name="Set">The set; null lets the plan pick a new one.</param>
/// <param name="ManualWear">The wear is typed in (<see cref="RacePlansViewModel.StartWear"/>), not read from the game.</param>
public sealed record StartChoice(string Label, PlannerSet? Set, bool ManualWear = false)
{
    public override string ToString() => Label;
}

/// <summary>A race length to plan for; 0: every length pooled.</summary>
public sealed record RaceLengthOption(int Length, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The strategy optimiser on the strategy tab and in the hub: the compound library of a track (the hub's sessions and
/// every recording there not saved to it, in the same game format) and the 1-, 2- and 3-stop plans it gives for a race
/// distance and length.
/// </summary>
public sealed partial class RacePlansViewModel(TelemetryRuntime runtime, SettingsService settings) : ObservableObject
{
    /// <summary>A live session's library is rebuilt at most this often (each build reads every recording at the track).</summary>
    private static readonly TimeSpan LiveRebuild = TimeSpan.FromMinutes(1);

    /// <summary>The chart's colours: the three best plans, then the picked one when it is further down.</summary>
    private static readonly string[] PlanHex = [Palette.RaceAHex, Palette.RaceBHex, "#C77DFF", Palette.TextHiHex];

    /// <summary>How much of its colour a plan that isn't picked keeps on the chart.</summary>
    private const double UnpickedShare = 0.55;

    private CompoundLibrary? _library;
    private TyreSetsChange? _gameSets;
    private bool _gameSetsFromRace;
    private (long Id, bool Live)? _loadedFor;
    private DateTime _loadedAt;
    private int _version;

    /// <summary>Set while a load fills several inputs at once, so the plans are built once at its end.</summary>
    private bool _replanHeld;

    [ObservableProperty] public partial string Context { get; set; } = "RACE PLANS";

    /// <summary>"5 OF 7 MEASURED": how much of what the plans rest on was measured at this track.</summary>
    [ObservableProperty] public partial string GuideScore { get; set; } = "";

    /// <summary>Share of the guide's items that are measured, 0–1.</summary>
    [ObservableProperty] public partial double GuideProgress { get; set; }

    /// <summary>The most valuable run still to do, or that everything is measured.</summary>
    [ObservableProperty] public partial string GuideNext { get; set; } = "";

    [ObservableProperty] public partial bool HasGuide { get; set; }

    public ObservableCollection<GuideRowViewModel> Guide { get; } = [];

    /// <summary>The data guide last built (for the hub's guide page); null before one is.</summary>
    [ObservableProperty] public partial DataGuide? GuideData { get; private set; }

    /// <summary>The next run to do, shown large and moving; null when everything is measured.</summary>
    [ObservableProperty] public partial GuideRowViewModel? NextGuide { get; set; }

    /// <summary>The items best measured in practice, and those in a race: the guide's two groups of cards.</summary>
    public ObservableCollection<GuideRowViewModel> PracticeGuide { get; } = [];

    public ObservableCollection<GuideRowViewModel> RaceGuide { get; } = [];
    [ObservableProperty] public partial int RaceLaps { get; set; } = 20;
    [ObservableProperty] public partial string Basis { get; set; } = "";

    /// <summary>The figures behind the plans in one line; <see cref="Basis"/> (its tooltip) says where each comes from.</summary>
    [ObservableProperty] public partial string BasisShort { get; set; } = "";
    [ObservableProperty] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial bool HasLibrary { get; set; }
    [ObservableProperty] public partial bool HasPlans { get; set; }
    [ObservableProperty] public partial ChartModel? PlanChart { get; set; }

    public ObservableCollection<CompoundRowViewModel> Compounds { get; } = [];
    public ObservableCollection<PlanRowViewModel> Plans { get; } = [];

    /// <summary>The plans listed: the best <see cref="PlansListed"/> and the one picked, or every plan.</summary>
    public ObservableCollection<PlanRowViewModel> ShownPlans { get; } = [];

    private const int PlansListed = 3;

    [ObservableProperty] public partial bool ShowAllPlans { get; set; }

    /// <summary>"SHOW 5 MORE", "SHOW FEWER"; empty when there are no more.</summary>
    public string MorePlansText => Plans.Count <= PlansListed ? ""
        : ShowAllPlans ? "SHOW FEWER"
        : Plans.Count > ShownPlans.Count ? $"SHOW {Plans.Count - ShownPlans.Count} MORE" : "";

    partial void OnShowAllPlansChanged(bool value) => ListPlans();

    /// <summary>The plan driven: the best one until another is picked; null without a plan.</summary>
    [ObservableProperty] public partial PlanRowViewModel? SelectedPlan { get; private set; }

    [RelayCommand]
    private void SelectPlan(PlanRowViewModel row) => SelectedPlan = row;

    partial void OnSelectedPlanChanged(PlanRowViewModel? oldValue, PlanRowViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsPicked = false;
        }

        if (newValue is not null)
        {
            newValue.IsPicked = true;
        }

        ListPlans();
        BuildCharts();
        Fuel.Update();
    }

    private void ListPlans()
    {
        var shown = Plans.Where(p => ShowAllPlans || p.Rank <= PlansListed || p == SelectedPlan).ToList();
        if (!shown.SequenceEqual(ShownPlans))
        {
            ShownPlans.Clear();
            foreach (var plan in shown)
            {
                ShownPlans.Add(plan);
            }
        }

        OnPropertyChanged(nameof(MorePlansText));
    }

    /// <summary>What the track's sessions burn, for the race length planned for; read together with the compounds.</summary>
    public FuelModel? FuelModel { get; private set; }

    /// <summary>The start fuel of the plan picked.</summary>
    public FuelViewModel Fuel => field ??= new FuelViewModel(this);

    /// <summary>What the race can start on: the plan's pick, the sets the game listed, or a used set of each compound.</summary>
    public ObservableCollection<StartChoice> StartChoices { get; } = [];

    [ObservableProperty] public partial StartChoice? SelectedStart { get; set; }

    /// <summary>Wear of a used start set typed in, %.</summary>
    [ObservableProperty] public partial int StartWear { get; set; } = 20;

    public bool StartWearVisible => SelectedStart?.ManualWear == true;

    partial void OnSelectedStartChanged(StartChoice? value)
    {
        OnPropertyChanged(nameof(StartWearVisible));
        Replan();
    }

    partial void OnStartWearChanged(int value) => Replan();

    /// <summary>The recording has the game's tyre sets (packet 12), so the plans can use them instead of the counts.</summary>
    [ObservableProperty] public partial bool HasGameSets { get; set; }

    /// <summary>Plan on the sets the game listed rather than the counts typed in; saved in the settings.</summary>
    [ObservableProperty] public partial bool SetsFromGame { get; set; } = settings.Current.RaceSetsFromGame;

    /// <summary>The sets the game listed, as the plans use them.</summary>
    [ObservableProperty] public partial string GameSets { get; set; } = "";

    public bool UsesGameSets => HasGameSets && SetsFromGame;

    public bool UsesCounts => !UsesGameSets;

    partial void OnHasGameSetsChanged(bool value) => OnSetsSourceChanged();

    partial void OnSetsFromGameChanged(bool value)
    {
        settings.Current.RaceSetsFromGame = value;
        settings.Save();
        OnSetsSourceChanged();
    }

    private void OnSetsSourceChanged()
    {
        OnPropertyChanged(nameof(UsesGameSets));
        OnPropertyChanged(nameof(UsesCounts));
        Replan();
    }

    partial void OnRaceLapsChanged(int value) => Replan();

    /// <summary>New sets of each dry compound the plans can use (a plan runs each set once); saved in the settings.</summary>
    [ObservableProperty] public partial int SoftSets { get; set; } = settings.Current.RaceSoftSets;

    [ObservableProperty] public partial int MediumSets { get; set; } = settings.Current.RaceMediumSets;
    [ObservableProperty] public partial int HardSets { get; set; } = settings.Current.RaceHardSets;

    partial void OnSoftSetsChanged(int value) => SaveSets();

    partial void OnMediumSetsChanged(int value) => SaveSets();

    partial void OnHardSetsChanged(int value) => SaveSets();

    private void SaveSets()
    {
        settings.Current.RaceSoftSets = SoftSets;
        settings.Current.RaceMediumSets = MediumSets;
        settings.Current.RaceHardSets = HardSets;
        settings.Save();
        Replan();
    }

    public void Clear()
    {
        _version++;
        _library = null;
        _gameSets = null;
        _loadedFor = null;
        _builtFor = null;
        FuelModel = null;
        Compounds.Clear();
        Plans.Clear();
        HasLibrary = HasPlans = HasGameSets = HasGuide = false;
        GameSets = "";
        StartChoices.Clear();
        PlanChart = null;
        PlanCharts.Clear();
        _shownPlans = null;
        SelectedPlan = null;
        ListPlans();
        Fuel.Update();
        GuideData = null;
        Guide.Clear();
        PracticeGuide.Clear();
        RaceGuide.Clear();
        NextGuide = null;
        GuideScore = GuideNext = "";
        GuideProgress = 0;
    }

    /// <summary>
    /// Builds the library for <paramref name="recording"/>'s track, unless it is already loaded (a live recording's is
    /// rebuilt once <see cref="LiveRebuild"/> has passed, so new laps count without reading the track on every refresh).
    /// </summary>
    /// <param name="sessionLaps">Laps of <paramref name="recording"/>: the race distance offered when no race was recorded at the track.</param>
    public async Task LoadAsync(RecordingInfo recording, int sessionLaps)
    {
        var live = recording.Id == runtime.Recorder.ActiveRecordingId;
        if (_loadedFor == (recording.Id, live) && (!live || DateTime.UtcNow - _loadedAt < LiveRebuild))
        {
            return;
        }

        var firstLoad = _loadedFor?.Id != recording.Id;
        _loadedFor = (recording.Id, live);
        _loadedAt = DateTime.UtcNow;
        _target = new PlanTarget(recording.Format, recording.TrackId, recording.TrackName, recording, sessionLaps);
        await BuildAsync(firstLoad);
    }

    /// <summary>
    /// Builds the library of a track on its own, with no session on screen (the hub): paces in the conditions of the
    /// session with the most laps, the sets typed in. Read again (back at the hub, a session saved), the race stays as it
    /// was set up.
    /// </summary>
    public async Task LoadTrackAsync(GameFormat format, int trackId, string trackName)
    {
        _loadedFor = null;
        _target = new PlanTarget(format, trackId, trackName, null, 0);
        await BuildAsync(firstLoad: _builtFor != (format, trackId));
    }

    /// <summary>What the plans are for: a recording's track (the strategy tab), or a track on its own (the hub).</summary>
    private sealed record PlanTarget(GameFormat Format, int TrackId, string TrackName, RecordingInfo? Recording, int SessionLaps);

    private PlanTarget? _target;

    /// <summary>The track the plans on show are for.</summary>
    private (GameFormat Format, int TrackId)? _builtFor;

    /// <summary>The race length and laps last offered: a track read again offers anew what was left at them.</summary>
    private int? _offeredLength;
    private int? _offeredLaps;

    /// <summary>The race lengths to plan for: every length pooled, then each length a session at the track was run at.</summary>
    public ObservableCollection<RaceLengthOption> RaceLengthOptions { get; } = [];

    [ObservableProperty] public partial RaceLengthOption? SelectedRaceLength { get; set; }

    public bool HasRaceLengths => RaceLengthOptions.Count > 1;

    partial void OnSelectedRaceLengthChanged(RaceLengthOption? value)
    {
        if (!_replanHeld && value is not null && _target is not null)
        {
            _ = BuildAsync(firstLoad: false, lengthChanged: true);
        }
    }

    private async Task BuildAsync(bool firstLoad, bool lengthChanged = false)
    {
        if (_target is not { } target)
        {
            return;
        }

        var version = ++_version;
        var recording = target.Recording;
        try
        {
            var sessions = await runtime.Analysis.LoadTrackSessionsAsync(target.Format, target.TrackId);
            var again = recording is null && !firstLoad && !lengthChanged;
            var offerLength = firstLoad || (again && SelectedRaceLength?.Length == _offeredLength);
            var length = offerLength
                ? DefaultLength(sessions, recording)
                : SelectedRaceLength?.Length ?? 0;
            var knowledge = await runtime.Analysis.BuildTrackKnowledgeAsync(target.Format, target.TrackId, recording?.Id, length);
            var library = knowledge.Library;
            var snapshots = recording is null ? [] : await runtime.Store.GetTyreSetsAsync(recording.Id);
            if (version != _version)
            {
                return;
            }

            // Every input below would build the plans again as it is set: hold that until they are all in.
            _replanHeld = true;
            _library = library;
            FuelModel = knowledge.Fuel;
            _gameSets = recording is null ? null : RaceTyreSets.ForPlanning(snapshots, recording.SessionType);
            _gameSetsFromRace = recording is not null && SessionTypes.IsRace(recording.SessionType);
            LoadGameSets(firstLoad);
            LoadGuide(knowledge.Guide, target.TrackName);
            LoadRaceLengths(library, length);
            _offeredLength = offerLength ? SelectedRaceLength?.Length : _offeredLength;
            var saved = sessions.Count(s => s.IsSaved);
            Context = ($"RACE PLANS · {target.TrackName} · {Core.Games.GameCatalog.FormatName(target.Format)} · "
                       + $"FROM {library.Sessions} {(library.Sessions == 1 ? "SESSION" : "SESSIONS")} AT THIS TRACK"
                       + (saved > 0 ? $" ({saved} IN THE HUB)" : "")).ToUpperInvariant();
            var fastest = library.Compounds.Where(c => c.IsDry).Select(c => c.BaseLapSeconds).DefaultIfEmpty(0).Min();
            Compounds.Clear();
            foreach (var compound in library.Compounds)
            {
                Compounds.Add(new CompoundRowViewModel(compound, fastest));
            }

            HasLibrary = Compounds.Count > 0;
            var defaults = new PlannerOptions();
            string Neutralised(string name, double? measured, int stops, double factor) => measured is { } seconds
                ? string.Create(CultureInfo.InvariantCulture, $"{name} {seconds:0.0} s ({stops} recorded)")
                : string.Create(CultureInfo.InvariantCulture, $"{name} {library.PitLossSeconds * factor:0.0} s (default {factor:0%})");
            Basis = string.Create(CultureInfo.InvariantCulture,
                $"Pit stop {library.PitLossSeconds:0.0} s ({(library.PitLossStops > 0 ? $"median of {library.PitLossStops} recorded {(library.PitLossStops == 1 ? "stop" : "stops")}" : "default: no race with a stop recorded here")}) · "
                + $"under {Neutralised("SC", library.SafetyCarPitLossSeconds, library.SafetyCarPitLossStops, defaults.SafetyCarPitLossFactor)}, "
                + $"{Neutralised("VSC", library.VirtualSafetyCarPitLossSeconds, library.VirtualSafetyCarPitLossStops, defaults.VirtualSafetyCarPitLossFactor)} · "
                + $"fuel {library.FuelPerLap:0.00} kg/lap at {library.FuelEffect.SecondsPerKg:0.000} s/kg ({library.FuelEffect.Basis}) · ")
                + (recording is null ? "paces in the conditions of the session with the most laps" : "paces in this session's conditions")
                + (library.RaceLength != 0 ? $" · wear, degradation, cliff and fuel for {RaceLengths.Name(library.RaceLength).ToLowerInvariant()} races where measured" : "");
            BasisShort = string.Create(CultureInfo.InvariantCulture,
                $"PIT {library.PitLossSeconds:0.0} s · SC {StrategyPlanner.SafetyCarPitLoss(library, defaults):0.0} s · VSC {StrategyPlanner.VirtualSafetyCarPitLoss(library, defaults):0.0} s · FUEL {library.FuelPerLap:0.00} kg/lap");

            if (firstLoad || (lengthChanged && library.RaceLaps is not null) || (again && RaceLaps == _offeredLaps))
            {
                // Suggest the longest race recorded here (at this race length), else this session's length.
                RaceLaps = library.RaceLaps is { } raced ? Math.Max(MinRaceLaps, raced) : Math.Max(6, target.SessionLaps > 0 ? target.SessionLaps : RaceLaps);
                _offeredLaps = RaceLaps;
            }

            _replanHeld = false;
            var picked = _builtFor == (target.Format, target.TrackId) && !lengthChanged ? SelectedPlan?.Mix : null;
            _builtFor = (target.Format, target.TrackId);
            Replan(picked);
        }
        catch (Exception ex)
        {
            Problem = $"Could not build the compound library: {ex.Message}";
            HasPlans = false;
            _builtFor = null;
            FuelModel = null;
            Plans.Clear();
            SelectedPlan = null;
            ListPlans();
            Fuel.Update();
            GuideData = null;
        }
        finally
        {
            _replanHeld = false;
        }
    }

    /// <summary>The data guide: the checklist, its score, the next run, and the cards by session.</summary>
    private void LoadGuide(DataGuide guide, string trackName)
    {
        GuideData = guide;
        Guide.Clear();
        foreach (var item in guide.Items)
        {
            Guide.Add(new GuideRowViewModel(item));
        }

        HasGuide = Guide.Count > 0;
        GuideScore = $"{guide.Done} OF {guide.Total} MEASURED AT {trackName.ToUpperInvariant()}";
        GuideProgress = guide.Total > 0 ? (double)guide.Done / guide.Total : 0;
        GuideNext = guide.Next is { } next
            ? $"Next: {next.Title.ToLowerInvariant()} ({next.Session.ToString().ToLowerInvariant()}). {next.Do}"
            : "Everything the plans use is measured here. More clean laps still steady the figures.";

        NextGuide = Guide.FirstOrDefault(row => row.Item == guide.Next);
        PracticeGuide.Clear();
        RaceGuide.Clear();
        foreach (var row in Guide)
        {
            (row.Item.Session == GuideSession.Race ? RaceGuide : PracticeGuide).Add(row);
        }
    }

    /// <summary>
    /// The race length to plan for at first: the session's own (a race's, or its weekend race's), else the length most
    /// sessions at the track were run at, else every length pooled.
    /// </summary>
    private static int DefaultLength(IReadOnlyList<TrackSession> sessions, RecordingInfo? recording)
    {
        if (recording is not null && sessions.FirstOrDefault(s => s.Recording?.Id == recording.Id) is { } own && RaceLengths.IsKnown(own.RaceLength))
        {
            return own.RaceLength;
        }

        return TrackHub.MostCommonLength(sessions);
    }

    private void LoadRaceLengths(CompoundLibrary library, int length)
    {
        RaceLengthOptions.Clear();
        RaceLengthOptions.Add(new RaceLengthOption(0, "ANY LENGTH"));
        foreach (var known in library.Lengths.Append(length).Where(RaceLengths.IsKnown).Distinct().Order())
        {
            RaceLengthOptions.Add(new RaceLengthOption(known, RaceLengths.Name(known).ToUpperInvariant()));
        }

        SelectedRaceLength = RaceLengthOptions.FirstOrDefault(o => o.Length == library.RaceLength) ?? RaceLengthOptions[0];
        OnPropertyChanged(nameof(HasRaceLengths));
    }

    /// <summary>
    /// The game's sets for the plans and the start choices. On a recording's first load a race starts on the set fitted
    /// as it started; otherwise the choice made stays when it is still offered.
    /// </summary>
    private void LoadGameSets(bool firstLoad)
    {
        var sets = _gameSets is { } snapshot ? RaceTyreSets.Available(snapshot) : [];
        var fitted = _gameSets is { } fittedIn ? RaceTyreSets.Fitted(fittedIn) : null;
        GameSets = sets.Count == 0 ? "" : Describe(sets);

        var choices = new List<StartChoice> { new("PLAN PICKS A NEW SET", null) };
        if (fitted is not null)
        {
            choices.Add(new StartChoice($"FITTED: {Name(fitted)}", fitted));
        }

        choices.AddRange(sets.Where(s => !s.IsNew).Distinct().OrderBy(s => CompoundLibraryBuilder.CompoundOrder(s.Compound)).ThenBy(s => s.WearPercent)
            .Where(s => s != fitted).Select(s => new StartChoice($"USED {Name(s)}", s)));
        choices.AddRange(new[] { "Soft", "Medium", "Hard" }.Select(c => new StartChoice($"USED {c.ToUpperInvariant()} · WEAR…", new PlannerSet(c, 1), ManualWear: true)));

        var keep = firstLoad ? null : SelectedStart?.Label;
        StartChoices.Clear();
        foreach (var choice in choices)
        {
            StartChoices.Add(choice);
        }

        HasGameSets = sets.Count > 0;
        // The fitted set's label carries its wear, which moves while a session is live.
        SelectedStart = choices.FirstOrDefault(c => c.Label == keep)
                        ?? (fitted is not null && (keep?.StartsWith("FITTED", StringComparison.Ordinal) == true || (firstLoad && _gameSetsFromRace)) ? choices[1] : choices[0]);
    }

    private static string Name(PlannerSet set) =>
        set.IsNew ? $"NEW {set.Compound.ToUpperInvariant()}" : string.Create(CultureInfo.InvariantCulture, $"{set.Compound.ToUpperInvariant()} · {set.WearPercent:0} %");

    /// <summary>"New 6 S · 2 M · 2 H · used S 18 %, M 30 %".</summary>
    private static string Describe(IReadOnlyList<PlannerSet> sets)
    {
        var fresh = sets.Where(s => s.IsNew).GroupBy(s => s.Compound).OrderBy(g => CompoundLibraryBuilder.CompoundOrder(g.Key))
            .Select(g => $"{g.Count()} {Palette.CompoundLetter(g.Key)}");
        var used = sets.Where(s => !s.IsNew).OrderBy(s => CompoundLibraryBuilder.CompoundOrder(s.Compound)).ThenBy(s => s.WearPercent)
            .Select(s => string.Create(CultureInfo.InvariantCulture, $"{Palette.CompoundLetter(s.Compound)} {s.WearPercent:0} %")).ToList();
        return $"NEW {string.Join(" · ", fresh.DefaultIfEmpty("NONE"))}{(used.Count > 0 ? $" · USED {string.Join(", ", used)}" : "")}";
    }

    /// <summary>The shortest race the game has; one under 6 laps has no plan, only fuel.</summary>
    public const int MinRaceLaps = 3;

    /// <param name="picked">The plan (its stints) to stay on when it is still there, after the track was read again; else the best one.</param>
    private void Replan(string? picked = null)
    {
        if (_replanHeld || _library is not { } library)
        {
            return;
        }

        var start = SelectedStart switch
        {
            { ManualWear: true, Set: { } set } => set with { WearPercent = Math.Clamp(StartWear, 0, 100) },
            { Set: { } set } => set,
            _ => null,
        };
        var result = StrategyPlanner.Plan(library, RaceLaps, new PlannerOptions
        {
            MaxSets = new Dictionary<string, int> { ["Soft"] = SoftSets, ["Medium"] = MediumSets, ["Hard"] = HardSets },
            Sets = UsesGameSets && _gameSets is { } game ? RaceTyreSets.Available(game) : null,
            StartSet = start,
        });
        Problem = library.Compounds.Count == 0 ? "No clean laps recorded at this track yet." : result.Problem;
        Plans.Clear();
        for (var i = 0; i < result.Plans.Count; i++)
        {
            var plan = result.Plans[i];
            var segments = plan.Stints.Select(s => new PlanSegmentViewModel(s.Compound, s.Laps,
                s.StartWear > 0 ? $"{s.Laps} U" : $"{s.Laps}",
                string.Create(CultureInfo.InvariantCulture, $"{s.Compound} · laps {s.FirstLap}–{s.LastLap}{(s.StartWear > 0 ? $" · used set, {s.StartWear:0} % worn" : " · new set")}"))).ToList();
            Plans.Add(new PlanRowViewModel(i + 1, plan, segments));
        }

        HasPlans = Plans.Count > 0;
        _shownPlans = result;
        SelectedPlan = Plans.FirstOrDefault(p => p.Mix == picked) ?? Plans.FirstOrDefault();
        ListPlans();
        Fuel.Update();
    }

    private const string ChartTitle = "Predicted lap times · fuel load included, stops not";

    /// <summary>The plans the charts show, kept to draw them again when the layout changes.</summary>
    private StrategyPlans? _shownPlans;

    /// <summary>The cursor (and zoom) shared by the plan charts, so a lap reads across all of them.</summary>
    public ChartSync ChartSync { get; } = new();

    /// <summary>One chart per plan, on the same lap and time axes, instead of the three plans on one chart; saved in the settings.</summary>
    [ObservableProperty] public partial bool SplitChart { get; set; } = settings.Current.RacePlanChartSplit;

    /// <summary>The plans' charts when <see cref="SplitChart"/>: one per plan, best first.</summary>
    public ObservableCollection<ChartModel> PlanCharts { get; } = [];

    partial void OnSplitChartChanged(bool value)
    {
        settings.Current.RacePlanChartSplit = value;
        settings.Save();
        BuildCharts();
    }

    /// <summary>The best plans and the picked one on one chart, or (<see cref="SplitChart"/>) each on its own.</summary>
    private void BuildCharts()
    {
        PlanCharts.Clear();
        ChartSync.Reset();
        if (!HasPlans || _shownPlans is null)
        {
            PlanChart = null;
            return;
        }

        var top = Plans.Where(p => p.Rank <= PlansListed || p == SelectedPlan).ToList();
        if (!SplitChart)
        {
            PlanChart = new ChartModel(ChartTitle, [.. top.Select(PlanSeries)], XLabel: "Lap", IntegerX: true,
                Timeline: [.. top.Select(PlanTimeline)], YIsTime: true);
            return;
        }

        // One value axis for them all, so the charts compare at a glance.
        var times = top.SelectMany(p => PlanSeries(p).Y).ToList();
        var pad = Math.Max(0.2, (times.Max() - times.Min()) * 0.06);
        var range = (times.Min() - pad, times.Max() + pad);
        PlanChart = null;
        foreach (var row in top)
        {
            var gap = row.Plan.GapSeconds < 0.05 ? "" : string.Create(CultureInfo.InvariantCulture, $" · +{row.Plan.GapSeconds:0.0} s");
            PlanCharts.Add(new ChartModel($"{row.RankText}{gap}", [PlanSeries(row)], XLabel: "Lap", IntegerX: true,
                Timeline: [PlanTimeline(row)], YIsTime: true, YRange: range, TimelineRow: 0.32));
        }
    }

    /// <summary>The picked plan in its full colour; the others stand back, unless each has a chart of its own.</summary>
    private string ChartHex(PlanRowViewModel row) =>
        PlanHex[Math.Min(row.Rank, PlanHex.Length) - 1] is var hex && (row.IsPicked || SplitChart) ? hex : Palette.FadedHex(hex, UnpickedShare);

    /// <summary>
    /// A plan's predicted lap times as one line: each stint runs on half a lap to the stop, where the line steps to the
    /// next stint's pace, so the stop reads as a step on the PIT line rather than a gap or a slope across it.
    /// </summary>
    private ChartSeries PlanSeries(PlanRowViewModel row)
    {
        var plan = row.Plan;
        var (x, y) = (new List<double>(), new List<double>());
        var stints = plan.Stints;
        for (var s = 0; s < stints.Count; s++)
        {
            var (first, last) = (stints[s].FirstLap, stints[s].LastLap);
            double At(int lap) => plan.LapSeconds[lap - 1];
            // Half a lap of the stint's own trend each side of a stop (flat for a one-lap stint).
            var slope = last > first ? (At(last) - At(first)) / (last - first) : 0;
            if (s > 0)
            {
                x.Add(first - 0.5);
                y.Add(At(first) - slope / 2);
            }

            for (var lap = first; lap <= last; lap++)
            {
                x.Add(lap);
                y.Add(At(lap));
            }

            if (s < stints.Count - 1)
            {
                x.Add(last + 0.5);
                y.Add(At(last) + slope / 2);
            }
        }

        return new ChartSeries($"{row.RankText} {string.Join("-", stints.Select(st => Palette.CompoundLetter(st.Compound)))}", ChartHex(row),
            [.. x], [.. y], Line: row.IsPicked ? ChartLine.Solid : ChartLine.Dashed, LineWidth: row.IsPicked ? 2.75f : 1.75f);
    }

    /// <summary>A plan's stints as a timeline row under the plot, a PIT chip at each stop.</summary>
    private ChartTimelineRow PlanTimeline(PlanRowViewModel row)
    {
        var plan = row.Plan;
        var segments = plan.Stints.Select(st => new ChartTimelineSegment(st.FirstLap - 0.5 + 0.08, st.LastLap + 0.5 - 0.08,
            Palette.CompoundLetter(st.Compound), $"{st.Compound.ToUpperInvariant()} · {st.Laps} LAPS", "", Hex(Palette.Compound(st.Compound)))).ToList();
        return new ChartTimelineRow(row.RankText, ChartHex(row), segments, [.. plan.Stops.Select(p => p.InLap + 0.5)]);
    }

    private static string Hex(IBrush brush) => brush is ISolidColorBrush solid ? $"#{solid.Color.R:X2}{solid.Color.G:X2}{solid.Color.B:X2}" : Palette.TextHiHex;
}
