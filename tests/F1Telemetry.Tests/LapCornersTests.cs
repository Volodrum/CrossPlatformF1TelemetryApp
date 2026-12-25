using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Models;

namespace F1Telemetry.Tests;

public class LapCornersTests
{
    /// <summary>A lap at 180 km/h (50 m/s), 60 samples a second, turning at each stretch's lateral g.</summary>
    private static List<TelemetrySample> Lap(params (double Metres, double G)[] stretches)
    {
        var samples = new List<TelemetrySample>();
        double d = 0, end = 0;
        foreach (var (metres, g) in stretches)
        {
            for (end += metres; d < end; d += 50 / 60.0)
            {
                samples.Add(new TelemetrySample { LapDistance = d, SessionTime = 100 + d / 50, Speed = 180, GForceLat = g });
            }
        }

        return samples;
    }

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 8, expected + 8);

    [Fact]
    public void A_straight_has_no_corners() => Assert.Empty(LapCorners.Find(Lap((1000, 0.2))));

    [Fact]
    public void One_bend_is_one_corner()
    {
        var corner = Assert.Single(LapCorners.Find(Lap((300, 0), (100, 2), (300, 0))));
        Assert.Equal(1, corner.Number);
        Near(300, corner.Start);
        Near(400, corner.End);
    }

    [Fact]
    public void A_chicane_is_two_corners() =>
        Assert.Equal([1, 2], LapCorners.Find(Lap((300, 0), (60, 2), (60, -2), (300, 0))).Select(c => c.Number));

    [Fact]
    public void A_short_bump_is_not_a_corner() => Assert.Empty(LapCorners.Find(Lap((300, 0), (10, 2), (300, 0))));

    [Fact]
    public void A_short_lift_does_not_split_a_corner_but_a_straight_does()
    {
        Assert.Single(LapCorners.Find(Lap((300, 0), (100, 2), (20, 0), (100, 2), (300, 0))));
        Assert.Equal(2, LapCorners.Find(Lap((300, 0), (100, 2), (60, 0), (100, 2), (300, 0))).Count);
    }

    [Fact]
    public void Laps_without_g_data_or_samples_have_no_corners()
    {
        Assert.Empty(LapCorners.Find(Lap((1000, 0))));
        Assert.Empty(LapCorners.Find([]));
    }

    [Fact]
    public void A_flashback_does_not_repeat_a_corner()
    {
        var lap = Lap((300, 0), (100, 2), (300, 0));
        var again = lap.Where(s => s.LapDistance >= 250).Select(s => new TelemetrySample
        {
            LapDistance = s.LapDistance, SessionTime = s.SessionTime + 20, Speed = 180, GForceLat = s.GForceLat,
        });
        Assert.Single(LapCorners.Find([.. lap, .. again]));
    }
}
