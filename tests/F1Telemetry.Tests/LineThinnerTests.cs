using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Tests;

/// <summary>Which points of a graph's line are worth drawing.</summary>
public class LineThinnerTests
{
    private static double[] Xs(int count, double step = 1) => [.. Enumerable.Range(0, count).Select(i => i * step)];

    private static List<int> Keep(double[] x, double[] y, bool step = false) => LineThinner.Keep(x, y, (double.MinValue, double.MaxValue), 1, 1, step);

    [Fact]
    public void A_straight_line_needs_two_points() =>
        Assert.Equal([0, 999], Keep(Xs(1000), [.. Xs(1000).Select(x => 2 * x)]));

    [Fact]
    public void No_point_left_out_is_further_than_the_tolerance()
    {
        // 900 px wide, 80 px high, with one sample of wheelspin.
        var x = Xs(2000, 2.5);
        double[] y = [.. x.Select(v => 200 + 100 * Math.Sin(v / 300))];
        y[777] += 40;
        var (px, py) = (900.0 / 5000, 80.0 / 360);
        var kept = LineThinner.Keep(x, y, (0, 5000), px, py);

        Assert.Contains(777, kept);
        Assert.InRange(kept.Count, 3, 666);
        for (var k = 1; k < kept.Count; k++)
        {
            var (a, b) = (kept[k - 1], kept[k]);
            var (dx, dy) = ((x[b] - x[a]) * px, (y[b] - y[a]) * py);
            for (var i = a + 1; i < b; i++)
            {
                var off = Math.Abs(dy * (x[i] - x[a]) * px - dx * (y[i] - y[a]) * py) / Math.Sqrt(dx * dx + dy * dy);
                Assert.True(off <= LineThinner.Tolerance + 1e-9, $"point {i} is {off:0.00} px off");
            }
        }
    }

    [Fact]
    public void Only_the_view_is_kept_and_a_point_on_each_side()
    {
        var x = Xs(1001);
        double[] y = [.. x.Select(v => v % 2 * 50)];
        var kept = LineThinner.Keep(x, y, (400.5, 499.5), 1, 1);
        Assert.Equal((400, 500), (kept[0], kept[^1]));
        Assert.Equal(101, kept.Count);
    }

    [Fact]
    public void Steps_stay_steps()
    {
        double[] gears = [3, 3, 3, 4, 4, 5, 5, 5, 3];
        var kept = Keep(Xs(gears.Length), gears, step: true);
        Assert.True(kept.Count < gears.Length);
        for (var i = 0; i < gears.Length; i++)
        {
            Assert.Equal(gears[i], gears[kept.Last(k => k <= i)]);
        }
    }

    [Fact]
    public void A_car_going_backwards_is_drawn()
    {
        double[] x = [0, 10, 20, 15, 12, 30];
        foreach (var step in new[] { false, true })
        {
            var kept = Keep(x, step ? [5, 5, 5, 5, 5, 5] : [0, 10, 20, 25, 28, 40], step);
            Assert.Contains(2, kept);
            Assert.Contains(4, kept);
        }
    }

    [Fact]
    public void Odd_input_is_no_problem()
    {
        Assert.Empty(Keep([], []));
        Assert.Equal([0], Keep([5], [1]));
        Assert.True(LineThinner.Keep(Xs(100), Xs(100), (200, 300), 1, 1).Count <= 2);
        Assert.True(LineThinner.Keep(Xs(100), Xs(100), (-300, -200), 1, 1).Count <= 2);

        // A gap in the data stays a gap.
        Assert.Equal([0, 49, 50, 51, 99], Keep(Xs(100), [.. Xs(100).Select(v => v == 50 ? double.NaN : v)]));
    }
}
