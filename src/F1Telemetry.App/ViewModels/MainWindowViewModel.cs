using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

public sealed record SourceOption(SourceKind Kind, string Label);

/// <summary>A game in the rail's game picker. A planned game is listed but can't be picked yet.</summary>
public sealed partial class GameOptionViewModel(GameInfo game, Action<GameInfo> select) : ObservableObject
{
    public GameInfo Game { get; } = game;
    public string Name => Game.Name;
    public string ShortName => Game.ShortName;
    public string Detail => Game.Detail;
    public bool IsSupported => Game.Supported;
    public string Status => Game.Supported ? Game.Connection.ToUpperInvariant() : "PLANNED";

    [ObservableProperty] public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => select(Game);
}

/// <summary>A telemetry mode of the current game in the toolbar (for F1: the UDP format, F1 25 or F1 26).</summary>
public sealed partial class ModeOptionViewModel(GameMode mode, Func<GameFormat, Task> select) : ObservableObject
{
    public string Label => mode.Label;
    public GameFormat Format => mode.Format;

    [ObservableProperty] public partial bool IsSelected { get; set; }

    /// <summary>
    /// Explicit click only. (A two-way bound RadioButton group flips the mode when a radio receives focus on
    /// window activation, which silently switched modes in testing.)
    /// </summary>
    [RelayCommand]
    private Task SelectAsync() => select(Format);
}

/// <summary>
/// Every place the main window can show. <see cref="MainSection"/> (the rail) and the sub-tabs are derived from it;
/// <see cref="LapDetail"/> is the laps sub-tab drilled into one lap.
/// </summary>
public enum MainTab
{
    Laps,
    LapDetail,
    Strategy,
    Energy,
    Setups,
    Overlays,
}

