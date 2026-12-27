using Avalonia.Threading;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.Services;

/// <summary>
/// The plan behind the live ERS PLAN overlay. It plans on the laps the hub's ENERGY page does (see
/// <see cref="TrackHubService.ErsPlanLapsAsync"/>): those of the sessions ticked there, races on their typical lap,
/// qualifying on the fastest, with the car model learned from every lap at the track. When they have too few laps it plans
/// on the session being driven, once it has <see cref="ErsSessions.MinLaps"/> typical laps: the battery over a lap or two
/// is a poor guide (out-laps, traffic, a car model learned from too little). Until then the overlay waits, and the plan is
/// re-learned after every lap while it rests on the session being driven. Every lap at the line it plans from the battery the car actually has, and
/// entering every deploy zone it re-plans the rest of the lap from the battery and harvest the car has there: a lap
/// that went off plan gets the best plan from where it is, never a mode the battery can't pay for. Where the line is on
/// a straight, a race lap's plan runs on to the first corner exit of the next lap (see <see cref="ErsPlanner.CrossesLine"/>):
/// the zone out of the last corner keeps the charge the straight past the line pays off.
/// Qualifying sessions and time trial plan qualifying laps, everything else race laps; <see cref="NextMode"/> steps
/// through race (normal, attack, recover) and qualifying. UI thread.
/// </summary>
public sealed class ErsPlanService
{
    // Planning on the session being driven, the plan is re-learned after every lap until it averages this many laps.
    private const int SettledLaps = 10;

    // The time of the lap just completed reaches the store a moment after the line.
    private static readonly TimeSpan LapTimeDelay = TimeSpan.FromSeconds(2);

    // A zone starting this close to the line is planned at the line: the game's per-lap counters may not have reset yet.
    private const double ReplanFrom = 2 * LapProfile.Step;

    private static readonly (PlanKind Kind, RaceStance Stance)[] Modes =
    [
        (PlanKind.Race, RaceStance.Normal),
        (PlanKind.Race, RaceStance.Attack),
        (PlanKind.Race, RaceStance.Recover),
        (PlanKind.Qualifying, RaceStance.Normal),
    ];

    private readonly TelemetryRuntime _runtime;
    private readonly LiveDataHub _hub;
    private readonly ErsSessionPicks _picks;
    private readonly ILogger _log;
    private (GameFormat Format, int TrackId)? _track;
    private int _sessionType = -1;
    private ErsPlanner? _race;
    private ErsPlanner? _qualifying;
    private double _steadyStart;
    private int _version;
    private bool _loading;

    // What this lap's plan aims to cross the line with, J, and the zone it was last re-planned at (0: at the line).
    private double _target;
    private int _zone;

    // The plan rests on the session being driven, or on ticked ones with too few laps: re-learn after every lap.
    private bool _learning;

    public ErsPlanService(TelemetryRuntime runtime, LiveDataHub hub, ErsSessionPicks picks, ILogger<ErsPlanService> log)
    {
        _runtime = runtime;
        _hub = hub;
        _picks = picks;
        _log = log;
        hub.SessionChanged += OnSession;
        hub.LapCompleted += _ => OnLapCompleted();
        hub.Tick += OnTick;

        // The laps to plan on may be others: a tick, a session saved, deleted or relabelled, or one that has ended (stopped, or the game went on to the next).
        picks.Changed += OnSessionsChanged;
        runtime.SessionsChanged += (format, trackId) => Dispatcher.UIThread.Post(() => OnSessionsChanged(format, trackId));
        runtime.Recorder.StateChanged += state => Dispatcher.UIThread.Post(() =>
        {
            if (state.Change != RecordingChange.Started && _track is { } track)
            {
                OnSessionsChanged(track.Format, track.TrackId);
            }
        });
    }

    public PlanKind Kind { get; private set; } = PlanKind.Race;
    public RaceStance Stance { get; private set; } = RaceStance.Normal;

