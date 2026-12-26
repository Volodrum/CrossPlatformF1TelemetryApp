using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Setups;
using F1Telemetry.Protocol.Packets;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

/// <summary>A library setup to start from.</summary>
/// <param name="Name">As in the library ("Monza · v3", or the name given to it).</param>
public sealed record TuneStartOption(SetupEntry Entry, string Name, IReadOnlyList<SetupRun> Runs)
{
    public int Laps => Runs.Sum(r => r.Laps);

    /// <summary>Its track is in the automatic name, not in one the driver gave it.</summary>
    public override string ToString() =>
        (Entry.Name is null ? Name : $"{Name} · {Entry.TrackName}") + " · " + GameCatalog.FormatName(Entry.Format);
}

/// <summary>A test of the starting setup.</summary>
public sealed record TuneTestOption(SetupTest Test, SetupEntry Tested, string Name)
{
    public override string ToString() => $"{Name} · {Test.CreatedAt.LocalDateTime.ToString("d MMM", CultureInfo.InvariantCulture)}";
}

/// <summary>One of the four sliders: where it stands, what that does to the car and what it costs.</summary>
public sealed partial class TuneSliderViewModel(
    TuneSlider slider, string name, string low, string high, (string Does, string Cost) left, (string Does, string Cost) right, Action moved) : ObservableObject
{
    private bool _placing;

    public TuneSlider Slider { get; } = slider;
    public string Name { get; } = name;
    public string Low { get; } = low;
    public string High { get; } = high;

    /// <summary>What the slider control holds; <see cref="Position"/> is the whole step it stands for.</summary>
    [ObservableProperty] public partial double Value { get; set; }

    /// <summary>"Rear suspension can't go any lower.", when a limit is in the way.</summary>
    [ObservableProperty] public partial string Stopped { get; set; } = "";

    /// <summary>How far it still changes the starting setup.</summary>
    public (int Min, int Max) Reach { get; private set; } = (-TunePositions.Furthest, TunePositions.Furthest);

    public int Position => (int)Math.Round(Value);
    public string PositionText => Position switch { 0 => "0", > 0 and var p => $"+{p}", var p => $"−{-p}" };
    public string Does => Position switch { 0 => "As in the starting setup.", > 0 => right.Does, _ => left.Does };
    public string Cost => Position switch { 0 => "", > 0 => right.Cost, _ => left.Cost };
    public bool HasCost => Position != 0;

    /// <summary>Puts the slider somewhere without it counting as the driver's move.</summary>
    public void Place(int position, (int Min, int Max) reach)
    {
        _placing = true;
        Reach = reach;
        Value = position;
        _placing = false;
    }

    partial void OnValueChanged(double value)
    {
        // Past the last position that changes anything it goes no further.
        if (!_placing && Math.Clamp(Math.Round(value), Reach.Min, Reach.Max) is var allowed && allowed != value)
        {
            Dispatcher.UIThread.Post(() => Value = allowed);
            return;
        }

        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(Does));
        OnPropertyChanged(nameof(Cost));
        OnPropertyChanged(nameof(HasCost));
        if (!_placing)
        {
            moved();
        }
    }
}

/// <summary>A setting to enter in the game, beside what the game has now.</summary>
/// <param name="Before">Empty for a setting that only has to go back to the starting setup's value.</param>
/// <param name="InGame">Null when the game has sent no setup.</param>
public sealed record TuneValueRow(string Label, string Before, string After, string? InGame, bool Matches)
{
    public bool HasBefore => Before.Length > 0;
    public string InGameText => InGame is null ? "" : Matches ? $"{InGame} ✓" : InGame;
    public IBrush InGameBrush => Matches ? Palette.Faster : Palette.TextMid;
}

/// <summary>A figure of the starting setup's laps beside the tested one's.</summary>
public sealed record TuneResultRow(string Label, string Before, string After, string Change = "");

/// <summary>
/// The TUNE page: four sliders in the driver's words, turned into setup values by <see cref="SetupTuner"/>, and what the
/// driver's own laps say about the change (<see cref="SetupComparer"/>).
/// </summary>
public sealed partial class TuneViewModel : ObservableObject
{
    /// <summary>With more other settings than this off, the game simply has another setup loaded.</summary>
    private const int MaxSetBack = 4;

