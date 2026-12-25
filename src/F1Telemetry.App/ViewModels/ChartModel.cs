using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

public enum ChartLine
{
    Solid,
    Dashed,
    None,
}

/// <param name="IsReference">Drawn as the grey dashed reference lap, whatever <paramref name="Color"/> says.</param>
/// <param name="MarkerSize">Dot per point, in pixels; 0 = none. Unset: dots only for one- and two-point series.</param>
/// <param name="OpenMarkers">Rings instead of filled dots, so two series stay apart without colour.</param>
/// <param name="InLegend">False keeps the series out of the legend (an unnamed companion of a series that has an entry).</param>
/// <param name="EndLabel">Text at the last point (a trend line's slope, say), above it, or below when <paramref name="EndLabelBelow"/>.</param>
/// <param name="FillToZero">A light fill between the line and y = 0.</param>
public sealed record ChartSeries(
    string Name,
    string Color,
    double[] X,
    double[] Y,
    bool Step = false,
    bool IsReference = false,
    ChartLine Line = ChartLine.Solid,
    float LineWidth = 2.25f,
    float? MarkerSize = null,
    bool OpenMarkers = false,
    bool InLegend = true,
    string EndLabel = "",
    bool EndLabelBelow = false,
    bool FillToZero = false);

/// <summary>A dotted vertical line at <paramref name="X"/> (a pit stop, say); only markers with a label get a legend entry.</summary>
public sealed record ChartMarker(double X, string Color, string Label = "");

/// <summary>
/// One row of a strategy timeline drawn under the plot on the same x axis: a badge (<paramref name="Label"/> on
/// <paramref name="Color"/>; none when the label is empty), its stints, and a PIT chip at each of <paramref name="Pits"/>
/// with a dotted line in <paramref name="Color"/> up through the plot.
/// </summary>
public sealed record ChartTimelineRow(string Label, string Color, IReadOnlyList<ChartTimelineSegment> Segments, IReadOnlyList<double> Pits);

/// <summary>
/// A stint on a timeline row, <paramref name="X0"/>–<paramref name="X1"/>: a ring with <paramref name="Badge"/> (a compound letter)
/// in <paramref name="Edge"/>, then <paramref name="Text"/> and, at the right end, <paramref name="Value"/>, as far as they fit.
/// The bar is filled with <paramref name="Fill"/> when given (a deploy mode, say), else the raised surface.
/// </summary>
public sealed record ChartTimelineSegment(double X0, double X1, string Badge, string Text, string Value, string Edge, string? Fill = null);

/// <param name="XIsTime">X values are seconds; ticks are formatted as m:ss.</param>
/// <param name="ZeroLine">Draws a dashed line at y = 0 (delta charts).</param>
/// <param name="YIsTime">Y values are seconds; ticks are formatted as m:ss.t (lap times).</param>
/// <param name="YRange">The value axis, fixed (charts stacked to compare share one); null fits it to the data.</param>
/// <param name="TimelineRow">Height of a timeline row, as a share of the value axis's span.</param>
/// <param name="XRange">The whole x range, fixed (rows of one lap share it); null fits it to the data.</param>
/// <param name="Bands">Stretches of x marked with a faint background (a lap's corners).</param>
/// <param name="YTicks">The value axis's ticks; null picks them.</param>
/// <param name="TopNote">Small text inside the plot at the top left: what values up there mean.</param>
/// <param name="BottomNote">The same at the bottom left.</param>
public sealed record ChartModel(
    string Title,
    IReadOnlyList<ChartSeries> Series,
    string XLabel = LapAxis.DistanceLabel,
    bool InvertY = false,
    bool IntegerY = false,
    string YPrefix = "",
    bool XIsTime = false,
    bool ZeroLine = false,
    IReadOnlyList<ChartMarker>? Markers = null,
    bool IntegerX = false,
    IReadOnlyList<ChartTimelineRow>? Timeline = null,
    bool YIsTime = false,
    (double Min, double Max)? YRange = null,
    double TimelineRow = 0.17,
    (double Left, double Right)? XRange = null,
    IReadOnlyList<(double X0, double X1)>? Bands = null,
    IReadOnlyList<(double Y, string Label)>? YTicks = null,
    string TopNote = "",
    string BottomNote = "");

public enum XAxisMode
{
    LapTime,
    Distance,
}

/// <summary>X values for lap charts: elapsed lap time (seconds) or lap distance (metres).</summary>
public static class LapAxis
{
    public const string DistanceLabel = "Lap distance (m)";
    public const string TimeLabel = "Lap time";

    /// <summary>Clock-friendly tick steps in seconds.</summary>
    public static IReadOnlyList<double> TimeSteps { get; } = [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200];

    public static string Label(XAxisMode mode) => mode == XAxisMode.LapTime ? TimeLabel : DistanceLabel;

    public static double[] X(IReadOnlyList<TelemetrySample> lap, XAxisMode mode) =>
        mode == XAxisMode.LapTime ? LapTimes(lap) : lap.Select(s => s.LapDistance).ToArray();

    /// <summary>Seconds since the lap started, per sample.</summary>
    public static double[] LapTimes(IReadOnlyList<TelemetrySample> lap) => LapTrace.LapTimes(lap);

