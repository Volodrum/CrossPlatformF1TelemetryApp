using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>A filled box with its bottom-right corner cut off: the shape of the one main action on a screen.</summary>
public sealed class ChamferBorder : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<ChamferBorder>();

    /// <summary>How much of the corner is cut (px).</summary>
    public static readonly StyledProperty<double> CutProperty = AvaloniaProperty.Register<ChamferBorder, double>(nameof(Cut), 10);

    static ChamferBorder()
    {
        AffectsRender<ChamferBorder>(BackgroundProperty, CutProperty);
    }

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    public double Cut { get => GetValue(CutProperty); set => SetValue(CutProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        var cut = Math.Min(Cut, Math.Min(w, h));
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(0, 0), true);
            g.LineTo(new Point(w, 0));
            g.LineTo(new Point(w, h - cut));
            g.LineTo(new Point(w - cut, h));
            g.LineTo(new Point(0, h));
            g.EndFigure(true);
        }

        context.DrawGeometry(Background, null, shape);
    }
}
