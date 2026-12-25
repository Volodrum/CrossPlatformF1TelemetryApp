using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>A sector above the stretch of the x axis it covers, with its time and its delta to the compared lap.</summary>
public sealed record BandSector(double X0, double X1, string Label, string Time, Chip Delta);

/// <summary>A numbered corner on the x axis.</summary>
public sealed record BandCorner(double X0, double X1, int Number);

/// <summary>
/// Drawn above or below a stack of compact <see cref="TelemetryPlot"/>s on the same x axis: follows their shared zoom
/// (and cursor), and places x where they do.
/// </summary>
public abstract class LapRuler : Control
{
    public static readonly StyledProperty<ChartSync?> SyncProperty = AvaloniaProperty.Register<LapRuler, ChartSync?>(nameof(Sync));

    protected static readonly Typeface DataFace = new(new FontFamily("avares://F1Telemetry/Assets/Fonts#JetBrains Mono"), FontStyle.Normal, FontWeight.Bold);
    protected static readonly Typeface LabelFace = new(new FontFamily("avares://F1Telemetry/Assets/Fonts#Chakra Petch, avares://F1Telemetry/Assets/Fonts#IBM Plex Sans"), FontStyle.Normal, FontWeight.Bold);

    private ChartSync? _attached;

    static LapRuler() => ClipToBoundsProperty.OverrideDefaultValue<LapRuler>(true);

    public ChartSync? Sync
    {
        get => GetValue(SyncProperty);
        set => SetValue(SyncProperty, value);
    }

    /// <summary>Whether the control draws the cursor, so moving it needs a redraw.</summary>
    protected virtual bool FollowsCursor => false;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(Sync);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SyncProperty && this.IsAttachedToVisualTree())
        {
            Attach(Sync);
        }
    }

    private void Attach(ChartSync? sync)
    {
        if (_attached is { } old)
        {
            old.XRangeChanged -= Redraw;
            old.CursorChanged -= Redraw;
        }

        _attached = sync;
        if (sync is not null)
        {
            sync.XRangeChanged += Redraw;
            if (FollowsCursor)
            {
                sync.CursorChanged += Redraw;
            }
        }

        InvalidateVisual();
    }

    private void Redraw(object? source) => InvalidateVisual();

    /// <summary>What is in view, in x values; null before a lap is shown or without room to draw.</summary>
    protected (double Left, double Right)? InView =>
        Bounds.Width > TelemetryPlot.CompactAxisWidth && Sync?.View is { } view && view.Right > view.Left ? view : null;

    /// <summary>The pixel of an x value, the same as in the plots.</summary>
    protected double Pixel(double x, (double Left, double Right) view) =>
        TelemetryPlot.CompactAxisWidth + (x - view.Left) / (view.Right - view.Left) * (Bounds.Width - TelemetryPlot.CompactAxisWidth);

    protected static FormattedText Text(string text, Typeface face, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);

    /// <summary>Draws a text with its box centred on <paramref name="centreY"/>.</summary>
    protected static void Draw(DrawingContext context, FormattedText text, double left, double centreY) =>
        context.DrawText(text, new Point(left, centreY - text.Height / 2));
}

/// <summary>A lap's sectors, each above its stretch of track, and the numbers of its corners under them.</summary>
public sealed class LapBand : LapRuler
{
    public static readonly StyledProperty<IReadOnlyList<BandSector>?> SectorsProperty =
        AvaloniaProperty.Register<LapBand, IReadOnlyList<BandSector>?>(nameof(Sectors));

    public static readonly StyledProperty<IReadOnlyList<BandCorner>?> CornersProperty =
        AvaloniaProperty.Register<LapBand, IReadOnlyList<BandCorner>?>(nameof(Corners));

    private const double SectorHeight = 24;
    private const double CornerHeight = 18;

    static LapBand()
    {
        AffectsRender<LapBand>(SectorsProperty, CornersProperty);
        AffectsMeasure<LapBand>(SectorsProperty, CornersProperty);
    }

    public IReadOnlyList<BandSector>? Sectors
    {
        get => GetValue(SectorsProperty);
        set => SetValue(SectorsProperty, value);
    }

    public IReadOnlyList<BandCorner>? Corners
    {
        get => GetValue(CornersProperty);
        set => SetValue(CornersProperty, value);
    }

