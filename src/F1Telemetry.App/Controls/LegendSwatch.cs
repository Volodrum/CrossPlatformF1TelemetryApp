using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>How a chart's legend shows a line: a leaning bar, two short ones (dashed), an upright line (a marked place) or a dot.</summary>
public enum LegendShape
{
    Solid,
    Dashed,
    Place,
    Dot,
    Ring,
}

/// <summary>The colour of a line in a chart's legend, in the shape of the line.</summary>
public sealed class LegendSwatch(LegendShape shape, IBrush brush) : Control
{
    protected override Size MeasureOverride(Size availableSize) => new(shape is LegendShape.Solid or LegendShape.Dashed ? 20 : 10, 10);

    public override void Render(DrawingContext context)
    {
        switch (shape)
        {
            case LegendShape.Solid:
                context.DrawGeometry(brush, null, SlantBorder.Shape(new Rect(1, 1, 18, 8)));
                break;
            case LegendShape.Dashed:
                context.DrawGeometry(brush, null, SlantBorder.Shape(new Rect(1, 1, 7, 8)));
                context.DrawGeometry(brush, null, SlantBorder.Shape(new Rect(12, 1, 7, 8)));
                break;
            case LegendShape.Place:
                context.DrawRectangle(brush, null, new Rect(4, 0, 2, 4));
                context.DrawRectangle(brush, null, new Rect(4, 6, 2, 4));
                break;
            default:
                context.DrawEllipse(shape == LegendShape.Dot ? brush : null, new Pen(brush, 2), new Point(5, 5), 3.5, 3.5);
                break;
        }
    }
}
