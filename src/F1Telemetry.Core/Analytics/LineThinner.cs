namespace F1Telemetry.Core.Analytics;

/// <summary>
/// Leaves out the points of a graph's line that don't change its picture: a lap has some 2,200 samples, of which a graph
/// a thousand pixels wide shows a fifth.
/// </summary>
public static class LineThinner
{
    /// <summary>How far the drawn line may be from a point left out, in pixels.</summary>
    public const double Tolerance = 0.3;

    /// <summary>
    /// The points to draw, in order: those in <paramref name="view"/> that move the line by more than the tolerance, and
    /// the one before and after them. A value that isn't a number is kept: the line breaks there.
    /// </summary>
    /// <param name="step">The line holds each value until the next point, so every change is kept exactly.</param>
    public static List<int> Keep(double[] x, double[] y, (double Left, double Right) view, double pixelsPerX, double pixelsPerY,
        bool step = false, double tolerance = Tolerance)
    {
        // The first and the last point of a piece of the line in view. The car can go backwards, so x isn't sorted.
        var (first, last) = (-1, -1);
        for (var i = 0; i < x.Length; i++)
        {
            var (from, to) = i + 1 < x.Length ? (Math.Min(x[i], x[i + 1]), Math.Max(x[i], x[i + 1])) : (x[i], x[i]);
            if (to >= view.Left && from <= view.Right)
            {
                first = first < 0 ? i : first;
                last = Math.Min(i + 1, x.Length - 1);
            }
        }

        var kept = new List<int>();
        if (first < 0)
        {
            return kept;
        }

        if (step)
        {
            KeepSteps(x, y, first, last, kept);
            return kept;
        }

        for (var i = first; i <= last;)
        {
            if (!double.IsFinite(y[i]))
            {
                kept.Add(i++);
                continue;
            }

            var end = i;
            while (end < last && double.IsFinite(y[end + 1]))
            {
                end++;
            }

            KeepLine(x, y, i, end, pixelsPerX, pixelsPerY, tolerance, kept);
            i = end + 1;
        }

        return kept;
    }

    private static void KeepSteps(double[] x, double[] y, int first, int last, List<int> kept)
    {
        kept.Add(first);
        for (var i = first + 1; i <= last; i++)
        {
            var turns = i < last && Math.Sign(x[i + 1] - x[i]) != Math.Sign(x[i] - x[i - 1]);
            if (i == last || turns || !y[i].Equals(y[i - 1]))
            {
                kept.Add(i);
            }
        }
    }

    /// <summary>Douglas and Peucker's way: the point furthest from a straight line cuts it in two, until none is too far.</summary>
    private static void KeepLine(double[] x, double[] y, int first, int last, double pixelsPerX, double pixelsPerY, double tolerance, List<int> kept)
    {
        var pieces = new Stack<(int From, int To)>();
        kept.Add(first);
        pieces.Push((first, last));
        while (pieces.TryPop(out var piece))
        {
            var (from, to) = piece;
            var (dx, dy) = ((x[to] - x[from]) * pixelsPerX, (y[to] - y[from]) * pixelsPerY);
            var length = Math.Sqrt(dx * dx + dy * dy);
            var (worst, at) = (tolerance, -1);
            for (var i = from + 1; i < to; i++)
            {
                var (px, py) = ((x[i] - x[from]) * pixelsPerX, (y[i] - y[from]) * pixelsPerY);

                // The distance to the piece, not to the line it lies on: a point can be past its end when the car went back.
                var along = length > 0 ? (px * dx + py * dy) / length : 0;
                var off = length <= 0 || along <= 0 ? Math.Sqrt(px * px + py * py)
                    : along >= length ? Math.Sqrt((px - dx) * (px - dx) + (py - dy) * (py - dy))
                    : Math.Abs(dy * px - dx * py) / length;
                if (off > worst)
                {
                    (worst, at) = (off, i);
                }
            }

            if (at >= 0)
            {
                // The left half on top, so the points come out in order.
                pieces.Push((at, to));
                pieces.Push((from, at));
            }
            else if (to > from)
            {
                kept.Add(to);
            }
        }
    }
}
