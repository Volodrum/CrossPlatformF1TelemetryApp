namespace F1Telemetry.Core.Energy;

/// <summary>
/// A stretch of a plan's lap that is worth a look: a deploy zone, or the way between two of them on which the battery
/// recharges. <see cref="To"/> is past the lap's length for one that ends on the next lap.
/// </summary>
/// <param name="Zone">The deploy zone; null for a recharging stretch.</param>
/// <param name="Mode">The deploy mode it starts in.</param>
/// <param name="SwitchAt">Where the second mode takes over, counted as <paramref name="To"/> is; null with one mode throughout.</param>
/// <param name="Then">The second mode.</param>
/// <param name="StartStore">The battery where it starts, J.</param>
/// <param name="EndStore">The battery where it ends (a <see cref="ZonePlan.ExitStore"/> is the next zone's start), J.</param>
public sealed record PlanStretch(ZonePlan? Zone, double From, double To, int Mode, double? SwitchAt, int? Then, double StartStore, double EndStore)
{
    /// <summary>The deploy zone's number among those that deploy, from 1; 0 for a recharging stretch.</summary>
    public int Number { get; init; }
}

/// <summary>Cuts a plan's lap into the stretches a map shows.</summary>
public static class PlanStretches
{
    /// <summary>A shorter way between two zones is no stretch of its own, m.</summary>
    public const double MinRecharge = 120;

    /// <summary>Nor is one that gives less than this back, J.</summary>
    public const double MinGain = EnergyAnalyzer.Capacity / 100;

    /// <summary>
    /// The plan's stretches in the order they are driven. A race lap repeats, so its last way back to the first zone is one
    /// stretch across the line; a qualifying lap starts and ends at the line. A zone the plan leaves on None deploys
    /// nothing: it is part of the way it lies on.
    /// </summary>
    public static IReadOnlyList<PlanStretch> Of(LapPlan plan, double lapLength)
    {
        var zones = plan.Zones.Select(z => Zone(plan, z, lapLength)).OfType<PlanStretch>().OrderBy(z => z.From)
            .Select((z, i) => z with { Number = i + 1 }).ToList();
        if (zones.Count == 0)
        {
            return [];
        }

        var all = new List<PlanStretch>();
        void Way(double from, double to, double start, double end)
        {
            if (to - from >= MinRecharge && end - start >= MinGain)
            {
                all.Add(new PlanStretch(null, from, to, DeployModes.None, null, null, start, end));
            }
        }

        var wraps = plan.Kind == PlanKind.Race;
        if (!wraps)
        {
            Way(0, zones[0].From, plan.StartStore, zones[0].StartStore);
        }

        for (var i = 0; i < zones.Count; i++)
        {
            all.Add(zones[i]);
            if (i < zones.Count - 1)
            {
                Way(zones[i].To, zones[i + 1].From, zones[i].EndStore, zones[i + 1].StartStore);
            }
            else if (wraps)
            {
                // The lap may end with more in the battery than it began with: that is there at the first zone too.
                Way(zones[i].To, zones[0].From + lapLength, zones[i].EndStore, zones[0].StartStore + plan.EndStore - plan.StartStore);
            }
            else
            {
                Way(zones[i].To, lapLength, zones[i].EndStore, plan.EndStore);
            }
        }

        return all;
    }

    /// <summary>A zone with the modes the plan runs on its segments; null when it runs none.</summary>
    private static PlanStretch? Zone(LapPlan plan, ZonePlan zone, double lapLength)
    {
        var count = plan.Modes.Length;
        var (first, end) = ((int)Math.Round(zone.From / LapProfile.Step), (int)Math.Round(zone.To / LapProfile.Step));
        if (count == 0 || end <= first)
        {
            return null;
        }

        int ModeAt(int segment) => plan.Modes[segment % count];
        var mode = ModeAt(first);
        var change = Enumerable.Range(first, end - first).Cast<int?>().FirstOrDefault(i => ModeAt(i!.Value) != mode);
        if (mode == DeployModes.None && change is null)
        {
            return null;
        }

        var store = plan.Stores.Length > 0 ? plan.Stores[(end - 1) % plan.Stores.Length] : zone.ExitStore;
        return new PlanStretch(zone, zone.From, zone.To, mode, change * LapProfile.Step, change is { } at ? ModeAt(at) : null, zone.EntryStore, store);
    }
}
