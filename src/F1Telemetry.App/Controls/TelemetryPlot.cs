using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Localization;
using ScottPlot;
using ScottPlot.Avalonia;

namespace F1Telemetry.App.Controls;

/// <summary>
/// Binds a <see cref="ChartModel"/> to a ScottPlot surface (Skia rendered, handles 10k+ points smoothly), styled
/// like the pages: the title in Oswald capitals with the legend beside it, JetBrains Mono ticks, hairline axes, 2 px traces,
/// a dashed grey reference lap, stints and their plates leaning like the titles.
/// </summary>
/// <remarks>
/// ScottPlot draws on Avalonia's render thread, holding <see cref="Plot.Sync"/>: change the plot only under that lock, and
/// don't touch a control from ScottPlot's render events (an exception there stops the whole window from being drawn).
/// </remarks>
public sealed class TelemetryPlot : ContentControl
{
    public static readonly StyledProperty<ChartModel?> ModelProperty =
        AvaloniaProperty.Register<TelemetryPlot, ChartModel?>(nameof(Model));

    /// <summary>
    /// Synchronised zoom and cursor: set on a container, every chart inside shares its x range and cursor line
    /// (see <see cref="ChartSync"/>). Charts without one zoom on their own and show no cursor.
    /// </summary>
    public static readonly AttachedProperty<ChartSync?> SyncProperty =
        AvaloniaProperty.RegisterAttached<TelemetryPlot, Control, ChartSync?>("Sync", inherits: true);

    public static ChartSync? GetSync(Control control) => control.GetValue(SyncProperty);

    public static void SetSync(Control control, ChartSync? value) => control.SetValue(SyncProperty, value);

    /// <summary>
    /// A row in a stack of traces (the lap page): only the plot and a few value ticks. The name, the values at the cursor
    /// and the x axis are the page's, so there is no title, legend, readout or x axis here.
    /// </summary>
    public static readonly StyledProperty<bool> CompactProperty =
        AvaloniaProperty.Register<TelemetryPlot, bool>(nameof(Compact));

    /// <summary>Room for the value ticks left of a compact chart's data, in pixels; its data ends at the right edge.</summary>
    public const double CompactAxisWidth = 44;

    private const string DataFont = "JetBrains Mono";
    /// <summary>The letters in compound rings and plates; every other label in the plot is in the data font.</summary>
    private const string DisplayFont = "Oswald";
    private static readonly Color Bg0 = Color.FromHex(ViewModels.Palette.Bg0Hex);
    private static readonly Color Panel = Color.FromHex(ViewModels.Palette.PanelHex);
    private static readonly Color Divider = Color.FromHex(ViewModels.Palette.DividerHex);
    private static readonly Color Line = Color.FromHex(ViewModels.Palette.LineHex);
    private static readonly Color TextHi = Color.FromHex(ViewModels.Palette.TextHiHex);
    private static readonly Color TextMid = Color.FromHex(ViewModels.Palette.TextMidHex);
    private static readonly Color TextLo = Color.FromHex(ViewModels.Palette.TextLoHex);

    // The room around the data of a chart that isn't compact: the same for all, so charts above each other line up.
    private const double AxisWidth = 64, RightRoom = 16, AxisHeight = 48, TopRoom = 8;

