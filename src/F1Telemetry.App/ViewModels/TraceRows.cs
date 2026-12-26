using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

/// <summary>One line of a row's value column: whose value (<paramref name="Name"/>), the value, and what follows it (a difference).</summary>
/// <param name="Swatch">The colour of the line it belongs to; null = none.</param>
public sealed record TraceValue(string Text, IBrush Brush, string Name = "", IBrush? Swatch = null, string Extra = "");

/// <summary>
/// A place in a row's value column: it stays while the cursor moves and only what it shows changes, so the page doesn't
/// build the column's controls anew at every step of the pointer.
/// </summary>
public sealed partial class TraceSlot(TraceValue shown) : ObservableObject
{
    [ObservableProperty] public partial TraceValue Shown { get; set; } = shown;
}

/// <summary>A line of a row as the value column reads it.</summary>
public sealed record TraceLine(string Name, string Color, double[] X, double[] Y);

/// <summary>What the rows of a lap are marked with: its corners (faint bands) and sectors (thin lines).</summary>
public sealed record TraceMarks(IReadOnlyList<LapCorner> Corners, IReadOnlyList<LapSector> Sectors)
{
    public static TraceMarks None { get; } = new([], []);
}

/// <summary>One row of the lap page: its name and unit, its plot, and the values of its lines at the cursor.</summary>
public sealed partial class TraceRow : ObservableObject
{
    private readonly TraceLine[] _lines;
    private readonly TraceLine? _reference;
    private readonly Func<double, string> _format;
    private readonly Func<double, IBrush>? _colour;
    private readonly Func<double, string>? _difference;
    private readonly (string Lap, string Reference) _labels;

    /// <param name="lines">Lap A's lines.</param>
    /// <param name="reference">Lap B's line, on a row with one line.</param>
    /// <param name="colour">For a row that is itself a comparison (a delta): one value, in this colour.</param>
    /// <param name="difference">How A − B is written; null where it says nothing (a mode, say).</param>
    public TraceRow(string name, string unit, double height, ChartModel chart, IReadOnlyList<TraceLine> lines, TraceLine? reference,
        Func<double, string> format, (string Lap, string Reference) labels, Func<double, IBrush>? colour = null, Func<double, string>? difference = null)
    {
        (Name, Unit, Height, Chart) = (name, unit, height, chart);
        _lines = [.. lines.Select(Lookup)];
        _reference = reference is null ? null : Lookup(reference);
        (_format, _labels, _colour, _difference) = (format, labels, colour, difference);
        Values = [];
        ReadAt(null);
    }

    public string Name { get; }

    public string Unit { get; }

    public double Height { get; }

    public ChartModel Chart { get; }

    [ObservableProperty] public partial IReadOnlyList<TraceSlot> Values { get; set; }

    /// <summary>Shows the lines' values at <paramref name="x"/>, or what the lines are when it is null.</summary>
    public void ReadAt(double? x)
    {
        var values = Read(x);
        if (Values.Count != values.Count)
        {
            Values = [.. values.Select(v => new TraceSlot(v))];
            return;
        }

        for (var i = 0; i < values.Count; i++)
        {
            Values[i].Shown = values[i];
        }
    }

    private IReadOnlyList<TraceValue> Read(double? x) => _colour is not null ? [ReadDelta(x)]
        : _lines.Length == 1 ? ReadLaps(x)
        : [.. _lines.Select(l => new TraceValue(x is null ? "" : Text(l, x.Value), Palette.TextHi, l.Name, Swatch(l.Color)))];

    private TraceValue ReadDelta(double? x)
    {
        if (x is null)
        {
            return new TraceValue($"{_labels.Lap} − {_labels.Reference}", Palette.TextMid);
        }

        return At(_lines[0], x.Value) is { } value ? new TraceValue(_format(value), _colour!(value)) : new TraceValue("—", Palette.TextMid);
    }

    private IReadOnlyList<TraceValue> ReadLaps(double? x)
    {
        var line = _lines[0];
        var lap = new TraceValue(x is null ? _labels.Lap : Text(line, x.Value), Palette.TextHi, "A", Swatch(line.Color));
        if (_reference is null)
        {
            return [lap];
        }

        if (x is null)
        {
            return [lap, new TraceValue(_labels.Reference, Palette.TextMid, "B", Palette.TextLo)];
        }

        var difference = _difference is not null && At(line, x.Value) is { } a && At(_reference, x.Value) is { } b ? Signed(a - b, _difference) : "";
        return [lap, new TraceValue(Text(_reference, x.Value), Palette.TextMid, "B", Palette.TextLo, difference)];
    }

    private string Text(TraceLine line, double x) => At(line, x) is { } value ? _format(value) : "—";

    private static double? At(TraceLine line, double x) => LapTrace.NearestIndex(line.X, x) is >= 0 and var i ? line.Y[i] : null;

