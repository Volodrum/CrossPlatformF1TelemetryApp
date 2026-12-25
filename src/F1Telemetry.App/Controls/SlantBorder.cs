using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>A box whose sides lean like the page titles (a stint of a race plan). What is inside stays upright.</summary>
public sealed class SlantBorder : Decorator
{
    /// <summary>How far a side leans over its height: the 12° of the titles.</summary>
    public const double Lean = 0.2126;

    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<SlantBorder>();

    public static readonly StyledProperty<IBrush?> BorderBrushProperty = Border.BorderBrushProperty.AddOwner<SlantBorder>();

    static SlantBorder() => AffectsRender<SlantBorder>(BackgroundProperty, BorderBrushProperty);

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }

    public override void Render(DrawingContext context) =>
        context.DrawGeometry(Background, BorderBrush is { } edge ? new Pen(edge) : null, Shape(new Rect(Bounds.Size).Deflate(0.5)));

    /// <summary>The box leaning to the right about its middle, so a row of them stays evenly spaced.</summary>
    public static Geometry Shape(Rect box)
    {
        var shift = box.Height * Lean / 2;
        var shape = new StreamGeometry();
        using var g = shape.Open();
        g.BeginFigure(new Point(box.X + shift, box.Y), true);
        g.LineTo(new Point(box.Right + shift, box.Y));
        g.LineTo(new Point(box.Right - shift, box.Bottom));
        g.LineTo(new Point(box.X - shift, box.Bottom));
        g.EndFigure(true);
        return shape;
    }
}
