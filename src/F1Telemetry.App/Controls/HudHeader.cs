using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>
/// The top line of an overlay over the game: a red plate naming it, then whatever it is given (a lap count, a best time).
/// Race Telemetry's panels start the same way.
/// </summary>
public sealed class HudHeader : ContentControl
{
    public static readonly StyledProperty<string?> PlateProperty = AvaloniaProperty.Register<HudHeader, string?>(nameof(Plate));

    public static readonly StyledProperty<IBrush?> PlateBrushProperty = AvaloniaProperty.Register<HudHeader, IBrush?>(nameof(PlateBrush), Palette.Brand);

    public static readonly StyledProperty<IBrush?> PlateForegroundProperty = AvaloniaProperty.Register<HudHeader, IBrush?>(nameof(PlateForeground), Brushes.White);

    public string? Plate { get => GetValue(PlateProperty); set => SetValue(PlateProperty, value); }

    public IBrush? PlateBrush { get => GetValue(PlateBrushProperty); set => SetValue(PlateBrushProperty, value); }

    public IBrush? PlateForeground { get => GetValue(PlateForegroundProperty); set => SetValue(PlateForegroundProperty, value); }
}

/// <summary>A filled box flush with the left edge whose right side leans, 7 px over the header's height.</summary>
public sealed class HudPlate : Decorator
{
    private const double Lean = 7;

    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<HudPlate>();

    static HudPlate() => AffectsRender<HudPlate>(BackgroundProperty);

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    public override void Render(DrawingContext context)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(0, 0), true);
            g.LineTo(new Point(Bounds.Width, 0));
            g.LineTo(new Point(Bounds.Width - Lean, Bounds.Height));
            g.LineTo(new Point(0, Bounds.Height));
            g.EndFigure(true);
        }

        context.DrawGeometry(Background, null, shape);
    }
}