    /// <summary>A number with its sign, "±" when it rounds to zero.</summary>
    public static string Signed(double value, Func<double, string> format)
    {
        var size = format(Math.Abs(value));
        return size.Any(c => c is >= '1' and <= '9') ? (value > 0 ? "+" : "−") + size : "±" + size;
    }

    private static TraceLine Lookup(TraceLine line)
    {
        var (x, y) = LapTrace.FirstPass(line.X, line.Y);
        return line with { X = x, Y = y };
    }

    private static IBrush Swatch(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
}

/// <summary>The rows of the lap page's chart tabs.</summary>
public static class TraceCatalog
{
    private const string White = Palette.TextHiHex, Green = "#2EE88F", Red = Palette.DangerHex, Blue = "#4DB5FF", Amber = "#FFC23D", Purple = "#C77DFF";
    private const double GroupHeight = 110;

    /// <summary>The x range of every row: lap A's own start and end.</summary>
    public static (double Left, double Right) FullRange(IReadOnlyList<TelemetrySample> lap, XAxisMode mode)
    {
        var trace = new LapTrace(lap);
        var (start, end) = mode == XAxisMode.Distance ? (trace.Start, trace.Length) : (0, LapAxis.LapTimes(lap).LastOrDefault());
        return (start, end > start ? end : start + 1);
    }

    /// <summary>Every chart tab's rows for a lap, compared with <paramref name="reference"/> where a row has a single line.</summary>
    /// <param name="lapLabel">"L2"; the reference's names its recording too when that is another one ("L1 #4").</param>
    public static IReadOnlyList<(string Tab, IReadOnlyList<TraceRow> Rows)> Build(IReadOnlyList<TelemetrySample> lap,
        IReadOnlyList<TelemetrySample>? reference, string lapLabel, string referenceLabel, XAxisMode mode, TraceMarks marks)
    {
        var b = new Builder(lap, reference is { Count: > 0 } ? reference : null, (lapLabel, referenceLabel), mode, marks);
        return
        [
            ("Driving", Rows(
                b.TimeDelta(),
                b.Lap("Speed", "km/h", 170, White, s => s.Speed, "0"),
                b.Lap("Throttle", "%", 56, Green, s => s.Throttle * 100, "0", Percent, PercentTicks),
                b.Lap("Brake", "%", 56, Red, s => s.Brake * 100, "0", Percent, PercentTicks),
                b.Lap("Gear", "", 56, Blue, s => s.Gear, Gear, (-1.6, 8.6), [(0, "N"), (4, "4"), (8, "8")], step: true, difference: Number("0")),
                b.Lap("Steering", "%", 64, White, s => s.Steer * 100, "0", (-108, 108), [(-100, "−100"), (0, "0"), (100, "100")]),
                b.Lap("RPM", "", 84, Blue, s => s.Rpm, "0"),
                b.Lap("Lateral", "g", 84, Amber, s => s.GForceLat, "0.0"),
                b.Lap("Longitudinal", "g", 84, Blue, s => s.GForceLon, "0.0"),
                b.RacePosition())),
            ("Tyres", Rows(
                b.Group("Surface temp", "°C", "0", Wheels(s => s.TyresSurfaceTempFl, s => s.TyresSurfaceTempFr, s => s.TyresSurfaceTempRl, s => s.TyresSurfaceTempRr)),
                b.Group("Inner temp", "°C", "0", Wheels(s => s.TyresInnerTempFl, s => s.TyresInnerTempFr, s => s.TyresInnerTempRl, s => s.TyresInnerTempRr)),
                b.Group("Wear", "%", "0.0", Wheels(s => s.TyreWearFl, s => s.TyreWearFr, s => s.TyreWearRl, s => s.TyreWearRr)),
                b.Group("Pressure", "psi", "0.0", Wheels(s => s.TyresPressureFl, s => s.TyresPressureFr, s => s.TyresPressureRl, s => s.TyresPressureRr)),
                b.Group("Brake temp", "°C", "0", Wheels(s => s.BrakesTempFl, s => s.BrakesTempFr, s => s.BrakesTempRl, s => s.BrakesTempRr)))),
            ("Energy", Rows(
                b.Lap("Fuel", "kg", GroupHeight, Blue, s => s.FuelInTank, "0.00"),
                b.Lap("ERS store", "MJ", GroupHeight, Amber, s => s.ErsStoreEnergy / 1_000_000, "0.00"),
                b.BatteryDelta(),
                b.Group("ERS this lap", "MJ", "0.00", [("Deployed", Amber, s => s.ErsDeployed / 1_000_000), ("Harvested", Green, s => s.ErsHarvestedMguk / 1_000_000)]),
                b.Lap("Deploy mode", "", GroupHeight, Palette.DeployModeHex[3], s => s.ErsDeployMode, v => DeployModes.Letter((int)v), (-0.3, 3.3),
                    [.. Enumerable.Range(0, 4).Select(m => ((double)m, DeployModes.Letter(m)))], step: true),
                b.Group("Power", "kW", "0", [("MGU-K", Blue, s => s.EnginePowerMguk / 1000), ("ICE", White, s => s.EnginePowerIce / 1000)]),
                b.Group("Overtake / aero", "", "0", [("Overtake", Red, s => s.OvertakeActive), ("Aero mode", Blue, s => s.ActiveAeroMode)], step: true))),
            ("Health", Rows(
                b.Group("Aero damage", "%", "0", [("FL wing", Red, s => s.FrontLeftWingDamage), ("FR wing", Amber, s => s.FrontRightWingDamage), ("Rear wing", White, s => s.RearWingDamage), ("Floor", Purple, s => s.FloorDamage), ("Sidepod", Blue, s => s.SidepodDamage)]),
                b.Group("Power unit wear", "%", "0", [("ICE", Red, s => s.EngineIceWear), ("MGU-K", Amber, s => s.EngineMgukWear), ("MGU-H", White, s => s.EngineMguhWear), ("ES", Green, s => s.EngineEsWear), ("Gearbox", Blue, s => s.GearBoxDamage)]),
                b.Lap("Engine temp", "°C", GroupHeight, Amber, s => s.EngineTemp, "0"))),
        ];
    }

