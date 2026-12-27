namespace F1Telemetry.Core.Analytics;

/// <summary>How the lap page's strip shares its width between the picked laps' cards and the session's laps.</summary>
public static class LapStripLayout
{
    public const double Card = 208, NarrowCard = 144, Gap = 8;

    /// <summary>Between two boxes.</summary>
    public const double BoxGap = 4;

    /// <summary>A box has no use for more: a session of three laps doesn't stretch over the page.</summary>
    public const double WidestBox = 132;

    private const double OneLineBox = 84, TwoLineBox = 61, LeastForBoxes = 300;

    /// <summary>One line when each lap gets enough of it, else two; sideways scrolling when that isn't enough either.</summary>
    public static (int Lines, double BoxWidth, bool Scrolls) Boxes(double width, int laps)
    {
        double Each(int columns) => (width - BoxGap * (columns - 1)) / columns;
        if (laps == 0)
        {
            return (1, OneLineBox, false);
        }

        if (Each(laps) is >= OneLineBox and var box)
        {
            return (1, Math.Min(box, WidestBox), false);
        }

        box = Each((laps + 1) / 2);
        return box < TwoLineBox ? (2, TwoLineBox, true) : (2, Math.Min(box, WidestBox), false);
    }

    /// <summary>Whether the cards have to be the narrow ones, to leave the laps enough room.</summary>
    public static bool NarrowCards(double width, int cards) => width - cards * (Card + Gap) < LeastForBoxes;
}
