using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.Controls;

/// <summary>
/// One sector of the sector box: colour only, like the TV graphic. Purple = fastest of anyone, green = personal
/// best, yellow = slower, grey = invalid lap. The live sector fills with light grey as the car drives through it. Its ends lean
/// like the race plans' stints.
/// </summary>
public sealed class SectorBar : Control
{
    public static readonly StyledProperty<SectorMark> MarkProperty =
        AvaloniaProperty.Register<SectorBar, SectorMark>(nameof(Mark));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<SectorBar, double>(nameof(Progress));

    static SectorBar()
    {
        AffectsRender<SectorBar>(MarkProperty, ProgressProperty);
        HeightProperty.OverrideDefaultValue<SectorBar>(10);
    }

    public SectorMark Mark
    {
        get => GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    /// <summary>0–1 progress through the sector while it is <see cref="SectorMark.Live"/>.</summary>
    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var box = rect.Deflate(new Thickness(rect.Height * SlantBorder.Lean / 2, 0));
        context.DrawGeometry(Mark == SectorMark.Live ? Palette.Divider : Fill(Mark), null, SlantBorder.Shape(box));
        var progress = Mark == SectorMark.Live ? Math.Clamp(Progress, 0, 1) : 0;
        if (progress > 0)
        {
            context.DrawGeometry(Palette.TextMid, null, SlantBorder.Shape(box.WithWidth(box.Width * progress)));
        }
    }

    private static IBrush Fill(SectorMark mark) => mark switch
    {
        SectorMark.SessionBest => Palette.SessionBest,
        SectorMark.PersonalBest => Palette.Faster,
        SectorMark.Slower => Palette.Slower,
        SectorMark.Invalid => Palette.LineStrong,
        _ => Palette.Raised,
    };
}
