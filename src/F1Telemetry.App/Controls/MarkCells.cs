using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Controls;

/// <summary>
/// The numbers left of a graph, from the top down, each in a grey tag that points at its line in the plot beside it. They
/// share the height equally: <see cref="Core.Analytics.GraphScale"/> puts the lines at the middles of the shares.
/// </summary>
public sealed class MarkCells : Control
{
    private const double Tip = 7, Gap = 4, MostHeight = 21;

    private static readonly Typeface Face = new(new FontFamily("avares://F1Telemetry/Assets/Fonts#JetBrains Mono"), FontStyle.Normal, FontWeight.Bold);

    public static readonly StyledProperty<IReadOnlyList<TraceMark>?> MarksProperty = AvaloniaProperty.Register<MarkCells, IReadOnlyList<TraceMark>?>(nameof(Marks));

    static MarkCells() => AffectsRender<MarkCells>(MarksProperty);

    public IReadOnlyList<TraceMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    /// <summary>Where the tags are; a number that can't exist has none.</summary>
    internal IReadOnlyList<Rect> Tags
    {
        get
        {
            var marks = Marks ?? [];
            var share = Bounds.Height / Math.Max(1, marks.Count);
            var height = Math.Min(MostHeight, share - Gap);
            return [.. marks.Index().Where(m => m.Item.Text.Length > 0).Select(m => new Rect(0, (m.Index + 0.5) * share - height / 2, Bounds.Width, height))];
        }
    }

    public override void Render(DrawingContext context)
    {
        foreach (var (mark, tag) in (Marks ?? []).Where(m => m.Text.Length > 0).Zip(Tags))
        {
            var shape = new StreamGeometry();
            using (var outline = shape.Open())
            {
                outline.BeginFigure(tag.TopLeft, true);
                outline.LineTo(new Point(tag.Right - Tip, tag.Top));
                outline.LineTo(new Point(tag.Right, tag.Center.Y));
                outline.LineTo(new Point(tag.Right - Tip, tag.Bottom));
                outline.LineTo(tag.BottomLeft);
                outline.EndFigure(true);
            }

            context.DrawGeometry(Palette.Divider, null, shape);
            var text = new FormattedText(mark.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, Palette.TextMid);
            context.DrawText(text, new Point((tag.Width - Tip - text.Width) / 2, tag.Center.Y - text.Height / 2));
        }
    }
}
