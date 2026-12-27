using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Recording;
using F1Telemetry.Core.Tracks;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Simulation;
using F1Telemetry.Storage;

namespace F1Telemetry.Tests;

/// <summary>Stores of simulated sessions at Monza, in a folder of the test's own.</summary>
public abstract class HubTestBase : IAsyncLifetime
{
    protected const GameFormat Format = GameFormat.F1_26;
    protected const int Monza = 11;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "f1tel-tests-" + Guid.NewGuid().ToString("N"));

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }

        return ValueTask.CompletedTask;
    }

    protected async Task<DuckDbTelemetryStore> OpenAsync(string name)
    {
        var store = new DuckDbTelemetryStore(Path.Combine(_dir, name));
        await store.InitializeAsync(Ct);
        return store;
    }

    /// <summary>Records a simulated session at Monza and returns its recording.</summary>
    protected static async Task<RecordingInfo> RecordAsync(DuckDbTelemetryStore store, ulong uid, int laps = 6, byte length = RaceLengths.Medium, TimeSpan? stopAt = null)
    {
        var track = new TrackLibrary(Path.Combine(AppContext.BaseDirectory, "track_maps")).Get("Monza");
        var engine = new SessionEngine();
        using var coordinator = new RecordingCoordinator(engine, store);
        var options = new SimulationOptions { Format = Format, Track = track, Laps = laps, PitOnLap = 3, TickRateHz = 20, SessionUid = uid, SessionLength = length, Seed = (int)uid };
        foreach (var datagram in new SessionSimulator(options).Generate(Ct))
        {
            if (datagram.Time > stopAt)
            {
                break;
            }

            engine.Process(PacketParser.Parse(datagram.Data).Packet!);
            if (!coordinator.IsRecording && engine.Session is { TrackId: >= 0 })
            {
                coordinator.Start("Hub");
            }
        }

        coordinator.Stop();
        await store.FlushAsync(Ct);
        return (await store.GetRecordingsAsync(Ct)).Single(r => r.SessionUid == uid.ToString());
    }

    /// <summary>
    /// A store with a Medium race and a practice at Monza, the practice counting for the race of its weekend. Recorded once
    /// for all tests and copied.
    /// </summary>
    protected async Task<(DuckDbTelemetryStore Store, RecordingInfo Race, RecordingInfo Practice)> OpenWeekendAsync(string name)
    {
        File.Copy(await Weekend.Value, Path.Combine(_dir, name));
        var store = await OpenAsync(name);
        var recordings = await store.GetRecordingsAsync(Ct);
        return (store, recordings.Single(r => r.SessionUid == "1"), recordings.Single(r => r.SessionUid == "2"));
    }

    private static readonly Lazy<Task<string>> Weekend = new(async () =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"f1tel-weekend-{Environment.ProcessId}.duckdb");
        File.Delete(path);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.Delete(path);
        await using var store = new DuckDbTelemetryStore(path);
        await store.InitializeAsync();
        await RecordAsync(store, 1);
        var practice = await RecordAsync(store, 2);
        store.UpdateRecording(practice.Id, sessionType: 1, sessionLength: 0);
        await store.FlushAsync();
        return path;
    });
}
