using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Energy;

/// <summary>Which laps of a session the energy analysis is built on.</summary>
public static class SessionLaps
{
    /// <summary>How far before the line a push lap's run-up is looked at, s: the out-lap's last straight and corners.</summary>
    public const double RunUpSeconds = 30;

    /// <summary>
    /// The fullest the battery was in the <see cref="RunUpSeconds"/> before <paramref name="lap"/> crossed the line, J:
    /// from the out-lap (lap 0 outside races) or the lap before. 0 when nothing was recorded there.
    /// <para>A push lap's own first sample is not enough: the battery filled on the out-lap is often spent in part on
    /// the run to the line, Overtake on the last straight, so the lap starts short of full although it was full.</para>
    /// </summary>
    public static async Task<double> RunUpStoreAsync(Recording.ITelemetryStore store, long recordingId, IReadOnlyList<TelemetrySample> lap,
        CancellationToken ct = default)
    {
        if (lap.Count == 0)
        {
            return 0;
        }

        var start = lap.Min(s => s.SessionTime);
        var lapNumber = lap[0].LapNumber;
        var before = (await store.GetLapSamplesAsync(recordingId, 0, ct)).AsEnumerable();
        if (lapNumber > 1)
        {
            before = before.Concat(await store.GetLapSamplesAsync(recordingId, lapNumber - 1, ct));
        }

        return before.Where(s => s.SessionTime < start && s.SessionTime >= start - RunUpSeconds)
            .Select(s => (double)s.ErsStoreEnergy).DefaultIfEmpty(0).Max();
    }

    /// <summary>A lap slower than the session's median by more than this share is not a typical lap (traffic, a mistake, lap 1).</summary>
    public const double Spread = 0.03;

    /// <summary>
    /// The session's typical laps, the ones a race plan should hold for: timed, not a pit, safety car or virtual safety car
    /// lap, and within <see cref="Spread"/> of the median lap time either way: much faster is a low-fuel push lap off a
    /// battery filled on the out-lap, not race pace. In lap order.
    /// </summary>
    public static IReadOnlyList<LapRecord> Representative(IEnumerable<LapRecord> laps)
    {
        var timed = laps.Where(l => l.HasTime && l.LapType == LapType.Regular).ToList();
        if (timed.Count == 0)
        {
            return [];
        }

        var times = timed.Select(l => (double)l.LapTimeMs).Order().ToList();
        var median = times.Count % 2 == 1 ? times[times.Count / 2] : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
        return [.. timed.Where(l => l.LapTimeMs <= median * (1 + Spread) && l.LapTimeMs >= median * (1 - Spread)).OrderBy(l => l.LapNumber)];
    }

    /// <summary>The session's fastest timed regular lap: the reference for a qualifying lap. Null when none is timed.</summary>
    public static LapRecord? Fastest(IEnumerable<LapRecord> laps) =>
        laps.Where(l => l.HasTime && l.LapType == LapType.Regular).OrderBy(l => l.LapTimeMs).FirstOrDefault();

    /// <summary>
    /// How <paramref name="lapNumbers"/> were driven, every <paramref name="step"/> m along the lap: the average battery
    /// level and the deploy mode most of them ran there. Needs only the battery samples, not engine power. Null when
    /// none of the laps has samples.
    /// </summary>
    public static TypicalLap? Typical(IReadOnlyList<TelemetrySample> samples, IReadOnlyCollection<int> lapNumbers, double step = LapProfile.Step) => TypicalOf(
    [
        .. samples.Where(s => lapNumbers.Contains(s.LapNumber) && s.LapDistance >= 0).GroupBy(s => s.LapNumber)
            .Select(g => g.OrderBy(s => s.LapDistance).ToList()).Where(l => l.Count > 1),
    ], step);

    /// <summary>Where a lap went, a point every <paramref name="step"/> m from the start line; null when its positions weren't recorded.</summary>
    public static IReadOnlyList<TelemetrySample>? Line(IReadOnlyList<TelemetrySample> lap, double step = LapProfile.Step)
    {
        List<TelemetrySample> driven = [.. lap.Where(s => s.LapDistance >= 0 && (s.WorldPosX != 0 || s.WorldPosZ != 0)).OrderBy(s => s.LapDistance)];
        if (driven.Count < 2)
        {
            return null;
        }

        var line = new List<TelemetrySample>();
        var next = 1;
        for (var d = 0.0; d <= driven[^1].LapDistance; d += step)
        {
            while (next < driven.Count - 1 && driven[next].LapDistance < d)
            {
                next++;
            }

            var (a, b) = (driven[next - 1], driven[next]);
            var share = b.LapDistance > a.LapDistance ? (float)Math.Clamp((d - a.LapDistance) / (b.LapDistance - a.LapDistance), 0, 1) : 0;
            line.Add(new TelemetrySample
            {
                LapNumber = a.LapNumber, LapDistance = (float)d, WorldPosX = a.WorldPosX + (b.WorldPosX - a.WorldPosX) * share, WorldPosZ = a.WorldPosZ + (b.WorldPosZ - a.WorldPosZ) * share,
            });
        }

        return line;
    }

    private static TypicalLap? TypicalOf(List<List<TelemetrySample>> laps, double step)
    {
        if (laps.Count == 0)
        {
            return null;
        }

        var points = (int)Math.Floor(laps.Min(l => l[^1].LapDistance) / step) + 1;
        var level = new double[points];
        var mode = new int[points];
        var at = new int[laps.Count];
        for (var i = 0; i < points; i++)
        {
            var d = i * step;
            double sum = 0;
            var votes = new Dictionary<int, int>();
            for (var k = 0; k < laps.Count; k++)
            {
                var lap = laps[k];
                while (at[k] < lap.Count - 1 && lap[at[k]].LapDistance < d)
                {
                    at[k]++;
                }

                var sample = lap[at[k]];
                sum += sample.ErsStoreEnergy;
                votes[sample.ErsDeployMode] = votes.GetValueOrDefault(sample.ErsDeployMode) + 1;
            }

            level[i] = sum / laps.Count;
            mode[i] = votes.MaxBy(v => v.Value).Key;
        }

        return new TypicalLap(step, level, mode, laps.Count);
    }
}

/// <summary>
/// A session's laps averaged along the lap: battery <see cref="Level"/> and majority deploy <see cref="Mode"/> at every
/// <see cref="Step"/> m (index i is at i · Step m).
/// </summary>
public sealed record TypicalLap(double Step, double[] Level, int[] Mode, int LapCount)
{
    /// <summary>The index of the point at or just before <paramref name="distance"/> m.</summary>
    public int IndexAt(double distance) => Math.Clamp((int)(distance / Step), 0, Level.Length - 1);

    /// <summary>The lap as runs of one deploy mode.</summary>
    public IEnumerable<ModeRun> Runs()
    {
        var start = 0;
        for (var i = 1; i <= Mode.Length; i++)
        {
            if (i < Mode.Length && Mode[i] == Mode[start])
            {
                continue;
            }

            yield return new ModeRun(Mode[start], start * Step, i * Step);
            start = i;
        }
    }
}
