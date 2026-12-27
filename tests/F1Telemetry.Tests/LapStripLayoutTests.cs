using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Tests;

/// <summary>How a session's laps and the picked laps' cards share the width.</summary>
public class LapStripLayoutTests
{
    [Theory]
    [InlineData(860, 9, 1, 92, false)]
    [InlineData(860, 10, 2, 168.8, false)]
    [InlineData(860, 25, 2, 62.46, false)]
    [InlineData(860, 50, 2, 61, true)]
    public void Boxes_take_one_line_then_two_then_scroll(double width, int laps, int lines, double box, bool scrolls)
    {
        var layout = LapStripLayout.Boxes(width, laps);
        Assert.Equal((lines, scrolls), (layout.Lines, layout.Scrolls));
        Assert.Equal(Math.Min(box, LapStripLayout.WidestBox), layout.BoxWidth, 2);
    }

    [Theory]
    [InlineData(1304, 4, false)]
    [InlineData(964, 3, false)]
    [InlineData(964, 4, true)]
    public void Cards_narrow_when_the_boxes_would_get_too_little(double width, int cards, bool narrow) =>
        Assert.Equal(narrow, LapStripLayout.NarrowCards(width, cards));

    [Fact]
    public void Nothing_to_show_is_no_problem() => Assert.False(LapStripLayout.Boxes(0, 0).Scrolls);
}