    private double SectorRoom => Sectors is { Count: > 0 } ? SectorHeight : 0;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, SectorRoom + (Corners is { Count: > 0 } ? CornerHeight : 0));

    public override void Render(DrawingContext context)
    {
        if (InView is not { } view)
        {
            return;
        }

        foreach (var sector in Sectors ?? [])
        {
            var left = Math.Max(Pixel(sector.X0, view), TelemetryPlot.CompactAxisWidth);
            var right = Math.Min(Pixel(sector.X1, view), Bounds.Width);
            if (right - left > 4)
            {
                DrawSector(context, sector, new Rect(left + 1, 0, right - left - 2, SectorHeight));
            }
        }

        DrawCorners(context, view);
    }

    private static void DrawSector(DrawingContext context, BandSector sector, Rect box)
    {
        context.DrawRectangle(Palette.Raised, null, box, 4, 4);
        List<FormattedText> parts = [Text(sector.Label, LabelFace, 13, Palette.TextMid), Text(sector.Time, DataFace, 13, Palette.TextHi)];
        if (sector.Delta != Chip.Empty)
        {
            // The chip's colour as text: a filled chip's own text colour is for its fill.
            var colour = sector.Delta.Text.StartsWith('▼') ? Palette.Faster : Palette.Slower;
            parts.Add(Text(sector.Delta.Text, DataFace, 13, colour));
        }

        const double Gap = 8;
        double Width() => parts.Sum(p => p.WidthIncludingTrailingWhitespace) + Gap * (parts.Count - 1);
        while (parts.Count > 0 && Width() > box.Width - 8)
        {
            parts.RemoveAt(parts.Count - 1); // the delta, then the time, then the label
        }

        var x = box.Center.X - Width() / 2;
        foreach (var part in parts)
        {
            Draw(context, part, x, box.Center.Y);
            x += part.WidthIncludingTrailingWhitespace + Gap;
        }
    }

    private void DrawCorners(DrawingContext context, (double Left, double Right) view)
    {
        // Labels that would touch are joined: "C1-2".
        var groups = new List<(int First, int Last, double X0, double X1)>();
        foreach (var corner in Corners ?? [])
        {
            var (x0, x1) = (Pixel(corner.X0, view), Pixel(corner.X1, view));
            if (x1 < TelemetryPlot.CompactAxisWidth || x0 > Bounds.Width)
            {
                continue;
            }

            var next = (First: corner.Number, Last: corner.Number, X0: Math.Max(x0, TelemetryPlot.CompactAxisWidth), X1: Math.Min(x1, Bounds.Width));
            while (groups.Count > 0 && Span(groups[^1]).Right + 6 > Span(next).Left)
            {
                next = (groups[^1].First, next.Last, groups[^1].X0, next.X1);
                groups.RemoveAt(groups.Count - 1);
            }

            groups.Add(next);
        }

        foreach (var group in groups)
        {
            Draw(context, Label(group), Span(group).Left, SectorRoom + CornerHeight / 2);
        }
    }

    private static FormattedText Label((int First, int Last, double X0, double X1) group) =>
        Text(group.First == group.Last ? $"C{group.First}" : $"C{group.First}-{group.Last}", DataFace, 12, Palette.TextLo);

    /// <summary>Where a label goes: centred on its corners, inside the control.</summary>
    private (double Left, double Right) Span((int First, int Last, double X0, double X1) group)
    {
        var width = Label(group).WidthIncludingTrailingWhitespace;
        var left = Math.Clamp((group.X0 + group.X1 - width) / 2, 0, Math.Max(0, Bounds.Width - width));
        return (left, left + width);
    }
}

/// <summary>The x axis under a stack of compact charts: its ticks, and the cursor's place on it.</summary>
public sealed class LapAxisStrip : LapRuler
{
    public static readonly StyledProperty<bool> IsTimeProperty = AvaloniaProperty.Register<LapAxisStrip, bool>(nameof(IsTime));

    private const double MinTickGap = 90;

    static LapAxisStrip() => AffectsRender<LapAxisStrip>(IsTimeProperty);

    /// <summary>X is lap time in seconds; else distance in metres.</summary>
    public bool IsTime
    {
        get => GetValue(IsTimeProperty);
        set => SetValue(IsTimeProperty, value);
    }

    protected override bool FollowsCursor => true;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, 28);

    public override void Render(DrawingContext context)
    {
        if (InView is not { } view)
        {
            return;
        }

        var middle = Bounds.Height / 2 + 1;
        var step = Step((view.Right - view.Left) * MinTickGap / (Bounds.Width - TelemetryPlot.CompactAxisWidth));
        var tick = new Pen(Palette.LineStrong);

        // The cursor's place, drawn last; a tick label it would half cover is left out.
        var cursor = Sync?.CursorX is { } at && at >= view.Left && at <= view.Right ? at : (double?)null;
        var cursorLabel = cursor is null ? null : Text(IsTime ? LapAxis.FormatTime(cursor.Value) : cursor.Value.ToString("0", CultureInfo.InvariantCulture), DataFace, 12, Palette.Panel);
        var boxWidth = cursorLabel is null ? 0 : cursorLabel.WidthIncludingTrailingWhitespace + 12;
        var boxLeft = cursor is null ? 0 : Inside(Pixel(cursor.Value, view), boxWidth);
        for (var i = Math.Ceiling(view.Left / step - 1e-9) + 0.0; i * step <= view.Right + step * 1e-9; i++)
        {
            var x = Pixel(i * step, view);
            context.DrawLine(tick, new Point(x, 0), new Point(x, 4));
            var label = Text(Format(i * step), DataFace, 12, Palette.TextLo);
            var left = Inside(x, label.WidthIncludingTrailingWhitespace);
            if (cursorLabel is null || left > boxLeft + boxWidth + 2 || left + label.WidthIncludingTrailingWhitespace < boxLeft - 2)
            {
                Draw(context, label, left, middle);
            }
        }

        if (cursorLabel is not null)
        {
            context.DrawRectangle(Palette.TextMid, null, new Rect(boxLeft, middle - 10, boxWidth, 20), 4, 4);
            Draw(context, cursorLabel, boxLeft + 6, middle);
        }
    }

    /// <summary>Where a label of <paramref name="width"/> centred there starts, kept inside the strip.</summary>
    private double Inside(double centre, double width) => Math.Clamp(centre - width / 2, 0, Math.Max(0, Bounds.Width - width));

    private string Format(double x) => IsTime ? LapAxis.FormatTime(x) : x.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The smallest round step of at least <paramref name="least"/>.</summary>
    private double Step(double least)
    {
        if (IsTime)
        {
            return LapAxis.TimeSteps.FirstOrDefault(s => s >= least, LapAxis.TimeSteps[^1]);
        }

        var power = Math.Pow(10, Math.Floor(Math.Log10(least)));
        return new[] { 1, 2, 5, 10 }.Select(d => d * power).First(s => s >= least * (1 - 1e-9));
    }
}
