using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Protocol.Packets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace F1Telemetry.Core.Engine;

/// <summary>
/// Live state machine for the player's session. Consumes decoded packets (single-threaded, in arrival
/// order) and publishes typed events. It never touches storage or UI: persistence is handled by
/// <see cref="Recording.RecordingCoordinator"/>, presentation by whoever subscribes.
/// </summary>
public sealed class SessionEngine
{
    private const double TimingIntervalSeconds = 0.05;

    private readonly ILogger _log;
    private readonly LapTypeTracker _lapTypes = new();
    private readonly ConsumptionTracker _consumption;
    private readonly DeltaCalculator _delta = new();
    private readonly FieldTracker _field = new();
    private readonly SectorTimer _sectors = new();
    private readonly DamageMonitor _damageMonitor = new();
    private readonly Dictionary<int, int> _positionByLap = [];

    // Laps on which a new tyre stint began, seen live from the pit-stop counter (see TrackPitStops).
    private readonly List<int> _observedStintStarts = [];
    private int? _pitStops;
    private bool _inGarage;

    // Pit-lane visits keyed by the lap the car entered the lane on (see TrackPitLane).
    private readonly Dictionary<int, (uint Lane, uint Stationary)> _pitVisits = [];
    private int? _pitEntryLap;

    // Lap times seen outside the session history, keyed by lap (see TrackLapTimes). The game never writes the final
    // lap of a race into the player's history: it stops updating it at the flag, leaving that lap with no time and S3.
    private readonly Dictionary<int, uint> _lapTimesFromLapData = [];
    private uint _lastLapTimeMs;
    private uint _currentLapTimeMs;
    private bool _timerRestartOwed; // the lap number went up without the lap timer restarting (see CrossedLineAtFlag)

    // Past the line at the flag, from the moment it was crossed (the car may be classified a packet or more later).
    private bool _tookFlag;

    // Red flag: from the race being stopped to the first lap after the restart (see TrackRedFlag).
    private bool _redFlag;
    private bool _redFlagInPits; // the car has been in the pit lane or garage since the flag
    private bool _redFlagBackOnTrack; // ...and has driven out of them since
    private int? _redFlagRestartLap; // the lap the lights went out on for a standing restart
    private byte? _redFlagPeriods;
    private SessionHistoryPacket? _playerHistory;

    private ulong? _sessionUid;
    private SessionData? _sessionData;
    private LapDataPacket? _lapData;
    private CarStatus? _status;
    private CarDamage? _damage;
    private CarMotion? _motion;
    private CarTelemetry2? _telemetry2;
    private int _currentLap;
    private bool _currentLapClean = true;
    private double _lastTimingEmit = double.NegativeInfinity;
    private bool _lastBoxFinished;
    private int? _lastBoxSplit;
    private uint _buttons;

    public SessionEngine(StrategyOptions? options = null, ILogger<SessionEngine>? log = null)
    {
        _consumption = new ConsumptionTracker(options ?? new StrategyOptions());
        _log = log ?? NullLogger<SessionEngine>.Instance;
    }

    /// <summary>Raised when the session UID changes (new session loaded in game). Args: previous, current.</summary>
    public event Action<SessionInfo?, SessionInfo>? SessionChanged;

    /// <summary>Raised when session identity details (track, type) become known or change.</summary>
    public event Action<SessionInfo>? SessionInfoUpdated;

    public event Action<TrackConditions>? ConditionsUpdated;
    public event Action<RadarFrame>? RadarUpdated;
    public event Action<StrategySnapshot>? StrategyUpdated;
    public event Action<TelemetrySample>? SampleCaptured;

    /// <summary>
    /// Player pedal inputs on every car-telemetry packet (ingest thread, before any other processing). Unlike
    /// <see cref="SampleCaptured"/> it needs no status/damage packets and allocates nothing: it feeds the input
    /// overlay, which must track the pedals with minimal latency.
    /// </summary>
    public event Action<InputSample>? InputsCaptured;

    /// <summary>All player laps with engine-resolved lap types; raised on every player history packet.</summary>
    public event Action<IReadOnlyList<LapRecord>>? LapsUpdated;

    public event Action<LapTimingSnapshot>? LapTimingUpdated;
    public event Action<DeltaUpdate>? DeltaUpdated;

    /// <summary>
    /// The player's safety-car delta in seconds, as the game shows it under an SC or VSC (above zero is legal, below
    /// zero is too fast), on every lap-data packet. Null while no safety car is out.
    /// </summary>
    public event Action<float?>? SafetyCarDeltaUpdated;

    /// <summary>Raised when the player crosses the line. Arg: the lap number just completed.</summary>
    public event Action<int>? LapCompleted;

    public event Action<string>? GameEvent;

