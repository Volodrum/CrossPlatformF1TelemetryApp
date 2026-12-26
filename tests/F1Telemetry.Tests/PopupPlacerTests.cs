using F1Telemetry.Core.Layout;

namespace F1Telemetry.Tests;

public sealed class PopupPlacerTests
{
    private const double Width = 200, Height = 120, AreaWidth = 1000, AreaHeight = 470;

    private static bool Covers((double X, double Y) at, (double X, double Y) p, double margin) =>
        p.X > at.X - margin && p.X < at.X + Width + margin && p.Y > at.Y - margin && p.Y < at.Y + Height + margin;

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 0)]
    [InlineData(0, 470)]
    [InlineData(1000, 470)]
    [InlineData(500, 235)]
    public void It_stays_inside_and_off_what_it_is_about(double x, double y)
    {
        (double X, double Y)[] zone = [.. Enumerable.Range(-10, 21).Select(i => (x + i * 8.0, y))];

        var at = PopupPlacer.Place(Width, Height, AreaWidth, AreaHeight, zone, (x, y));

        Assert.InRange(at.X, 6, AreaWidth - Width - 6);
        Assert.InRange(at.Y, 6, AreaHeight - Height - 6);
        Assert.DoesNotContain(zone, p => Covers(at, p, 14));
    }

    [Fact]
    public void It_is_as_near_as_it_can_be()
    {
        var at = PopupPlacer.Place(Width, Height, AreaWidth, AreaHeight, [(500, 235)], (500, 235));

        var middle = (X: at.X + Width / 2, Y: at.Y + Height / 2);
        Assert.InRange(Math.Sqrt(Math.Pow(middle.X - 500, 2) + Math.Pow(middle.Y - 235, 2)), 0, Height / 2 + 14 + 24);
    }

    [Fact]
    public void Without_room_it_covers_the_least()
    {
        // Points all over but for the right-hand side, where only every third column has them.
        var points = from i in Enumerable.Range(0, 20)
                     from j in Enumerable.Range(0, 10)
                     where i < 12 || i % 3 == 0
                     select (i * 50.0, j * 47.0);

        var at = PopupPlacer.Place(Width, Height, AreaWidth, AreaHeight, [.. points], (0, 0));

        Assert.True(at.X > 550, $"placed at {at.X:0}");
    }

    [Fact]
    public void An_area_smaller_than_the_box_gives_its_corner() =>
        Assert.Equal((0, 0), PopupPlacer.Place(Width, Height, 150, 100, [(10, 10)], (10, 10)));
}
