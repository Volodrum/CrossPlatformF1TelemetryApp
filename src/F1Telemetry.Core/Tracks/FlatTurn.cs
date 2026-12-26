namespace F1Telemetry.Core.Tracks;

/// <summary>Turns a circuit so that its long side lies flat, for a wide and low place.</summary>
public static class FlatTurn
{
    private const int Steps = 60;

    /// <summary>The turn, in radians, that leaves <paramref name="line"/> the least height, in steps of 3°.</summary>
    public static double Angle(IReadOnlyList<TrackPoint> line) =>
        line.Count == 0 ? 0 : Enumerable.Range(-Steps / 2, Steps).Select(step => step * Math.PI / Steps).MinBy(angle => Height(line, angle));

    public static TrackPoint Turn(TrackPoint point, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return new TrackPoint(point.X * cos - point.Z * sin, point.X * sin + point.Z * cos);
    }

    private static double Height(IReadOnlyList<TrackPoint> line, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        var (low, high) = (double.PositiveInfinity, double.NegativeInfinity);
        foreach (var p in line)
        {
            var z = p.X * sin + p.Z * cos;
            (low, high) = (Math.Min(low, z), Math.Max(high, z));
        }

        return high - low;
    }
}
