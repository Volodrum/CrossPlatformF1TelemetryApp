using F1Telemetry.App.Infrastructure;
using F1Telemetry.Core;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Hub;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Core.Tracks;
using F1Telemetry.Ingest;
using F1Telemetry.Protocol;
using F1Telemetry.Simulation;
using F1Telemetry.Storage;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.Services;

public enum SourceKind
{
    Udp,
    Demo,
    Replay,
}

/// <summary>The raw captures a deleted recording left: deleted (<paramref name="Bytes"/> in all), and any that couldn't be.</summary>
public sealed record CaptureCleanup(IReadOnlyList<string> Deleted, IReadOnlyList<string> Failed, long Bytes);

/// <summary>
/// Composition root for the non-UI runtime: store, engine, recording coordinator and ingest pipeline.
/// Switches between live UDP, the built-in simulator (demo) and <c>.f1rec</c> replays, and applies the
/// telemetry mode (F1 25 / F1 26) that decides which packet format is accepted.
/// </summary>
public sealed class TelemetryRuntime : IAsyncDisposable
{
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private readonly ILogger _log;

    public TelemetryRuntime(SettingsService settings, AppPaths paths, ILoggerFactory loggers)
    {
        _settings = settings;
        _paths = paths;
        _log = loggers.CreateLogger<TelemetryRuntime>();

        var strategy = new StrategyOptions { TyreWearLimitPercent = settings.Current.TyreWearLimitPercent };
        Store = new DuckDbTelemetryStore(paths.DatabasePath, loggers.CreateLogger<DuckDbTelemetryStore>());
        Engine = new SessionEngine(strategy, loggers.CreateLogger<SessionEngine>());
        Recorder = new RecordingCoordinator(Engine, Store, loggers.CreateLogger<RecordingCoordinator>());
        Statistics = new PacketStatistics();
        Pipeline = new TelemetryPipeline(Engine, Statistics, loggers.CreateLogger<TelemetryPipeline>());
        Analysis = new SessionAnalysisService(Store, strategy);
        Hub = new TrackHubService(Store, Analysis);
        Tracks = new TrackLibrary(paths.TrackMapsDirectory, paths.TracksDirectory);

        Hub.Changed += (format, trackId) => SessionsChanged?.Invoke(format, trackId);
        Recorder.StateChanged += OnRecordingStateChanged;
    }

    /// <summary>A session was saved to the hub, taken out of it, relabelled or deleted at this track. Raised on any thread.</summary>
    public event Action<GameFormat, int>? SessionsChanged;

    public ITelemetryStore Store { get; }
    public SessionEngine Engine { get; }
    public RecordingCoordinator Recorder { get; }
    public PacketStatistics Statistics { get; }
    public TelemetryPipeline Pipeline { get; }
    public SessionAnalysisService Analysis { get; }

    /// <summary>The track hub: what the strategy, energy and setup views learned, kept after recordings are deleted.</summary>
    public TrackHubService Hub { get; }
    public TrackLibrary Tracks { get; }
    public SourceKind? ActiveSourceKind { get; private set; }

    /// <summary>
    /// The game the app is set up for. Today every source, the engine and the store speak F1's UDP telemetry; another
    /// game plugs in here with its own packet source and engine, picked by this, and the pages follow its
    /// <see cref="GameInfo.Features"/>. A game that isn't supported yet can't be selected.
    /// </summary>
    public GameInfo Game => GameCatalog.Get(_settings.Current.Game) is { Supported: true } game ? game : GameCatalog.F1;

    public event Action<GameInfo>? GameChanged;

    /// <summary>Switches the game; false when it isn't supported yet (nothing changes).</summary>
    public bool SetGame(GameId id)
    {
        var game = GameCatalog.Get(id);
        if (!game.Supported)
        {
            return false;
        }

        if (game.Id != Game.Id)
        {
            _settings.Current.Game = game.Id;
            _settings.Save();
            _log.LogInformation("Game set to {Game}", game.Name);
            GameChanged?.Invoke(game);
        }

        return true;
    }

    public GameFormat Mode => _settings.Current.TelemetryMode;

    public event Action<GameFormat>? ModeChanged;

