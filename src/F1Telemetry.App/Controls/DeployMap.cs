using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Layout;
using F1Telemetry.Core.Models;
using F1Telemetry.Core.Tracks;

namespace F1Telemetry.App.Controls;

/// <summary>
/// An energy page's map: a circuit laid flat with the deploy modes along it, planned or as driven, wider for more power, and a tag
/// where each stretch that deploys starts. Pointing at one or at a recharging stretch dims the others and shows its details (the child, whose
/// data is the <see cref="StretchViewModel"/>) beside it; a click keeps them until the next click elsewhere.
/// Wheel zooms around the cursor, drag pans, double click shows all of it again. Lines keep their width at any zoom.
/// </summary>
public sealed class DeployMap : Decorator
{
    public static readonly StyledProperty<TrackOutline?> OutlineProperty = AvaloniaProperty.Register<DeployMap, TrackOutline?>(nameof(Outline));

    public static readonly StyledProperty<IReadOnlyList<TelemetrySample>?> LineProperty =
        AvaloniaProperty.Register<DeployMap, IReadOnlyList<TelemetrySample>?>(nameof(Line));

    public static readonly StyledProperty<IReadOnlyList<StretchViewModel>?> StretchesProperty =
        AvaloniaProperty.Register<DeployMap, IReadOnlyList<StretchViewModel>?>(nameof(Stretches));

    /// <summary>A mode's width on the map, None to Overtake, px.</summary>
    public static readonly IReadOnlyList<double> Widths = [3, 7, 9, 11];

    private const double Band = 16;
    private const double SideRoom = 100, TopRoom = 48; // for the tags
    private const double Reach = 14;                   // how near a stretch is pointed at
    private const double ClickSlop = 4;
    private const double Dimmed = 0.25;
    private const double Sample = 6.25;                // m between the drawn points
    private const double TagHeight = 24, TagLetter = 22, TagPad = 7, TagGap = 16, TagEdge = 4;

    private static readonly IBrush Ground = Palette.Panel;
    private static readonly IPen BandPen = new Pen(Palette.Divider, Band, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen[] ModePens = [.. Widths.Select((width, mode) =>
        (IPen)new Pen(mode == DeployModes.None ? Palette.DeployNoneLine : Palette.DeployMode(mode), width, lineJoin: PenLineJoin.Round))];
    private static readonly IPen RechargePen = new Pen(Palette.Faster, 5, lineJoin: PenLineJoin.Round);
    private static readonly IPen StartPen = new Pen(Palette.Brand, 4);
    private static readonly IPen DotPen = new Pen(Palette.OnColor, 2);
    private static readonly IPen TagPen = new Pen(Palette.LineStrong, 1);
    private static readonly Typeface TagFace = new(new FontFamily("avares://F1Telemetry/Assets/Fonts#JetBrains Mono"), FontStyle.Normal, FontWeight.Bold);

    private Drawing? _drawing;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragStart;
    private Point _pressedAt;
    private bool _moved;
    private bool _pinned;

    static DeployMap()
    {
        ClipToBoundsProperty.OverrideDefaultValue<DeployMap>(true);
        ChildProperty.Changed.AddClassHandler<DeployMap>((map, _) => map.ShowChild());
        OutlineProperty.Changed.AddClassHandler<DeployMap>((map, _) => map.Reset());
        LineProperty.Changed.AddClassHandler<DeployMap>((map, _) => map.Renew());
        StretchesProperty.Changed.AddClassHandler<DeployMap>((map, _) => map.Renew());
    }

    public TrackOutline? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }

