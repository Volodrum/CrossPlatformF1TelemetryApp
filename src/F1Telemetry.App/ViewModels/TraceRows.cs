using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

/// <summary>A picked lap as the graphs draw it.</summary>
/// <param name="Label">"L14"; with its recording when that is another one ("L1 #4").</param>
public sealed record TraceLap(string Label, string Color, IReadOnlyList<TelemetrySample> Samples);

/// <summary>One of the numbers beside a graph; its text is empty where the number can't exist (P0).</summary>
public sealed record TraceMark(double Value, string Text);

/// <summary>A cell of a graph's right column: a line's colour, its name and its value at the cursor.</summary>
/// <param name="Tip">The name in full, where the cell has a short one.</param>
public sealed record TraceValue(string Text, string Name, IBrush Swatch, string Tip = "");

/// <summary>
/// A place in a graph's right column: it stays while the cursor moves and only what it shows changes, so the page doesn't
/// build the column's controls anew at every step of the pointer.
/// </summary>
public sealed partial class TraceSlot(TraceValue shown) : ObservableObject
{
    [ObservableProperty] public partial TraceValue Shown { get; set; } = shown;
}

/// <summary>A line of a graph as its right column reads it.</summary>
/// <param name="Fixed">What its cell always says, for one that isn't drawn (the lap the others are measured from).</param>
public sealed record TraceLine(string Name, string Color, double[] X, double[] Y, string Tip = "", string? Fixed = null);

/// <summary>What the graphs of a lap are marked with: its corners (faint bands) and sectors (thin lines).</summary>
public sealed record TraceMarks(IReadOnlyList<LapCorner> Corners, IReadOnlyList<LapSector> Sectors)
{
    public static TraceMarks None { get; } = new([], []);
}

/// <summary>One graph of the lap page: its name and unit, its numbers, its plot, and its lines' values at the cursor.</summary>
public sealed class TraceRow
{
    /// <summary>The numbers on the left are three as a rule: the values stand level with them.</summary>
    private const int LeastCells = 3;

    private readonly TraceLine[] _lines;
    private readonly IBrush[] _swatches;
    private readonly Func<double, string> _format;

    /// <param name="marks">From the top down.</param>
    /// <param name="hint">Says why the graph is empty.</param>
    public TraceRow(string name, string unit, ChartModel chart, IReadOnlyList<TraceMark> marks, IReadOnlyList<TraceLine> lines, Func<double, string> format, string hint = "")
    {
        (Name, Unit, Chart, Marks, Hint, _format) = (name, unit, chart, marks, hint, format);
        _lines = [.. lines.Select(Lookup)];
        _swatches = [.. lines.Select(l => new ImmutableSolidColorBrush(Color.Parse(l.Color)))];
        Values = [.. Enumerable.Range(0, Math.Max(LeastCells, lines.Count)).Select(i => new TraceSlot(Read(i, null)))];
    }

    public string Name { get; }

    public string Unit { get; }

    public ChartModel Chart { get; }

    public IReadOnlyList<TraceMark> Marks { get; }

    public string Hint { get; }

    public IReadOnlyList<TraceSlot> Values { get; }

    /// <summary>Shows the lines' values at <paramref name="x"/>; only their names when it is null.</summary>
    public void ReadAt(double? x)
    {
        for (var i = 0; i < _lines.Length; i++)
        {
            Values[i].Shown = Read(i, x);
        }
    }

    private TraceValue Read(int cell, double? x)
    {
        if (cell >= _lines.Length)
        {
            return new TraceValue("", "", Brushes.Transparent);
        }

        return new TraceValue(TextAt(cell, x), _lines[cell].Name, _swatches[cell], _lines[cell].Tip);
    }

    /// <summary>What a line's cell says at <paramref name="x"/>; empty when it is null.</summary>
    public string TextAt(int line, double? x) => _lines[line].Fixed ?? (x is not { } at ? "" : ValueAt(line, at) is { } value ? _format(value) : "—");

    /// <summary>A line's value at <paramref name="x"/>; null outside its lap.</summary>
    public double? ValueAt(int line, double x) => LapTrace.NearestIndex(_lines[line].X, x) is >= 0 and var i ? _lines[line].Y[i] : null;

    private static TraceLine Lookup(TraceLine line)
    {
        var (x, y) = LapTrace.FirstPass(line.X, line.Y);
        return line with { X = x, Y = y };
    }
}

/// <summary>The graphs of the lap page's chart tabs.</summary>
public static class TraceCatalog
{
    /// <summary>Every graph's height, so that they read as one table and the six driving ones fit a 900 px high window.</summary>
    public const double RowHeight = 84;

