using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>Tyre compound badge: coloured ring plus letter, so the compound still reads when colour fades at an angle.</summary>
public sealed class CompoundBadge : Control
{
    public static readonly StyledProperty<string?> CompoundProperty =
        AvaloniaProperty.Register<CompoundBadge, string?>(nameof(Compound));

    /// <summary>The letter's font: the theme sets the pages' title font, and the overlays their own.</summary>
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<CompoundBadge>();

    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse(Palette.Bg0Hex));

    static CompoundBadge()
    {
        AffectsRender<CompoundBadge>(CompoundProperty, FontFamilyProperty);
        WidthProperty.OverrideDefaultValue<CompoundBadge>(44);
        HeightProperty.OverrideDefaultValue<CompoundBadge>(44);
    }

    public string? Compound
    {
        get => GetValue(CompoundProperty);
        set => SetValue(CompoundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        var compound = Compound ?? "Unknown";
        var color = Palette.Compound(compound);
        var ring = Math.Max(2.5, size * 0.11);
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = size / 2 - ring / 2 - 1;
        context.DrawEllipse(Fill, new Pen(color, ring), centre, radius, radius);

        var text = new FormattedText(Palette.CompoundLetter(compound), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyle.Normal, FontWeight.Bold), size * 0.43, color);

        // Centred on the letter's own ink, not the font's line box, and drawn as a shape: text is moved to whole pixels, which
        // in a ring this small is seen.
        if (text.BuildGeometry(default) is { } letter)
        {
            using (context.PushTransform(Matrix.CreateTranslation(centre - letter.Bounds.Center)))
            {
                context.DrawGeometry(color, null, letter);
            }
        }
    }
}
