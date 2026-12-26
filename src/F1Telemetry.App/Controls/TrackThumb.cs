using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Tracks;

namespace F1Telemetry.App.Controls;

/// <summary>A circuit's shape as one thin line, small, to recognise a track by; nothing without a map of the track.</summary>
public sealed class TrackThumb : Control
{
    private const double Edge = 2;

    public static readonly StyledProperty<TrackOutline?> OutlineProperty = AvaloniaProperty.Register<TrackThumb, TrackOutline?>(nameof(Outline));

    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<TrackThumb, IBrush?>(nameof(Stroke), Palette.TextLo);

    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<TrackThumb, double>(nameof(Thickness), 1.6);

    /// <summary>Turned so that the long side lies flat, for a wide and low place.</summary>
    public static readonly StyledProperty<bool> FlatProperty = AvaloniaProperty.Register<TrackThumb, bool>(nameof(Flat));

    static TrackThumb() => AffectsRender<TrackThumb>(OutlineProperty, StrokeProperty, ThicknessProperty, FlatProperty);

    public TrackOutline? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }

    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    public bool Flat { get => GetValue(FlatProperty); set => SetValue(FlatProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Outline is not { Centerline.Count: > 1 } outline)
        {
            return;
        }

        List<Point> line = [.. outline.Centerline.Select(p => new Point(p.X, p.Z))];
        if (Flat)
        {
            // The turn that leaves the least height, in steps of 3°.
            line = Enumerable.Range(-30, 60).Select(step => Turned(line, step * Math.PI / 60)).MinBy(turned => Box(turned).Height)!;
        }

        var box = Box(line);
        var room = new Rect(Bounds.Size).Deflate(Edge);
        var scale = Math.Min(room.Width / Math.Max(1, box.Width), room.Height / Math.Max(1, box.Height));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            for (var i = 0; i < line.Count; i++)
            {
                var at = room.Center + (line[i] - box.Center) * scale;
                if (i == 0)
                {
                    g.BeginFigure(at, false);
                }
                else
                {
                    g.LineTo(at);
                }
            }

            g.EndFigure(true);
        }

        context.DrawGeometry(null, new Pen(Stroke, Thickness, lineJoin: PenLineJoin.Round), shape);
    }

    private static List<Point> Turned(List<Point> line, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return [.. line.Select(p => new Point(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos))];
    }

    private static Rect Box(List<Point> line) =>
        new(new Point(line.Min(p => p.X), line.Min(p => p.Y)), new Point(line.Max(p => p.X), line.Max(p => p.Y)));
}