    /// <summary>
    /// X values for a <paramref name="reference"/> lap drawn over <paramref name="lap"/>. Against distance that is its own
    /// distance. Against lap time each reference sample sits at the time <paramref name="lap"/> reached the same distance,
    /// so the two traces line up corner by corner instead of drifting apart by the gap between the laps (the time-delta
    /// chart shows that gap).
    /// </summary>
    public static double[] ReferenceX(IReadOnlyList<TelemetrySample> lap, IReadOnlyList<TelemetrySample> reference, XAxisMode mode)
    {
        if (mode == XAxisMode.Distance)
        {
            return X(reference, mode);
        }

        // Lap time as a function of distance; drop points that don't advance (standstill, resets).
        var lapTimes = LapTimes(lap);
        var distance = new List<double>(lap.Count);
        var time = new List<double>(lap.Count);
        for (var i = 0; i < lap.Count; i++)
        {
            var d = lap[i].LapDistance;
            if (d >= 0 && (distance.Count == 0 || d > distance[^1]))
            {
                distance.Add(d);
                time.Add(lapTimes[i]);
            }
        }

        if (distance.Count < 2)
        {
            return LapTimes(reference);
        }

        var x = new double[reference.Count];
        for (var i = 0; i < reference.Count; i++)
        {
            var d = reference[i].LapDistance;
            var j = distance.BinarySearch(d);
            if (j >= 0)
            {
                x[i] = time[j];
            }
            else
            {
                // Between two points, or past either end of the lap (extrapolated from the end segment).
                var hi = Math.Clamp(~j, 1, distance.Count - 1);
                var lo = hi - 1;
                x[i] = time[lo] + (d - distance[lo]) / (distance[hi] - distance[lo]) * (time[hi] - time[lo]);
            }

            // Keep the trace moving forward where the reference's distance jumps back.
            if (i > 0 && x[i] < x[i - 1])
            {
                x[i] = x[i - 1];
            }
        }

        return x;
    }

    /// <summary>m:ss (h:mm:ss past an hour), with tenths only when the value has them.</summary>
    public static string FormatTime(double seconds)
    {
        var sign = seconds < 0 ? "-" : "";
        var totalTenths = (long)Math.Round(Math.Abs(seconds) * 10);
        var tenths = totalTenths % 10 == 0 ? "" : $".{totalTenths % 10}";
        var totalSeconds = totalTenths / 10;
        var (h, m, s) = (totalSeconds / 3600, totalSeconds / 60 % 60, totalSeconds % 60);
        return h > 0 ? $"{sign}{h}:{m:00}:{s:00}{tenths}" : $"{sign}{m}:{s:00}{tenths}";
    }
}

/// <summary>How a lap compares with another at the same places on the track.</summary>
public static class ChartCatalog
{
    /// <summary>
    /// Running time gap to the reference lap: at each point of the lap, elapsed time minus the reference's elapsed
    /// time at the same lap distance (negative = ahead). Null when the laps don't overlap.
    /// </summary>
    public static (double[] X, double[] Y)? TimeDelta(IReadOnlyList<TelemetrySample> lap, IReadOnlyList<TelemetrySample>? reference, XAxisMode mode)
    {
        if (lap.Count < 2 || reference is not { Count: > 1 })
        {
            return null;
        }

        var lapTimes = LapAxis.LapTimes(lap);
        return Delta(lap, reference, LapAxis.LapTimes(reference), i => lapTimes[i], mode);
    }

    /// <summary>
    /// Battery level minus the reference lap's at the same lap distance, in MJ (above 0 = more charge than the
    /// reference there). Null when the laps don't overlap.
    /// </summary>
    public static (double[] X, double[] Y)? BatteryDelta(IReadOnlyList<TelemetrySample> lap, IReadOnlyList<TelemetrySample>? reference, XAxisMode mode) =>
        lap.Count < 2 || reference is not { Count: > 1 }
            ? null
            : Delta(lap, reference, [.. reference.Select(s => s.ErsStoreEnergy / 1_000_000)], i => lap[i].ErsStoreEnergy / 1_000_000, mode);

    /// <summary>
    /// <paramref name="value"/> of each lap sample minus <paramref name="referenceValues"/> interpolated at the same lap
    /// distance, against the chosen x axis. Null when fewer than two points overlap.
    /// </summary>
    private static (double[] X, double[] Y)? Delta(IReadOnlyList<TelemetrySample> lap, IReadOnlyList<TelemetrySample> reference,
        IReadOnlyList<double> referenceValues, Func<int, double> value, XAxisMode mode)
    {
        // Reference value as a function of distance; drop points that don't advance (standstill, resets).
        var refDistance = new List<double>(reference.Count);
        var refValue = new List<double>(reference.Count);
        for (var i = 0; i < reference.Count; i++)
        {
            var d = reference[i].LapDistance;
            if (d >= 0 && (refDistance.Count == 0 || d > refDistance[^1]))
            {
                refDistance.Add(d);
                refValue.Add(referenceValues[i]);
            }
        }

        if (refDistance.Count < 2)
        {
            return null;
        }

        var lapTimes = mode == XAxisMode.LapTime ? LapAxis.LapTimes(lap) : null;
        var xs = new List<double>(lap.Count);
        var ys = new List<double>(lap.Count);
        for (var i = 0; i < lap.Count; i++)
        {
            var d = lap[i].LapDistance;
            if (d < refDistance[0] || d > refDistance[^1])
            {
                continue;
            }

            var j = refDistance.BinarySearch(d);
            double atReference;
            if (j >= 0)
            {
                atReference = refValue[j];
            }
            else
            {
                var hi = ~j;
                var lo = hi - 1;
                var f = (d - refDistance[lo]) / (refDistance[hi] - refDistance[lo]);
                atReference = refValue[lo] + f * (refValue[hi] - refValue[lo]);
            }

            xs.Add(lapTimes?[i] ?? d);
            ys.Add(value(i) - atReference);
        }

        return xs.Count < 2 ? null : (xs.ToArray(), ys.ToArray());
    }
}