    /// <summary>
    /// Wheel / pad buttons that went down in a <c>BUTN</c> event (bit flags, see <see cref="EventPacket.UdpActionMask"/>).
    /// Only presses are reported: a button held down, or released, raises nothing.
    /// </summary>
    public event Action<uint>? ButtonsPressed;

    /// <summary>Every running car in position order (≤ 20 Hz, from lap-data packets).</summary>
    public event Action<FieldSnapshot>? FieldUpdated;

    /// <summary>The player's sector box (≤ 20 Hz, plus every sector split and lap completion).</summary>
    public event Action<SectorBoxSnapshot>? SectorBoxUpdated;

    /// <summary>Latest damage of the player's car, on every damage packet.</summary>
    public event Action<CarDamage>? DamageUpdated;

    /// <summary>The player's car took new bodywork / gearbox / engine damage or a new fault (see <see cref="DamageMonitor"/>).</summary>
    public event Action<CarDamage>? DamageTaken;

    /// <summary>
    /// The player's setup became known or changed (fuel load aside, see <see cref="CarSetup.SameSettings"/>): a setup
    /// loaded or edited in the garage, or a new front wing at a pit stop.
    /// </summary>
    public event Action<SetupChange>? SetupChanged;

    /// <summary>
    /// The player's tyre sets became known or changed (a set wore further, was fitted or stopped being available; the
    /// lap deltas alone don't count, see <see cref="TyreSetsChange.SameSets"/>).
    /// </summary>
    public event Action<TyreSetsChange>? TyreSetsChanged;

    public SessionInfo? Session { get; private set; }

    /// <summary>The player's latest tyre sets this session, or null until the game has sent them.</summary>
    public TyreSetsChange? CurrentTyreSets { get; private set; }

    /// <summary>The player's latest setup this session, or null until the game has sent one.</summary>
    public SetupChange? CurrentSetup { get; private set; }

    public int CurrentLap => _currentLap;
    public byte SafetyCarStatus => _sessionData?.SafetyCarStatus ?? 0;
    public StrategyOptions StrategyOptions => _consumption.Options;

    public void Process(Packet packet)
    {
        var header = packet.Header;

        // Session UID 0 means "no session": the game sends a burst of these while leaving a session for the menus.
        // Treating them as a session switch made real -> 0 -> same real session look like a new session, which
        // reset the engine and auto-split the recording into an empty one.
        if (header.SessionUid == 0)
        {
            return;
        }

        if (_sessionUid != header.SessionUid)
        {
            StartNewSession(header);
        }

        switch (packet)
        {
            case MotionPacket motion:
                OnMotion(motion);
                break;
            case SessionPacket session:
                OnSession(session);
                break;
            case LapDataPacket lapData:
                OnLapData(lapData);
                break;
            case CarStatusPacket status:
                _status = status.Player;
                _field.OnStatus(status);
                break;
            case CarDamagePacket damage:
                OnDamage(damage.Player);
                break;
            case ParticipantsPacket participants:
                _field.OnParticipants(participants);
                break;
            case CarSetupsPacket setups:
                OnSetups(setups);
                break;
            case TyreSetsPacket tyreSets:
                OnTyreSets(tyreSets);
                break;
            case CarTelemetry2Packet telemetry2:
                _telemetry2 = telemetry2.Player;
                break;
            case CarTelemetryPacket telemetry:
                OnCarTelemetry(telemetry);
                break;
            case SessionHistoryPacket history:
                _field.OnHistory(history);
                if (history.IsPlayer)
                {
                    _playerHistory = history;
                    OnPlayerHistory(history);
                }

                break;
            case FinalClassificationPacket classification:
                OnFinalClassification(classification.Player);
                break;
            case EventPacket evt:
                GameEvent?.Invoke(evt.Code);
                OnRaceControl(evt.Code);
                if (evt.ButtonStatus is { } buttons)
                {
                    OnButtons(buttons);
                }

                break;
        }
    }

    private void StartNewSession(PacketHeader header)
    {
        var previous = Session;
        _sessionUid = header.SessionUid;
        _sessionData = null;
        _lapData = null;
        _status = null;
        _damage = null;
        _motion = null;
        _telemetry2 = null;
        _currentLap = 0;
        _currentLapClean = true;
        _positionByLap.Clear();
        _observedStintStarts.Clear();
        _pitStops = null;
        _inGarage = false;
        _pitVisits.Clear();
        _pitEntryLap = null;
        _lapTimesFromLapData.Clear();
        _lastLapTimeMs = 0;
        _currentLapTimeMs = 0;
        _timerRestartOwed = false;
        _tookFlag = false;
        _redFlag = false;
        _redFlagInPits = false;
        _redFlagBackOnTrack = false;
        _redFlagRestartLap = null;
        _redFlagPeriods = null;
        _playerHistory = null;
        _lapTypes.Reset();
        _consumption.Reset();
        _delta.Reset();
        _field.Reset();
        _sectors.Reset();
        _damageMonitor.Reset();
        _lastTimingEmit = double.NegativeInfinity;
        _lastBoxFinished = false;
        _lastBoxSplit = null;
        _buttons = 0;
        CurrentSetup = null;
        CurrentTyreSets = null;

        Session = new SessionInfo(header.SessionUid, header.Format, -1, "Unknown", 0, SessionTypes.Name(0), "", 0, header.PlayerCarIndex);
        _log.LogInformation("New session {Uid} ({Format})", header.SessionUid, header.Format);
        SessionChanged?.Invoke(previous, Session);
    }