    public const string NoGap = "Pick a second lap to see the gap";

    private const string White = Palette.TextHiHex, Green = "#2EE88F", Red = Palette.DangerHex, Blue = "#4DB5FF", Amber = "#FFC23D", Purple = "#C77DFF";

    /// <summary>A time gap in seconds as DELTA writes it: "+0.123", "−0.456".</summary>
    public static string TimeGap(double seconds) => Signed("0.000")(seconds);

    /// <summary>The x range of every graph: lap A's own start and end.</summary>
    public static (double Left, double Right) FullRange(IReadOnlyList<TelemetrySample> lap, XAxisMode mode)
    {
        var trace = new LapTrace(lap);
        var (start, end) = mode == XAxisMode.Distance ? (trace.Start, trace.Length) : (0, LapAxis.LapTimes(lap).LastOrDefault());
        return (start, end > start ? end : start + 1);
    }

    /// <summary>Every chart tab's graphs of the picked laps. Those with several lines of their own show the first lap only.</summary>
    public static IReadOnlyList<(string Tab, IReadOnlyList<TraceRow> Rows)> Build(IReadOnlyList<TraceLap> laps, XAxisMode mode, TraceMarks marks)
    {
        var b = new Builder(laps, mode, marks);
        return
        [
            ("Driving",
            [
                b.TimeDelta(),
                b.Laps("Speed", "km/h", s => s.Speed, d => GraphScale.Fixed(80, 120, d.Min, d.Max), "0"),
                b.Laps("Throttle", "%", s => s.Throttle * 100, d => GraphScale.Fixed(0, 50, d.Min, d.Max), "0"),
                b.Laps("Brake", "%", s => s.Brake * 100, d => GraphScale.Fixed(0, 50, d.Min, d.Max), "0"),
                b.Laps("Gear", "", s => s.Gear, d => GraphScale.Fixed(0, 4, d.Min, d.Max), Gear, step: true),
                b.Laps("Steering", "%", s => s.Steer * 100, d => GraphScale.Fixed(-100, 100, d.Min, d.Max), "0", least: double.MinValue),
                b.Laps("RPM", "", s => s.Rpm, Fit(1000), "0"),
                b.Laps("Lateral", "g", s => s.GForceLat, Fit(1), "0.0", least: double.MinValue),
                b.Laps("Longitudinal", "g", s => s.GForceLon, Fit(1), "0.0", least: double.MinValue),
                b.Laps("Race position", "", s => s.Position, d => GraphScale.Fit(d.Min, d.Max, 1, whole: true), v => $"P{v:0}", least: 1, step: true, downwards: true),
            ]),
            ("Tyres",
            [
                b.Group("Surface temp", "°C", Fit(5), "0", Wheels(s => s.TyresSurfaceTempFl, s => s.TyresSurfaceTempFr, s => s.TyresSurfaceTempRl, s => s.TyresSurfaceTempRr)),
                b.Group("Inner temp", "°C", Fit(5), "0", Wheels(s => s.TyresInnerTempFl, s => s.TyresInnerTempFr, s => s.TyresInnerTempRl, s => s.TyresInnerTempRr)),
                b.Group("Wear", "%", Fit(1), "0.0", Wheels(s => s.TyreWearFl, s => s.TyreWearFr, s => s.TyreWearRl, s => s.TyreWearRr)),
                b.Group("Pressure", "psi", Fit(0.5), "0.0", Wheels(s => s.TyresPressureFl, s => s.TyresPressureFr, s => s.TyresPressureRl, s => s.TyresPressureRr)),
                b.Group("Brake temp", "°C", Fit(5), "0", Wheels(s => s.BrakesTempFl, s => s.BrakesTempFr, s => s.BrakesTempRl, s => s.BrakesTempRr)),
            ]),
            ("Energy",
            [
                b.Laps("Fuel", "kg", s => s.FuelInTank, Fit(0.1), "0.00"),
                b.Laps("ERS store", "MJ", s => s.ErsStoreEnergy / 1_000_000, Fit(0.1), "0.00"),
                b.BatteryDelta(),
                b.Group("ERS this lap", "MJ", Fit(0.1), "0.00", [("DEPL", "Deployed", Amber, s => s.ErsDeployed / 1_000_000), ("HARV", "Harvested", Green, s => s.ErsHarvestedMguk / 1_000_000)]),
                b.Laps("Deploy mode", "", s => s.ErsDeployMode, _ => GraphScale.Categories(4), v => DeployModes.Letter((int)v), step: true),
                b.Group("Power", "kW", Fit(50), "0", [("MGU-K", "", Blue, s => s.EnginePowerMguk / 1000), ("ICE", "", White, s => s.EnginePowerIce / 1000)]),
                b.Group("Overtake / aero", "", d => GraphScale.Categories(double.IsFinite(d.Max) ? Math.Max(2, (int)d.Max + 1) : 2), "0",
                    [("OVT", "Overtake", Red, s => s.OvertakeActive), ("AERO", "Aero mode", Blue, s => s.ActiveAeroMode)], step: true),
            ]),
            ("Health",
            [
                b.Group("Aero damage", "%", Fit(1), "0", [("FL", "Front left wing", Red, s => s.FrontLeftWingDamage), ("FR", "Front right wing", Amber, s => s.FrontRightWingDamage),
                    ("REAR", "Rear wing", White, s => s.RearWingDamage), ("FLOOR", "Floor", Purple, s => s.FloorDamage), ("POD", "Sidepod", Blue, s => s.SidepodDamage)]),
                b.Group("Power unit wear", "%", Fit(1), "0", [("ICE", "", Red, s => s.EngineIceWear), ("MGU-K", "", Amber, s => s.EngineMgukWear), ("MGU-H", "", White, s => s.EngineMguhWear),
                    ("ES", "", Green, s => s.EngineEsWear), ("GBOX", "Gearbox", Blue, s => s.GearBoxDamage)]),
                b.Laps("Engine temp", "°C", s => s.EngineTemp, Fit(5), "0"),
            ]),
        ];
    }

