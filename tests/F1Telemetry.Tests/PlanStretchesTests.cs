using F1Telemetry.Core.Energy;
using F1Telemetry.Protocol;

namespace F1Telemetry.Tests;

/// <summary>What the energy page's map shows of a plan: its deploy zones and the recharging between them, on a 3 km lap.</summary>
public sealed class PlanStretchesTests
{
    private const double Length = 3000;
    private const double Percent = EnergyAnalyzer.Capacity / 100;
    private static readonly DeployOption Overtake = new(DeployModes.Overtake, DeployModes.Overtake);
    private static readonly DeployOption OvertakeThenNone = new(DeployModes.Overtake, DeployModes.None, UntilFraction: 0.5);

    private static ZonePlan Zone(int number, double from, double to, DeployOption choice) => new(number, from, to, choice, 0, 0, 0, 0) { LapLength = Length };

    /// <summary>
    /// A plan whose battery falls by 0.5 % a segment where it deploys and rises as much where it doesn't, from 50 % at the
    /// first zone (or at the line in qualifying), driven round once.
    /// </summary>
    private static LapPlan Plan(PlanKind kind, params ZonePlan[] zones)
    {
        const int count = (int)(Length / LapProfile.Step);
        var (modes, stores) = (new int[count], new double[count]);
        var start = kind == PlanKind.Race ? (int)(zones[0].From / LapProfile.Step) : 0;
        var store = 50 * Percent;
        var entries = new Dictionary<int, double>();
        for (var i = start; i < start + count; i++)
        {
            var d = (i % count) * LapProfile.Step;
            if (zones.FirstOrDefault(z => z.Contains(d)) is { } zone)
            {
                entries.TryAdd(zone.Number, store);
                var share = (zone.Along(d) - zone.From) / zone.Length;
                modes[i % count] = zone.Choice.UntilFraction is { } until && share >= until ? zone.Choice.Then : zone.Choice.First;
            }

            store += modes[i % count] == DeployModes.None ? 0.5 * Percent : -0.5 * Percent;
            stores[i % count] = store;
        }

        return new LapPlan(kind, 50 * Percent, store, 80, [.. zones.Select(z => z with { EntryStore = entries[z.Number] })], modes, stores)
        {
            StartsAtLine = kind == PlanKind.Qualifying,
        };
    }

    private static int At(double store) => (int)Math.Round(store / Percent * 2); // half per cents