    /// <summary>The lap's line, a point every <see cref="LapProfile.Step"/> m from the start line.</summary>
    public IReadOnlyList<TelemetrySample>? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }

    public IReadOnlyList<StretchViewModel>? Stretches { get => GetValue(StretchesProperty); set => SetValue(StretchesProperty, value); }

    /// <summary>The stretch whose details are on show.</summary>
    public StretchViewModel? Shown { get; private set; }

    /// <summary>Where the zones' tags are, in the zones' order; a zone out of view has none.</summary>
    public IReadOnlyList<Rect> TagRects => [.. Drawn().Tags.Select(t => t.Rect)];

    /// <summary>Where the details are; empty while there are none.</summary>
    public Rect PopupRect { get; private set; }

    /// <summary>The points of a stretch as drawn.</summary>
    public IReadOnlyList<Point> PointsOf(StretchViewModel stretch) => Drawn().Paths.TryGetValue(stretch, out var path) ? path : [];

    /// <summary>Shows the details of <paramref name="stretch"/>; null hides them.</summary>
    public void Show(StretchViewModel? stretch)
    {
        if (Shown == stretch)
        {
            return;
        }

        Shown = stretch;
        ShowChild();
        InvalidateVisual();
    }

    private void ShowChild()
    {
        if (Child is { } child)
        {
            child.IsHitTestVisible = false;
            child.DataContext = Shown;
            child.IsVisible = Shown is not null;
        }

        InvalidateArrange();
    }

    /// <summary>Another track: all of it is shown.</summary>
    private void Reset()
    {
        (_zoom, _pan) = (1, default);
        Renew();
    }

    private void Renew()
    {
        _pinned = false;
        Show(null);
        Redraw();
    }

    private void Redraw()
    {
        _drawing = null;
        InvalidateArrange();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(Size.Infinity);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not { } child)
        {
            return finalSize;
        }

        if (Shown is not { } shown || !Drawn(finalSize).Paths.TryGetValue(shown, out var path) || path.Count == 0)
        {
            PopupRect = default;
            child.Arrange(default);
            return finalSize;
        }

        var size = child.DesiredSize;
        List<(double X, double Y)> avoid = [.. path.Select(p => (p.X, p.Y))];
        if (Drawn(finalSize).Tags.FirstOrDefault(t => t.Stretch == shown) is { } own)
        {
            avoid.AddRange(new[] { own.Rect.TopLeft, own.Rect.TopRight, own.Rect.Center, own.Rect.BottomLeft, own.Rect.BottomRight }.Select(p => (p.X, p.Y)));
        }

        var middle = path[path.Count / 2];
        var (x, y) = PopupPlacer.Place(size.Width, size.Height, finalSize.Width, finalSize.Height, avoid, (middle.X, middle.Y));
        PopupRect = new Rect(new Point(x, y), size);
        child.Arrange(PopupRect);
        return finalSize;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Redraw();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Ground, new Rect(Bounds.Size));
        var drawing = Drawn();
        if (drawing.Lap.Count < 2)
        {
            return;
        }

        context.DrawGeometry(null, BandPen, Shape(drawing.Lap, closed: true));
        if (drawing.Tarmac is { } tarmac)
        {
            context.DrawGeometry(Palette.Divider, null, tarmac); // its true width, once zoomed in that far
        }

        context.DrawGeometry(null, ModePens[DeployModes.None], Shape(drawing.Lap, closed: true));
        foreach (var (stretch, first, then) in drawing.Zones)
        {
            using (context.PushOpacity(OpacityOf(stretch)))
            {
                context.DrawGeometry(null, ModePens[Math.Clamp(stretch.Stretch.Mode, 0, 3)], Shape(first, closed: false));
                if (then.Count > 1 && stretch.Stretch.Then is { } mode and not DeployModes.None)
                {
                    context.DrawGeometry(null, ModePens[Math.Clamp(mode, 0, 3)], Shape(then, closed: false));
                }
            }
        }

        if (Shown is { Deploys: false } recharge)
        {
            context.DrawGeometry(null, RechargePen, Shape(drawing.Paths[recharge], closed: false));
        }

        context.DrawLine(StartPen, drawing.Start.From, drawing.Start.To);
        foreach (var tag in drawing.Tags)
        {
            using (context.PushOpacity(OpacityOf(tag.Stretch)))
            {
                DrawTag(context, tag);
            }
        }
    }

    private double OpacityOf(StretchViewModel stretch) => Shown is null || Shown == stretch ? 1 : Dimmed;

    private static void DrawTag(DrawingContext context, MapTag tag)
    {
        if (tag.IsFar)
        {
            context.DrawLine(TagPen, tag.At, Nearest(tag.Rect, tag.At));
        }

        context.DrawEllipse(Palette.TextHi, DotPen, tag.At, 4.5, 4.5);
        var (rect, stretch) = (tag.Rect, tag.Stretch);
        context.DrawRectangle(Palette.OnColor, TagPen, rect.Deflate(0.5));
        context.FillRectangle(stretch.Fill, rect.WithWidth(TagLetter));
        var letter = Text(stretch.Letter, 13, stretch.Foreground);
        context.DrawText(letter, new Point(rect.X + (TagLetter - letter.Width) / 2, rect.Center.Y - letter.Height / 2));
        var text = Text(stretch.Tag, 12, Palette.TextHi);
        context.DrawText(text, new Point(rect.X + TagLetter + TagPad, rect.Center.Y - text.Height / 2));
    }

    private static FormattedText Text(string text, double size, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TagFace, size, brush);

    private static Point Nearest(Rect rect, Point to) => new(Math.Clamp(to.X, rect.X, rect.Right), Math.Clamp(to.Y, rect.Y, rect.Bottom));

    private static StreamGeometry Shape(IReadOnlyList<Point> points, bool closed)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(points[0], false);
        foreach (var p in points.Skip(1))
        {
            g.LineTo(p);
        }

        g.EndFigure(closed);
        return geometry;
    }

    private Drawing Drawn(Size? size = null) => _drawing ??= Draw(size ?? Bounds.Size);

    private Drawing Draw(Size size)
    {
        if (Line is not { Count: > 3 } line || size.Width < 1 || size.Height < 1)
        {
            return Drawing.Empty;
        }

        // Turned as the track is in the page's header, then fitted with room for the tags round it.
        List<TrackPoint> points = [.. line.Select(s => new TrackPoint(s.WorldPosX, s.WorldPosZ))];
        var angle = FlatTurn.Angle(Outline?.Centerline ?? points);
        points = [.. points.Select(p => FlatTurn.Turn(p, angle))];
        var (minX, maxX, minZ, maxZ) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Z), points.Max(p => p.Z));
        var scale = Math.Min(Math.Max(40, size.Width - 2 * SideRoom) / Math.Max(1, maxX - minX), Math.Max(40, size.Height - 2 * TopRoom) / Math.Max(1, maxZ - minZ)) * _zoom;
        var middle = new TrackPoint((minX + maxX) / 2, (minZ + maxZ) / 2);
        Point Map(TrackPoint p) => new((p.X - middle.X) * scale + size.Width / 2 * _zoom + _pan.X, (p.Z - middle.Z) * scale + size.Height / 2 * _zoom + _pan.Y);

        var step = (line[^1].LapDistance - line[0].LapDistance) / (line.Count - 1);
        var lap = step * (line.Count - 1);
        if (step <= 0)
        {
            return Drawing.Empty;
        }

        Point At(double d) => Map(Curve(points, (d % lap + lap) % lap / step));
        List<Point> Path(double from, double to)
        {
            var path = new List<Point>();
            for (var d = from; d < to; d += Sample)
            {
                path.Add(At(d));
            }

            path.Add(At(to));
            return path;
        }

        var stretches = Stretches ?? [];
        var zones = stretches.Where(s => s.Deploys).ToList();
        var ahead = At(Sample) - At(0);
        var side = Unit(new Vector(-ahead.Y, ahead.X)) * 13;
        var whole = Path(0, lap - Sample);
        return new Drawing(
            whole,
            Outline is { } outline ? Tarmac(outline, p => Map(FlatTurn.Turn(p, angle))) : null,
            (At(0) - side, At(0) + side),
            [.. zones.Select(z => (z, Path(z.Stretch.From, z.Stretch.SwitchAt ?? z.Stretch.To), z.Stretch.SwitchAt is { } at ? Path(at, z.Stretch.To) : []))],
            PlaceTags(size, zones, At, whole),
            stretches.ToDictionary(s => s, s => (IReadOnlyList<Point>)Path(s.Stretch.From, s.Stretch.To)));
    }

    /// <summary>The line at boundary <paramref name="at"/> and a part, on a smooth curve through the points (Catmull–Rom).</summary>
    private static TrackPoint Curve(List<TrackPoint> points, double at)
    {
        var i = Math.Min((int)at, points.Count - 1);
        var t = at - i;
        TrackPoint P(int k) => points[(k + points.Count) % points.Count];
        var (a, b, c, d) = (P(i - 1), P(i), P(i + 1), P(i + 2));
        double On(double p0, double p1, double p2, double p3) =>
            0.5 * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
        return new TrackPoint(On(a.X, b.X, c.X, d.X), On(a.Z, b.Z, c.Z, d.Z));
    }

    private static StreamGeometry Tarmac(TrackOutline outline, Func<TrackPoint, Point> map)
    {
        // One closed ring there and back, as the lap page's map fills it.
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(map(outline.Left[0]), true);
        foreach (var p in outline.Left.Skip(1).Append(outline.Left[0]).Append(outline.Right[0]).Concat(outline.Right.Reverse()))
        {
            g.LineTo(map(p));
        }

        g.EndFigure(true);
        return geometry;
    }

    /// <summary>
    /// A tag beside the start of each zone in view: straight out from the circuit where it is free, otherwise turned or
    /// further off, on the map and never on another tag.
    /// </summary>
    private static List<MapTag> PlaceTags(Size size, List<StretchViewModel> zones, Func<double, Point> at, List<Point> lap)
    {
        var tags = new List<MapTag>();
        var middle = new Point((lap.Min(p => p.X) + lap.Max(p => p.X)) / 2, (lap.Min(p => p.Y) + lap.Max(p => p.Y)) / 2);
        var area = new Rect(size).Deflate(TagEdge);
        var starts = zones.Select(z => at(z.Stretch.From)).ToList();
        foreach (var (zone, start) in zones.Zip(starts))
        {
            if (!area.Contains(start))
            {
                continue;
            }

            var along = at(zone.Stretch.From + 24) - at(zone.Stretch.From - 24);
            var outward = Unit(new Vector(-along.Y, along.X));
            if (Vector.Dot(outward, start - middle) < 0)
            {
                outward = -outward;
            }

            var box = new Size(Math.Ceiling(TagLetter + 2 * TagPad + Text(zone.Tag, 12, Palette.TextHi).Width), TagHeight);
            (double Cost, Rect Rect, double Gap)? best = null;
            for (var turn = 0; turn < 24; turn++)
            {
                var (sin, cos) = Math.SinCos(turn * Math.PI / 12);
                var way = new Vector(outward.X * cos - outward.Y * sin, outward.X * sin + outward.Y * cos);
                foreach (var gap in new[] { TagGap, 30, 50, 75, 105 })
                {
                    // Far enough out that the whole tag clears the line whichever way it lies.
                    var centre = start + way * (gap + Math.Abs(way.X) * box.Width / 2 + Math.Abs(way.Y) * box.Height / 2);
                    var x = Math.Clamp(centre.X - box.Width / 2, area.X, Math.Max(area.X, area.Right - box.Width));
                    var y = Math.Clamp(centre.Y - box.Height / 2, area.Y, Math.Max(area.Y, area.Bottom - box.Height));
                    var rect = new Rect(new Point(x, y), box);
                    var clear = rect.Inflate(9);
                    var cost = 100_000.0 * tags.Count(t => t.Rect.Inflate(4).Intersects(rect))
                               + 200 * starts.Count(clear.Contains) + 12 * lap.Count(clear.Contains)
                               + (gap - TagGap) * 2 + 60 * (1 - cos);
                    if (best is null || cost < best.Value.Cost)
                    {
                        best = (cost, rect, gap);
                    }
                }
            }

            if (best is { Cost: < 100_000 } placed)
            {
                tags.Add(new MapTag(zone, placed.Rect, start, placed.Gap > TagGap));
            }
        }

        return tags;
    }

    private static Vector Unit(Vector v) => v.Length > 1e-6 ? v / v.Length : new Vector(0, -1);

    /// <summary>The stretch under the pointer: by its tag, or the nearest within <see cref="Reach"/> px.</summary>
    private StretchViewModel? StretchAt(Point at)
    {
        var drawing = Drawn();
        if (drawing.Tags.FirstOrDefault(t => t.Rect.Contains(at)) is { } tag)
        {
            return tag.Stretch;
        }

        var (nearest, distance) = ((StretchViewModel?)null, Reach);
        foreach (var (stretch, path) in drawing.Paths)
        {
            for (var i = 1; i < path.Count; i++)
            {
                var d = Distance(at, path[i - 1], path[i]);
                if (d < distance)
                {
                    (nearest, distance) = (stretch, d);
                }
            }
        }

        return nearest;
    }

    private static double Distance(Point p, Point a, Point b)
    {
        Vector ab = b - a, ap = p - a;
        var t = ab.SquaredLength > 0 ? Math.Clamp(Vector.Dot(ap, ab) / ab.SquaredLength, 0, 1) : 0;
        return (ap - ab * t).Length;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var zoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.2 : 1 / 1.2), 0.5, 60);
        var cursor = (Vector)e.GetPosition(this);
        _pan = cursor - (cursor - _pan) * (zoom / _zoom);
        _zoom = zoom;
        Redraw();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _dragStart = null;
            Reset();
            return;
        }

        _pressedAt = e.GetPosition(this);
        _dragStart = _pressedAt - _pan;
        _moved = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_dragStart is { } start)
        {
            _moved |= ((Vector)(at - _pressedAt)).Length >= ClickSlop;
            if (_moved)
            {
                _pan = at - start;
                Redraw();
            }
        }
        else if (!_pinned)
        {
            Show(StretchAt(at));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_dragStart is not null && !_moved)
        {
            var stretch = StretchAt(e.GetPosition(this));
            _pinned = stretch is not null;
            Show(stretch);
        }

        _dragStart = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_pinned)
        {
            Show(null);
        }
    }

    private sealed record MapTag(StretchViewModel Stretch, Rect Rect, Point At, bool IsFar);

    /// <summary>Everything as it lies on the screen at one size and zoom.</summary>
    private sealed record Drawing(IReadOnlyList<Point> Lap, Geometry? Tarmac, (Point From, Point To) Start,
        IReadOnlyList<(StretchViewModel Stretch, IReadOnlyList<Point> First, IReadOnlyList<Point> Then)> Zones,
        IReadOnlyList<MapTag> Tags, IReadOnlyDictionary<StretchViewModel, IReadOnlyList<Point>> Paths)
    {
        public static Drawing Empty { get; } = new([], null, default, [], [], new Dictionary<StretchViewModel, IReadOnlyList<Point>>());
    }
}