    private static Func<(double Min, double Max), GraphScale> Fit(double leastStep) => d => GraphScale.Fit(d.Min, d.Max, leastStep);

    private static string Gear(double gear) => gear switch { < 0 => "R", 0 => "N", _ => gear.ToString("0", CultureInfo.InvariantCulture) };

    private static (string, string, string, Func<TelemetrySample, double>)[] Wheels(Func<TelemetrySample, double> fl, Func<TelemetrySample, double> fr,
        Func<TelemetrySample, double> rl, Func<TelemetrySample, double> rr) => [("FL", "", Blue, fl), ("FR", "", Amber, fr), ("RL", "", Green, rl), ("RR", "", Purple, rr)];

    private static Func<double, string> Number(string format) => v =>
    {
        var text = Math.Abs(v).ToString(format, CultureInfo.InvariantCulture);
        return v < 0 && HasSize(text) ? "−" + text : text;
    };

    /// <summary>A number with its sign, "±" when it rounds to zero.</summary>
    private static Func<double, string> Signed(string format) => v =>
    {
        var text = Math.Abs(v).ToString(format, CultureInfo.InvariantCulture);
        return HasSize(text) ? (v > 0 ? "+" : "−") + text : "±" + text;
    };

    private static bool HasSize(string number) => number.Any(c => c is >= '1' and <= '9');

    /// <summary>The numbers of a scale as they are written, all with as many decimals as the step between them needs.</summary>
    private static Func<double, string> Written(GraphScale scale)
    {
        var step = scale.Marks.Count > 1 ? scale.Marks[1] - scale.Marks[0] : 1;
        var decimals = Enumerable.Range(0, 4).First(d => d == 3 || Math.Abs(step * Math.Pow(10, d) - Math.Round(step * Math.Pow(10, d))) < 1e-6);
        return Number("F" + decimals);
    }

    private sealed class Builder
    {
        private readonly IReadOnlyList<TraceLap> _laps;
        private readonly XAxisMode _mode;
        private readonly double[][] _x;
        private readonly LapTrace _trace;
        private readonly (double, double) _range;
        private readonly IReadOnlyList<(double, double)> _corners;
        private readonly IReadOnlyList<ChartMarker> _sectorEnds;

        public Builder(IReadOnlyList<TraceLap> laps, XAxisMode mode, TraceMarks marks)
        {
            (_laps, _mode) = (laps, mode);
            var first = laps[0].Samples;
            _x = [.. laps.Select((l, i) => i == 0 ? LapAxis.X(first, mode) : LapAxis.ReferenceX(first, l.Samples, mode))];
            _range = FullRange(first, mode);
            _trace = new LapTrace(first);
            _corners = [.. marks.Corners.Select(c => (At(c.Start), At(c.End)))];
            _sectorEnds = [.. marks.Sectors.Where(s => s.Number < 3).Select(s => new ChartMarker(At(s.End), Palette.LineStrongHex))];
        }

