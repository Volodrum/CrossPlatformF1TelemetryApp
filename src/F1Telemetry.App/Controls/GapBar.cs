using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>A bar from the left, as long as its value's share of the width, with its text right after it. The longest bar leaves room for any text.</summary>
public sealed class GapBar : Decorator
{
    private const double Space = 8, BarHeight = 12;

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<GapBar, double>(nameof(Value));

    public static readonly StyledProperty<double> TextRoomProperty = AvaloniaProperty.Register<GapBar, double>(nameof(TextRoom), 90);

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<GapBar, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<bool> IsHatchedProperty = AvaloniaProperty.Register<GapBar, bool>(nameof(IsHatched));

    static GapBar()
    {
        AffectsRender<GapBar>(ValueProperty, FillProperty, IsHatchedProperty, TextRoomProperty);
        AffectsArrange<GapBar>(ValueProperty, TextRoomProperty);
    }

    /// <summary>0 to 1.</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double TextRoom { get => GetValue(TextRoomProperty); set => SetValue(TextRoomProperty, value); }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public bool IsHatched { get => GetValue(IsHatchedProperty); set => SetValue(IsHatchedProperty, value); }

    /// <summary>The bar itself, from the left edge.</summary>
    public double BarWidth(double width) => Math.Max(0, width - TextRoom) * Math.Clamp(Value, 0, 1);

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is { } text)
        {
            var bar = BarWidth(size.Width);
            var left = bar > 0 ? bar + Space : 0;
            text.Arrange(new Rect(left, 0, Math.Max(0, Math.Min(text.DesiredSize.Width, size.Width - left)), size.Height));
        }

        return size;
    }

    public override void Render(DrawingContext context)
    {
        var bar = new Rect(0, Math.Round((Bounds.Height - BarHeight) / 2), BarWidth(Bounds.Width), BarHeight);
        if (IsHatched)
        {
            using var clip = context.PushClip(bar);
            ShareBar.DrawHatch(context, bar, Fill);
        }
        else
        {
            context.FillRectangle(Fill ?? Palette.TextLo, bar);
        }
    }
}
