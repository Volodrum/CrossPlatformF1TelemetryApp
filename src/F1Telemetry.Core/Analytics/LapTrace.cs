using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>A finished sector of a lap, in metres from the line.</summary>
public sealed record LapSector(int Number, double Start, double End);

/// <summary>A stretch of a time delta on one side of zero, its ends on zero where the delta crosses it.</summary>
public sealed record DeltaRun(bool Behind, double[] X, double[] Y);

/// <summary>
/// Where the car was when: a lap's elapsed time and distance, one from the other. Where the distance jumps back (a
/// flashback), each place keeps the time it was first reached.
/// </summary>
public sealed class LapTrace
{
    /// <summary>A lap whose first sample is no further round than this was recorded from its start.</summary>
    private const double ByTheLine = 300;

    private readonly double[] _distance;
    private readonly double[] _time;

    public LapTrace(IReadOnlyList<TelemetrySample> samples)
    {
        var times = LapTimes(samples);
        var advancing = Advancing(samples);
        _distance = [.. advancing.Select(i => samples[i].LapDistance)];
        _time = [.. advancing.Select(i => times[i])];
    }

    /// <summary>Where the lap starts, in metres: the line, or the grid slot behind it.</summary>
    public double Start => _distance.Length == 0 ? 0 : Math.Min(0, _distance[0]);

    /// <summary>The furthest the lap got, in metres; 0 without samples.</summary>
    public double Length => _distance.Length == 0 ? 0 : _distance[^1];

    /// <summary>Lap time in seconds at a distance, held at the lap's first and last sample outside it.</summary>
    public double TimeAt(double metres) => Interpolate(_distance, _time, metres);

    /// <summary>Distance in metres at a lap time, held at the lap's first and last sample outside it.</summary>
    public double DistanceAt(double seconds) => Interpolate(_time, _distance, seconds);

    /// <summary>
    /// The sectors the lap has a time for, up to the first one without. A finished lap is measured back from the line it
    /// ended on: its first sample may be part way round (the recording started there) or standing on the grid, where the
    /// sector times don't count yet. An unfinished lap has only its start to go by, and no sectors when that is missing.
    /// </summary>
    public IReadOnlyList<LapSector> Sectors(LapRecord lap)
    {
        var sectors = new List<LapSector>();
        if (Length <= 0)
        {
            return sectors;
        }

        var finished = lap is { Sector1Ms: > 0, Sector2Ms: > 0, Sector3Ms: > 0 };
        if (!finished && _distance[0] is < 0 or >= ByTheLine)
        {
            return sectors;
        }

        var start = Start;
        var seconds = finished ? _time[^1] - ((double)lap.Sector1Ms + lap.Sector2Ms + lap.Sector3Ms) / 1000 : 0;
        foreach (var ms in new[] { lap.Sector1Ms, lap.Sector2Ms, lap.Sector3Ms })
        {
            if (ms == 0)
            {
                break;
            }

            seconds += ms / 1000.0;
            var end = sectors.Count == 2 ? Length : DistanceAt(seconds);
            sectors.Add(new LapSector(sectors.Count + 1, start, end));
            start = end;
        }

        return sectors;
    }

    /// <summary>Whether a lap was recorded from its start, and not from part way round.</summary>
    public static bool StartsByTheLine(IReadOnlyList<TelemetrySample> lap) => lap.Count > 0 && lap[0].LapDistance < ByTheLine;

    /// <summary>
    /// Seconds since the lap started, per sample. The first sample of a lap lands a few metres past the line, so
    /// the start is extrapolated back from that sample's distance and speed.
    /// </summary>
    public static double[] LapTimes(IReadOnlyList<TelemetrySample> lap)
    {
        if (lap.Count == 0)
        {
            return [];
        }

        var first = lap[0];
        var start = first.SessionTime;
        if (first.LapDistance is > 0 and < ByTheLine && first.Speed > 10)
        {
            start -= first.LapDistance / (first.Speed / 3.6);
        }

        return [.. lap.Select(s => s.SessionTime - start)];
    }

    /// <summary>The samples further round the lap than any before them, by index.</summary>
    internal static List<int> Advancing(IReadOnlyList<TelemetrySample> lap)
    {
        var indices = new List<int>(lap.Count);
        for (var i = 0; i < lap.Count; i++)
        {
            if (indices.Count == 0 || lap[i].LapDistance > lap[indices[^1]].LapDistance)
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    /// <summary>A line's points further along <paramref name="x"/> than any before them, so it can be looked up by x.</summary>
    public static (double[] X, double[] Y) FirstPass(double[] x, double[] y)
    {
        var (xs, ys) = (new List<double>(x.Length), new List<double>(x.Length));
        for (var i = 0; i < x.Length; i++)
        {
            if (xs.Count == 0 || x[i] > xs[^1])
            {
                xs.Add(x[i]);
                ys.Add(y[i]);
            }
        }

        return ([.. xs], [.. ys]);
    }

    /// <summary>The point of ascending <paramref name="x"/> nearest to a value; -1 outside the data.</summary>
    public static int NearestIndex(double[] x, double at)
    {
        if (x.Length == 0 || !(at >= x[0] && at <= x[^1]))
        {
            return -1;
        }

        var i = Array.BinarySearch(x, at);
        if (i >= 0)
        {
            return i;
        }

        i = ~i;
        return at - x[i - 1] < x[i] - at ? i - 1 : i;
    }

    /// <summary>A time delta cut where it crosses zero; exactly level counts as not behind.</summary>
    public static IReadOnlyList<DeltaRun> DeltaRuns(double[] x, double[] y)
    {
        var runs = new List<DeltaRun>();
        var (xs, ys) = (new List<double>(), new List<double>());
        for (var i = 0; i < x.Length; i++)
        {
            if (i > 0 && y[i] > 0 != y[i - 1] > 0)
            {
                var crossing = x[i - 1] + (x[i] - x[i - 1]) * y[i - 1] / (y[i - 1] - y[i]);
                xs.Add(crossing);
                ys.Add(0);
                runs.Add(new DeltaRun(y[i - 1] > 0, [.. xs], [.. ys]));
                (xs, ys) = ([crossing], [0]);
            }

            xs.Add(x[i]);
            ys.Add(y[i]);
        }

        if (xs.Count > 0)
        {
            runs.Add(new DeltaRun(y[^1] > 0, [.. xs], [.. ys]));
        }

        return runs;
    }

    private static double Interpolate(double[] from, double[] to, double at)
    {
        if (from.Length == 0)
        {
            return 0;
        }

        var i = Array.BinarySearch(from, at);
        if (i >= 0)
        {
            return to[i];
        }

        i = ~i;
        return i == 0 ? to[0]
            : i == from.Length ? to[^1]
            : to[i - 1] + (at - from[i - 1]) / (from[i] - from[i - 1]) * (to[i] - to[i - 1]);
    }
}
