using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>Progress in a few leaning pieces, green as far as it has come.</summary>
public sealed class SegmentBar : Control
{
    private const double Gap = 3;

    public static readonly StyledProperty<int> CountProperty = AvaloniaProperty.Register<SegmentBar, int>(nameof(Count), 8);

    public static readonly StyledProperty<int> FilledProperty = AvaloniaProperty.Register<SegmentBar, int>(nameof(Filled));

    static SegmentBar() => AffectsRender<SegmentBar>(CountProperty, FilledProperty);

    public int Count { get => GetValue(CountProperty); set => SetValue(CountProperty, value); }

    public int Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    public override void Render(DrawingContext context)
    {
        var width = (Bounds.Width - Gap * (Count - 1)) / Count;
        for (var i = 0; i < Count; i++)
        {
            context.DrawGeometry(i < Filled ? Palette.Faster : Palette.LineStrong, null, SlantBorder.Shape(new Rect(i * (width + Gap), 0, width, Bounds.Height)));
        }
    }
}