    private void OnMotion(MotionPacket motion)
    {
        _motion = motion.Player;
        RadarUpdated?.Invoke(RadarCalculator.Compute(motion, _lapData));
    }

    private void OnSession(SessionPacket packet)
    {
        var data = packet.Data;
        _sessionData = data;
        _field.OnSession(data);
        var track = Protocol.Lookups.Tracks.Get(data.TrackId);

        var info = Session! with
        {
            TrackId = data.TrackId,
            TrackName = track.Name,
            SessionType = data.SessionType,
            SessionTypeName = SessionTypes.Name(data.SessionType),
            FormulaName = Formulas.Name(data.Formula),
            TotalLaps = data.TotalLaps,
            SessionLength = data.SessionLength,
            WeekendId = data.WeekendLinkId,
            PlayerCarIndex = packet.Header.PlayerCarIndex,
        };

        if (info != Session)
        {
            Session = info;
            SessionInfoUpdated?.Invoke(info);
        }

        if (_currentLap > 0)
        {
            _lapTypes.OnSafetyCar(_currentLap, data.SafetyCarStatus);
        }

        // The red-flag count backs up the RDFL event, which a dropped packet can lose.
        if (_redFlagPeriods is { } periods && data.NumRedFlagPeriods > periods)
        {
            OnRedFlag();
        }

        _redFlagPeriods = data.NumRedFlagPeriods;

        ConditionsUpdated?.Invoke(new TrackConditions(
            track.Name, data.Weather, data.TrackTemperature, data.AirTemperature, data.TotalLaps,
            data.SafetyCarStatus, data.WeatherForecast));
    }

    private void OnLapData(LapDataPacket packet)
    {
        _lapData = packet;
        _field.OnLapData(packet);
        var lap = packet.Player;
        SafetyCarDeltaUpdated?.Invoke(Protocol.Lookups.SafetyCarStatus.IsNeutralised(SafetyCarStatus) ? lap.SafetyCarDelta : null);
        if (lap.CurrentLapNum == 0)
        {
            return;
        }

        var lapNum = (int)lap.CurrentLapNum;
        var lineAtFlag = CrossedLineAtFlag(lapNum, lap);
        _tookFlag = lap.ResultStatus == ResultStatus.Finished || lineAtFlag || (_tookFlag && lapNum == _currentLap);
        EmitTiming(packet.Header.SessionTime, lap, lineAtFlag);

        TrackRedFlag(lapNum, lap);
        _lapTypes.OnPitStatus(lapNum, lap.PitStatus);
        TrackPitStops(lapNum, lap);
        TrackPitLane(lapNum, lap);
        TrackLapTimes(lapNum, lap, lineAtFlag);
        _consumption.EnsureStarted(_status, _damage);

        if (_currentLap != 0 && lapNum > _currentLap)
        {
            var ended = _currentLap;
            var countsTowardsAverages = _currentLapClean && _lapTypes.Get(ended) == LapType.Regular;
            _consumption.OnLapCompleted(CurrentCompound(), countsTowardsAverages, _status, _damage);
            _currentLapClean = true;
            _currentLap = lapNum;
            LapCompleted?.Invoke(ended);
        }

        _currentLap = lapNum;
        if (!IsCleanDrivingState(lap))
        {
            _currentLapClean = false;
        }

        _positionByLap[lapNum] = lap.CarPosition;
    }

    private void OnRaceControl(string code)
    {
        switch (code)
        {
            case EventPacket.RedFlag:
                OnRedFlag();
                break;
            case EventPacket.LightsOut when _redFlag && _currentLap > 0:
                // A standing restart: the lap it starts on is no clean lap either.
                _redFlagRestartLap = _currentLap;
                _lapTypes.OnRedFlag(_currentLap);
                break;
        }
    }

    private void OnRedFlag()
    {
        if (_redFlag)
        {
            return;
        }

        _redFlag = true;
        _redFlagInPits = false;
        _redFlagBackOnTrack = false;
        _redFlagRestartLap = null;
        if (_currentLap > 0)
        {
            _lapTypes.OnRedFlag(_currentLap);
        }
    }

