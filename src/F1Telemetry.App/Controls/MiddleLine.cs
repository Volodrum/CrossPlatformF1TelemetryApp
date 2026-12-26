using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>
/// A tuner slider as a picture: a line, red from its middle to where the slider stands. With a knob on the setups card;
/// without one under the real slider, whose own knob is on top.
/// </summary>
public sealed class MiddleLine : Control
{
    private static readonly IPen Line = new Pen(Palette.LineStrong, 2);
    private static readonly IPen Moved = new Pen(Palette.Brand, 2);

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<MiddleLine, double>(nameof(Value));

    /// <summary>The furthest position to either side.</summary>
    public static readonly StyledProperty<double> FurthestProperty = AvaloniaProperty.Register<MiddleLine, double>(nameof(Furthest), 3);

    /// <summary>Radius of the knob; the line ends this far from the sides.</summary>
    public static readonly StyledProperty<double> KnobProperty = AvaloniaProperty.Register<MiddleLine, double>(nameof(Knob), 6);

    public static readonly StyledProperty<bool> HasKnobProperty = AvaloniaProperty.Register<MiddleLine, bool>(nameof(HasKnob), true);

    public MiddleLine() => IsHitTestVisible = false;

    static MiddleLine() => AffectsRender<MiddleLine>(ValueProperty, FurthestProperty, KnobProperty, HasKnobProperty);

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Furthest { get => GetValue(FurthestProperty); set => SetValue(FurthestProperty, value); }

    public double Knob { get => GetValue(KnobProperty); set => SetValue(KnobProperty, value); }

    public bool HasKnob { get => GetValue(HasKnobProperty); set => SetValue(HasKnobProperty, value); }

    public override void Render(DrawingContext context)
    {
        var (middle, y) = (Bounds.Width / 2, Bounds.Height / 2);
        var reach = Math.Max(0, middle - Knob);
        var at = new Point(middle + reach * Math.Clamp(Value / Furthest, -1, 1), y);
        context.DrawLine(Line, new Point(middle - reach, y), new Point(middle + reach, y));
        context.DrawLine(Moved, new Point(middle, y), at);
        if (HasKnob)
        {
            context.DrawEllipse(Palette.TextHi, null, at, Knob, Knob);
        }
    }
}
