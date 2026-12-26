using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Threading;
using F1Telemetry.App.Infrastructure;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Games;
using F1Telemetry.Core.Models;
using F1Telemetry.Ingest;
using F1Telemetry.Protocol;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.Services;

public enum OverlayVisibility
{
    Never,
    Session,
    Always,
}

public enum EnergyUnit
{
    /// <summary>Megajoules.</summary>
    Mj,

    /// <summary>Percent of the battery's capacity.</summary>
    Percent,
}

public enum OverlayKind
{
    LapTiming,
    Delta,
    Radar,
    TrackConditions,
    Inputs,
    SectorBox,
    TimingTower,
    ErsPlan,
}

public sealed class OverlaySettings
{
    public const double MinScale = 0.5;
    public const double MaxScale = 2.5;
    public const double MinOpacity = 0.2;

    public OverlayVisibility Mode { get; set; } = OverlayVisibility.Session;

    /// <summary>Size multiplier for the whole overlay (1 = design size).</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Opacity of the overlay content, 0.2–1.</summary>
    public double Opacity { get; set; } = 1.0;

    public int? X { get; set; }
    public int? Y { get; set; }
}

public sealed class AppSettings
{
    /// <summary>The game the app is set up for (see <see cref="GameCatalog"/>): its telemetry modes, pages and overlays.</summary>
    public GameId Game { get; set; } = GameId.F1;

    /// <summary>F1 25 or F1 26 (2026 Season Pack). Must match the game's Settings → Telemetry → UDP Format.</summary>
    public GameFormat TelemetryMode { get; set; } = GameFormat.F1_25;

    /// <summary>The app's language ("en", "uk"); null follows the system language when the app has it, else English.</summary>
    public string? Language { get; set; }

    public int UdpPort { get; set; } = UdpPacketSource.DefaultPort;
    public bool ListenOnStartup { get; set; } = true;
    public string StartStopHotkey { get; set; } = "Ctrl+Alt+S";
    public string ToggleOverlaysHotkey { get; set; } = "Ctrl+Alt+O";

    /// <summary>Switches the conditions &amp; strategy overlay between its strategy and car damage pages.</summary>
    public string StrategyPageHotkey { get; set; } = "Ctrl+Alt+D";

    /// <summary>
    /// Wheel / pad button for the same switch: the game's "UDP Action" number (1–12) the player has bound to a button,
    /// or 0 for none. Works on every OS (it arrives with the telemetry, not through a keyboard hook).
    /// </summary>
    public int StrategyPageUdpAction { get; set; }

    /// <summary>Steps the ERS PLAN overlay through race (normal, attack, recover) and qualifying plans.</summary>
    public string ErsPlanHotkey { get; set; } = "Ctrl+Alt+E";

    /// <summary>Controller buttons read directly from the pad (DualSense, Xbox, …), e.g. "Touchpad+DPadRight". Empty = none.</summary>
    public string StartStopPadButton { get; set; } = "";
    public string ToggleOverlaysPadButton { get; set; } = "";
    public string StrategyPagePadButton { get; set; } = "";
    public string ErsPlanPadButton { get; set; } = "";

    /// <summary>How the energy tab shows battery energy: megajoules or percent of the battery.</summary>
    public EnergyUnit EnergyUnit { get; set; } = EnergyUnit.Mj;

    /// <summary>What the sector box's gap chips compare against.</summary>
    public SectorReference SectorBoxReference { get; set; } = SectorReference.SessionBest;

    /// <summary>Darken the edge of the screen on the side a car is alongside (with the radar overlay).</summary>
    public bool RadarSideShade { get; set; } = true;

    /// <summary>
    /// Only read: "Spotter" in settings saved by 0.6.0, whose radar position was moved for the spotter bars and is put
    /// back once (see <see cref="OverlayManager.Initialize"/>). Never written again.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RadarStyle { get; set; }

    /// <summary>Race gap column of the timing tower.</summary>
    public TowerGapMode TowerGap { get; set; } = TowerGapMode.GapToMe;