    /// <summary>This lap's plan; null until a session to plan on and a car model are ready.</summary>
    public LapPlan? Plan { get; private set; }

    /// <summary>Why there is no plan, or what the plan is based on.</summary>
    public string Status { get; private set; } = "Waiting for a session.";

    /// <summary>The plan, mode or status changed.</summary>
    public event Action? Changed;

    /// <summary>Hotkey / controller: race normal → attack → recover → qualifying → race normal.</summary>
    public void NextMode()
    {
        var index = Array.IndexOf(Modes, (Kind, Stance));
        (Kind, Stance) = Modes[(index + 1) % Modes.Length];
        Changed?.Invoke();
        _ = ReplanAsync();
    }

    private void OnSession(SessionInfo session)
    {
        if (session.TrackId < 0)
        {
            return;
        }

        if (session.SessionType != _sessionType)
        {
            _sessionType = session.SessionType;
            (Kind, Stance) = SessionTypes.IsQualifying(session.SessionType) || session.SessionType == SessionTypes.TimeTrial
                ? (PlanKind.Qualifying, RaceStance.Normal)
                : (PlanKind.Race, RaceStance.Normal);
            Changed?.Invoke();
        }

        var track = (session.Format, (int)session.TrackId);
        if (_track != track)
        {
            _track = track;
            _ = LoadAsync(track, fresh: true);
        }
        else
        {
            _ = ReplanAsync();
        }
    }

    private void OnSessionsChanged(GameFormat format, int trackId)
    {
        if (_track is { } track && track == (format, trackId))
        {
            _ = LoadAsync(track);
        }
    }

    /// <summary>At the line: plan the new lap, and learn again while the plan is still settling (or there is none yet).</summary>
    private void OnLapCompleted()
    {
        if (_track is { } track && (_race is null || _learning) && !_loading)
        {
            _ = LoadAsync(track, afterLap: true);
        }

        _ = ReplanAsync();
    }

    /// <summary>
    /// Learns the car model and reads the laps to plan on. A <paramref name="fresh"/> load (a new track) drops the plan
    /// first; otherwise the plan on show stays until a new one is ready. The last load asked for is the one that counts.
    /// </summary>
    private async Task LoadAsync((GameFormat Format, int TrackId) track, bool fresh = false, bool afterLap = false)
    {
        var version = ++_version;
        _loading = true;
        if (fresh)
        {
            (_race, _qualifying, _learning) = (null, null, false);
            SetStatus("Learning the car model for this track…");
        }

        try
        {
            if (afterLap)
            {
                await Task.Delay(LapTimeDelay);
            }

            await _runtime.Store.FlushAsync();
            var sessions = await _runtime.Hub.SessionsAsync(track.Format, track.TrackId);
            var model = await _runtime.Hub.BuildErsModelAsync(track.Format, track.TrackId, sessions);
            if (version != _version)
            {
                return;
            }

            if (!model.HasPowerData || model.StraightLine.Count == 0 || model.Deploy.Curves.Count == 0)
            {
                Waiting($"No laps with ICE and MGU-K power at this track yet. Record here: the plan starts after {ErsSessions.MinLaps} laps.");
                return;
            }

            var live = _runtime.Recorder.ActiveRecordingId;
            var laps = await _runtime.Hub.ErsPlanLapsAsync(model, sessions, _picks.Unticked(track.Format, track.TrackId, sessions), live);
            if (version != _version)
            {
                return;
            }

            if (laps.Laps is not { } found || laps.From == ErsLapsFrom.FewDriven)
            {
                Waiting(live is null
                    ? $"No earlier session at this track to plan on. Record this one: the plan starts after {ErsSessions.MinLaps} typical laps."
                    : $"Learning the battery: {laps.DrivenLaps} of {ErsSessions.MinLaps} typical laps in this session.");
                return;
            }

            if (LapSimulator.Create(found.Race, model, LapSimulator.RaceReserve) is not { } raceLap || LapSimulator.Create(found.Qualifying, model) is not { } qualifyingLap)
            {
                Waiting("The laps at this track can't be simulated yet. Record a few more.");
                return;
            }

            var (race, qualifying, steady) = await Task.Run(() =>
            {
                var race = new ErsPlanner(raceLap, PlanKind.Race);
                return (race, new ErsPlanner(qualifyingLap, PlanKind.Qualifying), race.Plan(PlanKind.Race).Plan.StartStore);
            });
            if (version != _version)
            {
                return;
            }

            var learning = laps.From == ErsLapsFrom.FewTicked || (laps.From == ErsLapsFrom.Driven && found.RaceLaps < SettledLaps);
            (_race, _qualifying, _steadyStart, _learning) = (race, qualifying, steady, learning);
            var typical = found.RaceLaps == 1 ? "1 typical lap" : $"{found.RaceLaps} typical laps";
            Status = laps.From == ErsLapsFrom.Driven
                ? $"Based on this session ({typical}{(learning ? ", still learning" : "")})."
                : $"Based on the hub's ENERGY page: {(laps.Sessions == 1 ? "1 session" : $"{laps.Sessions} sessions")}, {typical}.";
            await ReplanAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Live ERS plan failed");
            if (version == _version)
            {
                Waiting($"Could not plan: {ex.Message}");
            }
        }
        finally
        {
            if (version == _version)
            {
                _loading = false;
            }
        }
    }