    /// <summary>
    /// Marks every lap from the red flag to the restart as a red-flag lap. The field drives into the pit lane and may
    /// change tyres there, which used to look like a pit stop with a loss of minutes. The red flag ends on the first new
    /// lap after a standing restart (lights out), or, for a restart without one, on the first line the car crosses after
    /// driving out of the pits. A car put on the grid straight from the garage has not driven out: that lap is the
    /// restart's.
    /// </summary>
    private void TrackRedFlag(int lapNum, LapData lap)
    {
        if (!_redFlag)
        {
            return;
        }

        if (_currentLap != 0 && lapNum > _currentLap
            && (_redFlagRestartLap is { } restart ? lapNum > restart : _redFlagBackOnTrack))
        {
            _redFlag = false;
            return;
        }

        _lapTypes.OnRedFlag(lapNum);
        if (lap.PitStatus != PitStatus.None || lap.DriverStatus == DriverStatus.InGarage)
        {
            (_redFlagInPits, _redFlagBackOnTrack) = (true, false);
        }
        else if (_redFlagInPits && IsCleanDrivingState(lap))
        {
            _redFlagBackOnTrack = true;
        }
    }

    /// <summary>
    /// Records where each pit stop really happened. The pit-stop counter goes up as the car leaves its box, and the lap
    /// distance at that moment tells which lap the tyres changed on: late in the lap (box before the line) means this
    /// is the in-lap and the new stint starts next lap; early in the lap (box after the line) means this is already
    /// the out-lap. The game's stint history is not exact about this: it can end a stint a lap early, which used to
    /// turn the lap before the in-lap into a third PIT lap with the new compound.
    /// </summary>
    private void TrackPitStops(int lapNum, LapData lap)
    {
        // Outside races a run ends in the garage, and the pit-stop counter doesn't move. The lap the car is on when it
        // gets there is abandoned (driving that belongs to no lap: see LapRestarts) and numbered again when the next run
        // starts its first timed lap, so that lap starts the new stint. The game ends the stint a lap early here too.
        var inGarage = lap.DriverStatus == DriverStatus.InGarage;
        if (inGarage && !_inGarage && !SessionTypes.IsRace(Session?.SessionType ?? 0) && !_observedStintStarts.Contains(lapNum))
        {
            _observedStintStarts.Add(lapNum);
        }

        _inGarage = inGarage;
        if (_pitStops is { } previous && lap.NumPitStops > previous)
        {
            var length = _sessionData?.TrackLength ?? 0;
            var start = length > 0 && lap.LapDistance > length / 2f ? lapNum + 1 : lapNum;
            if (!_observedStintStarts.Contains(start))
            {
                _observedStintStarts.Add(start);
            }
        }
        else if (_pitStops is { } before && lap.NumPitStops < before)
        {
            _observedStintStarts.RemoveAll(start => start > lapNum); // flashback to before the stop
            foreach (var entryLap in _pitVisits.Keys.Where(entryLap => entryLap >= lapNum).ToList())
            {
                _pitVisits.Remove(entryLap);
            }
        }

        _pitStops = lap.NumPitStops;
    }

    /// <summary>
    /// Times each pit-lane visit. The game's lane and stop timers run only while the car is in the lane and carry on
    /// across the line, so a visit is kept against the lap it started on: the in-lap of a normal stop.
    /// </summary>
    private void TrackPitLane(int lapNum, LapData lap)
    {
        if (!lap.PitLaneTimerActive)
        {
            _pitEntryLap = null;
            return;
        }

        var entryLap = _pitEntryLap ??= lapNum;
        var visit = _pitVisits.GetValueOrDefault(entryLap);
        _pitVisits[entryLap] = (Math.Max(visit.Lane, lap.PitLaneTimeInLaneMs), Math.Max(visit.Stationary, lap.PitStopTimerMs));
    }

    /// <summary>
    /// The car crossed the line on this packet without the lap number moving on, which in a race happens only at the flag:
    /// the final lap's time comes in and the lap timer restarts. The game can mark the car classified on this packet or on
    /// a later one (Imola, COTA), so this does not wait for <see cref="ResultStatus.Finished"/>. A flashback within the lap
    /// also takes the timer back, but never brings a new time; a timer restart still owed to a lap number that went up
    /// first is that lap's start, not the flag.
    /// </summary>
    private bool CrossedLineAtFlag(int lapNum, LapData lap) =>
        SessionTypes.IsRace(Session?.SessionType ?? 0) && _currentLap != 0 && lapNum == _currentLap && !_timerRestartOwed
        && lap.CurrentLapTimeMs < _currentLapTimeMs && lap.LastLapTimeMs != _lastLapTimeMs && lap.LastLapTimeMs != 0;