    /// <summary>How many cars the timing tower shows ahead of the player and behind (0–21 each).</summary>
    public int TowerAhead { get; set; } = TimingTower.Ahead;

    public int TowerBehind { get; set; } = TimingTower.Behind;

    /// <summary>Every car on the tower instead; the two numbers are kept for when it is turned off.</summary>
    public bool TowerWholeField { get; set; }

    /// <summary>Jump to the damage page when the car takes new damage (tyre wear is ignored).</summary>
    public bool DamagePopup { get; set; } = true;

    /// <summary>How long the damage pop-up stays before the overlay returns to the page it was on.</summary>
    public double DamagePopupSeconds { get; set; } = 8;
    public double TyreWearLimitPercent { get; set; } = 75;

    /// <summary>How many seconds of pedal history the input overlay shows.</summary>
    public double InputTraceSeconds { get; set; } = 6;

    public bool CaptureRawPackets { get; set; }

    /// <summary>Installed builds look for a new release on GitHub at startup and download it in the background.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>New sets of each dry compound race plans can use: the F1 weekend allocation unless changed.</summary>
    public int RaceSoftSets { get; set; } = 8;

    public int RaceMediumSets { get; set; } = 3;
    public int RaceHardSets { get; set; } = 2;

    /// <summary>Race plans use the tyre sets the game sent (packet 12) when a recording has them, instead of the counts.</summary>
    public bool RaceSetsFromGame { get; set; } = true;

    /// <summary>The race plans chart draws each plan on its own chart instead of all on one.</summary>
    public bool RacePlanChartSplit { get; set; }

    /// <summary>
    /// Recordings whose typical laps the energy tab's map, summary and plans (and the ERS PLAN overlay) add to the
    /// session on screen, by track and game format (key: <see cref="EnergyPoolKey"/>).
    /// </summary>
    public Dictionary<string, List<long>> EnergyPools { get; set; } = [];

    public static string EnergyPoolKey(GameFormat format, int trackId) => $"{format}:{trackId}";

    /// <summary>The recordings picked for a track (empty when none are).</summary>
    public IReadOnlyList<long> EnergyPool(GameFormat format, int trackId) => EnergyPools.GetValueOrDefault(EnergyPoolKey(format, trackId)) ?? [];

    public void SetEnergyPool(GameFormat format, int trackId, IEnumerable<long> recordings)
    {
        var ids = recordings.Distinct().Order().ToList();
        if (ids.Count == 0)
        {
            EnergyPools.Remove(EnergyPoolKey(format, trackId));
        }
        else
        {
            EnergyPools[EnergyPoolKey(format, trackId)] = ids;
        }
    }
    public Dictionary<OverlayKind, OverlaySettings> Overlays { get; set; } = Enum.GetValues<OverlayKind>().ToDictionary(k => k, _ => new OverlaySettings());

    public OverlaySettings Overlay(OverlayKind kind)
    {
        if (!Overlays.TryGetValue(kind, out var settings))
        {
            Overlays[kind] = settings = new OverlaySettings();
        }

        return settings;
    }
}

/// <summary>JSON-file settings (single source of truth; the old app kept them in both DuckDB and JSON).</summary>
public sealed class SettingsService(AppPaths paths, ILogger<SettingsService> log)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettings Current { get; private set; } = new();

    private DispatcherTimer? _saveTimer;

    public event Action<AppSettings>? Changed;

    /// <summary>Saves shortly after the last call (for sliders that change many times per second). UI thread.</summary>
    public void SaveSoon()
    {
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) =>
        {
            _saveTimer!.Stop();
            Save();
        });
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(paths.SettingsPath))
            {
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(paths.SettingsPath), Json) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            log.LogWarning(ex, "Settings file unreadable, using defaults");
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            var temp = paths.SettingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Json));
            File.Move(temp, paths.SettingsPath, overwrite: true);
        }
        catch (IOException ex)
        {
            log.LogError(ex, "Failed to save settings");
        }

        Changed?.Invoke(Current);
    }
}
