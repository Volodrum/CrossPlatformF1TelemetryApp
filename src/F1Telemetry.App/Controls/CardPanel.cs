using Avalonia;
using Avalonia.Controls;

namespace F1Telemetry.App.Controls;

/// <summary>Cards of one width in rows that fill the panel's: as many side by side as fit at <see cref="Least"/> px or more. A card's gap is its own margin.</summary>
public sealed class CardPanel : Panel
{
    public static readonly StyledProperty<double> LeastProperty = AvaloniaProperty.Register<CardPanel, double>(nameof(Least), 300);

    static CardPanel() => AffectsMeasure<CardPanel>(LeastProperty);

    public double Least { get => GetValue(LeastProperty); set => SetValue(LeastProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Least * Children.Count : availableSize.Width;
        var columns = Columns(width);
        foreach (var child in Children)
        {
            child.Measure(new Size(width / columns, double.PositiveInfinity));
        }

        return new Size(width, Children.Chunk(columns).Sum(row => row.Max(c => c.DesiredSize.Height)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var (width, y) = (finalSize.Width / columns, 0.0);
        foreach (var row in Children.Chunk(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * width, y, width, height));
            }

            y += height;
        }

        return finalSize;
    }

    private int Columns(double width) => Math.Max(1, (int)(width / Least));
}