        private double At(double metres) => _mode == XAxisMode.LapTime ? _trace.TimeAt(metres) : metres;

        public TraceRow Laps(string name, string unit, Func<TelemetrySample, double> value, Func<(double Min, double Max), GraphScale> scale, string format, double least = 0) =>
            Row(name, unit, LapLines(value), scale, Number(format), null, least);

        /// <summary>A line per lap. What isn't written as a number is written the same way beside the graph.</summary>
        public TraceRow Laps(string name, string unit, Func<TelemetrySample, double> value, Func<(double Min, double Max), GraphScale> scale, Func<double, string> format,
            double least = 0, bool step = false, bool downwards = false) =>
            Row(name, unit, LapLines(value), scale, format, format, least, step, downwards);

        private IReadOnlyList<TraceLine> LapLines(Func<TelemetrySample, double> value) =>
            [.. _laps.Select((l, i) => new TraceLine(l.Label, l.Color, _x[i], [.. l.Samples.Select(value)]))];

        /// <summary>Several lines of the first lap: those of four laps in one graph would be hard to read.</summary>
        public TraceRow Group(string name, string unit, Func<(double Min, double Max), GraphScale> scale, string format,
            IReadOnlyList<(string Name, string Tip, string Color, Func<TelemetrySample, double> Value)> lines, bool step = false) =>
            Row(name, unit, [.. lines.Select(l => new TraceLine(l.Name, l.Color, _x[0], [.. _laps[0].Samples.Select(l.Value)], l.Tip))], scale, Number(format), null, step: step);

        /// <summary>The time gap to the first lap along the lap: above 0 is slower.</summary>
        public TraceRow TimeDelta() => Gap("Delta", "s", ChartCatalog.TimeDelta, "0.000");

        /// <summary>The battery's level against the first lap's at the same place: above 0 is more charge.</summary>
        public TraceRow BatteryDelta() => Gap("Battery delta", "MJ", ChartCatalog.BatteryDelta, "0.00");

        private TraceRow Gap(string name, string unit, Func<IReadOnlyList<TelemetrySample>, IReadOnlyList<TelemetrySample>, (double[] X, double[] Y)?> gap, string format)
        {
            var lines = new List<TraceLine> { new(_laps[0].Label, _laps[0].Color, [], [], Fixed: "REF") };
            foreach (var lap in _laps.Skip(1))
            {
                var (x, y) = gap(lap.Samples, _laps[0].Samples) ?? ([], []);
                lines.Add(new TraceLine(lap.Label, lap.Color, _mode == XAxisMode.LapTime ? [.. x.Select(_trace.TimeAt)] : x, y));
            }

            return Row(name, unit, lines, d => GraphScale.Fit(d.Min, d.Max, 0.1, withZero: true), Signed(format), null, double.MinValue, zeroLine: true, hint: _laps.Count == 1 ? NoGap : "");
        }

        /// <param name="mark">How the numbers beside the graph are written; null = with the decimals they need.</param>
        /// <param name="least">The least the quantity can be: a number below it isn't written.</param>
        /// <param name="downwards">The low numbers are at the top.</param>
        private TraceRow Row(string name, string unit, IReadOnlyList<TraceLine> lines, Func<(double Min, double Max), GraphScale> scale, Func<double, string> format, Func<double, string>? mark,
            double least = 0, bool step = false, bool downwards = false, bool zeroLine = false, string hint = "")
        {
            var values = lines.SelectMany(l => l.Y).Where(double.IsFinite).ToList();
            var numbers = scale(values.Count == 0 ? (double.NaN, double.NaN) : (values.Min(), values.Max()));
            mark ??= Written(numbers);
            List<TraceMark> marks = [.. numbers.Marks.Select(v => new TraceMark(v, v < least ? "" : mark(v)))];
            if (!downwards)
            {
                marks.Reverse();
            }

            // The first lap is drawn last, over the others.
            List<ChartSeries> series = [.. lines.Reverse().Select(l => new ChartSeries(l.Name, l.Color, l.X, l.Y, step))];
            var chart = new ChartModel(name, series, LapAxis.Label(_mode), XIsTime: _mode == XAxisMode.LapTime, Markers: _sectorEnds, ZeroLine: zeroLine,
                YRange: downwards ? (numbers.High, numbers.Low) : (numbers.Low, numbers.High), XRange: _range, Bands: _corners,
                GridLines: [.. marks.Where(m => m.Text.Length > 0).Select(m => m.Value)]);
            return new TraceRow(name, unit, chart, marks, lines, format, hint);
        }
    }
}
