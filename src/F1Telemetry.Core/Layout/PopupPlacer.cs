namespace F1Telemetry.Core.Layout;

/// <summary>
/// Where a popup goes on a map: inside it, off the line it is about, and otherwise as near as it can be. Where every place
/// covers some of the line, the one that covers the least.
/// </summary>
public static class PopupPlacer
{
    /// <summary>Room kept to the area's edge, px.</summary>
    public const double Edge = 6;

    /// <summary>Room kept to the line, px.</summary>
    public const double Clear = 14;

    private const double Grid = 12;

    /// <param name="avoid">Points of the line.</param>
    /// <param name="anchor">What the popup belongs to.</param>
    /// <returns>Its top-left corner; (0, 0) in an area it doesn't fit in.</returns>
    public static (double X, double Y) Place(double width, double height, double areaWidth, double areaHeight,
        IReadOnlyList<(double X, double Y)> avoid, (double X, double Y) anchor)
    {
        var (right, bottom) = (areaWidth - width - Edge, areaHeight - height - Edge);
        if (right < Edge || bottom < Edge)
        {
            return (0, 0);
        }

        var best = (X: Edge, Y: Edge);
        var (fewest, nearest) = (int.MaxValue, double.PositiveInfinity);
        foreach (var x in Places(right))
        {
            foreach (var y in Places(bottom))
            {
                var covered = 0;
                foreach (var p in avoid)
                {
                    if (p.X > x - Clear && p.X < x + width + Clear && p.Y > y - Clear && p.Y < y + height + Clear)
                    {
                        covered++;
                    }
                }

                var (dx, dy) = (x + width / 2 - anchor.X, y + height / 2 - anchor.Y);
                var distance = dx * dx + dy * dy;
                if (covered < fewest || (covered == fewest && distance < nearest))
                {
                    (best, fewest, nearest) = ((x, y), covered, distance);
                }
            }
        }

        return best;
    }

    private static IEnumerable<double> Places(double last)
    {
        for (var at = Edge; at < last; at += Grid)
        {
            yield return at;
        }

        yield return last;
    }
}
