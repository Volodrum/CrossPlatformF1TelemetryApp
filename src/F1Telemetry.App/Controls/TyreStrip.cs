using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Analytics;

namespace F1Telemetry.App.Controls;

/// <summary>A session's tyres as one thin line: a part per set, as long as the laps run on it, in the tyre's colour.</summary>
public sealed class TyreStrip : Control
{
    private const double Gap = 2;

    public static readonly StyledProperty<IReadOnlyList<TyreRun>?> TyresProperty = AvaloniaProperty.Register<TyreStrip, IReadOnlyList<TyreRun>?>(nameof(Tyres));

    static TyreStrip() => AffectsRender<TyreStrip>(TyresProperty);

    public IReadOnlyList<TyreRun>? Tyres { get => GetValue(TyresProperty); set => SetValue(TyresProperty, value); }

    /// <summary>Where the parts are, in the order the sets were run.</summary>
    public IReadOnlyList<Rect> Parts
    {
        get
        {
            if (Tyres is not { Count: > 0 } tyres)
            {
                return [];
            }

            var perLap = Math.Max(0, Bounds.Width - Gap * (tyres.Count - 1)) / tyres.Sum(t => t.Laps);
            var parts = new List<Rect>();
            var x = 0.0;
            foreach (var run in tyres)
            {
                parts.Add(new Rect(x, 0, run.Laps * perLap, Bounds.Height));
                x += run.Laps * perLap + Gap;
            }

            return parts;
        }
    }

    public override void Render(DrawingContext context)
    {
        foreach (var (run, part) in (Tyres ?? []).Zip(Parts))
        {
            context.FillRectangle(Palette.Compound(run.Compound), part);
        }
    }
}