    // 0–100 with room at both ends, so full throttle isn't cut by the row's edge.
    private static readonly (double, double) Percent = (-4, 104);
    private static readonly (double, string)[] PercentTicks = [(0, "0"), (50, "50"), (100, "100")];

    private static string Gear(double gear) => gear switch { < 0 => "R", 0 => "N", _ => gear.ToString("0", CultureInfo.InvariantCulture) };

    private static IReadOnlyList<TraceRow> Rows(params TraceRow?[] rows) => [.. rows.OfType<TraceRow>()];

    private static (string, string, Func<TelemetrySample, double>)[] Wheels(Func<TelemetrySample, double> fl, Func<TelemetrySample, double> fr,
        Func<TelemetrySample, double> rl, Func<TelemetrySample, double> rr) => [("FL", Blue, fl), ("FR", Amber, fr), ("RL", Green, rl), ("RR", Purple, rr)];

    private static Func<double, string> Number(string format) => v =>
    {
        var text = Math.Abs(v).ToString(format, CultureInfo.InvariantCulture);
        return v < 0 && text.Any(c => c is >= '1' and <= '9') ? "−" + text : text;
    };

    private sealed class Builder
    {
        private readonly IReadOnlyList<TelemetrySample> _lap;
        private readonly IReadOnlyList<TelemetrySample>? _reference;
        private readonly (string Lap, string Reference) _labels;
        private readonly XAxisMode _mode;
        private readonly double[] _x;
        private readonly double[] _referenceX;
        private readonly (double, double) _range;
        private readonly IReadOnlyList<(double, double)> _corners;
        private readonly IReadOnlyList<ChartMarker> _sectorEnds;

        public Builder(IReadOnlyList<TelemetrySample> lap, IReadOnlyList<TelemetrySample>? reference, (string, string) labels, XAxisMode mode, TraceMarks marks)
        {
            (_lap, _reference, _labels, _mode) = (lap, reference, labels, mode);
            _x = LapAxis.X(lap, mode);
            _referenceX = reference is null ? [] : LapAxis.ReferenceX(lap, reference, mode);
            _range = FullRange(lap, mode);
            var trace = new LapTrace(lap);
            double At(double metres) => mode == XAxisMode.LapTime ? trace.TimeAt(metres) : metres;
            _corners = [.. marks.Corners.Select(c => (At(c.Start), At(c.End)))];
            _sectorEnds = [.. marks.Sectors.Where(s => s.Number < 3).Select(s => new ChartMarker(At(s.End), Palette.LineStrongHex))];
        }

        public TraceRow Lap(string name, string unit, double height, string color, Func<TelemetrySample, double> value, string format,
            (double, double)? range = null, IReadOnlyList<(double, string)>? ticks = null) =>
            Lap(name, unit, height, color, value, Number(format), range, ticks, difference: Number(format));

        /// <summary>One line, over lap B's in dashed grey.</summary>
        public TraceRow Lap(string name, string unit, double height, string color, Func<TelemetrySample, double> value, Func<double, string> format,
            (double, double)? range = null, IReadOnlyList<(double, string)>? ticks = null, bool step = false, Func<double, string>? difference = null)
        {
            var line = new TraceLine(name, color, _x, [.. _lap.Select(value)]);
            var other = _reference is null ? null : new TraceLine(name, color, _referenceX, [.. _reference.Select(value)]);
            var series = new List<ChartSeries>();
            if (other is not null)
            {
                series.Add(new ChartSeries(name, color, other.X, other.Y, step, IsReference: true));
            }

            series.Add(new ChartSeries(name, color, line.X, line.Y, step));
            return new TraceRow(name, unit, height, Chart(name, series, range ?? Fit(series), ticks), [line], other, format, _labels, difference: difference);
        }

