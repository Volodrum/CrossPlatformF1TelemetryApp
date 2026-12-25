using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>Diagonal hairlines behind a page header, coming in towards the right: the GSL website's poster hatching.</summary>
public sealed class Hatch : Control
{
    /// <summary>Between two lines, measured along the top edge (22 px across them).</summary>
    private const double Step = 31;

    private static readonly IPen Line = new Pen(new SolidColorBrush(Color.Parse("#22262E")), 1);

    public Hatch()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = [new GradientStop(Colors.Transparent, 0.3), new GradientStop(Colors.Black, 1)],
        };
    }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        for (var x = 0.0; x < w + h; x += Step)
        {
            context.DrawLine(Line, new Point(x, 0), new Point(x - h, h));
        }
    }
}