    private readonly TelemetryRuntime _runtime;
    private readonly ILogger _log;
    private IReadOnlyList<SetupEntry> _library = [];
    private IReadOnlyDictionary<long, int> _versions = new Dictionary<long, int>();
    private ILookup<long, SetupRun> _runs = Array.Empty<SetupRun>().ToLookup(r => r.SetupId);
    private IReadOnlyList<SetupTest> _tests = [];
    private SetupLimits _limits = SetupLimits.Published;
    private CarSetup _target;
    private (CarSetup? Setup, Core.Models.SessionInfo? Session) _game;
    private int _gamePosted;
    private int _version;
    private int _resultVersion;
    private (long Start, long Tested) _resultOf;
    private bool _filling;

    public TuneViewModel(TelemetryRuntime runtime, ILogger<TuneViewModel> log)
    {
        _runtime = runtime;
        _log = log;
        Sliders =
        [
            new(TuneSlider.RearOnThrottle, "Rear on throttle", "lively", "planted",
                ("More drive out of corners.", "Cost: more wheelspin."),
                ("Calmer when you get on the power.", "Cost: a little less drive out of corners."), OnSliderMoved),
            new(TuneSlider.TurningIn, "Turning in", "calm", "sharp",
                ("Calmer when you lift and brake.", "Cost: more understeer."),
                ("The nose turns in more willingly.", "Cost: the rear can step out when you lift."), OnSliderMoved),
            new(TuneSlider.FastCorners, "Fast corners", "agile", "secure",
                ("Turns more freely in fast corners.", "Cost: the rear is less stable."),
                ("The rear holds on in fast corners.", "Cost: lower top speed."), OnSliderMoved),
            new(TuneSlider.StraightSpeed, "Straight speed", "grip", "speed",
                ("More grip in corners.", "Cost: lower top speed."),
                ("Faster on the straights.", "Cost: less grip in corners."), OnSliderMoved),
        ];

        // Raised on the ingest thread, some of them several times a second.
        runtime.Engine.SetupChanged += _ => PostGame();
        runtime.Engine.SessionChanged += (_, _) => PostGame();
        runtime.Engine.SessionInfoUpdated += _ => PostGame();
    }

    public IReadOnlyList<TuneSliderViewModel> Sliders { get; }

    public ObservableCollection<TuneStartOption> StartOptions { get; } = [];

    /// <summary>The starting setup's tests, last started first.</summary>
    public ObservableCollection<TuneTestOption> TestOptions { get; } = [];

    /// <summary>What to change in the game's menu.</summary>
    public ObservableCollection<TuneValueRow> Values { get; } = [];

    /// <summary>Other settings where the game isn't on the starting setup: the test wouldn't match.</summary>
    public ObservableCollection<TuneValueRow> SetBack { get; } = [];