    /// <summary>
    /// Keeps the time of each lap as the car finishes it (<c>m_lastLapTimeInMS</c>), the lap history's fallback. On the
    /// line the lap number goes up with it, except at the flag, where the lap number stays: there the line is the new
    /// time with the lap timer restarting (see <see cref="CrossedLineAtFlag"/>), or, once the car is classified, the
    /// last-lap time changing or the lap timer restarting (two laps can take the same time). Otherwise a new time belongs
    /// to the lap before (first packet received, or the lap number moved first).
    /// </summary>
    private void TrackLapTimes(int lapNum, LapData lap, bool lineAtFlag)
    {
        if (lapNum < _currentLap)
        {
            // Flashback to an earlier lap: the laps from here on will be driven again.
            foreach (var undone in _lapTimesFromLapData.Keys.Where(lapNumber => lapNumber >= lapNum).ToList())
            {
                _lapTimesFromLapData.Remove(undone);
            }
        }

        var time = lap.LastLapTimeMs;
        var timeChanged = time != _lastLapTimeMs;
        var timerRestarted = lap.CurrentLapTimeMs < _currentLapTimeMs;
        _lastLapTimeMs = time;
        _currentLapTimeMs = lap.CurrentLapTimeMs;
        _timerRestartOwed = lapNum == _currentLap
            ? _timerRestartOwed && !timerRestarted
            : _currentLap != 0 && lapNum > _currentLap && !timerRestarted;

        int finishedLap;
        if (_currentLap != 0 && lapNum > _currentLap)
        {
            finishedLap = _currentLap;
        }
        else if (lineAtFlag
                 || (lap.ResultStatus == ResultStatus.Finished && lapNum == _currentLap
                     && (timeChanged || (timerRestarted && !_lapTimesFromLapData.ContainsKey(lapNum)))))
        {
            finishedLap = lapNum;
        }
        else if (timeChanged)
        {
            finishedLap = lapNum - 1;
        }
        else
        {
            return;
        }

        if (time == 0 || finishedLap <= 0 || _lapTimesFromLapData.GetValueOrDefault(finishedLap) == time)
        {
            return;
        }

        _lapTimesFromLapData[finishedLap] = time;
        if (_playerHistory is { } history && finishedLap <= history.Laps.Length && history.Laps[finishedLap - 1].LapTimeMs == 0)
        {
            OnPlayerHistory(history);
        }
    }

    /// <summary>
    /// The race time of the final lap, if neither the history nor the lap data had it: the total race time less every
    /// other lap (lap 1 is timed from the start, like the race).
    /// </summary>
    private void OnFinalClassification(FinalClassification result)
    {
        if (_playerHistory is not { } history || result.NumLaps == 0 || result.NumLaps > history.Laps.Length
            || history.Laps[result.NumLaps - 1].LapTimeMs != 0 || _lapTimesFromLapData.ContainsKey(result.NumLaps))
        {
            return;
        }

        var earlier = 0L;
        for (var lapNumber = 1; lapNumber < result.NumLaps; lapNumber++)
        {
            var ms = LapTimeMs(history, lapNumber);
            if (ms == 0)
            {
                return;
            }

            earlier += ms;
        }

        var last = (long)Math.Round(result.TotalRaceTime * 1000) - earlier;
        if (last > 0)
        {
            _lapTimesFromLapData[result.NumLaps] = (uint)last;
            OnPlayerHistory(history);
        }
    }

    private uint LapTimeMs(SessionHistoryPacket history, int lapNumber) =>
        history.Laps[lapNumber - 1].LapTimeMs is > 0 and var ms ? ms : _lapTimesFromLapData.GetValueOrDefault(lapNumber);

    /// <summary>
    /// Last lap of each stint (255 for the running one): the game's value, unless a stop was seen live within a lap or
    /// two of it, in which case that stop's in-lap.
    /// </summary>
    private int[] StintEndLaps(SessionHistoryPacket history)
    {
        var ends = new int[history.Stints.Length];
        var previousEnd = 0;
        for (var i = 0; i < ends.Length; i++)
        {
            int end = history.Stints[i].EndLap;
            if (end != TyreStint.Current)
            {
                // Stints are in order: a stop already matched to an earlier stint can't end this one too.
                var inLaps = _observedStintStarts.Select(start => start - 1)
                    .Where(inLap => inLap > previousEnd && inLap >= end - 1 && inLap <= end + 2);
                if (inLaps.OrderBy(inLap => Math.Abs(inLap - end)).FirstOrDefault() is > 0 and var observed)
                {
                    end = observed;
                }

                previousEnd = end;
            }

            ends[i] = end;
        }

        return ends;
    }

