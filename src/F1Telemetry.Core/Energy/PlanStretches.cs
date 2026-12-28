namespace F1Telemetry.Core.Energy;

/// <summary>
/// A stretch of a lap that is worth a look: a plan's deploy zone or one driven in one mode, or a way on which the battery
/// recharges. <see cref="To"/> is past the lap's length for one that ends on the next lap.
/// </summary>
/// <param name="Zone">The plan's deploy zone; null for a recharging stretch, and on a lap as driven.</param>
/// <param name="Mode">The deploy mode it starts in.</param>
/// <param name="SwitchAt">Where the second mode takes over, counted as <paramref name="To"/> is; null with one mode throughout.</param>
/// <param name="Then">The second mode.</param>
/// <param name="StartStore">The battery where it starts, J.</param>
/// <param name="EndStore">The battery where it ends (a <see cref="ZonePlan.ExitStore"/> is the next zone's start), J.</param>
public sealed record PlanStretch(ZonePlan? Zone, double From, double To, int Mode, double? SwitchAt, int? Then, double StartStore, double EndStore)
{
    /// <summary>The deploy zone's number among those that deploy, from 1; 0 without a zone.</summary>
    public int Number { get; init; }

    public bool IsRecharge => Zone is null && Mode == DeployModes.None;
}

/// <summary>Cuts a lap, planned or driven, into the stretches a map shows.</summary>
public static class PlanStretches
{
    /// <summary>A shorter way between two zones is no stretch of its own, m.</summary>
    public const double MinRecharge = 120;

    /// <summary>Nor is one that gives less than this back, J.</summary>
    public const double MinGain = EnergyAnalyzer.Capacity / 100;

    /// <summary>A mode driven for less than this is noise in an averaged lap, m.</summary>
    private const double MinDriven = 75;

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
            if (Recharges(from, to, start, end))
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

    private static bool Recharges(double from, double to, double start, double end) => to - from >= MinRecharge && end - start >= MinGain;

    /// <summary>
    /// The lap as driven, cut where the deploy mode changes and at the start line. A mode run too briefly to mean anything is
    /// part of the stretch before it.
    /// </summary>
    public static IReadOnlyList<PlanStretch> Of(TypicalLap lap)
    {
        var runs = new List<ModeRun>();
        foreach (var run in lap.Runs())
        {
            // The last point is the line itself: no way is driven after it.
            var to = Math.Min(run.To, (lap.Mode.Length - 1) * lap.Step);
            if (runs is [.., var before] && (to - run.From < MinDriven || run.Mode == before.Mode))
            {
                runs[^1] = before with { To = to };
            }
            else
            {
                runs.Add(run with { To = to });
            }
        }

        if (runs.Count > 1 && runs[0].To - runs[0].From < MinDriven)
        {
            runs[1] = runs[1] with { From = runs[0].From };
            runs.RemoveAt(0);
        }

        return
        [
            .. runs.Where(r => r.To > r.From)
                .Select(r => new PlanStretch(null, r.From, r.To, r.Mode, null, null, lap.Level[lap.IndexAt(r.From)], lap.Level[lap.IndexAt(r.To)]))
                .Where(s => !s.IsRecharge || Recharges(s.From, s.To, s.StartStore, s.EndStore)),
        ];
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