    /// <summary>Switches telemetry mode; a running demo restarts in the new format.</summary>
    public async Task SetModeAsync(GameFormat mode)
    {
        if (mode == Mode)
        {
            return;
        }

        _settings.Current.TelemetryMode = mode;
        _settings.Save();
        Pipeline.Mode = mode;
        _log.LogInformation("Telemetry mode set to {Mode}", mode);
        if (ActiveSourceKind == SourceKind.Demo)
        {
            await StartSourceAsync(SourceKind.Demo);
        }

        ModeChanged?.Invoke(mode);
    }

    public async Task InitializeAsync()
    {
        Pipeline.Mode = Mode;
        await Store.InitializeAsync();
        if (_settings.Current.ListenOnStartup)
        {
            await StartSourceAsync(SourceKind.Udp);
        }
    }

    public async Task StartSourceAsync(SourceKind kind, string? replayPath = null, double replaySpeed = 1.0)
    {
        IPacketSource source = kind switch
        {
            SourceKind.Udp => new UdpPacketSource(_settings.Current.UdpPort),
            SourceKind.Demo => new SimulatorPacketSource(() => DemoOptions(Mode)),
            SourceKind.Replay => new ReplayPacketSource(replayPath ?? throw new ArgumentNullException(nameof(replayPath)), replaySpeed),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        await Pipeline.StartAsync(source);
        ActiveSourceKind = kind;
    }

    /// <summary>
    /// Makes a running UDP source listen on the port in the settings; see <see cref="TelemetryPipeline.MoveUdpAsync"/>.
    /// A recording carries on: only the socket changes.
    /// </summary>
    public Task<bool> ApplyUdpPortAsync() => Pipeline.MoveUdpAsync(_settings.Current.UdpPort);

    public async Task StopSourceAsync()
    {
        await Pipeline.StopAsync();
        ActiveSourceKind = null;
    }

    private SimulationOptions DemoOptions(GameFormat format) => new()
    {
        Format = format,
        Track = Tracks.ForTrackId(11),
        TrackId = 11,
        Laps = 12,
        PitOnLap = 6,
        SessionUid = (ulong)Random.Shared.NextInt64(1, long.MaxValue),
        Seed = Random.Shared.Next(),
    };

    private void OnRecordingStateChanged(RecordingState state)
    {
        if (!_settings.Current.CaptureRawPackets)
        {
            return;
        }

        if (state.Change == RecordingChange.Stopped)
        {
            Pipeline.StopRawCapture();
        }
        else
        {
            var path = Path.Combine(_paths.CapturesDirectory, RecordingCaptures.FileName(state.RecordingId ?? 0, DateTime.Now));
            Pipeline.StartRawCapture(path);
            _log.LogInformation("Raw capture → {Path}", path);
        }
    }

    /// <summary>
    /// Deletes a recording: its rows in the database, then its raw captures (<see cref="RecordingCaptures.Find"/>).
    /// A capture that can't be deleted (open as the replay source, say) is left and listed in <c>Failed</c>.
    /// </summary>
    public async Task<CaptureCleanup> DeleteRecordingAsync(RecordingInfo recording)
    {
        var existing = (await Store.GetRecordingsAsync()).Select(r => r.Id).ToHashSet();
        var captures = RecordingCaptures.Find(_paths.CapturesDirectory, recording, existing);
        await Store.DeleteRecordingAsync(recording.Id);
        Analysis.Forget(recording.Id);
        Hub.Forget(recording.Id);

        var deleted = new List<string>();
        var failed = new List<string>();
        long bytes = 0;
        foreach (var capture in captures)
        {
            try
            {
                var size = new FileInfo(capture).Length;
                File.Delete(capture);
                bytes += size;
                deleted.Add(capture);
                _log.LogInformation("Deleted raw capture {Path} of recording {Id}", capture, recording.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(capture);
                _log.LogWarning(ex, "Could not delete raw capture {Path} of recording {Id}", capture, recording.Id);
            }
        }

        SessionsChanged?.Invoke(recording.Format, recording.TrackId);
        return new CaptureCleanup(deleted, failed, bytes);
    }

    public async ValueTask DisposeAsync()
    {
        Recorder.Stop();
        await Pipeline.DisposeAsync();
        Recorder.Dispose();
        await Store.DisposeAsync();
    }
}