    private readonly AvaPlot _plot = new();
    private readonly Avalonia.Controls.TextBlock _title = new() { Classes = { "h2", "raw" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Avalonia.Controls.TextBlock _detail = new() { Classes = { "label", "raw" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly WrapPanel _legend = new() { ItemSpacing = 16, LineSpacing = 4, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private readonly DockPanel _header;
    private ChartModel? _model;
    private ChartSync? _sync;
    private readonly CursorLayer _cursor;
    private Point? _doublePress;

    /// <summary>A compact chart scrolled out of its page's view.</summary>
    private bool _isOutOfSight;

    /// <summary>Its lap or the shared range changed while it was out of sight.</summary>
    private bool _isOutOfDate;

    /// <summary>The whole x range of the data: a shared range is clamped to it.</summary>
    private (double Left, double Right) _full;

    /// <summary>The x range in view.</summary>
    private (double Left, double Right) _view;

    static TelemetryPlot() => RegisterFonts();

    public TelemetryPlot()
    {
        // The legend beside the title, not in the plot: it hides no trace and takes no width from the laps.
        DockPanel.SetDock(_legend, Dock.Right);
        _header = new DockPanel
        {
            Margin = new Thickness(16, 12, 16, 4),
            HorizontalSpacing = 24,
            Children = { _legend, new StackPanel { Spacing = 2, Children = { _title, _detail } } },
        };
        DockPanel.SetDock(_header, Dock.Top);
        // The traces are drawn once and kept: a cursor moving over them redraws only itself.
        // The cache is on a border around the plot: on the plot itself, Avalonia 12.1 never redraws it after a zoom.
        _cursor = new CursorLayer(this);
        var traces = new Border { Child = _plot, CacheMode = new Avalonia.Media.BitmapCache() };
        Content = new DockPanel { Children = { _header, new Avalonia.Controls.Panel { Children = { traces, _cursor } } } };
        MinHeight = 200;
        ApplyStyle(_plot.Plot);
        _plot.Plot.HideLegend();
        _plot.UserInputProcessor.DoubleLeftClickBenchmark(false);

        EffectiveViewportChanged += OnViewportChanged;

        // Tunnel so this runs before ScottPlot sees the wheel.
        AddHandler(PointerWheelChangedEvent, OnPreviewPointerWheel, RoutingStrategies.Tunnel);

        AddHandler(PointerMovedEvent, OnPointerMovedOverPlot, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerExitedEvent, (_, _) => _sync?.SetCursor(this, null), RoutingStrategies.Direct, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, e) => _doublePress = Compact && e.ClickCount == 2 ? e.GetPosition(this) : null, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnPointerReleasedOverPlot, RoutingStrategies.Bubble, handledEventsToo: true);

        // Bubbling, so ScottPlot has already zoomed or panned.
        AddHandler(PointerWheelChangedEvent, (_, _) => ShareView(), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => ShareView(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// A double-click on a compact chart shows the whole lap: on release, after ScottPlot is done with the press (moving
    /// a pixel in between would pan back to where the press began).
    /// </summary>
    private void OnPointerReleasedOverPlot(object? sender, PointerReleasedEventArgs e)
    {
        ShareView();
        if (_doublePress is { } press && Point.Distance(press, e.GetPosition(this)) < 5)
        {
            _sync?.ShowAll();
        }

        _doublePress = null;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(GetSync(this));
    }

    private void Attach(ChartSync? sync)
    {
        if (ReferenceEquals(sync, _sync))
        {
            return;
        }

        if (_sync is { } old)
        {
            old.XRangeChanged -= OnSharedRangeChanged;
            old.CursorChanged -= OnSharedCursorChanged;
        }

        _sync = sync;
        if (sync is not null)
        {
            sync.XRangeChanged += OnSharedRangeChanged;
            sync.CursorChanged += OnSharedCursorChanged;
            if (_model is not null)
            {
                Rebuild(_model); // the shared layout and range
            }
        }
    }

    /// <summary>
    /// After each input ScottPlot has handled: when it zoomed or panned this chart, the others follow. Done here and not in
    /// ScottPlot's AxisLimitsChanged, which is raised while drawing, on the render thread.
    /// </summary>
    private void ShareView()
    {
        if (_model is null)
        {
            return;
        }

        (double Left, double Right) view;
        lock (_plot.Plot.Sync)
        {
            var limits = _plot.Plot.Axes.GetLimits();
            if (limits.Left == _view.Left && limits.Right == _view.Right)
            {
                return;
            }

            // A pan past an end of the data stops there, as wide as it was.
            var width = Math.Min(limits.Right - limits.Left, _full.Right - _full.Left);
            var left = Math.Clamp(limits.Left, _full.Left, Math.Max(_full.Left, _full.Right - width));
            view = (left, left + width);
            _plot.Plot.Axes.SetLimitsX(view.Left, view.Right);
        }

        _view = view;
        _cursor.InvalidateVisual();
        _sync?.SetXRange(this, view.Left, view.Right);
    }

    private void OnSharedRangeChanged(object? source)
    {
        if (ReferenceEquals(source, this) || _model is null || _sync is null)
        {
            return;
        }

        if (_isOutOfSight)
        {
            _isOutOfDate = true;
            return;
        }

        _view = _sync.XRange is { } range ? Clamp(range) : _full;
        lock (_plot.Plot.Sync)
        {
            _plot.Plot.Axes.SetLimitsX(_view.Left, _view.Right);
        }

        _plot.Refresh();
        _cursor.InvalidateVisual();
    }

    /// <summary>A row scrolled out of sight isn't kept up to date, so a zoom costs only the rows that show; it catches up when it comes back.</summary>
    private void OnViewportChanged(object? sender, Avalonia.Layout.EffectiveViewportChangedEventArgs e)
    {
        _isOutOfSight = Compact && Bounds.Height > 0 && !e.EffectiveViewport.Intersects(new Rect(Bounds.Size));
        if (_isOutOfDate && !_isOutOfSight)
        {
            _isOutOfDate = false;
            Rebuild(Model);
        }
    }

    /// <summary>A shared range inside this chart's data; the whole range when they don't overlap.</summary>
    private (double Left, double Right) Clamp((double Left, double Right) range)
    {
        var left = Math.Max(range.Left, _full.Left);
        var right = Math.Min(range.Right, _full.Right);
        return right > left ? (left, right) : _full;
    }

    private void OnPointerMovedOverPlot(object? sender, PointerEventArgs e)
    {
        ShareView();
        if (_sync is not { } sync || _model is null)
        {
            return;
        }

        var position = e.GetPosition(_plot);
        var data = DataArea(_plot.Bounds.Size);
        sync.SetCursor(this, data.Width > 0 && data.Contains(position)
            ? _view.Left + (position.X - data.Left) / data.Width * (_view.Right - _view.Left)
            : null);
    }

    private void OnSharedCursorChanged(object? source) => _cursor.InvalidateVisual();

    /// <summary>Where the data is drawn in a plot of <paramref name="size"/>: the fixed layout <see cref="Rebuild"/> gives it.</summary>
    private Rect DataArea(Size size)
    {
        var room = Compact ? new Thickness(CompactAxisWidth, 0, 0, 0) : new Thickness(AxisWidth, TopRoom, RightRoom, AxisHeight);
        return new Rect(room.Left, room.Top, Math.Max(0, size.Width - room.Left - room.Right), Math.Max(0, size.Height - room.Top - room.Bottom));
    }

    /// <summary>Each named series' value at <paramref name="x"/> (its nearest point), one per line.</summary>
    private static string Readout(ChartModel model, double x)
    {
        var lines = new List<string>();
        // On a lap axis only whole laps are values (a line may carry joining points between them, at a pit stop say).
        x = model.IntegerX ? Math.Round(x) : x;
        foreach (var series in model.Series.Where(s => s.InLegend && s.X.Length > 0))
        {
            var i = LapTrace.NearestIndex(series.X, x);
            if (i < 0 || (model.IntegerX && series.X[i] != x))
            {
                continue;
            }

            var y = series.Y[i];
            var value = model.YIsTime ? LapAxis.FormatTime(y)
                : model.IntegerY ? model.YPrefix + y.ToString("0")
                : Math.Abs(y) >= 100 ? y.ToString("0") : Math.Abs(y) >= 10 ? y.ToString("0.0") : y.ToString("0.00");
            lines.Add($"{Loc.T(series.Name)}  {value}");
        }

        return string.Join("\n", lines.Take(6));
    }

    /// <summary>
    /// Inside a scrollable page a plain wheel scrolls the page, so a stack of charts never traps the pointer;
    /// Ctrl + wheel zooms along the lap. Charts outside a scrollable page zoom with a plain wheel as before.
    /// </summary>
    private void OnPreviewPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        var scroller = this.FindAncestorOfType<ScrollViewer>();
        if (scroller is null || scroller.Extent.Height <= scroller.Viewport.Height)
        {
            return;
        }

        // 50 px per wheel notch, the same step ScrollViewer uses; Offset is clamped by the ScrollViewer.
        scroller.Offset = scroller.Offset.WithY(scroller.Offset.Y - e.Delta.Y * 50);
        e.Handled = true;
    }

    /// <summary>A timeline's text and badge room are sized in pixels: lay it out again once the chart's real width is known.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _legend.MaxWidth = Math.Max(240, e.NewSize.Width * 0.55);
        if (_model?.Timeline is { Count: > 0 } && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 30)
        {
            Rebuild(_model);
        }
    }

    public ChartModel? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <inheritdoc cref="CompactProperty"/>
    public bool Compact
    {
        get => GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty)
        {
            Rebuild(Model);
        }
        else if (change.Property == CompactProperty)
        {
            MinHeight = Compact ? 0 : 200;
            _header.IsVisible = !Compact;
            lock (_plot.Plot.Sync)
            {
                foreach (var panel in _plot.Plot.Axes.GetPanels().Where(p => p != _plot.Plot.Axes.Left))
                {
                    panel.IsVisible = !Compact;
                }

                _plot.Plot.Grid.IsVisible = !Compact;
                _plot.Plot.Axes.Left.FrameLineStyle.IsVisible = !Compact;
            }

            Rebuild(_model);
        }
        else if (change.Property == SyncProperty && this.IsAttachedToVisualTree())
        {
            Attach(GetSync(this));
        }
    }

    private void Rebuild(ChartModel? model)
    {
        if (_isOutOfSight)
        {
            _isOutOfDate = true;
            return;
        }

        lock (_plot.Plot.Sync)
        {
            Build(model);
        }

        _plot.Refresh();
        _cursor.InvalidateVisual();
    }

    private void Build(ChartModel? model)
    {
        var plot = _plot.Plot;
        plot.Clear();
        _model = model;
        if (model is null)
        {
            return;
        }

        ShowHeader(model);
        plot.Axes.Bottom.Label.Text = Loc.T(model.XLabel).ToUpperInvariant();
        plot.Axes.Bottom.Label.FontName = DataFont;
        plot.Axes.Bottom.Label.FontSize = 11;
        plot.Axes.Bottom.Label.Bold = false;
        plot.Axes.Bottom.Label.ForeColor = TextLo;

        foreach (var (x0, x1) in model.Bands ?? [])
        {
            var band = plot.Add.HorizontalSpan(x0, x1, TextLo.WithAlpha(0.13));
            band.LineStyle.IsVisible = false;
            band.LegendText = "";
        }

        if (Compact)
        {
            AddCompactTicks(plot, model);
        }

        foreach (var series in model.Series)
        {
            if (series.X.Length == 0)
            {
                continue;
            }

            var color = series.IsReference ? TextLo : Color.FromHex(series.Color);
            var dashed = series.IsReference || series.Line == ChartLine.Dashed;
            if (Compact && series.X.Length >= 3 && series is { MarkerSize: null, Line: not ChartLine.None })
            {
                plot.Add.Plottable(new ThinLine(series) { Color = color, Dashed = dashed });
                continue;
            }

            var scatter = plot.Add.Scatter(series.X, series.Y);
            scatter.Color = color;
            // A line of one or two points would be invisible or easy to miss.
            scatter.MarkerSize = series.MarkerSize ?? (series.X.Length < 3 ? 7 : 0);
            scatter.MarkerShape = series.OpenMarkers ? MarkerShape.OpenCircle : MarkerShape.FilledCircle;
            scatter.MarkerLineWidth = 2;
            scatter.LineWidth = series.IsReference ? 2 : series.Line == ChartLine.None ? 0 : Compact ? 2 : series.LineWidth;
            if (dashed)
            {
                scatter.LinePattern = LinePattern.Dashed;
            }

            if (series.FillToZero)
            {
                scatter.FillY = true;
                scatter.FillYValue = 0;
                scatter.FillYColor = scatter.Color.WithAlpha(0.25);
            }

            if (series.Step)
            {
                scatter.ConnectStyle = ConnectStyle.StepHorizontal;
            }

            if (series.EndLabel.Length > 0)
            {
                var label = AddLabel(plot, series.EndLabel, series.X[^1], series.Y[^1], DataFont, 12, TextHi);
                label.LabelAlignment = series.EndLabelBelow ? Alignment.UpperRight : Alignment.LowerRight;
                label.LabelOffsetY = series.EndLabelBelow ? 8 : -8;
            }
        }

        if (model.ZeroLine)
        {
            var zero = plot.Add.HorizontalLine(0, 1, TextLo, LinePattern.Dashed);
            zero.ExcludeFromLegend = true;
        }

        foreach (var marker in model.Markers ?? [])
        {
            var line = plot.Add.VerticalLine(marker.X, Compact ? 1 : 1.5f, Color.FromHex(marker.Color), Compact ? LinePattern.Solid : LinePattern.Dotted);
            line.ExcludeFromLegend = true;
        }

        AddNote(plot, model.TopNote, Alignment.UpperLeft);
        AddNote(plot, model.BottomNote, Alignment.LowerLeft);

        if (!Compact)
        {
            plot.Axes.Left.TickGenerator = model.YIsTime ? new TimeTickGenerator()
                : model.IntegerY ? new ScottPlot.TickGenerators.NumericAutomatic { IntegerTicksOnly = true, LabelFormatter = v => model.YPrefix + v.ToString("0") }
                : new ScottPlot.TickGenerators.NumericAutomatic();
        }

        plot.Axes.Bottom.TickGenerator = model.XIsTime
            ? new TimeTickGenerator()
            : new ScottPlot.TickGenerators.NumericAutomatic { IntegerTicksOnly = model.IntegerX };
        plot.Axes.AutoScale();

        // Mouse drag / wheel only pans and zooms along the lap-distance axis; the value axis stays fixed,
        // and the view can't leave the recorded distance range.
        var limits = plot.Axes.GetLimits();
        var (bottom, top) = model.YRange is { } fixedY ? (fixedY.Min, fixedY.Max)
            : model.InvertY ? (limits.Top, limits.Bottom) : (limits.Bottom, limits.Top);
        if (!model.InvertY && model.Series.Any(s => s.EndLabel.Length > 0))
        {
            // Labels sit above or below a line's last point: keep them inside the plot.
            var span = top - bottom;
            (bottom, top) = (bottom - span * 0.06, top + span * 0.08);
        }

        var withData = model.Series.Where(s => s.X.Length > 0).ToList();
        var (left, right) = withData.Count > 0 ? (withData.Min(s => s.X.Min()), withData.Max(s => s.X.Max())) : (limits.Left, limits.Right);
        IReadOnlyList<ChartTimelineRow> timeline = model.InvertY ? [] : model.Timeline ?? [];
        var segments = timeline.SelectMany(r => r.Segments).ToList();
        if (segments.Count > 0)
        {
            left = Math.Min(left, segments.Min(s => s.X0));
            right = Math.Max(right, segments.Max(s => s.X1));
            if (timeline.Max(r => r.Label.Length) is > 0 and var chars)
            {
                // Room for the badges at the start of each row, in pixels (a share of the axis clips them on a narrow
                // chart): widen the axis by r px of a w px wide data area, r / (w − r) of its span.
                var room = 16 + 10.0 * chars;
                left -= (right - left) * room / (DataWidth - room);
            }

            right += (right - left) * 6 / DataWidth; // the last bar leans past its end
        }

        if (right <= left)
        {
            right = left + 1;
        }

        if (model.XRange is { } whole)
        {
            (left, right) = whole;
        }

        if (segments.Count > 0)
        {
            // No x ticks under the badges, left of the first stint.
            plot.Axes.Bottom.TickGenerator = new FromTickGenerator(plot.Axes.Bottom.TickGenerator, segments.Min(s => s.X0));
            bottom = AddTimeline(plot, timeline, bottom, top, left, right, model.TimelineRow);
        }

        // Every chart has the same data area, whatever its tick labels, so cursor lines and x ticks line up down the page.
        plot.Layout.Fixed(Compact
            ? new PixelPadding(left: (float)CompactAxisWidth, right: 0, bottom: 0, top: 0)
            : new PixelPadding(left: (float)AxisWidth, right: (float)RightRoom, bottom: (float)AxisHeight, top: (float)TopRoom));

        _full = (left, right);
        _view = _sync?.XRange is { } shared ? Clamp(shared) : _full;
        plot.Axes.SetLimits(_view.Left, _view.Right, bottom, top);
        plot.Axes.Rules.Clear();
        plot.Axes.Rules.Add(new ScottPlot.AxisRules.LockedVertical(plot.Axes.Left, bottom, top));
        plot.Axes.Rules.Add(new ScottPlot.AxisRules.MaximumBoundary(plot.Axes.Bottom, plot.Axes.Left,
            new AxisLimits(left, right, Math.Min(bottom, top), Math.Max(bottom, top))));
    }

    /// <summary>How wide the data is drawn, in pixels (a guess before the chart has a size).</summary>
    private double DataWidth => Math.Max(400, (Bounds.Width > 0 ? Bounds.Width : 1300) - AxisWidth - RightRoom);

    /// <summary>
    /// The title up to its first " · " large, the rest small under it, and a legend when there is more than one thing to
    /// tell apart. Translated here, whole: the parts have no translation of their own.
    /// </summary>
    private void ShowHeader(ChartModel model)
    {
        var title = Loc.T(model.Title).Split(" · ", 2);
        _title.Text = title[0];
        _detail.Text = title.Length > 1 ? title[1] : "";
        _detail.IsVisible = title.Length > 1;

        _legend.Children.Clear();
        foreach (var series in model.Series.Where(s => s.InLegend && s.X.Length > 0))
        {
            var shape = series.Line == ChartLine.None ? series.OpenMarkers ? LegendShape.Ring : LegendShape.Dot
                : series.IsReference || series.Line == ChartLine.Dashed ? LegendShape.Dashed : LegendShape.Solid;
            AddLegend(shape, series.IsReference ? ViewModels.Palette.TextLo : Avalonia.Media.Brush.Parse(series.Color), series.Name);
        }

        foreach (var marker in (model.Markers ?? []).Where(m => m.Label.Length > 0))
        {
            AddLegend(LegendShape.Place, Avalonia.Media.Brush.Parse(marker.Color), marker.Label);
        }

        _legend.IsVisible = _legend.Children.Count > 1;
        _legend.MaxWidth = Math.Max(240, (Bounds.Width > 0 ? Bounds.Width : 1300) * 0.55);

        void AddLegend(LegendShape shape, Avalonia.Media.IBrush brush, string name) => _legend.Children.Add(new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 7,
            Children =
            {
                new LegendSwatch(shape, brush) { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                new Avalonia.Controls.TextBlock { Classes = { "label", "strong" }, Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
            },
        });
    }

    /// <summary>A compact chart's few value ticks, with a grid line behind the data at each.</summary>
    private static void AddCompactTicks(Plot plot, ChartModel model)
    {
        var ticks = model.YTicks ?? (model.YRange is { } range ? RoundTicks(range.Min, range.Max) : []);
        foreach (var (y, _) in ticks)
        {
            plot.Add.HorizontalLine(y, 1, Divider).ExcludeFromLegend = true;
        }

        plot.Axes.Left.TickGenerator = new CompactTickGenerator(ticks);
        plot.Axes.Left.MajorTickStyle.Length = 0;
        plot.Axes.Left.TickLabelStyle.FontSize = 12;
    }

    /// <summary>At most three round values between two others.</summary>
    private static IReadOnlyList<(double Y, string Label)> RoundTicks(double low, double high)
    {
        var span = high - low;
        if (!(span > 0) || !double.IsFinite(span))
        {
            return [];
        }

        for (var power = (int)Math.Floor(Math.Log10(span)) - 1; ; power++)
        {
            foreach (var digit in new[] { 1, 2, 5 })
            {
                var step = digit * Math.Pow(10, power);
                var (first, last) = (Math.Ceiling(low / step), Math.Floor(high / step));
                if (last - first < 3)
                {
                    var format = "F" + Math.Max(0, -power);
                    return [.. Enumerable.Range(0, (int)(last - first) + 1).Select(i => (first + i) * step)
                        .Select(y => (y, y.ToString(format, System.Globalization.CultureInfo.InvariantCulture).Replace('-', '−')))];
                }
            }
        }
    }

    /// <summary>What values at the top or bottom of the plot mean, in small text inside it.</summary>
    private static void AddNote(Plot plot, string text, Alignment alignment)
    {
        if (text.Length == 0)
        {
            return;
        }

        var note = plot.Add.Annotation(Loc.T(text), alignment);
        note.LabelFontName = DataFont;
        note.LabelFontSize = 11;
        note.LabelFontColor = TextLo;
        note.LabelBackgroundColor = Colors.Transparent;
        note.LabelBorderColor = Colors.Transparent;
        note.LabelShadowColor = Colors.Transparent;
        note.OffsetX = 4;
        note.OffsetY = 0;
    }

    /// <summary>
    /// Draws a strategy timeline under the data on the same x axis: one row per entry, each stint a leaning bar in its
    /// compound colour (a tint, edged in it) with a compound ring, its text and its value (as far as they fit), a PIT chip between stints,
    /// and a dotted line from each chip up through the data so the stop can be read against the laps.
    /// Value ticks stop at the data. Returns the new bottom of the value axis.
    /// </summary>
    private double AddTimeline(Plot plot, IReadOnlyList<ChartTimelineRow> rows, double dataBottom, double dataTop, double left, double right, double rowShare)
    {
        var rowHeight = (dataTop - dataBottom) * rowShare;
        var divider = dataBottom - rowHeight * 0.3;
        var bottom = divider - rowHeight * rows.Count - rowHeight * 0.1;
        if (plot.Axes.Left.TickGenerator is TimeTickGenerator ticks)
        {
            ticks.Min = dataBottom;
        }
        else
        {
            plot.Axes.Left.TickGenerator = new FromTickGenerator(plot.Axes.Left.TickGenerator, dataBottom);
        }

        var rule = plot.Add.HorizontalLine(divider, 1, Line);
        rule.ExcludeFromLegend = true;

        // Pixels per x unit, to decide what text fits a stint.
        var pixelsPerUnit = DataWidth / (right - left);
        const double CharWidth = 7.5;

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var y1 = divider - rowHeight * (r + 0.15);
            var y0 = y1 - rowHeight * 0.75;
            var mid = (y0 + y1) / 2;
            var raceColor = Color.FromHex(row.Color);

            if (row.Label.Length > 0)
            {
                plot.Add.Plottable(new BarChip(left, mid, y1 - y0, 4, Loc.T(row.Label), 14, raceColor.Luminance < 0.48 ? TextHi : Panel, raceColor, null, centred: false));
            }

            for (var s = 0; s < row.Segments.Count; s++)
            {
                var segment = row.Segments[s];
                var edge = Color.FromHex(segment.Edge);
                plot.Add.Plottable(new StintBar(segment.X0, segment.X1, y0, y1, segment.Fill is { } fill ? Color.FromHex(fill) : edge.WithAlpha(0.2), edge));

                // Keep clear of the PIT chips that sit on the stint's ends (about 18 px into each side).
                var startInset = s > 0 ? 22.0 : 6.0;
                var endInset = s < row.Segments.Count - 1 ? 24.0 : 8.0;
                var room = (segment.X1 - segment.X0) * pixelsPerUnit - startInset - endInset;
                if (room < 20)
                {
                    continue; // too short for its ring: the bar alone says it
                }

                // A true circle (a padded text label comes out oval), like the compound badges on the pages.
                plot.Add.Plottable(new CompoundRing(segment.X0, mid, (float)startInset, segment.Badge, edge));

                var (text, value) = (Loc.T(segment.Text), Loc.T(segment.Value));
                var textWidth = text.Length * CharWidth;
                var valueWidth = value.Length * CharWidth;
                const double RingRoom = CompoundRing.Diameter + 8;
                if (room >= RingRoom + textWidth)
                {
                    plot.Add.Plottable(new BarText(segment.X0, mid, (float)(startInset + RingRoom), text, DataFont, TextHi, alignRight: false));
                }

                if (room >= RingRoom + textWidth + 16 + valueWidth)
                {
                    plot.Add.Plottable(new BarText(segment.X1, mid, (float)-endInset, value, DataFont, TextMid, alignRight: true));
                }
            }

            foreach (var pit in row.Pits)
            {
                // The proximity line: from the chip up through the data, behind the laps.
                var line = plot.Add.Line(pit, mid, pit, dataTop);
                line.LineColor = raceColor;
                line.LineWidth = 1;
                line.LinePattern = LinePattern.Dotted;
                line.LegendText = "";
                plot.MoveToBack(line);

                plot.Add.Plottable(new BarChip(pit, mid, y1 - y0, 0, Loc.T("PIT"), 11, TextHi, Bg0, raceColor, centred: true));
            }
        }

        return bottom;
    }

    private static ScottPlot.Plottables.Text AddLabel(Plot plot, string text, double x, double y, string font, float size, Color color)
    {
        var label = plot.Add.Text(Loc.T(text), x, y);
        label.LabelFontName = font;
        label.LabelFontSize = size;
        label.LabelBold = true;
        label.LabelFontColor = color;
        return label;
    }

    private static void ApplyStyle(Plot plot)
    {
        plot.FigureBackground.Color = Panel;
        plot.DataBackground.Color = Panel;
        plot.Axes.Color(TextLo);
        plot.Axes.FrameColor(Line);
        plot.Grid.MajorLineColor = Divider;
        plot.Grid.MajorLineWidth = 1;
        plot.Axes.Right.FrameLineStyle.IsVisible = false;
        plot.Axes.Top.FrameLineStyle.IsVisible = false;
        foreach (var axis in plot.Axes.GetAxes())
        {
            axis.TickLabelStyle.FontName = DataFont;
            axis.TickLabelStyle.FontSize = 12;
            axis.TickLabelStyle.Bold = false;
            axis.TickLabelStyle.ForeColor = TextLo;
            axis.MajorTickStyle.Color = Line;
            axis.MinorTickStyle.Length = 0;
        }
    }

    /// <summary>
    /// The shared cursor over the plot: a line and, unless the chart is compact, its x value on the axis and the series'
    /// values there. A layer of its own, so following the pointer never redraws the traces.
    /// </summary>
    private sealed class CursorLayer : Control
    {
        private static readonly Avalonia.Media.FontFamily Face = new("avares://F1Telemetry/Assets/Fonts#" + DataFont);
        private static readonly Avalonia.Media.IPen CursorPen = new Avalonia.Media.Immutable.ImmutablePen(Avalonia.Media.Color.Parse(ViewModels.Palette.TextMidHex).ToUInt32(), 1.5);
        private static readonly Avalonia.Media.IPen BoxPen = new Avalonia.Media.Immutable.ImmutablePen(Avalonia.Media.Color.Parse(ViewModels.Palette.LineHex).ToUInt32());
        private static readonly Avalonia.Media.IBrush BoxFill = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(ViewModels.Palette.Bg0Hex), 220 / 255.0);

        private readonly TelemetryPlot _chart;

        public CursorLayer(TelemetryPlot chart)
        {
            _chart = chart;
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        public override void Render(Avalonia.Media.DrawingContext context)
        {
            if (_chart._sync?.CursorX is not { } x || _chart._model is not { } model)
            {
                return;
            }

            var (full, view, data) = (_chart._full, _chart._view, _chart.DataArea(Bounds.Size));
            var at = model.IntegerX ? Math.Round(x) : x;
            if (x < full.Left || x > full.Right || data.Width <= 0)
            {
                return;
            }

            if (at >= view.Left && at <= view.Right)
            {
                var pixel = data.Left + (at - view.Left) / (view.Right - view.Left) * data.Width;
                context.DrawLine(CursorPen, new Point(pixel, data.Top), new Point(pixel, data.Bottom));
                if (!_chart.Compact)
                {
                    var label = Text(model.XIsTime ? LapAxis.FormatTime(x) : x.ToString(model.IntegerX ? "0" : "0.#"), ViewModels.Palette.Panel, Avalonia.Media.FontWeight.Bold);
                    var box = new Rect(pixel - label.Width / 2 - 5, data.Bottom, label.Width + 10, label.Height + 10);
                    context.DrawRectangle(ViewModels.Palette.TextMid, null, box);
                    context.DrawText(label, new Point(box.X + 5, box.Y + 5));
                }
            }

            if (!_chart.Compact && Readout(model, x) is { Length: > 0 } values)
            {
                var text = Text(values, ViewModels.Palette.TextHi);
                var box = new Rect(data.Left + 5, data.Top + 5, Math.Ceiling(text.Width) + 10, Math.Ceiling(text.Height) + 10);
                context.DrawRectangle(BoxFill, BoxPen, box);
                context.DrawText(text, new Point(box.X + 5, box.Y + 5));
            }
        }

        private static Avalonia.Media.FormattedText Text(string text, Avalonia.Media.IBrush brush, Avalonia.Media.FontWeight weight = Avalonia.Media.FontWeight.Medium) =>
            new(text, System.Globalization.CultureInfo.InvariantCulture, Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(Face, Avalonia.Media.FontStyle.Normal, weight), 12, brush);
    }

    /// <summary>Ticks for an axis in seconds, on clock-friendly steps (5 s, 30 s, 1 min, 5 min…) labelled m:ss.</summary>
    private sealed class TimeTickGenerator : ITickGenerator
    {
        public Tick[] Ticks { get; set; } = [];
        public int MaxTickCount { get; set; } = 1000;

        /// <summary>No ticks below <see cref="Min"/> or above <see cref="Max"/> (a timeline under the data has no values).</summary>
        public double Min { get; set; } = double.NegativeInfinity;

        public double Max { get; set; } = double.PositiveInfinity;

        public void Regenerate(CoordinateRange range, Edge edge, PixelLength size, Paint paint, LabelStyle labelStyle)
        {
            var span = range.Max - range.Min;
            if (!(span > 0) || double.IsInfinity(span))
            {
                Ticks = [];
                return;
            }

            // Roughly one label per 90 px keeps m:ss.t labels from colliding side by side; stacked, 40 px is enough.
            var maxTicks = Math.Max(2, size.Length / (edge is Edge.Left or Edge.Right ? 40 : 90));
            var step = LapAxis.TimeSteps.FirstOrDefault(s => span / s <= maxTicks, LapAxis.TimeSteps[^1]);
            var first = Math.Ceiling(Math.Max(range.Min, Min) / step);
            var ticks = new List<Tick>();
            for (var i = first; i * step <= Math.Min(range.Max, Max) && ticks.Count < MaxTickCount; i++)
            {
                var value = i * step;
                ticks.Add(Tick.Major(value, LapAxis.FormatTime(value)));
            }

            Ticks = [.. ticks];
        }
    }

    /// <summary>Fixed ticks, their labels kept inside a low chart: one at the very edge is moved in instead of cut off.</summary>
    private sealed class CompactTickGenerator(IReadOnlyList<(double Y, string Label)> ticks) : ITickGenerator
    {
        private const double HalfLabel = 8;

        public Tick[] Ticks { get; private set; } = [];

        public int MaxTickCount { get; set; } = 10;

        public void Regenerate(CoordinateRange range, Edge edge, PixelLength size, Paint paint, LabelStyle labelStyle)
        {
            var (low, high) = (Math.Min(range.Min, range.Max), Math.Max(range.Min, range.Max));
            var margin = Math.Min((high - low) / 2, size.Length > 0 ? (high - low) * HalfLabel / size.Length : 0);
            Ticks = [.. ticks.Select(t => Tick.Major(Math.Clamp(t.Y, low + margin, high - margin), t.Label))];
        }
    }

    /// <summary>Another generator's ticks from <paramref name="min"/> up (a timeline under the data has no values).</summary>
    /// <summary>
    /// A compound ring on a timeline bar: a circle of fixed pixel size with the compound letter centred in it, drawn
    /// <paramref name="offsetX"/> pixels right of a point on the data. Matches <see cref="CompoundBadge"/>.
    /// </summary>
    private sealed class CompoundRing(double x, double y, float offsetX, string letter, Color color) : IPlottable
    {
        public const float Diameter = 20;

        public bool IsVisible { get; set; } = true;

        public IAxes Axes { get; set; } = new Axes();

        public IEnumerable<LegendItem> LegendItems => [];

        public AxisLimits GetAxisLimits() => AxisLimits.NoLimits;

        public void Render(RenderPack rp)
        {
            var anchor = Axes.GetPixel(new Coordinates(x, y));
            var centre = new SkiaSharp.SKPoint(anchor.X + offsetX + Diameter / 2, anchor.Y);
            const float Stroke = 2;
            var radius = Diameter / 2 - Stroke / 2;
            using var fill = new SkiaSharp.SKPaint { Color = Bg0.ToSKColor(), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Fill };
            using var ring = new SkiaSharp.SKPaint { Color = color.ToSKColor(), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = Stroke };
            rp.Canvas.DrawCircle(centre, radius, fill);
            rp.Canvas.DrawCircle(centre, radius, ring);

            // Centred on the letter's own ink, not the font's line box (which leaves a capital high).
            using var font = new SkiaSharp.SKFont(Fonts.GetTypeface(DisplayFont, true, false), 11);
            font.MeasureText(letter, out var ink);
            using var paint = new SkiaSharp.SKPaint { Color = color.ToSKColor(), IsAntialias = true };
            rp.Canvas.DrawText(letter, centre.X - ink.MidX, centre.Y - ink.MidY, font, paint);
        }
    }

    /// <summary>A stint (or a run of one deploy mode) on the timeline: a bar leaning about its ends like the page titles.</summary>
    private sealed class StintBar(double x0, double x1, double y0, double y1, Color fill, Color edge) : IPlottable
    {
        public bool IsVisible { get; set; } = true;

        public IAxes Axes { get; set; } = new Axes();

        public IEnumerable<LegendItem> LegendItems => [];

        public AxisLimits GetAxisLimits() => AxisLimits.NoLimits;

        public void Render(RenderPack rp)
        {
            var (from, to) = (Axes.GetPixel(new Coordinates(x0, y1)), Axes.GetPixel(new Coordinates(x1, y0)));
            using var path = Leaning(new SkiaSharp.SKRect(from.X, Math.Min(from.Y, to.Y), to.X, Math.Max(from.Y, to.Y)));
            using var inside = new SkiaSharp.SKPaint { Color = fill.ToSKColor(), IsAntialias = true };
            using var outline = new SkiaSharp.SKPaint { Color = edge.ToSKColor(), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 1 };
            rp.Canvas.DrawPath(path, inside);
            rp.Canvas.DrawPath(path, outline);
        }
    }

    /// <summary>A box leaning to the right about its middle, as <see cref="SlantBorder"/> draws it.</summary>
    private static SkiaSharp.SKPath Leaning(SkiaSharp.SKRect box)
    {
        var shift = box.Height * (float)SlantBorder.Lean / 2;
        var path = new SkiaSharp.SKPath();
        path.AddPoly([new(box.Left + shift, box.Top), new(box.Right + shift, box.Top), new(box.Right - shift, box.Bottom), new(box.Left - shift, box.Bottom)]);
        return path;
    }

    /// <summary>
    /// A leaning plate with a word in it on the timeline (a race's letter, a PIT stop), the word's capitals centred in the
    /// chip and the chip centred on the bar: <paramref name="offsetX"/> pixels right of a point on the data, starting there
    /// or (<paramref name="centred"/>) centred on it. No taller than the bar it sits on, its text smaller there if need be.
    /// </summary>
    private sealed class BarChip(double x, double y, double barHeight, float offsetX, string text, float size, Color textColor, Color fill, Color? border, bool centred) : IPlottable
    {
        private const float Padding = 6, Stroke = 1.5f;

        public bool IsVisible { get; set; } = true;

        public IAxes Axes { get; set; } = new Axes();

        public IEnumerable<LegendItem> LegendItems => [];

        public AxisLimits GetAxisLimits() => AxisLimits.NoLimits;

        public void Render(RenderPack rp)
        {
            var anchor = Axes.GetPixel(new Coordinates(x, y));
            var bar = Math.Abs(Axes.GetPixel(new Coordinates(x, y + barHeight)).Y - anchor.Y);
            using var font = new SkiaSharp.SKFont(Fonts.GetTypeface(DisplayFont, true, false), Math.Min(size, bar * 0.72f)) { SkewX = -(float)SlantBorder.Lean };
            var capHeight = font.Metrics.CapHeight;
            var width = font.MeasureText(text) + 2 * Padding;
            var height = Math.Min(capHeight + 2 * Padding + 2, bar);
            var left = anchor.X + offsetX - (centred ? width / 2 : 0);
            var box = new SkiaSharp.SKRect(left, anchor.Y - height / 2, left + width, anchor.Y + height / 2);
            using var fillPaint = new SkiaSharp.SKPaint { Color = fill.ToSKColor(), IsAntialias = true };
            using var plate = Leaning(box);
            rp.Canvas.DrawPath(plate, fillPaint);
            if (border is { } edge)
            {
                using var borderPaint = new SkiaSharp.SKPaint { Color = edge.ToSKColor(), IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = Stroke };
                rp.Canvas.DrawPath(plate, borderPaint);
            }

            using var ink = new SkiaSharp.SKPaint { Color = textColor.ToSKColor(), IsAntialias = true };
            // Skewed about its baseline: half the lean back, so it sits in the middle of the plate.
            rp.Canvas.DrawText(text, left + Padding - capHeight * (float)SlantBorder.Lean / 2, anchor.Y + capHeight / 2, font, ink);
        }
    }

    /// <summary>
    /// A stint's text or value on its timeline bar, 12 px bold, its capitals centred on the bar (ScottPlot's middle
    /// alignment centres the font's line box, which leaves capitals about 3 px high): <paramref name="offsetX"/> pixels
    /// from a point on the data, starting there or (<paramref name="alignRight"/>) ending there.
    /// </summary>
    private sealed class BarText(double x, double y, float offsetX, string text, string fontName, Color color, bool alignRight) : IPlottable
    {
        public bool IsVisible { get; set; } = true;

        public IAxes Axes { get; set; } = new Axes();

        public IEnumerable<LegendItem> LegendItems => [];

        public AxisLimits GetAxisLimits() => AxisLimits.NoLimits;

        public void Render(RenderPack rp)
        {
            var anchor = Axes.GetPixel(new Coordinates(x, y));
            using var font = new SkiaSharp.SKFont(Fonts.GetTypeface(fontName, true, false), 12);
            using var paint = new SkiaSharp.SKPaint { Color = color.ToSKColor(), IsAntialias = true };
            var width = font.MeasureText(text);
            var left = anchor.X + offsetX - (alignRight ? width : 0);
            rp.Canvas.DrawText(text, left, anchor.Y + font.Metrics.CapHeight / 2, font, paint);
        }
    }

    private sealed class FromTickGenerator(ITickGenerator inner, double min) : ITickGenerator
    {
        public Tick[] Ticks => [.. inner.Ticks.Where(t => t.Position >= min - 1e-9)];

        public int MaxTickCount
        {
            get => inner.MaxTickCount;
            set => inner.MaxTickCount = value;
        }

        public void Regenerate(CoordinateRange range, Edge edge, PixelLength size, Paint paint, LabelStyle labelStyle) =>
            inner.Regenerate(range, edge, size, paint, labelStyle);
    }

    /// <summary>Skia can't read Avalonia's embedded resources, so the fonts ship as files next to the exe too.</summary>
    private static void RegisterFonts()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "fonts");
        void Add(string name, string file, bool bold)
        {
            var path = Path.Combine(dir, file);
            if (File.Exists(path))
            {
                Fonts.AddFontFile(name, path, bold, italic: false);
            }
        }

        Add(DataFont, "JetBrainsMono-Medium.ttf", bold: false);
        Add(DataFont, "JetBrainsMono-ExtraBold.ttf", bold: true);
        Add(DisplayFont, "Oswald-SemiBold.ttf", bold: false);
        Add(DisplayFont, "Oswald-Bold.ttf", bold: true);
    }
}
