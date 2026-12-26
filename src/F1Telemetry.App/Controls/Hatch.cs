using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>
/// Diagonal lines behind a page header, coming in towards the right: the GSL website's poster hatching. On a red ground
/// they are darker stripes over all of it.
/// </summary>
public sealed class Hatch : Control
{
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Hatch, IBrush?>(nameof(Stroke), ViewModels.Palette.Divider);

    public static readonly StyledProperty<double> LineWidthProperty = AvaloniaProperty.Register<Hatch, double>(nameof(LineWidth), 1);

    /// <summary>Between two lines, measured along the top edge (31: 22 px across them).</summary>
    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<Hatch, double>(nameof(Step), 31);

    /// <summary>The lines come in from the left third to the right edge.</summary>
    public static readonly StyledProperty<bool> FadesProperty = AvaloniaProperty.Register<Hatch, bool>(nameof(Fades), true);

    private static readonly IBrush Fade = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = [new GradientStop(Colors.Transparent, 0.3), new GradientStop(Colors.Black, 1)],
    }.ToImmutable();

    static Hatch()
    {
        AffectsRender<Hatch>(StrokeProperty, LineWidthProperty, StepProperty);
        FadesProperty.Changed.AddClassHandler<Hatch>((hatch, e) => hatch.OpacityMask = e.GetNewValue<bool>() ? Fade : null);
    }

    public Hatch()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        OpacityMask = Fade;
    }

    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double LineWidth { get => GetValue(LineWidthProperty); set => SetValue(LineWidthProperty, value); }

    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }

    public bool Fades { get => GetValue(FadesProperty); set => SetValue(FadesProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        var line = new Pen(Stroke, LineWidth);
        for (var x = 0.0; x < w + h; x += Math.Max(4, Step))
        {
            context.DrawLine(line, new Point(x, 0), new Point(x - h, h));
        }
    }
}