    private static int StintIndexForLap(int[] stintEnds, int lapNumber)
    {
        for (var i = 0; i < stintEnds.Length; i++)
        {
            if (stintEnds[i] == TyreStint.Current || lapNumber <= stintEnds[i])
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Field and sector box at most every 50 ms of session time, but always on the packet where the player crosses a
    /// split or the line, so the sector box never misses a split.
    /// </summary>
    private void EmitTiming(double time, LapData lap, bool lineAtFlag)
    {
        var box = _sectors.Update(lap, time, _field, lineAtFlag);
        var changed = box.IsFinished != _lastBoxFinished || box.LastSplit?.Sector != _lastBoxSplit;
        _lastBoxFinished = box.IsFinished;
        _lastBoxSplit = box.LastSplit?.Sector;
        if (!changed && time - _lastTimingEmit is >= 0 and < TimingIntervalSeconds)
        {
            return;
        }

        _lastTimingEmit = time;
        SectorBoxUpdated?.Invoke(box);
        FieldUpdated?.Invoke(_field.Snapshot());
    }

    private void OnButtons(uint status)
    {
        var pressed = status & ~_buttons;
        _buttons = status;
        if (pressed != 0)
        {
            ButtonsPressed?.Invoke(pressed);
        }
    }

    private void OnTyreSets(TyreSetsPacket packet)
    {
        if (!packet.IsPlayer || packet.Sets.All(set => set.IsEmpty))
        {
            return;
        }

        var sets = new TyreSetsChange(_currentLap, packet.Header.SessionTime, packet.Sets, packet.FittedIndex);
        if (CurrentTyreSets?.SameSets(sets) == true)
        {
            return;
        }

        CurrentTyreSets = sets;
        TyreSetsChanged?.Invoke(sets);
    }

    private void OnSetups(CarSetupsPacket packet)
    {
        var setup = packet.Player;
        if (setup.IsEmpty || CurrentSetup?.Setup.SameSettings(setup) == true)
        {
            return;
        }

        var conditions = _sessionData is { } d ? new SessionConditions(d.Weather, d.TrackTemperature, d.AirTemperature) : (SessionConditions?)null;
        CurrentSetup = new SetupChange(_currentLap, packet.Header.SessionTime, setup, conditions);
        SetupChanged?.Invoke(CurrentSetup);
    }

    private void OnDamage(CarDamage damage)
    {
        _damage = damage;
        var isNew = _damageMonitor.Update(damage);
        DamageUpdated?.Invoke(damage);
        if (isNew)
        {
            DamageTaken?.Invoke(damage);
        }
    }

    private void OnCarTelemetry(CarTelemetryPacket packet)
    {
        var telemetry = packet.Player;
        InputsCaptured?.Invoke(new InputSample(packet.Header.SessionTime, telemetry.Throttle, telemetry.Brake));

        if (_status is { } status && _damage is { } damage)
        {
            StrategyUpdated?.Invoke(BuildStrategy(status, damage));

            // Past the flag the lap number stays on the final lap: a sample there would join it from the start line.
            if (!_tookFlag)
            {
                SampleCaptured?.Invoke(BuildSample(packet.Header, telemetry, status, damage));
            }
        }
    }

    private void OnPlayerHistory(SessionHistoryPacket history)
    {
        var isRace = SessionTypes.IsRace(Session?.SessionType ?? 0);

        // In races, stint boundaries are pit stops: in-lap = stint end lap, out-lap = next lap. This also covers stops
        // made before the app was listening; stops seen live correct the game's end laps (see TrackPitStops).
        // Recomputed on every packet (not stored in the sticky tracker), so a later correction also clears a lap.
        // A set changed under a red flag is no pit stop.
        var stintEnds = StintEndLaps(history);
        var stintPitLaps = new HashSet<int>();
        if (isRace)
        {
            foreach (var end in stintEnds)
            {
                if (end is not TyreStint.Current and > 0
                    && _lapTypes.Get(end) != LapType.RedFlag && _lapTypes.Get(end + 1) != LapType.RedFlag)
                {
                    stintPitLaps.Add(end);
                    stintPitLaps.Add(end + 1);
                }
            }
        }

        var laps = new List<LapRecord>(history.Laps.Length);
        for (var i = 0; i < history.Laps.Length; i++)
        {
            var h = history.Laps[i];
            var lapNumber = i + 1;
            var stintIdx = StintIndexForLap(stintEnds, lapNumber);
            var stint = stintIdx >= 0 ? history.Stints[stintIdx] : default;
            var lapTimeMs = LapTimeMs(history, lapNumber);
            var lapType = _lapTypes.Get(lapNumber);
            var sector3Ms = h.Sector3Ms == 0 && h.Sector1Ms > 0 && h.Sector2Ms > 0 && lapTimeMs > h.Sector1Ms + h.Sector2Ms
                ? lapTimeMs - h.Sector1Ms - h.Sector2Ms
                : h.Sector3Ms;

            laps.Add(new LapRecord
            {
                LapNumber = lapNumber,
                LapTimeMs = lapTimeMs,
                Sector1Ms = h.Sector1Ms,
                Sector2Ms = h.Sector2Ms,
                Sector3Ms = sector3Ms,
                IsValid = h.IsLapValid,
                IsBestLap = history.BestLapNum == lapNumber,
                IsBestSector1 = history.BestSector1LapNum == lapNumber,
                IsBestSector2 = history.BestSector2LapNum == lapNumber,
                IsBestSector3 = history.BestSector3LapNum == lapNumber,
                Compound = stintIdx >= 0 ? Compounds.Visual(stint.VisualCompound).ToString() : "Unknown",
                ActualCompound = stintIdx >= 0 ? Compounds.Actual(stint.ActualCompound) : "Unknown",
                StintIndex = stintIdx,
                CarPosition = _positionByLap.TryGetValue(lapNumber, out var pos) ? pos : null,
                LapType = lapType != LapType.RedFlag && stintPitLaps.Contains(lapNumber) ? LapType.Pit : lapType,
                Neutralisation = _lapTypes.GetNeutralisation(lapNumber),
                PitLaneTimeMs = _pitVisits.GetValueOrDefault(lapNumber).Lane,
                PitStopTimeMs = _pitVisits.GetValueOrDefault(lapNumber).Stationary,
            });
        }

        // The game's bests leave out a lap it never timed: a final lap filled in above can beat them.
        for (var i = 0; i < laps.Count; i++)
        {
            if (history.Laps[i].LapTimeMs != 0 || !laps[i].HasTime || !laps[i].IsValid)
            {
                continue;
            }

            if (!laps.Any(l => l.IsBestLap && l.LapTimeMs <= laps[i].LapTimeMs))
            {
                laps = [.. laps.Select(l => l with { IsBestLap = l.LapNumber == laps[i].LapNumber })];
            }

            if (laps[i].Sector3Ms > 0 && !laps.Any(l => l.IsBestSector3 && l.Sector3Ms <= laps[i].Sector3Ms))
            {
                laps = [.. laps.Select(l => l with { IsBestSector3 = l.LapNumber == laps[i].LapNumber })];
            }
        }

        LapsUpdated?.Invoke(laps);

        var recent = laps.AsEnumerable().Reverse().Take(5).ToList();
        var best = laps.Where(l => l.HasTime).MinBy(l => l.LapTimeMs);
        LapTimingUpdated?.Invoke(new LapTimingSnapshot(recent, best));

        if (_delta.Update(laps) is { } delta)
        {
            DeltaUpdated?.Invoke(delta);
        }
    }

    private StrategySnapshot BuildStrategy(CarStatus status, CarDamage damage)
    {
        var compound = CurrentCompound();
        var wear = ConsumptionTracker.ToWheels(damage);
        var worst = Enumerable.Range(0, 4).MaxBy(i => wear[i]);
        var lap = _lapData?.Player;

        return new StrategySnapshot(
            Compound: compound,
            TyresAgeLaps: status.TyresAgeLaps,
            TyreWear: wear,
            HighestWearTyre: WheelValues.ShortNames[worst],
            HighestWear: wear[worst],
            TyreLapsRemaining: _consumption.TyreLapsRemaining(compound, wear),
            FuelInTank: status.FuelInTank,
            FuelLapsRemaining: _consumption.FuelLapsRemaining(compound, status.FuelInTank),
            GameFuelRemainingLaps: status.FuelRemainingLaps,
            AverageFuelPerLap: _consumption.AverageFuelPerLap(compound),
            PitStatus: lap?.PitStatus ?? PitStatus.None,
            DriverStatus: lap?.DriverStatus ?? DriverStatus.OnTrack,
            CurrentLapClean: _currentLapClean,
            CurrentLapInvalidated: lap?.CurrentLapInvalid ?? false);
    }

    private TelemetrySample BuildSample(PacketHeader header, CarTelemetry t, CarStatus s, CarDamage d)
    {
        var lap = _lapData?.Player;
        var m = _motion;
        return new TelemetrySample
        {
            LapNumber = _currentLap,
            SessionTime = header.SessionTime,
            LapDistance = lap?.LapDistance ?? 0,
            Position = lap?.CarPosition ?? 0,
            Speed = t.Speed,
            Throttle = t.Throttle,
            Steer = t.Steer,
            Brake = t.Brake,
            Clutch = t.Clutch,
            Gear = t.Gear,
            Rpm = t.EngineRpm,
            Drs = t.Drs ? 1 : 0,
            FuelInTank = s.FuelInTank,
            FuelRemainingLaps = s.FuelRemainingLaps,
            ErsStoreEnergy = s.ErsStoreEnergy,
            ErsDeployMode = s.ErsDeployMode,
            ErsHarvestedMguk = s.ErsHarvestedThisLapMguk,
            ErsHarvestedMguh = s.ErsHarvestedThisLapMguh,
            ErsDeployed = s.ErsDeployedThisLap,
            EnginePowerIce = s.EnginePowerIce,
            EnginePowerMguk = s.EnginePowerMguk,
            ErsHarvestLimit = s.ErsHarvestLimitPerLap ?? 0,
            BrakesTempFl = t.BrakesTemperature.FrontLeft,
            BrakesTempFr = t.BrakesTemperature.FrontRight,
            BrakesTempRl = t.BrakesTemperature.RearLeft,
            BrakesTempRr = t.BrakesTemperature.RearRight,
            TyresSurfaceTempFl = t.TyresSurfaceTemperature.FrontLeft,
            TyresSurfaceTempFr = t.TyresSurfaceTemperature.FrontRight,
            TyresSurfaceTempRl = t.TyresSurfaceTemperature.RearLeft,
            TyresSurfaceTempRr = t.TyresSurfaceTemperature.RearRight,
            TyresInnerTempFl = t.TyresInnerTemperature.FrontLeft,
            TyresInnerTempFr = t.TyresInnerTemperature.FrontRight,
            TyresInnerTempRl = t.TyresInnerTemperature.RearLeft,
            TyresInnerTempRr = t.TyresInnerTemperature.RearRight,
            EngineTemp = t.EngineTemperature,
            TyresPressureFl = t.TyresPressure.FrontLeft,
            TyresPressureFr = t.TyresPressure.FrontRight,
            TyresPressureRl = t.TyresPressure.RearLeft,
            TyresPressureRr = t.TyresPressure.RearRight,
            ActualCompound = s.ActualTyreCompound,
            VisualCompound = s.VisualTyreCompound,
            TyresAgeLaps = s.TyresAgeLaps,
            TyreWearFl = d.TyresWear.FrontLeft,
            TyreWearFr = d.TyresWear.FrontRight,
            TyreWearRl = d.TyresWear.RearLeft,
            TyreWearRr = d.TyresWear.RearRight,
            TyreDamageFl = d.TyresDamage.FrontLeft,
            TyreDamageFr = d.TyresDamage.FrontRight,
            TyreDamageRl = d.TyresDamage.RearLeft,
            TyreDamageRr = d.TyresDamage.RearRight,
            TyreBlistersFl = d.TyreBlisters.FrontLeft,
            TyreBlistersFr = d.TyreBlisters.FrontRight,
            TyreBlistersRl = d.TyreBlisters.RearLeft,
            TyreBlistersRr = d.TyreBlisters.RearRight,
            BrakesDamageFl = d.BrakesDamage.FrontLeft,
            BrakesDamageFr = d.BrakesDamage.FrontRight,
            BrakesDamageRl = d.BrakesDamage.RearLeft,
            BrakesDamageRr = d.BrakesDamage.RearRight,
            FrontLeftWingDamage = d.FrontLeftWingDamage,
            FrontRightWingDamage = d.FrontRightWingDamage,
            RearWingDamage = d.RearWingDamage,
            FloorDamage = d.FloorDamage,
            DiffuserDamage = d.DiffuserDamage,
            SidepodDamage = d.SidepodDamage,
            GearBoxDamage = d.GearBoxDamage,
            EngineDamage = d.EngineDamage,
            EngineMguhWear = d.EngineMguhWear,
            EngineEsWear = d.EngineEsWear,
            EngineCeWear = d.EngineCeWear,
            EngineIceWear = d.EngineIceWear,
            EngineMgukWear = d.EngineMgukWear,
            EngineTcWear = d.EngineTcWear,
            WorldPosX = m?.WorldPositionX ?? 0,
            WorldPosY = m?.WorldPositionY ?? 0,
            WorldPosZ = m?.WorldPositionZ ?? 0,
            GForceLat = m?.GForceLateral ?? 0,
            GForceLon = m?.GForceLongitudinal ?? 0,
            GForceVert = m?.GForceVertical ?? 0,
            ActiveAeroMode = _telemetry2?.ActiveAeroMode ?? 0,
            OvertakeActive = _telemetry2?.OvertakeActive == true ? 1 : 0,
            ActiveAeroAvailable = _telemetry2?.ActiveAeroAvailable == true ? 1 : 0,
            OvertakeAvailable = _telemetry2?.OvertakeAvailable == true ? 1 : 0,
        };
    }

    private string CurrentCompound() =>
        _status is { } s ? Compounds.Visual(s.VisualTyreCompound).ToString() : "Unknown";

    /// <summary>A lap only counts for consumption averages if the car stayed out of the pits and on a flying/on-track state.</summary>
    private static bool IsCleanDrivingState(LapData lap) =>
        lap.PitStatus == PitStatus.None && lap.DriverStatus is DriverStatus.FlyingLap or DriverStatus.OnTrack;
}
