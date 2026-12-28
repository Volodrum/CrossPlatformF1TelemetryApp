using F1Telemetry.Core.Analytics;

namespace F1Telemetry.Tests;

/// <summary>The numbers beside a graph and the range they stand in.</summary>
public class GraphScaleTests
{
    private static void AssertScale(GraphScale scale, double[] marks, double low, double high)
    {
        Assert.Equal(marks, scale.Marks);
        Assert.Equal((low, high), (scale.Low, scale.High));
    }

    [Theory]
    [InlineData(38.2, 40.1, 0.1, false, 38, 39, 40, 37.5, 40.5)]
    [InlineData(12.4, 13.1, 1, false, 12, 13, 14, 11.5, 14.5)]
    [InlineData(10, 10, 1, false, 9, 10, 11, 8.5, 11.5)]
    [InlineData(-0.12, 0.83, 0.1, true, 0, 0.5, 1, -0.25, 1.25)]
    [InlineData(-0.9, -0.2, 0.1, true, -1, -0.5, 0, -1.25, 0.25)]
    [InlineData(double.NaN, double.NaN, 1, false, -1, 0, 1, -1.5, 1.5)]
    public void Three_round_numbers_around_the_data(double min, double max, double least, bool withZero, double a, double b, double c, double low, double high) =>
        AssertScale(GraphScale.Fit(min, max, least, withZero), [a, b, c], low, high);

    [Fact]
    public void Fixed_numbers_give_way_to_data_that_does_not_fit()
    {
        AssertScale(GraphScale.Fixed(80, 120, 62, 331), [80, 200, 320], 20, 380);
        AssertScale(GraphScale.Fixed(80, 120, 0, 331), [0, 200, 400], -100, 500);
        AssertScale(GraphScale.Fixed(0, 50, double.NaN, double.NaN), [0, 50, 100], -25, 125);
    }

    [Fact]
    public void Places_get_whole_numbers()
    {
        for (var min = 1; min <= 22; min++)
        {
            for (var max = min; max <= 22; max++)
            {
                var scale = GraphScale.Fit(min, max, 1, whole: true);
                Assert.True(scale.Marks.All(double.IsInteger), $"P{min} to P{max}: {string.Join(", ", scale.Marks)}");
            }
        }
    }

    /// <summary>A line on the graph's very edge would be drawn half cut.</summary>
    [Theory]
    [InlineData(1, 5, 1)]
    [InlineData(0, 25, 1)]
    [InlineData(-0.5, 2.49, 1)]
    public void Data_keeps_clear_of_the_edges(double min, double max, double least)
    {
        foreach (var scale in new[] { GraphScale.Fit(min, max, least), GraphScale.Fixed(0, least, min, max) })
        {
            var room = (scale.Marks[1] - scale.Marks[0]) * 0.05;
            Assert.True(scale.Low + room <= min && scale.High - room >= max, $"{min} to {max} in {scale.Low} to {scale.High}");
        }
    }

    [Fact]
    public void Categories_have_a_number_each() => AssertScale(GraphScale.Categories(4), [0, 1, 2, 3], -0.5, 3.5);

    [Fact]
    public void Any_data_fits()
    {
        var random = new Random(28);
        for (var i = 0; i < 2000; i++)
        {
            var size = Math.Pow(10, random.Next(-3, 6));
            var (min, withZero) = ((random.NextDouble() - 0.5) * size * 4, random.Next(2) == 0);
            var max = min + random.NextDouble() * size;
            var scale = GraphScale.Fit(min, max, 0.001, withZero);
            Assert.Equal(3, scale.Marks.Count);
            var step = scale.Marks[1] - scale.Marks[0];
            Assert.Equal(step, scale.Marks[2] - scale.Marks[1], step * 1e-6);
            Assert.True(scale.Low <= min && scale.High >= max, $"{min} to {max} in {scale.Low} to {scale.High}");
            Assert.True(!withZero || scale.Marks.Contains(0));
        }
    }
}
