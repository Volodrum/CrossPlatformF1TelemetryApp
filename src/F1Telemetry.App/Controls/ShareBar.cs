using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>A thin bar filled from the left to a share of it; hatched, or with a mark either side of its middle instead.</summary>
public sealed class ShareBar : Control
{
    private const double Hatch = 5, MarkWidth = 2;

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ShareBar, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<bool> IsHatchedProperty = AvaloniaProperty.Register<ShareBar, bool>(nameof(IsHatched));

    public static readonly StyledProperty<bool> IsCentredProperty = AvaloniaProperty.Register<ShareBar, bool>(nameof(IsCentred));

    static ShareBar()
    {
        AffectsRender<ShareBar>(ValueProperty, FillProperty, IsHatchedProperty, IsCentredProperty);
        ClipToBoundsProperty.OverrideDefaultValue<ShareBar>(true);
    }

    /// <summary>0 to 1; −1 (left) to 1 when it is centred.</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public bool IsHatched { get => GetValue(IsHatchedProperty); set => SetValue(IsHatchedProperty, value); }

    public bool IsCentred { get => GetValue(IsCentredProperty); set => SetValue(IsCentredProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        context.FillRectangle(Palette.Divider, new Rect(Bounds.Size));
        if (IsCentred)
        {
            context.FillRectangle(Fill ?? Palette.TextHi, new Rect((width - MarkWidth) * (Math.Clamp(Value, -1, 1) + 1) / 2, 0, MarkWidth, height));
        }
        else if (IsHatched)
        {
            DrawHatch(context, new Rect(Bounds.Size), Fill);
        }
        else
        {
            context.FillRectangle(Fill ?? Palette.TextLo, new Rect(0, 0, width * Math.Clamp(Value, 0, 1), height));
        }
    }

    /// <summary>Leaning lines over an area; the caller clips them to it.</summary>
    public static void DrawHatch(DrawingContext context, Rect area, IBrush? fill)
    {
        var pen = new Pen(fill ?? Palette.TextLo, 1.5);
        for (var x = area.Left - area.Height; x < area.Right; x += Hatch)
        {
            context.DrawLine(pen, new Point(x, area.Bottom), new Point(x + area.Height, area.Top));
        }
    }
}