    /// <summary>Plans the lap now starting from the battery the car has (the line was just crossed).</summary>
    private async Task ReplanAsync()
    {
        var kind = Kind;
        if ((kind == PlanKind.Qualifying ? _qualifying : _race) is not { } planner)
        {
            return;
        }

        var version = _version;
        var store = _hub.LastSample?.ErsStoreEnergy is > 0 and var live ? live : _steadyStart;
        var target = _steadyStart + Stance switch
        {
            RaceStance.Attack => -ErsOptimizer.OneMj,
            RaceStance.Recover => ErsOptimizer.OneMj,
            _ => 0,
        };

        var end = kind == PlanKind.Qualifying ? 0 : Math.Clamp(target, 0, LapSimulator.Capacity);
        var plan = await Task.Run(() => planner.PlanFrom(kind, store, end));
        if (version == _version && (Kind == PlanKind.Qualifying ? _qualifying : _race) == planner)
        {
            (Plan, _target, _zone) = (plan, end, 0);
            Changed?.Invoke();
        }
    }

    /// <summary>Entering a deploy zone: re-plan the rest of the lap from the battery and harvest the car really has.</summary>
    private void OnTick()
    {
        if (Plan is not { } plan || _hub.LastSample is not { } sample || (Kind == PlanKind.Qualifying ? _qualifying : _race) is not { } planner)
        {
            return;
        }

        var zone = plan.Zones.FirstOrDefault(z => z.Contains(sample.LapDistance));
        if (zone is null || zone.Number <= _zone || zone.From < ReplanFrom)
        {
            return;
        }

        _zone = zone.Number;
        _ = ContinueAsync(planner, plan, zone.Number, sample.ErsStoreEnergy, sample.ErsHarvestedMguk);
    }

    private async Task ContinueAsync(ErsPlanner planner, LapPlan plan, int zone, double store, double harvested)
    {
        var version = _version;
        var target = _target;
        try
        {
            var next = await Task.Run(() => planner.Continue(plan, zone, store, harvested, target));
            if (next is not null && version == _version && Plan == plan)
            {
                Plan = next;
                Changed?.Invoke();
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Live ERS re-plan failed");
        }
    }

    /// <summary>Shows why there is no plan, unless there already is one (a re-learn that came to nothing keeps it).</summary>
    private void Waiting(string status)
    {
        if (_race is null)
        {
            SetStatus(status);
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        Plan = null;
        Changed?.Invoke();
    }
}