/// <summary>The navigation rail: what the user is doing. Only <see cref="Session"/> follows the recordings sidebar.</summary>
public enum MainSection
{
    Session,
    Setups,
    Overlays,
}

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly TelemetryRuntime _runtime;
    private readonly OverlayManager _overlays;
    private readonly ILogger _log;
    private readonly DispatcherTimer _liveRefresh;
    private bool _switchingSource;

    /// <summary>The session sub-tab to come back to from another section (the laps tab remembers an open lap).</summary>
    private MainTab _lastSessionTab = MainTab.Laps;

    /// <summary>Recording of the lap open in the lap detail.</summary>
    private long? _lapRecordingId;

    public MainWindowViewModel(
        TelemetryRuntime runtime,
        LiveDataHub hub,
        OverlayManager overlays,
        HotkeyService hotkeys,
        GamepadService gamepads,
        ConnectionViewModel connection,
        SessionViewModel session,
        LapDetailViewModel lapDetail,
        EnergyViewModel energy,
        SetupsViewModel setups,
        HubViewModel trackHub,
        SettingsViewModel settings,
        ErsPlanService ersPlan,
        ILogger<MainWindowViewModel> log)
    {
        _runtime = runtime;
        _overlays = overlays;
        _log = log;
        Connection = connection;
        Session = session;
        LapDetail = lapDetail;
        Energy = energy;
        Setups = setups;
        Hub = trackHub;
        Strip = new SessionStripViewModel(runtime, log);
        runtime.SessionsChanged += (_, _) => Dispatcher.UIThread.Post(() => _ = FollowSessionsAsync());
        trackHub.SessionOpened += session => _ = OpenSessionAsync(session);
        Settings = settings;

        Sources =
        [
            new(SourceKind.Udp, "Game (UDP)"),
            new(SourceKind.Demo, "Demo (simulator)"),
            new(SourceKind.Replay, "Replay .f1rec file…"),
        ];
        _selectedSource = Sources.FirstOrDefault(s => s.Kind == runtime.ActiveSourceKind);
        Games = [.. GameCatalog.All.Select(g => new GameOptionViewModel(g, SelectGame))];
        ApplyGame();

        session.LapOpened += async (recording, lap) =>
        {
            _lapRecordingId = recording.Id;
            SelectedTab = MainTab.LapDetail;
            await lapDetail.LoadAsync(recording, lap);
        };
        lapDetail.BackRequested += BackToLaps;

        hub.RecordingChanged += OnRecordingChanged;
        hub.LapCompleted += _ => ScheduleLiveRefresh();
        hotkeys.StartStopPressed += () => ToggleRecording();
        hotkeys.ToggleOverlaysPressed += () => overlays.GloballyVisible = !overlays.GloballyVisible;
        hotkeys.StrategyPagePressed += overlays.ToggleStrategyPage;
        gamepads.StartStopPressed += () => ToggleRecording();
        gamepads.ToggleOverlaysPressed += () => overlays.GloballyVisible = !overlays.GloballyVisible;
        gamepads.StrategyPagePressed += overlays.ToggleStrategyPage;
        hotkeys.ErsPlanPressed += ersPlan.NextMode;
        gamepads.ErsPlanPressed += ersPlan.NextMode;
        overlays.StateChanged += () => OnPropertyChanged(nameof(OverlaysEnabled));
        runtime.ModeChanged += _ => Dispatcher.UIThread.Post(MarkSelectedMode);
        runtime.Pipeline.SourceChanged += _ => Dispatcher.UIThread.Post(RestoreSourceSelection);
        runtime.Store.WriteFailed += ex => Dispatcher.UIThread.Post(() =>
            StatusMessage = $"Telemetry could not be saved: {ex.Message} (details in the log)");

        // While recording, laps/strategy refresh shortly after each lap (session history lags the line by ~1 s) and every 5 s.
        _liveRefresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _liveRefresh.Tick += async (_, _) =>
        {
            try
            {
                await RefreshLiveSessionAsync();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Live session refresh failed");
            }
        };
    }

    /// <summary>The telemetry feed as the toolbar shows it: session, packet rate, the LIVE badge and a wrong-mode warning.</summary>
    public ConnectionViewModel Connection { get; }
    public SessionViewModel Session { get; }
    public LapDetailViewModel LapDetail { get; }
    public EnergyViewModel Energy { get; }
    public SetupsViewModel Setups { get; }

    /// <summary>The track hub (with the setup library in it).</summary>
    public HubViewModel Hub { get; }
    public SettingsViewModel Settings { get; }
    public IReadOnlyList<SourceOption> Sources { get; }
    public ObservableCollection<RecordingItemViewModel> Recordings { get; } = [];

    /// <summary>Set by the view: opens a file picker and returns the chosen .f1rec path.</summary>
    public Func<Task<string?>>? PickReplayFile { get; set; }

    [ObservableProperty] public partial bool IsRecording { get; set; }
    [ObservableProperty] public partial RecordingItemViewModel? SelectedRecording { get; set; }
    [ObservableProperty] public partial MainTab SelectedTab { get; set; }

    /// <summary>Settings is a page of its own, opened from the toolbar, not one of the section tabs.</summary>
    [ObservableProperty] public partial bool IsSettingsOpen { get; set; }

    /// <summary>The recording waiting for the user to confirm its deletion, or null.</summary>
    [ObservableProperty] public partial RecordingItemViewModel? PendingDelete { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = "";

    private SourceOption? _selectedSource;

    public SourceOption? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (SetProperty(ref _selectedSource, value) && value is not null && !_switchingSource)
            {
                _ = SwitchSourceAsync(value);
            }
        }
    }

    /// <summary>Every game the app knows, for the rail's picker: the supported ones and the planned ones.</summary>
    public IReadOnlyList<GameOptionViewModel> Games { get; }

    /// <summary>The game everything on screen is about.</summary>
    public GameInfo Game => _runtime.Game;

    public string GameShortName => Game.ShortName;
    public string GameTip => $"Game: {Game.Name}. Click to see the games.";

    /// <summary>The current game's telemetry modes (F1: F1 25 / F1 26), shown in the toolbar when there is a choice.</summary>
    public ObservableCollection<ModeOptionViewModel> Modes { get; } = [];

    public bool HasModes => Modes.Count > 1;

    // Pages that exist only for games whose telemetry carries what they are built on.
    public bool HasEnergy => Game.Has(GameFeatures.Ers);
    public bool HasSetups => Game.Has(GameFeatures.Setups);

    private void SelectGame(GameInfo game)
    {
        if (!_runtime.SetGame(game.Id))
        {
            StatusMessage = $"{game.Name} isn't supported yet: it is planned. The app stays on {Game.Name}.";
            return;
        }

        ApplyGame();
        StatusMessage = $"Game: {Game.Name} ({Game.Connection}).";
        _ = RefreshRecordingsAsync();
    }

    /// <summary>Brings the picker, the toolbar's modes and the game's pages in line with the current game.</summary>
    private void ApplyGame()
    {
        foreach (var option in Games)
        {
            option.IsSelected = option.Game.Id == Game.Id;
        }

        Modes.Clear();
        foreach (var mode in Game.Modes)
        {
            Modes.Add(new ModeOptionViewModel(mode, SetModeAsync));
        }

        MarkSelectedMode();

        // A page the new game doesn't have can't stay on screen.
        if (!HasEnergy && _lastSessionTab == MainTab.Energy)
        {
            _lastSessionTab = MainTab.Laps;
        }

        if ((!HasSetups && SelectedTab == MainTab.Setups) || (!HasEnergy && SelectedTab == MainTab.Energy))
        {
            SelectedTab = MainTab.Laps;
        }

        OnPropertyChanged(nameof(Game));
        OnPropertyChanged(nameof(GameShortName));
        OnPropertyChanged(nameof(GameTip));
        OnPropertyChanged(nameof(HasModes));
        OnPropertyChanged(nameof(HasEnergy));
        OnPropertyChanged(nameof(HasSetups));
    }

    private void MarkSelectedMode()
    {
        foreach (var mode in Modes)
        {
            mode.IsSelected = mode.Format == _runtime.Mode;
        }
    }

    private async Task SetModeAsync(GameFormat mode)
    {
        await _runtime.SetModeAsync(mode);
        StatusMessage = $"Telemetry mode: {GameCatalog.FormatName(mode)}. Set the same UDP Format in the game (Settings → Telemetry).";
    }

    public bool OverlaysEnabled
    {
        get => _overlays.GloballyVisible;
        set => _overlays.GloballyVisible = value;
    }

    partial void OnSelectedRecordingChanged(RecordingItemViewModel? value)
    {
        PendingDelete = null;
        Strip.Show(value?.Entry);
        _ = Session.LoadAsync(value?.Info);

        // An open lap belongs to the recording it came from; another recording starts on its lap list.
        if (value?.Info.Id != _lapRecordingId)
        {
            _lapRecordingId = null;
            if (_lastSessionTab == MainTab.LapDetail)
            {
                _lastSessionTab = MainTab.Laps;
            }

            if (SelectedTab == MainTab.LapDetail)
            {
                SelectedTab = MainTab.Laps;
            }
        }

        if (SelectedTab == MainTab.Energy)
        {
            _ = ActivateEnergyAsync();
        }
    }

    public MainSection Section => SelectedTab switch
    {
        MainTab.Setups => MainSection.Setups,
        MainTab.Overlays => MainSection.Overlays,
        _ => MainSection.Session,
    };

    // What is on screen: one section, or the settings page in place of all of them. Also the rail's highlight.
    public bool IsSessionActive => !IsSettingsOpen && Section == MainSection.Session;
    public bool IsSetupsActive => !IsSettingsOpen && Section == MainSection.Setups;
    public bool IsOverlaysActive => !IsSettingsOpen && Section == MainSection.Overlays;

    /// <summary>The laps sub-tab shows one lap instead of the list.</summary>
    public bool IsLapOpen => SelectedTab == MainTab.LapDetail;

    /// <summary>The strip under the open session's title: what the hub has of it, and the ways there.</summary>
    public SessionStripViewModel Strip { get; }

    /// <summary>What the open session tab is, in its ⓘ.</summary>
    public string SessionHelp => SelectedTab switch
    {
        MainTab.Laps => "Click a lap to open its telemetry and compare it with any other lap of any recording on the same track. Purple: fastest of the session. Outlined red: an invalid lap. PIT, SC and VSC laps are marked under TYRE / TYPE.",
        MainTab.Strategy => "THIS SESSION: what happened. Stints come from the game's tyre history; pit, safety-car and out-laps are excluded from every average. Pick a stint to see its tyre life, degradation and fuel. RACE PLANS: what to do in the race, from every recording at this track. DATA GUIDE: what those plans rest on, and what to drive in practice, qualifying and the race to measure the rest.",
        MainTab.Energy => "The whole session, not one lap: it is analysed on its typical laps (pit, safety car and VSC laps and laps more than 3% off the median are left out). SESSION: what you ran. ERS PLAN: a deploy mode per zone, simulated on the car model. CAR MODEL: what the car's ERS delivers, learned from every lap at this track.",
        _ => "",
    };

    /// <summary>One lap is on screen.</summary>
    public bool IsLapShown => IsSessionActive && IsLapOpen;

    /// <summary>The recordings list beside the session's pages; one lap takes its room.</summary>
    public bool ShowRecordings => IsSessionActive && !IsLapOpen;

    /// <summary>Session sub-tabs: 0 laps (list or one lap), 1 strategy, 2 energy.</summary>
    public int SessionTabIndex
    {
        get => _lastSessionTab switch { MainTab.Strategy => 1, MainTab.Energy => 2, _ => 0 };
        set
        {
            // The hidden tab strip re-syncs while another section is shown; only a click inside the session navigates.
            if (Section != MainSection.Session || value == SessionTabIndex)
            {
                return;
            }

            SelectedTab = value switch
            {
                1 => MainTab.Strategy,
                2 => MainTab.Energy,
                _ => _lapRecordingId is not null && _lapRecordingId == SelectedRecording?.Info.Id ? MainTab.LapDetail : MainTab.Laps,
            };
        }
    }

    [RelayCommand]
    private void Navigate(MainSection section)
    {
        IsSettingsOpen = false;
        SelectedTab = section switch
        {
            MainSection.Setups => MainTab.Setups,
            MainSection.Overlays => MainTab.Overlays,
            _ => _lastSessionTab,
        };
    }

    // The hub is being opened at a track, which reads it: showing the section must not read it a second time.
    private bool _opensHub;

    /// <summary>The open session's track in the hub, on the track page last open.</summary>
    [RelayCommand]
    private Task OpenInHubAsync() => SelectedRecording?.Info is { TrackId: >= 0 } info
        ? GoToHubAsync(() => Hub.ShowTrackAsync(info.Format, info.TrackId))
        : Task.CompletedTask;

    /// <summary>A session's save, previewed in the hub (the open one's when none is given). Nothing is saved until it is confirmed there.</summary>
    [RelayCommand]
    private Task SaveToHubAsync(RecordingItemViewModel? item)
    {
        item ??= SelectedRecording;
        PendingDelete = null;
        return item?.Entry.Recording is { TrackId: >= 0 } recording ? GoToHubAsync(() => Hub.PreviewSaveAsync(recording)) : Task.CompletedTask;
    }

    private async Task GoToHubAsync(Func<Task> open)
    {
        Task opened;
        _opensHub = true;
        try
        {
            opened = open(); // picks the track before the hub is on screen
            SelectedTab = MainTab.Setups;
        }
        finally
        {
            _opensHub = false;
        }

        await opened;
    }

    /// <summary>A session picked in the hub, on its laps.</summary>
    private async Task OpenSessionAsync(TrackSession session)
    {
        if (session.Recording is not { } recording)
        {
            return;
        }

        try
        {
            if (Recordings.All(r => r.Info.Id != recording.Id))
            {
                await RefreshRecordingsAsync(recording.Id);
            }

            SelectedRecording = Recordings.FirstOrDefault(r => r.Info.Id == recording.Id);
            BackToLaps();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Opening session {Id} failed", recording.Id);
        }
    }

    /// <summary>From one lap back to the lap list.</summary>
    [RelayCommand]
    private void BackToLaps()
    {
        _lapRecordingId = null;
        Session.SelectedLap = null; // so the same lap can be opened again
        SelectedTab = MainTab.Laps;
    }

    partial void OnSelectedTabChanged(MainTab value)
    {
        IsSettingsOpen = false;
        if (Section == MainSection.Session)
        {
            _lastSessionTab = value;
        }

        // Overlay preview is opt-in on the overlays page and never outlives it.
        Hub.IsShown = value == MainTab.Setups;
        if (value != MainTab.Overlays)
        {
            Settings.PreviewOverlays = false;
        }

        OnPropertyChanged(nameof(Section));
        OnPropertyChanged(nameof(SessionTabIndex));
        OnPropertyChanged(nameof(IsLapOpen));
        OnPropertyChanged(nameof(SessionHelp));
        RaiseActiveChanged();

        if (value == MainTab.Energy)
        {
            _ = ActivateEnergyAsync();
        }
        else if (value == MainTab.Setups && !_opensHub)
        {
            _ = Hub.LoadAsync();
        }
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        // The settings page covers the overlays page, and the preview with it.
        if (value)
        {
            Settings.PreviewOverlays = false;
        }

        RaiseActiveChanged();
    }

    private void RaiseActiveChanged()
    {
        OnPropertyChanged(nameof(IsSessionActive));
        OnPropertyChanged(nameof(IsSetupsActive));
        OnPropertyChanged(nameof(IsOverlaysActive));
        OnPropertyChanged(nameof(IsLapShown));
        OnPropertyChanged(nameof(ShowRecordings));
        Strip.IsOnScreen = IsSessionActive && !IsLapOpen;
    }

    [RelayCommand]
    private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

    [RelayCommand]
    private void CloseSettings() => IsSettingsOpen = false;

    /// <summary>Shows the selected recording on the energy tab (loaded only while the tab is open).</summary>
    public async Task ActivateEnergyAsync()
    {
        try
        {
            await Energy.LoadAsync(SelectedRecording?.Info);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Energy analysis failed");
            StatusMessage = $"Energy analysis failed: {ex.Message}";
        }
    }

    public async Task InitializeAsync() => await RefreshRecordingsAsync();

    [RelayCommand]
    private void ToggleRecording() => _runtime.Recorder.Toggle();

    private Task _reading = Task.CompletedTask;
    private bool _readAgain;
    private long? _select;

    /// <summary>
    /// Reads the recordings again, one read at a time: asked for while one runs, it reads once more after it. The
    /// selection stays on its recording unless another one is asked for.
    /// </summary>
    [RelayCommand]
    private Task RefreshRecordingsAsync(long? select = null)
    {
        _select = select ?? _select;
        _readAgain = true;
        return _reading.IsCompleted ? _reading = ReadAsync() : _reading;

        async Task ReadAsync()
        {
            while (_readAgain)
            {
                _readAgain = false;
                var store = _runtime.Store;
                ShowSessions(SessionList.Of(await store.GetRecordingsAsync(), await store.GetHubSessionsAsync(), await store.GetLapSummariesAsync(), _runtime.Recorder.ActiveRecordingId));
            }
        }
    }

    /// <summary>
    /// Brings the list up to date row by row, so the selected row stays the same one: filling it afresh would drop the
    /// selection for a moment, and with it the open lap.
    /// </summary>
    private void ShowSessions(IReadOnlyList<SessionEntry> sessions)
    {
        // The sidebar lists the current game's recordings: a session or a setup never mixes games.
        var shown = sessions.Where(s => s.Recording is not null && GameCatalog.ForFormat(s.Info.Format).Id == Game.Id).ToList();
        var ids = shown.Select(s => s.Info.Id).ToHashSet();
        var before = SelectedRecording?.Info;
        for (var i = Recordings.Count - 1; i >= 0; i--)
        {
            if (!ids.Contains(Recordings[i].Info.Id))
            {
                Recordings.RemoveAt(i);
            }
        }

        for (var i = 0; i < shown.Count; i++)
        {
            if (Recordings.FirstOrDefault(r => r.Info.Id == shown[i].Info.Id) is { } row)
            {
                row.Update(shown[i]);
            }
            else
            {
                Recordings.Insert(Math.Min(i, Recordings.Count), new RecordingItemViewModel(shown[i]));
            }
        }

        if (PendingDelete is { } pending && !ids.Contains(pending.Info.Id))
        {
            PendingDelete = null;
        }

        var selectedId = _select ?? before?.Id;
        _select = null;
        SelectedRecording = Recordings.FirstOrDefault(r => r.Info.Id == selectedId);
        Strip.Show(SelectedRecording?.Entry);
        if (SelectedRecording is { } selected && selected.Info.Id == before?.Id && selected.Info != before)
        {
            _ = ReloadSessionAsync(selected.Info);
        }
    }

    /// <summary>The open session's recording changed (its type, its end): its pages are read again, an open lap stays.</summary>
    private async Task ReloadSessionAsync(RecordingInfo recording)
    {
        try
        {
            await Session.LoadAsync(recording);
            if (SelectedTab == MainTab.Energy)
            {
                await ActivateEnergyAsync();
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Reading session {Id} again failed", recording.Id);
        }
    }

    /// <summary>Sessions were saved, relabelled or deleted, here or in the hub: the list follows.</summary>
    private async Task FollowSessionsAsync()
    {
        try
        {
            await RefreshRecordingsAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Refreshing the recordings failed");
        }
    }

    /// <summary>First step of a delete: asks for confirmation in the sidebar (the raw captures go with it).</summary>
    [RelayCommand]
    private void DeleteRecording(RecordingItemViewModel? item)
    {
        item ??= SelectedRecording;
        if (item is null)
        {
            return;
        }

        if (item.Info.Id == _runtime.Recorder.ActiveRecordingId)
        {
            StatusMessage = "Stop the recording before deleting it.";
            return;
        }

        PendingDelete = item;
    }

    [RelayCommand]
    private void CancelDelete() => PendingDelete = null;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (PendingDelete is not { } item)
        {
            return;
        }

        PendingDelete = null;
        if (item.Info.Id == _runtime.Recorder.ActiveRecordingId)
        {
            StatusMessage = "Stop the recording before deleting it.";
            return;
        }

        var captures = await _runtime.DeleteRecordingAsync(item.Info);
        await RefreshRecordingsAsync();
        var mb = (captures.Bytes / 1_000_000.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        StatusMessage = $"Deleted recording #{item.Info.Id}"
            + (captures.Deleted.Count switch { 0 => "", 1 => $" and its raw capture ({mb} MB)", var n => $" and its {n} raw captures ({mb} MB)" })
            + (captures.Failed.Count > 0 ? $". Could not delete {string.Join(", ", captures.Failed.Select(Path.GetFileName))}: the file is in use." : ".");
    }

    private async Task SwitchSourceAsync(SourceOption option)
    {
        try
        {
            if (option.Kind == SourceKind.Replay)
            {
                var path = PickReplayFile is null ? null : await PickReplayFile();
                if (path is null)
                {
                    RestoreSourceSelection();
                    return;
                }

                await _runtime.StartSourceAsync(SourceKind.Replay, path);
            }
            else
            {
                await _runtime.StartSourceAsync(option.Kind);
            }

            StatusMessage = $"Source: {_runtime.Pipeline.ActiveSource?.Name}";
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to start source {Source}", option.Kind);
            StatusMessage = $"Could not start {option.Label}: {ex.Message}";
            RestoreSourceSelection();
        }
    }

    private void RestoreSourceSelection()
    {
        _switchingSource = true;
        SelectedSource = Sources.FirstOrDefault(s => s.Kind == _runtime.ActiveSourceKind);
        _switchingSource = false;
    }

    private async void OnRecordingChanged(RecordingState state)
    {
        IsRecording = _runtime.Recorder.IsRecording;
        try
        {
            await _runtime.Store.FlushAsync();
            await RefreshRecordingsAsync(state.RecordingId);
        }
        catch (Exception ex)
        {
            // async void: an escaping exception would take the whole app down.
            _log.LogError(ex, "Failed to refresh after recording change");
        }

        if (IsRecording)
        {
            // No tab switch: a recording is often started by hotkey mid-drive, so the user stays where they are.
            _liveRefresh.Start();
            StatusMessage = state.Change == RecordingChange.AutoSplit ? $"New session detected – continued in recording #{state.RecordingId}" : $"Recording #{state.RecordingId}";
        }
        else
        {
            _liveRefresh.Stop();
            StatusMessage = await FinishedAsync(state.RecordingId);
        }
    }

    /// <summary>What a recording that ended has, and whether the hub has it: "saved" always means the hub.</summary>
    private async Task<string> FinishedAsync(long? id)
    {
        try
        {
            if (id is { } recordingId && await _runtime.Store.GetRecordingAsync(recordingId) is { } recording)
            {
                var laps = (await _runtime.Analysis.GetClassifiedLapsAsync(recording)).Count(l => l.HasTime);
                var saved = (await _runtime.Store.GetHubSessionsAsync(recording.Format, recording.TrackId)).FirstOrDefault(s => s.IsOf(recording));
                return SessionStatus.Finished(recordingId, SessionStatus.Of(true, saved?.Laps, laps, isLive: false), laps);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Reading the finished recording failed");
        }

        return "";
    }

    private void ScheduleLiveRefresh()
    {
        if (IsRecording)
        {
            DispatcherTimer.RunOnce(async () =>
            {
                try
                {
                    await RefreshLiveSessionAsync();
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Live session refresh failed");
                }
            }, TimeSpan.FromSeconds(1.5));
        }
    }

    private async Task RefreshLiveSessionAsync()
    {
        if (!IsRecording || Session.Recording?.Id != _runtime.Recorder.ActiveRecordingId)
        {
            return;
        }

        await _runtime.Store.FlushAsync();
        await Session.RefreshAsync();
        if (Session.Recording is { } info)
        {
            if (SelectedRecording is { } row && row.Info.Id == info.Id)
            {
                row.Update(row.Entry with { Recording = info });
            }
        }

        if (SelectedTab == MainTab.Energy)
        {
            await Energy.RefreshAsync();
        }
    }
}
