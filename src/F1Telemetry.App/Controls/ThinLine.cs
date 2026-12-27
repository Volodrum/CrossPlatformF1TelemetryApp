using F1Telemetry.App.ViewModels;
using F1Telemetry.Core.Analytics;
using ScottPlot;
using SkiaSharp;

namespace F1Telemetry.App.Controls;

/// <summary>
/// A lap's trace on a compact chart, drawn from the points that show (<see cref="LineThinner"/>): a lap has thousands, and
/// ten rows of them are too many for a smooth zoom.
/// </summary>
/// <remarks>It is drawn on the render thread: it touches nothing but the plot's own data.</remarks>
internal sealed class ThinLine(ChartSeries series) : IPlottable
{
    private (AxisLimits Limits, PixelRect Area) _drawnFor;
    private List<int> _points = [];

    public bool IsVisible { get; set; } = true;

    public IAxes Axes { get; set; } = new Axes();

    public IEnumerable<LegendItem> LegendItems => [];

    public required Color Color { get; init; }

    public float Width { get; init; } = 2;

    public bool Dashed { get; init; }

    /// <summary>How many points the last drawing took.</summary>
    internal int Drawn => _points.Count;

    public AxisLimits GetAxisLimits()
    {
        var y = series.Y.Where(double.IsFinite).ToList();
        return y.Count == 0 ? AxisLimits.NoLimits : new AxisLimits(series.X.Min(), series.X.Max(), y.Min(), y.Max());
    }

    public void Render(RenderPack rp)
    {
        var (limits, area) = (new AxisLimits(Axes.XAxis.Min, Axes.XAxis.Max, Axes.YAxis.Min, Axes.YAxis.Max), rp.DataRect);
        if (area.Width <= 0 || area.Height <= 0 || !(limits.HorizontalSpan > 0) || limits.VerticalSpan == 0)
        {
            return;
        }

        if (_drawnFor != (limits, area))
        {
            _points = LineThinner.Keep(series.X, series.Y, (limits.Left, limits.Right), area.Width / limits.HorizontalSpan,
                area.Height / Math.Abs(limits.VerticalSpan), series.Step);
            _drawnFor = (limits, area);
        }

        using var line = new SKPath();
        using var fill = new SKPath();
        var zero = Axes.GetPixelY(0);
        Pixel? before = null;
        foreach (var i in _points)
        {
            if (!double.IsFinite(series.Y[i]))
            {
                EndFill();
                continue;
            }

            var at = Axes.GetPixel(new Coordinates(series.X[i], series.Y[i]));
            if (before is not { } last)
            {
                line.MoveTo(at.X, at.Y);
                fill.MoveTo(at.X, zero);
            }
            else if (series.Step)
            {
                line.LineTo(at.X, last.Y);
                fill.LineTo(at.X, last.Y);
            }

            line.LineTo(at.X, at.Y);
            fill.LineTo(at.X, at.Y);
            before = at;
        }

        EndFill();
        using var paint = new SKPaint { IsAntialias = true };
        if (series.FillToZero)
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = Color.WithAlpha(0.25).ToSKColor();
            rp.Canvas.DrawPath(fill, paint);
        }

        using var dashes = Dashed ? LinePattern.Dashed.GetPathEffect() : null;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = Width;
        paint.StrokeJoin = SKStrokeJoin.Bevel;
        paint.PathEffect = dashes;
        paint.Color = Color.ToSKColor();
        rp.Canvas.DrawPath(line, paint);

        void EndFill()
        {
            if (before is { } last)
            {
                fill.LineTo(last.X, zero);
                fill.Close();
            }

            before = null;
        }
    }
}