    [Fact]
    public void A_zone_and_the_way_to_the_next_are_two_stretches()
    {
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, Overtake), Zone(2, 1750, 2875, Overtake)), Length);

        Assert.Equal([(1, 300.0, 1300.0), (null, 1300, 1750), (2, 1750, 2875), (null, 2875, 3300)], stretches.Select(s => (s.Zone?.Number, s.From, s.To)));
        Assert.Equal([DeployModes.Overtake, DeployModes.None, DeployModes.Overtake, DeployModes.None], stretches.Select(s => s.Mode));

        // 40 segments of deploying take 20 %, the 18 to the next zone give 9 % back: the battery where each stretch ends.
        Assert.Equal([(100, 60), (60, 78), (78, 33), (33, 50)], stretches.Select(s => (At(s.StartStore), At(s.EndStore))));
    }

    [Fact]
    public void A_zone_across_the_line_is_one_stretch()
    {
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 700, 1300, Overtake), Zone(2, 2700, 3200, Overtake)), Length);

        Assert.Equal([(1, 700.0, 1300.0), (null, 1300, 2700), (2, 2700, 3200), (null, 3200, 3700)], stretches.Select(s => (s.Zone?.Number, s.From, s.To)));
        Assert.Equal(20, At(stretches[2].StartStore) - At(stretches[2].EndStore)); // 20 segments, eight of them on the next lap
    }

    [Fact]
    public void A_zone_the_plan_leaves_on_None_is_part_of_the_recharge_around_it()
    {
        var none = new DeployOption(DeployModes.None, DeployModes.None);
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 800, Overtake), Zone(2, 1200, 1500, none), Zone(3, 2000, 2500, Overtake)), Length);

        Assert.Equal([(1, 300.0, 800.0), (null, 800, 2000), (3, 2000, 2500), (null, 2500, 3300)], stretches.Select(s => (s.Zone?.Number, s.From, s.To)));
        Assert.Equal([1, 0, 2, 0], stretches.Select(s => s.Number)); // counted as shown: a map from Z1 to Z3 would leave the driver looking for Z2
    }

    [Fact]
    public void The_switch_is_where_the_second_mode_starts()
    {
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, OvertakeThenNone), Zone(2, 2700, 3200, OvertakeThenNone)), Length);

        Assert.Equal((DeployModes.Overtake, 800.0, DeployModes.None), (stretches[0].Mode, stretches[0].SwitchAt, stretches[0].Then));
        var across = stretches.Single(s => s.Zone?.Number == 2);
        Assert.Equal(2950, across.SwitchAt); // counted on from the zone's start, as its end is

        var whole = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, Overtake)), Length)[0];
        Assert.Null(whole.SwitchAt);
        Assert.Null(whole.Then);
    }

    [Fact]
    public void A_zone_past_its_switch_speed_from_the_start_runs_its_second_mode()
    {
        var plan = Plan(PlanKind.Race, Zone(1, 300, 1300, new DeployOption(DeployModes.Overtake, DeployModes.Medium, UntilKmh: 250)));
        for (var i = 12; i < 52; i++)
        {
            plan.Modes[i] = DeployModes.Medium;
        }

        var zone = PlanStretches.Of(plan, Length)[0];

        Assert.Equal((DeployModes.Medium, (double?)null, (int?)null), (zone.Mode, zone.SwitchAt, zone.Then));
    }

    [Fact]
    public void Short_or_empty_ways_are_no_recharge()
    {
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, Overtake), Zone(2, 1400, 2000, Overtake)), Length);
        Assert.Equal([1, 2, null], stretches.Select(s => s.Zone?.Number)); // 100 m between them

        var plan = Plan(PlanKind.Race, Zone(1, 300, 1300, Overtake), Zone(2, 1750, 2875, Overtake));
        var flat = plan with { Zones = [plan.Zones[0], plan.Zones[1] with { EntryStore = plan.Stores[51] + 0.5 * Percent }] };
        Assert.Equal([1, 2, null], PlanStretches.Of(flat, Length).Select(s => s.Zone?.Number)); // half a per cent gained
    }

    [Fact]
    public void A_qualifying_lap_does_not_wrap()
    {
        var plan = Plan(PlanKind.Qualifying, Zone(1, 300, 1300, Overtake), Zone(2, 1750, 2600, Overtake));
        var stretches = PlanStretches.Of(plan, Length);

        Assert.Equal([(null, 0.0, 300.0), (1, 300, 1300), (null, 1300, 1750), (2, 1750, 2600), (null, 2600, 3000)], stretches.Select(s => (s.Zone?.Number, s.From, s.To)));
        Assert.Equal(plan.StartStore, stretches[0].StartStore);
        Assert.Equal(plan.EndStore, stretches[^1].EndStore, 3);
    }

    [Fact]
    public void A_plan_that_never_deploys_has_no_stretches()
    {
        Assert.Empty(PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, new DeployOption(DeployModes.None, DeployModes.None))), Length));
    }

    [Fact]
    public void The_optimisers_race_plan_covers_the_lap_once()
    {
        var lap = LapProfile.From(ErsPlanTests.DriveLap(4_000_000), GameFormat.F1_26)!;
        var result = ErsOptimizer.Plan(LapSimulator.Create(lap, ErsPlanTests.Model, LapSimulator.RaceReserve)!, PlanKind.Race);

        var stretches = PlanStretches.Of(result.Plan, lap.Length);

        Assert.Contains(stretches, s => s.Zone is not null);
        Assert.True(stretches.Sum(s => s.To - s.From) <= lap.Length + 1e-6);
        Assert.All(stretches.Zip(stretches.Skip(1)), pair => Assert.True(pair.First.To <= pair.Second.From));
        Assert.All(stretches.Where(s => s.Zone is null), s => Assert.True(s.EndStore > s.StartStore));
    }

    /// <summary>A lap as driven: each part's mode, its length and what the battery is at its end, %; from 50 %.</summary>
    private static TypicalLap Driven(params (int Mode, double Metres, double End)[] parts)
    {
        var (modes, levels, level) = (new List<int>(), new List<double>(), 50.0);
        foreach (var (mode, metres, end) in parts)
        {
            var count = (int)(metres / LapProfile.Step);
            modes.AddRange(Enumerable.Repeat(mode, count));
            levels.AddRange(Enumerable.Range(0, count).Select(i => (level + (end - level) * i / count) * Percent));
            level = end;
        }

        modes.Add(modes[^1]); // the point at the line
        levels.Add(level * Percent);
        return new TypicalLap(LapProfile.Step, [.. levels], [.. modes], 3);
    }

    [Fact]
    public void A_driven_lap_is_cut_where_the_mode_changes()
    {
        var stretches = PlanStretches.Of(Driven((DeployModes.Hotlap, 300, 40), (DeployModes.Overtake, 200, 30), (DeployModes.None, 500, 35)));

        Assert.Equal([(DeployModes.Hotlap, 0.0, 300.0), (DeployModes.Overtake, 300, 500), (DeployModes.None, 500, 1000)], stretches.Select(s => (s.Mode, s.From, s.To)));
        Assert.Equal([(100, 80), (80, 60), (60, 70)], stretches.Select(s => (At(s.StartStore), At(s.EndStore))));
        Assert.Equal([false, false, true], stretches.Select(s => s.IsRecharge));
        Assert.All(stretches, s => Assert.Equal((null, 0, null, null), (s.Zone, s.Number, s.SwitchAt, s.Then)));
    }

    [Fact]
    public void A_short_or_poor_way_is_no_recharge()
    {
        var stretches = PlanStretches.Of(Driven((DeployModes.Hotlap, 300, 40), (DeployModes.None, 100, 45), (DeployModes.Hotlap, 300, 30), (DeployModes.None, 500, 30.5)));

        Assert.Equal([(0.0, 300.0), (400, 700)], stretches.Select(s => (s.From, s.To)));
    }

    [Fact]
    public void A_flicker_belongs_to_the_stretch_before_it()
    {
        Assert.Equal([(DeployModes.Hotlap, 0.0, 650.0)], PlanStretches.Of(Driven((DeployModes.Hotlap, 300, 40), (DeployModes.None, 50, 40), (DeployModes.Hotlap, 300, 30))).Select(s => (s.Mode, s.From, s.To)));

        // One at the line has none before it.
        Assert.Equal([(DeployModes.Hotlap, 0.0, 550.0)], PlanStretches.Of(Driven((DeployModes.None, 50, 50), (DeployModes.Hotlap, 500, 30))).Select(s => (s.Mode, s.From, s.To)));
    }

    [Fact]
    public void A_lap_driven_on_None_that_gains_nothing_has_no_stretches()
    {
        Assert.Empty(PlanStretches.Of(Driven((DeployModes.None, 3000, 50))));
        Assert.Empty(PlanStretches.Of(new TypicalLap(LapProfile.Step, [], [], 0)));
    }

    [Fact]
    public void Only_a_way_on_None_outside_the_zones_is_a_recharge()
    {
        var stretches = PlanStretches.Of(Plan(PlanKind.Race, Zone(1, 300, 1300, new DeployOption(DeployModes.None, DeployModes.Overtake, UntilFraction: 0.5)), Zone(2, 1750, 2875, Overtake)), Length);
        Assert.Equal([false, true, false, true], stretches.Select(s => s.IsRecharge));
    }
}