        /// <summary>Several lines of lap A only: eight lines in one row would be hard to read.</summary>
        public TraceRow Group(string name, string unit, string format, IReadOnlyList<(string Name, string Color, Func<TelemetrySample, double> Value)> lines, bool step = false)
        {
            List<TraceLine> traces = [.. lines.Select(l => new TraceLine(l.Name, l.Color, _x, [.. _lap.Select(l.Value)]))];
            List<ChartSeries> series = [.. traces.Select(l => new ChartSeries(l.Name, l.Color, l.X, l.Y, step))];
            return new TraceRow(name, unit, GroupHeight, Chart(name, series, Fit(series)), traces, null, Number(format), _labels);
        }

        public TraceRow RacePosition()
        {
            const string Name = "Race position";
            var line = new TraceLine(Name, White, _x, [.. _lap.Select(s => (double)s.Position)]);
            var (best, worst) = line.Y.Length == 0 ? (1, 1) : (line.Y.Min(), line.Y.Max());
            List<(double, string)> ticks = [(best, $"P{best:0}")];
            if (worst > best)
            {
                ticks.Add((worst, $"P{worst:0}"));
            }

            var room = Math.Max(0.5, (worst - best) * 0.12);
            return new TraceRow(Name, "", 56, Chart(Name, [new ChartSeries(Name, White, line.X, line.Y, Step: true)], (worst + room, best - room), ticks),
                [line], null, v => $"P{v:0}", _labels);
        }

        /// <summary>The time gap to lap B along the lap: amber above 0 (behind), green below (ahead).</summary>
        public TraceRow? TimeDelta()
        {
            if (ChartCatalog.TimeDelta(_lap, _reference, _mode) is not { } delta)
            {
                return null;
            }

            List<ChartSeries> series = [.. LapTrace.DeltaRuns(delta.X, delta.Y)
                .Select(r => new ChartSeries("Delta", r.Behind ? Amber : Green, r.X, r.Y, MarkerSize: 0, FillToZero: true))];
            // Room on both sides of zero, so "behind" and "ahead" both have a place off the line.
            var (low, high) = Fit(series, withZero: true);
            (low, high) = (Math.Min(low, -high * 0.35), Math.Max(high, -low * 0.35));
            var chart = Chart("Delta", series, (low, high)) with { ZeroLine = true, TopNote = "behind", BottomNote = "ahead" };
            return new TraceRow("Delta", "s", 84, chart, [new TraceLine("Delta", Amber, delta.X, delta.Y)], null,
                v => Signed(v, "0.000"), _labels, v => v > 0 ? Palette.Slower : Palette.Faster);
        }

        /// <summary>Battery level minus lap B's at the same place: above 0 = more charge.</summary>
        public TraceRow? BatteryDelta()
        {
            if (ChartCatalog.BatteryDelta(_lap, _reference, _mode) is not { } delta)
            {
                return null;
            }

            List<ChartSeries> series = [new ChartSeries("Battery delta", Blue, delta.X, delta.Y)];
            return new TraceRow("Battery delta", "MJ", GroupHeight, Chart("Battery delta", series, Fit(series, withZero: true)) with { ZeroLine = true },
                [new TraceLine("Battery delta", Blue, delta.X, delta.Y)], null, v => Signed(v, "0.00"), _labels, _ => Palette.TextHi);
        }

        private static string Signed(double value, string format) => TraceRow.Signed(value, Number(format));

        private ChartModel Chart(string name, IReadOnlyList<ChartSeries> series, (double, double) range, IReadOnlyList<(double, string)>? ticks = null) =>
            new(name, series, LapAxis.Label(_mode), XIsTime: _mode == XAxisMode.LapTime, Markers: _sectorEnds, YRange: range,
                XRange: _range, Bands: _corners, YTicks: ticks);

        /// <summary>The value axis around the data, with a little room at both ends.</summary>
        private static (double, double) Fit(IReadOnlyList<ChartSeries> series, bool withZero = false)
        {
            var values = series.SelectMany(s => s.Y).Where(double.IsFinite).Concat(withZero ? [0] : Array.Empty<double>()).ToList();
            if (values.Count == 0)
            {
                return (0, 1);
            }

            var (low, high) = (values.Min(), values.Max());
            var room = high - low > 1e-6 ? (high - low) * 0.08 : Math.Max(0.5, Math.Abs(high) * 0.05);
            return (low - room, high + room);
        }
    }
}
