using F1Telemetry.Protocol.Packets;

namespace F1Telemetry.Core.Setups;

/// <summary>What the car should do differently, in the driver's words.</summary>
public enum TuneSlider
{
    /// <summary>Lively to planted.</summary>
    RearOnThrottle,

    /// <summary>Calm to sharp.</summary>
    TurningIn,

    /// <summary>Agile to secure.</summary>
    FastCorners,

    /// <summary>Grip to speed.</summary>
    StraightSpeed,
}

/// <summary>Where the sliders stand: −3 to +3 each, 0 is the starting setup.</summary>
public readonly record struct TunePositions(int RearOnThrottle, int TurningIn, int FastCorners, int StraightSpeed)
{
    public const int Furthest = 3;

    public int this[TuneSlider slider] => slider switch
    {
        TuneSlider.RearOnThrottle => RearOnThrottle,
        TuneSlider.TurningIn => TurningIn,
        TuneSlider.FastCorners => FastCorners,
        _ => StraightSpeed,
    };

    public TunePositions With(TuneSlider slider, int position) => slider switch
    {
        TuneSlider.RearOnThrottle => this with { RearOnThrottle = position },
        TuneSlider.TurningIn => this with { TurningIn = position },
        TuneSlider.FastCorners => this with { FastCorners = position },
        _ => this with { StraightSpeed = position },
    };

    /// <summary>How many sliders are off centre.</summary>
    public int Moved
    {
        get
        {
            var positions = this;
            return Enum.GetValues<TuneSlider>().Count(s => positions[s] != 0);
        }
    }
}

/// <summary>How far the tuner may take each setting, by <see cref="SetupSetting.Key"/>.</summary>
public sealed class SetupLimits
{
    private readonly IReadOnlyDictionary<string, (int Min, int Max)> _limits;

    private SetupLimits(IReadOnlyDictionary<string, (int Min, int Max)> limits) => _limits = limits;

    /// <summary>
    /// The values found in published setups for 24 tracks. The game's own limits may be wider, but its menu takes these.
    /// </summary>
    public static SetupLimits Published { get; } = new(new Dictionary<string, (int Min, int Max)>
    {
        ["frontWing"] = (0, 50),
        ["rearWing"] = (0, 50),
        ["onThrottle"] = (55, 100),
        ["offThrottle"] = (20, 55),
        ["rearSuspension"] = (1, 20),
        ["frontAntiRollBar"] = (1, 15),
        ["rearAntiRollBar"] = (4, 20),
        ["brakeBias"] = (51, 58),
    });

    public (int Min, int Max) this[string key] => _limits[key];

    /// <summary>The same limits, widened to every value in <paramref name="driven"/>: the game's menu took those too.</summary>
    public SetupLimits WidenedBy(IEnumerable<CarSetup> driven)
    {
        var limits = _limits.ToDictionary();
        foreach (var setup in driven)
        {
            foreach (var setting in SetupSettings.All.Where(s => limits.ContainsKey(s.Key)))
            {
                var value = (int)setting.Get(setup);
                var (min, max) = limits[setting.Key];
                limits[setting.Key] = (Math.Min(min, value), Math.Max(max, value));
            }
        }

        return new SetupLimits(limits);
    }
}

/// <param name="Changed">Settings that differ from the starting setup, in the order of the game's menu.</param>
/// <param name="Stopped">Settings a limit kept from moving as far as the sliders asked.</param>
public sealed record TuneResult(CarSetup Setup, IReadOnlyList<SetupSetting> Changed, IReadOnlyList<SetupSetting> Stopped);

/// <summary>
/// Turns the sliders into setup values. The rules are what general setup guides agree on, not measurements of the game,
/// which is why a change is then tested on the driver's own laps (<see cref="SetupComparer"/>).
/// </summary>
public static class SetupTuner
{
    /// <summary>Totals from the starting setup at −3, −2, −1, 0, +1, +2, +3.</summary>
    private sealed record Rule(TuneSlider Slider, string Key, int[] Totals);

    private static readonly Rule[] Rules =
    [
        new(TuneSlider.RearOnThrottle, "onThrottle", [15, 10, 5, 0, -5, -10, -15]),
        new(TuneSlider.RearOnThrottle, "rearSuspension", [2, 1, 0, 0, 0, -1, -2]),
        new(TuneSlider.RearOnThrottle, "rearAntiRollBar", [1, 0, 0, 0, 0, 0, -1]),
        new(TuneSlider.TurningIn, "offThrottle", [15, 10, 5, 0, -5, -10, -15]),
        new(TuneSlider.TurningIn, "frontAntiRollBar", [0, 0, 0, 0, 0, -1, -2]),
        new(TuneSlider.TurningIn, "brakeBias", [2, 1, 0, 0, 0, 0, 0]),
        new(TuneSlider.FastCorners, "rearWing", [-6, -4, -2, 0, 2, 4, 6]),
        new(TuneSlider.StraightSpeed, "frontWing", [6, 4, 2, 0, -2, -4, -6]),
        new(TuneSlider.StraightSpeed, "rearWing", [6, 4, 2, 0, -2, -4, -6]),
    ];

    /// <summary>Whether <paramref name="slider"/> moves the setting at any position.</summary>
    public static bool Moves(TuneSlider slider, SetupSetting setting) => Rules.Any(r => r.Slider == slider && r.Key == setting.Key);

    /// <summary>The starting setup with the sliders at <paramref name="positions"/>. Its fuel load stays.</summary>
    public static TuneResult Apply(CarSetup start, TunePositions positions, SetupLimits limits)
    {
        var values = SetupSettings.ToValues(start).ToDictionary();
        var stopped = new List<SetupSetting>();
        foreach (var setting in SetupSettings.All)
        {
            // Two sliders can share a setting (the rear wing): their steps add up before the limit applies.
            var step = Rules.Where(r => r.Key == setting.Key).Sum(r => r.Totals[positions[r.Slider] + TunePositions.Furthest]);
            if (step == 0)
            {
                continue;
            }

            // A starting value already outside the limits stays there, unless the step brings it back.
            var (min, max) = limits[setting.Key];
            var from = values[setting.Key];
            var to = step > 0 ? Math.Min(Math.Max(max, from), from + step) : Math.Max(Math.Min(min, from), from + step);
            values[setting.Key] = to;
            if (to != from + step)
            {
                stopped.Add(setting);
            }
        }

        var setup = SetupSettings.FromValues(values) with { FuelLoad = start.FuelLoad };
        return new TuneResult(setup, SetupSettings.Differences(start, setup), stopped);
    }

    /// <summary>
    /// The furthest position each way that is still a different setup from the position before it, with the other
    /// sliders centred.
    /// </summary>
    public static (int Min, int Max) Reach(CarSetup start, TuneSlider slider, SetupLimits limits)
    {
        CarSetup At(int position) => Apply(start, default(TunePositions).With(slider, position), limits).Setup;

        int Furthest(int direction)
        {
            var position = TunePositions.Furthest;
            while (position > 0 && At(direction * position) == At(direction * (position - 1)))
            {
                position--;
            }

            return direction * position;
        }

        return (Furthest(-1), Furthest(1));
    }
}
