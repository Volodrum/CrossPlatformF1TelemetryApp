using Avalonia;
using Avalonia.Controls;

namespace F1Telemetry.App.Controls;

/// <summary>Children in a row, of which the first gives way: the others stand right after it and keep their width.</summary>
public sealed class TrimFirst : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<TrimFirst, double>(nameof(Spacing));

    static TrimFirst() => AffectsMeasure<TrimFirst>(SpacingProperty);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        double others = 0, height = 0;
        foreach (var child in Children.Skip(1).Where(c => c.IsVisible))
        {
            child.Measure(availableSize);
            others += child.DesiredSize.Width + Spacing;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        if (Children.Count == 0)
        {
            return default;
        }

        Children[0].Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - others)));
        return new Size(Children[0].DesiredSize.Width + others, Math.Max(height, Children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var child in Children.Where(c => c.IsVisible))
        {
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }

        return finalSize;
    }
}
