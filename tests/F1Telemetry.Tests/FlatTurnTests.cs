using F1Telemetry.Core.Tracks;

namespace F1Telemetry.Tests;

public sealed class FlatTurnTests
{
    private static (double Width, double Height) Turned(IReadOnlyList<TrackPoint> line)
    {
        var angle = FlatTurn.Angle(line);
        var turned = line.Select(p => FlatTurn.Turn(p, angle)).ToList();
        return (turned.Max(p => p.X) - turned.Min(p => p.X), turned.Max(p => p.Z) - turned.Min(p => p.Z));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(130)]
    public void A_long_shape_is_laid_flat(double degrees)
    {
        TrackPoint[] shape = [new(0, 0), new(100, 0), new(100, 10), new(0, 10)];
        var line = shape.Select(p => FlatTurn.Turn(p, degrees * Math.PI / 180)).ToList();

        var (width, height) = Turned(line);

        Assert.True(height <= 13, $"{height:0.0} high");
        Assert.True(width >= 99, $"{width:0.0} wide");
    }

    [Fact]
    public void Every_track_ends_up_wider_than_high()
    {
        var tracks = new TrackLibrary(Path.Combine(AppContext.BaseDirectory, "track_maps"));
        var seen = 0;
        foreach (var outline in Enumerable.Range(0, 50).Select(tracks.ForTrackId).OfType<TrackOutline>())
        {
            var (width, height) = Turned(outline.Centerline);
            Assert.True(width > height, $"{outline.Name}: {width:0} x {height:0}");
            seen++;
        }

        Assert.True(seen > 20, $"{seen} tracks");
    }

    [Fact]
    public void Nothing_to_turn_is_not_turned() => Assert.Equal(0, FlatTurn.Angle([]));
}
