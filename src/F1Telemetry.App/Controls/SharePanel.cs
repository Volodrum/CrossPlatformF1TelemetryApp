using Avalonia;
using Avalonia.Controls;

namespace F1Telemetry.App.Controls;

/// <summary>A row whose children share its whole width by their <see cref="ShareProperty"/> (the stints of a race plan by their laps).</summary>
public sealed class SharePanel : Panel
{
    /// <summary>What part of the width the child takes, against the others'.</summary>
    public static readonly AttachedProperty<double> ShareProperty = AvaloniaProperty.RegisterAttached<SharePanel, Control, double>("Share", 1);

    public static readonly StyledProperty<double> SpacingProperty = StackPanel.SpacingProperty.AddOwner<SharePanel>();

    /// <summary>No child is narrower, px (while there is room for it).</summary>
    public static readonly StyledProperty<double> LeastProperty = AvaloniaProperty.Register<SharePanel, double>(nameof(Least));

    static SharePanel()
    {
        AffectsParentMeasure<SharePanel>(ShareProperty);
        AffectsMeasure<SharePanel>(SpacingProperty, LeastProperty);
    }

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public double Least { get => GetValue(LeastProperty); set => SetValue(LeastProperty, value); }

    public static double GetShare(Control control) => control.GetValue(ShareProperty);

    public static void SetShare(Control control, double value) => control.SetValue(ShareProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var widths = double.IsFinite(availableSize.Width) ? Widths(availableSize.Width) : null;
        var size = new Size(0, 0);
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(widths?[i] ?? double.PositiveInfinity, availableSize.Height));
            size = new Size(size.Width + Children[i].DesiredSize.Width, Math.Max(size.Height, Children[i].DesiredSize.Height));
        }

        return new Size(widths is null ? size.Width + Gaps : availableSize.Width, size.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Widths(finalSize.Width);
        var x = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i] + Spacing;
        }

        return finalSize;
    }

    private double Gaps => Spacing * Math.Max(0, Children.Count - 1);

    /// <summary>The children that would be too narrow get the least; the rest share what is left.</summary>
    private double[] Widths(double width)
    {
        var shares = Children.Select(c => Math.Max(0, GetShare(c))).ToList();
        var room = Math.Max(0, width - Gaps);
        var least = Children.Count > 0 ? Math.Min(Least, room / Children.Count) : 0;
        var widths = new double[shares.Count];
        var open = Enumerable.Range(0, shares.Count).ToHashSet();
        while (open.Count > 0)
        {
            var (left, total) = (room - (shares.Count - open.Count) * least, open.Sum(i => shares[i]));
            foreach (var i in open)
            {
                widths[i] = total > 0 ? left * shares[i] / total : left / open.Count;
            }

            var narrow = open.Where(i => widths[i] < least - 1e-6).ToList();
            if (narrow.Count == 0)
            {
                break;
            }

            foreach (var i in narrow)
            {
                widths[i] = least;
                open.Remove(i);
            }
        }

        return widths;
    }
}
