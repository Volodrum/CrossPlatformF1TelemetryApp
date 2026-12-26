using F1Telemetry.Core.Setups;
using F1Telemetry.Protocol;
using F1Telemetry.Protocol.Packets;

namespace F1Telemetry.Tests;

public sealed class SetupTunerTests
{
    private static readonly CarSetup Start = new(
        FrontWing: 24, RearWing: 18, OnThrottle: 100, OffThrottle: 25, FrontCamber: -3.4f, RearCamber: -1.9f, FrontToe: 0.03f,
        RearToe: 0.13f, FrontSuspension: 32, RearSuspension: 10, FrontAntiRollBar: 5, RearAntiRollBar: 15, FrontSuspensionHeight: 22,
        RearSuspensionHeight: 49, BrakePressure: 99, BrakeBias: 56, EngineBraking: 50,
        TyresPressure: new Tyres<float>(24.1f, 24.1f, 28.2f, 28.2f), Ballast: 6, FuelLoad: 10);

    /// <summary>A setup with room to move both ways in everything the sliders change.</summary>
    private static readonly CarSetup Roomy = Start with
    {
        FrontWing = 25, RearWing = 25, OnThrottle = 80, OffThrottle = 40, FrontAntiRollBar = 8, RearAntiRollBar = 12, BrakeBias = 54,
    };

    private static TuneResult Tune(CarSetup start, TuneSlider slider, int position) =>
        SetupTuner.Apply(start, default(TunePositions).With(slider, position), SetupLimits.Published);

    [Fact]
    public void Centred_sliders_change_nothing()
    {
        var result = SetupTuner.Apply(Start, default, SetupLimits.Published);

        Assert.Equal(Start, result.Setup);
        Assert.Empty(result.Changed);
        Assert.Empty(result.Stopped);
    }

    // The design's slider table, a row per setting: totals from the starting setup at −3, −2, −1, 0, +1, +2, +3.
    public static TheoryData<TuneSlider, string, int[]> Table => new()
    {
        { TuneSlider.RearOnThrottle, "onThrottle", [15, 10, 5, 0, -5, -10, -15] },
        { TuneSlider.RearOnThrottle, "rearSuspension", [2, 1, 0, 0, 0, -1, -2] },
        { TuneSlider.RearOnThrottle, "rearAntiRollBar", [1, 0, 0, 0, 0, 0, -1] },
        { TuneSlider.TurningIn, "offThrottle", [15, 10, 5, 0, -5, -10, -15] },
        { TuneSlider.TurningIn, "frontAntiRollBar", [0, 0, 0, 0, 0, -1, -2] },
        { TuneSlider.TurningIn, "brakeBias", [2, 1, 0, 0, 0, 0, 0] },
        { TuneSlider.FastCorners, "rearWing", [-6, -4, -2, 0, 2, 4, 6] },
        { TuneSlider.StraightSpeed, "frontWing", [6, 4, 2, 0, -2, -4, -6] },
        { TuneSlider.StraightSpeed, "rearWing", [6, 4, 2, 0, -2, -4, -6] },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Each_position_moves_the_setting_by_the_table(TuneSlider slider, string key, int[] totals)
    {
        var setting = SetupSettings.All.Single(s => s.Key == key);
        for (var position = -3; position <= 3; position++)
        {
            Assert.Equal(totals[position + 3], setting.Get(Tune(Roomy, slider, position).Setup) - setting.Get(Roomy));
        }
    }

    [Theory]
    [InlineData(TuneSlider.RearOnThrottle, "onThrottle rearSuspension rearAntiRollBar")]
    [InlineData(TuneSlider.TurningIn, "offThrottle frontAntiRollBar brakeBias")]
    [InlineData(TuneSlider.FastCorners, "rearWing")]
    [InlineData(TuneSlider.StraightSpeed, "frontWing rearWing")]
    public void A_slider_leaves_every_other_setting_alone(TuneSlider slider, string keys)
    {
        for (var position = -3; position <= 3; position++)
        {
            var result = Tune(Roomy, slider, position);
            Assert.All(SetupSettings.Differences(Roomy, result.Setup), s => Assert.Contains(s.Key, keys.Split(' ')));
            Assert.Equal(Roomy.FrontCamber, result.Setup.FrontCamber); // exact: laps are matched on it
            Assert.Equal(Roomy.TyresPressure, result.Setup.TyresPressure);
        }
    }

    [Fact]
    public void Planted_rear_from_a_locked_differential()
    {
        var result = Tune(Start, TuneSlider.RearOnThrottle, 2);

        Assert.Equal(90, result.Setup.OnThrottle);
        Assert.Equal(9, result.Setup.RearSuspension);
        Assert.Equal(["Differential on throttle", "Rear suspension"], result.Changed.Select(s => s.Label));
        Assert.Empty(result.Stopped);
    }

    [Fact]
    public void Secure_and_speed_share_the_rear_wing()
    {
        var result = SetupTuner.Apply(Start, new TunePositions(0, 0, 1, 1), SetupLimits.Published);

        Assert.Equal(18, result.Setup.RearWing);
        Assert.Equal(22, result.Setup.FrontWing);
    }

    [Fact]
    public void A_value_stops_at_its_limit_and_says_so()
    {
        var result = Tune(Start, TuneSlider.TurningIn, 2);

        Assert.Equal(20, result.Setup.OffThrottle);
        Assert.Equal(4, result.Setup.FrontAntiRollBar);
        Assert.Equal(["offThrottle"], result.Stopped.Select(s => s.Key));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 10)]
    [InlineData(-1, 15)]
    public void A_start_outside_the_limits_is_not_pulled_in(int position, int expected) =>
        Assert.Equal(expected, Tune(Start with { OffThrottle = 10 }, TuneSlider.TurningIn, position).Setup.OffThrottle);

    [Fact]
    public void Limits_widen_to_what_was_driven()
    {
        var limits = SetupLimits.Published.WidenedBy([Start with { OffThrottle = 10 }]);

        Assert.Equal((10, 55), limits["offThrottle"]);
        Assert.Equal((20, 55), SetupLimits.Published["offThrottle"]);
        foreach (var key in new[] { "frontWing", "rearWing", "onThrottle", "rearSuspension", "frontAntiRollBar", "rearAntiRollBar", "brakeBias" })
        {
            Assert.Equal(SetupLimits.Published[key], limits[key]);
        }
    }

    [Fact]
    public void Reach_stops_where_nothing_changes()
    {
        Assert.Equal((0, 3), SetupTuner.Reach(Start with { RearSuspension = 20, RearAntiRollBar = 20 }, TuneSlider.RearOnThrottle, SetupLimits.Published));
        Assert.Equal((-3, 3), SetupTuner.Reach(Roomy, TuneSlider.RearOnThrottle, SetupLimits.Published));

        // Rear wing 3: −2 already takes it to 0, −3 would be the same setup again.
        Assert.Equal((-2, 3), SetupTuner.Reach(Start with { RearWing = 3 }, TuneSlider.FastCorners, SetupLimits.Published));
    }

    [Fact]
    public void Fuel_load_is_carried_over() =>
        Assert.Equal(42, Tune(Start with { FuelLoad = 42 }, TuneSlider.RearOnThrottle, 1).Setup.FuelLoad);
}