    public ObservableCollection<TuneResultRow> Result { get; } = [];
    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty] public partial TuneStartOption? SelectedStart { get; set; }

    /// <summary>The test on show; null while the sliders stand somewhere not tested yet.</summary>
    [ObservableProperty] public partial TuneTestOption? SelectedTest { get; set; }

    [ObservableProperty] public partial bool IsLoaded { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial string StartDetail { get; set; } = "";
    [ObservableProperty] public partial string RestText { get; set; } = "";

    /// <summary>Why laps driven now wouldn't count: another track, another car.</summary>
    [ObservableProperty] public partial string GameNote { get; set; } = "";

    [ObservableProperty] public partial bool HasGame { get; set; }
    [ObservableProperty] public partial bool SeveralMoved { get; set; }
    [ObservableProperty] public partial bool IsComparing { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = "";
    [ObservableProperty] public partial string Verdict { get; set; } = "";
    [ObservableProperty] public partial string VerdictDetail { get; set; } = "";
    [ObservableProperty] public partial IBrush VerdictBrush { get; set; } = Palette.TextHi;

    /// <summary>What the laps said about the test on show; null until they are read.</summary>
    private SetupComparison? _comparison;

    // The setups card on the hub: the test that is running, in a line.

    public int SetupCount => StartOptions.Count;

    public string CardTitle => !IsLoaded ? ""
        : !HasSetups ? "Setups arrive with your first recording."
        : SelectedTest is not { } test ? "Change how the car feels, then test it on your own laps."
        : _comparison is { Progress: null } ? test.Name
        : _comparison is { Progress.OnTested: false } ? $"Drive {SelectedStart?.Name} again"
        : $"Testing {test.Name}";

    /// <summary>"5 / 8 laps", or the verdict once there is one.</summary>
    public string CardCount => _comparison switch
    {
        null => "",
        { Progress: { } p } => $"{p.Done} / {p.Needed} laps",
        _ => Verdict,
    };

    public IBrush CardCountBrush => HasCardProgress ? Palette.TextHi : VerdictBrush;

    public bool HasCardProgress => _comparison?.Progress is not null;

    /// <summary>Of eight: how far the test is.</summary>
    public int CardSegments => _comparison?.Progress is { Needed: > 0 } p ? Math.Min(8, p.Done * 8 / p.Needed) : 0;

    private void RaiseCard()
    {
        OnPropertyChanged(nameof(SetupCount));
        OnPropertyChanged(nameof(CardTitle));
        OnPropertyChanged(nameof(CardCount));
        OnPropertyChanged(nameof(CardCountBrush));
        OnPropertyChanged(nameof(HasCardProgress));
        OnPropertyChanged(nameof(CardSegments));
    }

    public bool HasSetups => StartOptions.Count > 0;
    public bool IsEmpty => IsLoaded && !HasSetups;
    public bool HasValues => Values.Count > 0;
    public bool HasSetBack => SetBack.Count > 0;
    public bool HasTest => SelectedTest is not null;
    public bool HasSeveralTests => TestOptions.Count > 1;
    public bool HasResult => Result.Count > 0;
    public bool HasMoved => Positions.Moved > 0;

    private TunePositions Positions => Sliders.Aggregate(default(TunePositions), (p, s) => p.With(s.Slider, s.Position));

    partial void OnIsLoadedChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    partial void OnSelectedStartChanged(TuneStartOption? value)
    {
        if (!_filling)
        {
            ShowStart(null);
        }
    }

    partial void OnSelectedTestChanged(TuneTestOption? value)
    {
        OnPropertyChanged(nameof(HasTest));
        RaiseCard();
        if (!_filling)
        {
            if (value is not null)
            {
                Place(value.Test.Positions);
            }

            ShowValues();
            _ = LoadResultAsync();
        }
    }

    /// <summary>Reads the library, its runs and tests again, keeping the setup, sliders and test on show.</summary>
    public async Task LoadAsync()
    {
        var version = ++_version;
        try
        {
            await _runtime.Store.FlushAsync();
            var library = await _runtime.Store.GetSetupLibraryAsync();
            var runs = await _runtime.Store.GetSetupRunsAsync();
            var tests = await _runtime.Store.GetSetupTestsAsync();
            if (version != _version)
            {
                return;
            }

            (_library, _tests, _versions) = (library, tests, SetupLibrary.Versions(library));
            _runs = runs.ToLookup(r => r.SetupId);
            var kept = SelectedStart?.Entry.Id;
            var (positions, test) = (Positions, SelectedTest?.Test.Id);

            _filling = true;
            StartOptions.Clear();
            foreach (var option in library.Select(e => new TuneStartOption(e, Name(e), [.. _runs[e.Id]]))
                         .OrderByDescending(o => o.Runs.Select(r => r.RecordingStart).DefaultIfEmpty(DateTimeOffset.MinValue).Max())
                         .ThenByDescending(o => o.Entry.CreatedAt))
            {
                StartOptions.Add(option);
            }

            SelectedStart = StartOptions.FirstOrDefault(o => o.Entry.Id == kept) ?? DefaultStart();
            _filling = false;
            Status = "";
            OnPropertyChanged(nameof(HasSetups));
            IsLoaded = true;
            OnPropertyChanged(nameof(IsEmpty));

            RaiseCard();
            RefreshGame();
            ShowStart(SelectedStart is not null && SelectedStart.Entry.Id == kept ? (positions, test) : null);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Loading the tuner failed");
            Status = $"Could not load the setups: {ex.Message}";
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>
    /// The setup in the game now, else the last one driven. When that is a setup under test, the one it is tested
    /// against, so the page opens on the result.
    /// </summary>
    private TuneStartOption? DefaultStart()
    {
        var session = _runtime.Engine.Session;
        var current = _runtime.Engine.CurrentSetup?.Setup is { } setup
            ? StartOptions.FirstOrDefault(o => o.Entry.Format == session?.Format && o.Entry.TrackId == session.TrackId && o.Entry.Setup.SameSettings(setup))
            : null;
        current ??= StartOptions.FirstOrDefault();
        return _tests.FirstOrDefault(t => t.TestSetupId == current?.Entry.Id) is { } test
            ? StartOptions.FirstOrDefault(o => o.Entry.Id == test.StartSetupId) ?? current
            : current;
    }

    private string Name(SetupEntry entry) => SetupLibrary.DisplayName(entry, _versions.GetValueOrDefault(entry.Id));

    /// <summary>Fills the page for the starting setup: as it was (<paramref name="keep"/>), or with its latest test.</summary>
    private void ShowStart((TunePositions Positions, long? Test)? keep)
    {
        _filling = true;
        TestOptions.Clear();
        if (SelectedStart is { } start)
        {
            foreach (var test in _tests.Where(t => t.StartSetupId == start.Entry.Id))
            {
                if (_library.FirstOrDefault(e => e.Id == test.TestSetupId) is { } tested)
                {
                    TestOptions.Add(new TuneTestOption(test, tested, Name(tested)));
                }
            }

            _limits = SetupLimits.Published.WidenedBy(
                _library.Where(e => e.Format == start.Entry.Format && _runs[e.Id].Any()).Append(start.Entry).Select(e => e.Setup));
            StartDetail = $"{start.Entry.TrackName} · {GameCatalog.FormatName(start.Entry.Format)} · "
                          + (start.Laps switch { 0 => "not driven yet", 1 => "1 lap", var n => $"{n} laps" });
            SelectedTest = keep is { } k ? TestOptions.FirstOrDefault(t => t.Test.Id == k.Test) : TestOptions.FirstOrDefault();
            Place(SelectedTest?.Test.Positions ?? keep?.Positions ?? default);
        }
        else
        {
            StartDetail = "";
            SelectedTest = null;
        }

        _filling = false;
        OnPropertyChanged(nameof(HasSeveralTests));
        ShowValues();
        _ = LoadResultAsync();
    }

    private void Place(TunePositions positions)
    {
        if (SelectedStart is not { } start)
        {
            return;
        }

        foreach (var slider in Sliders)
        {
            slider.Place(positions[slider.Slider], SetupTuner.Reach(start.Entry.Setup, slider.Slider, _limits));
        }
    }

    private void OnSliderMoved()
    {
        if (SelectedStart is not { } start)
        {
            return;
        }

        // Back where a test was made: that test is on show again.
        var setup = SetupTuner.Apply(start.Entry.Setup, Positions, _limits).Setup;
        var test = TestOptions.FirstOrDefault(t => t.Tested.Setup.SameSettings(setup));
        if (test != SelectedTest)
        {
            _filling = true;
            SelectedTest = test;
            _filling = false;
            _ = LoadResultAsync();
        }

        ShowValues();
    }

    /// <summary>The values to enter, what the game has now, and which limits are in the way.</summary>
    private void ShowValues()
    {
        Values.Clear();
        SetBack.Clear();
        (RestText, GameNote, HasGame) = ("", "", false);
        if (SelectedStart is { } start)
        {
            var from = start.Entry.Setup;
            var tuned = SetupTuner.Apply(from, Positions, _limits);
            _target = SelectedTest?.Tested.Setup ?? tuned.Setup;
            ShowStops(from, tuned);

            var changed = SetupSettings.Differences(from, _target);
            var (game, session) = _game;
            HasGame = game is not null;
            foreach (var setting in changed)
            {
                Values.Add(new TuneValueRow(setting.Label, setting.Format(from), Text(setting, _target),
                    game is { } g ? setting.Format(g) : null, game is { } m && !setting.Differs(m, _target)));
            }

            RestText = changed.Count == 0 ? "Move a slider to see what to change." : $"Everything else stays as in {start.Name}.";
            if (session is { TrackId: >= 0 } && (session.TrackId != start.Entry.TrackId || session.Format != start.Entry.Format))
            {
                GameNote = session.Format != start.Entry.Format
                    ? $"The game is running {GameCatalog.FormatName(session.Format)}. Laps count only in {GameCatalog.FormatName(start.Entry.Format)}."
                    : $"The game is at {session.TrackName}. Laps count only at {start.Entry.TrackName}.";
            }
            else if (game is { } current && changed.Count > 0)
            {
                var other = SetupSettings.Differences(_target, current).Where(s => !changed.Contains(s)).ToList();
                if (other.Count > MaxSetBack)
                {
                    GameNote = $"The game has another setup loaded: {other.Count} more settings differ. Load {start.Name} there first.";
                }
                else
                {
                    foreach (var setting in other)
                    {
                        SetBack.Add(new TuneValueRow(setting.Label, "", Text(setting, _target), setting.Format(current), false));
                    }
                }
            }
        }

        SeveralMoved = Positions.Moved > 1;
        OnPropertyChanged(nameof(HasValues));
        OnPropertyChanged(nameof(HasSetBack));
        OnPropertyChanged(nameof(HasMoved));
        StartTestCommand.NotifyCanExecuteChanged();
    }

    private void ShowStops(CarSetup from, TuneResult tuned)
    {
        foreach (var slider in Sliders)
        {
            // At its last position that changes anything, what stops the next one says why there is no more.
            var beyond = Enumerable.Empty<SetupSetting>();
            if (slider.Position is var at && (at == slider.Reach.Min || at == slider.Reach.Max) && Math.Abs(at) < TunePositions.Furthest)
            {
                var next = at == slider.Reach.Max ? at + 1 : at - 1;
                beyond = SetupTuner.Apply(from, default(TunePositions).With(slider.Slider, next), _limits).Stopped;
            }

            var stopped = tuned.Stopped.Where(s => slider.Position != 0 && SetupTuner.Moves(slider.Slider, s)).Concat(beyond).Distinct();
            slider.Stopped = string.Join(Environment.NewLine, stopped.Select(s =>
                Core.Localization.Loc.T(s.Get(from) + s.Get(tuned.Setup) >= _limits[s.Key].Min + _limits[s.Key].Max
                    ? $"{s.Label} can't go any higher."
                    : $"{s.Label} can't go any lower.")));
        }
    }

    private static string Text(SetupSetting setting, CarSetup setup) => setting.Format(setup) + SetupsViewModel.Unit(setting);

    private bool CanStartTest => SelectedStart is not null && SelectedTest is null && HasValues;

    [RelayCommand(CanExecute = nameof(CanStartTest))]
    private async Task StartTestAsync()
    {
        if (SelectedStart is not { } start)
        {
            return;
        }

        try
        {
            var test = await _runtime.Store.StartSetupTestAsync(start.Entry.Id, _target, Positions);
            await LoadAsync();
            SelectedTest = TestOptions.FirstOrDefault(t => t.Test.Id == test.Id);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Starting a setup test failed");
            Status = $"Could not start the test: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Reset()
    {
        foreach (var slider in Sliders)
        {
            slider.Place(0, slider.Reach);
        }

        OnSliderMoved();
    }

    private void PostGame()
    {
        if (Interlocked.Exchange(ref _gamePosted, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _gamePosted, 0);
                if (RefreshGame())
                {
                    ShowValues();
                }
            });
        }
    }

    /// <summary>Reads what the game sent last; false when nothing here changed.</summary>
    private bool RefreshGame()
    {
        var game = (_runtime.Engine.CurrentSetup?.Setup, _runtime.Engine.Session);
        var same = game.Setup is { } a && _game.Setup is { } b ? a.SameSettings(b) : game.Setup is null && _game.Setup is null;
        if (same && game.Session?.TrackId == _game.Session?.TrackId && game.Session?.Format == _game.Session?.Format)
        {
            return false;
        }

        _game = game;
        return true;
    }

    /// <summary>What the driver's laps say about the test on show.</summary>
    private async Task LoadResultAsync()
    {
        var version = ++_resultVersion;
        if (SelectedStart is not { } start || SelectedTest is not { } test)
        {
            IsComparing = false;
            ClearResult();
            return;
        }

        var (before, after) = (start.Name, test.Name);
        ResultTitle = $"{after} against {before}";
        if (_resultOf != (start.Entry.Id, test.Tested.Id))
        {
            ClearResult(); // another test's verdict under this title would be read as its own
            _resultOf = (start.Entry.Id, test.Tested.Id);
        }

        IsComparing = true;
        try
        {
            var comparison = await Task.Run(() => _runtime.Analysis.CompareSetupsAsync(start.Entry.Format, start.Entry.TrackId, start.Entry.Id, test.Tested.Id));
            if (version == _resultVersion)
            {
                var kind = comparison.Where?.Kind;
                ShowResult(comparison, before, after, TopSpeed(start.Entry.Id, kind), TopSpeed(test.Tested.Id, kind));
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Comparing two setups failed");
            if (version == _resultVersion)
            {
                ClearResult();
                Status = $"Could not compare the laps: {ex.Message}";
            }
        }
        finally
        {
            if (version == _resultVersion)
            {
                IsComparing = false;
            }
        }
    }

    /// <summary>In the kind of session compared: a race's slipstream isn't the setup's doing.</summary>
    private int TopSpeed(long setupId, TestKind? kind) =>
        _runs[setupId].Where(r => kind is null || SetupLapReader.Kind(r.SessionType) == kind).Select(r => r.TopSpeed).DefaultIfEmpty().Max();

    private void ClearResult()
    {
        Result.Clear();
        Notes.Clear();
        _comparison = null;
        (Verdict, VerdictDetail) = ("", "");
        OnPropertyChanged(nameof(HasResult));
        RaiseCard();
    }

    private void ShowResult(SetupComparison c, string before, string after, int topBefore, int topAfter)
    {
        ClearResult();
        (Verdict, VerdictDetail, VerdictBrush) = c.Verdict switch
        {
            SetupVerdict.NeedLaps => ("NOT ENOUGH LAPS YET", Missing(c, before, after), Palette.TextHi),
            SetupVerdict.NothingComparable => ("NOTHING TO COMPARE YET", Apart(c), Palette.TextHi),
            SetupVerdict.Faster => ("KEEP IT", "Faster on your typical lap.", Palette.Faster),
            SetupVerdict.Slower => ("GO BACK", "Slower on your typical lap.", Palette.Slower),
            SetupVerdict.Steadier => ("KEEP IT", "No faster, but steadier.", Palette.Faster),
            SetupVerdict.NoBigDifference => ("NO BIG DIFFERENCE", "Under 0.4 s either way. Pick the one you like driving.", Palette.TextHi),
            SetupVerdict.NeedMoreLaps => ("CAN'T TELL YET", $"About {c.MoreAfter} more laps on each would show it.", Palette.TextHi),
            _ => ("CAN'T TELL", "Too close to be worth more laps.", Palette.TextHi),
        };

        var (a, b) = (c.Before, c.After);
        if (a.Laps + a.OtherLaps + a.SlowLaps + a.InvalidLaps + b.Laps + b.OtherLaps + b.SlowLaps + b.InvalidLaps > 0)
        {
            Result.Add(new TuneResultRow("Typical lap", Lap(a.TypicalSeconds), Lap(b.TypicalSeconds),
                c is { Difference: { } d, Margin: { } m } ? $"{Signed(d)} s ±{Number(m, 2)}" : ""));
            Result.Add(new TuneResultRow("Lap spread", Spread(a.SpreadSeconds), Spread(b.SpreadSeconds)));
            Result.Add(new TuneResultRow("Laps that count", $"{a.Laps}", $"{b.Laps}"));
            if (a.OtherLaps + b.OtherLaps > 0)
            {
                Result.Add(new TuneResultRow("Other laps", $"{a.OtherLaps}", $"{b.OtherLaps}"));
            }

            Result.Add(new TuneResultRow("Slow laps", Of(a), Of(b)));
            if (a.InvalidLaps + b.InvalidLaps > 0)
            {
                Result.Add(new TuneResultRow("Invalid laps", $"{a.InvalidLaps}", $"{b.InvalidLaps}"));
            }

            Result.Add(new TuneResultRow("Top speed", Speed(topBefore), Speed(topAfter)));
            if (a.WearPerLap is { } wa && b.WearPerLap is { } wb && wa.Rl + wa.Rr + wb.Rl + wb.Rr > 0)
            {
                Result.Add(new TuneResultRow("Rear wear per lap", $"{Number((wa.Rl + wa.Rr) / 2, 1)} %", $"{Number((wb.Rl + wb.Rr) / 2, 1)} %"));
            }
        }

        if (c.Verdict == SetupVerdict.NothingComparable)
        {
            Notes.Add(Missing(c, before, after));
        }

        if (c.Where is { } where && c.MoreBefore + c.MoreAfter > 0)
        {
            Notes.Add($"Drive them on {Tyres(where.Compound)} {Place(where.Kind)}, so they can be compared.");
        }

        if (c.LearnedTheTrack && c.Verdict is SetupVerdict.Faster or SetupVerdict.Steadier)
        {
            Notes.Add($"You may simply have learned the track. Drive 3 more laps on {before} to be sure.");
        }

        if (c.TemperatureGap is { } gap)
        {
            Notes.Add($"The track was {Number(Math.Abs(gap), 0)} °C hotter on {(gap > 0 ? after : before)}.");
        }

        _comparison = c;
        OnPropertyChanged(nameof(HasResult));
        RaiseCard();
    }

    private static string Missing(SetupComparison c, string before, string after) => (c.MoreBefore, c.MoreAfter) switch
    {
        ( > 0, > 0) => $"Drive {c.MoreBefore} more on {before} and {c.MoreAfter} more on {after}.",
        ( > 0, _) => $"Drive {c.MoreBefore} more on {before}.",
        _ => $"Drive {c.MoreAfter} more on {after}.",
    };

    /// <summary>What keeps the laps apart.</summary>
    private static string Apart(SetupComparison c) =>
        c.Where?.Compound != c.Apart?.Compound ? "Your laps on the two setups were on different tyres."
        : c.Where?.Weather != c.Apart?.Weather ? "Your laps on the two setups were in different weather."
        : "Your laps on the two setups were in different kinds of session.";

    private static string Tyres(string compound) => compound switch
    {
        "Soft" => "Softs",
        "Medium" => "Mediums",
        "Hard" => "Hards",
        "Inter" => "Inters",
        "Wet" => "full wets",
        _ => "the same tyres",
    };

    private static string Place(TestKind kind) => kind switch
    {
        TestKind.TimeTrial => "in time trial",
        TestKind.Race => "in a race",
        _ => "in practice or qualifying",
    };

    private static string Lap(double? seconds) => seconds is { } s ? TimeFormat.Lap(s * 1000) : "—";
    private static string Spread(double? seconds) => seconds is { } s ? $"±{Number(s, 2)} s" : "—";
    private static string Of(SetupSide side) => $"{side.SlowLaps} of {side.Laps + side.SlowLaps}";
    private static string Speed(int kmh) => kmh > 0 ? $"{kmh} km/h" : "—";
    private static string Signed(double seconds) => (seconds < 0 ? "−" : "+") + Number(Math.Abs(seconds), 2);
    private static string Number(double value, int decimals) => value.ToString("F" + decimals, CultureInfo.InvariantCulture);
}
