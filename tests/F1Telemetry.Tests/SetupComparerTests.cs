using F1Telemetry.Core.Models;
using F1Telemetry.Core.Setups;

namespace F1Telemetry.Tests;

public sealed class SetupComparerTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly double[] Offsets = [-.3, -.2, -.2, -.1, 0, 0, .1, .2, .2, .3];
    private static readonly LapCorrection NoCorrection = new(0, new Dictionary<string, double>());

    /// <summary>Ten laps around <paramref name="centre"/>; at scale 1 their spread is 0.297 s.</summary>
    private static List<SetupLap> Laps(double centre, double scale = 1, string compound = "Medium", WeatherBucket weather = WeatherBucket.Dry,
        TestKind kind = TestKind.TimeTrial, double fuel = 10, int age = 3, int? temperature = 30, int session = 0) =>
        [.. Offsets.Select((o, i) => Lap(centre + scale * o, i + 1) with
        {
            SessionStart = Day.AddHours(session), Compound = compound, Weather = weather, Kind = kind, FuelKg = fuel, TyreAge = age, TrackTemperature = temperature,
        })];

    private static SetupLap Lap(double seconds, int number = 50) =>
        new(Day, number, "Medium", WeatherBucket.Dry, TestKind.TimeTrial, seconds, 10, 3, true, 30, new WheelValues(1, 1, 2, 2));

    private static SetupComparison Compare(IReadOnlyList<SetupLap> before, IReadOnlyList<SetupLap> after) => SetupComparer.Compare(before, after, NoCorrection);

    [Fact]
    public void Progress_counts_the_setup_that_lacks_laps()
    {
        Assert.Equal(new SetupTestProgress(true, 5, 8), Compare(Laps(85), [.. Laps(84.5).Take(5)]).Progress);
        Assert.Equal(new SetupTestProgress(false, 3, 8), Compare([.. Laps(85).Take(3)], Laps(84.5)).Progress);
        Assert.Equal(new SetupTestProgress(true, 0, 8), Compare([], []).Progress);
        Assert.Equal(new SetupTestProgress(true, 10, 13), Compare(Laps(85), Laps(84.7)).Progress);
        Assert.Null(Compare(Laps(85), Laps(84.5)).Progress);
    }

    [Fact]
    public void Seven_laps_are_not_enough()
    {
        var result = Compare([.. Laps(85).Take(7)], Laps(84));

        Assert.Equal(SetupVerdict.NeedLaps, result.Verdict);
        Assert.Equal((1, 0), (result.MoreBefore, result.MoreAfter));
        Assert.Equal((7, 10), (result.Before.Laps, result.After.Laps));
    }

    [Fact]
    public void Laps_on_one_setup_only_ask_for_the_other()
    {
        var result = Compare(Laps(85), [.. Laps(85).Take(2)]);

        Assert.Equal(SetupVerdict.NeedLaps, result.Verdict);
        Assert.Equal((0, 6), (result.MoreBefore, result.MoreAfter));
        Assert.Equal(85, result.Before.TypicalSeconds!.Value, 3);
    }

    [Fact]
    public void Faster_by_more_than_the_margin()
    {
        var result = Compare(Laps(85), Laps(84.5));

        Assert.Equal(SetupVerdict.Faster, result.Verdict);
        Assert.Equal(-0.5, result.Difference!.Value, 0.001);
        Assert.Equal(0.332, result.Margin!.Value, 0.001);
        Assert.Equal(0.297, result.Before.SpreadSeconds!.Value, 0.001);
        Assert.Equal(new WheelValues(1, 1, 2, 2), result.After.WearPerLap);
    }

    [Fact]
    public void Slower_by_more_than_the_margin() => Assert.Equal(SetupVerdict.Slower, Compare(Laps(85), Laps(85.5)).Verdict);

    [Fact]
    public void Same_pace_is_no_big_difference() => Assert.Equal(SetupVerdict.NoBigDifference, Compare(Laps(85), Laps(85)).Verdict);

    [Fact]
    public void A_small_gap_asks_for_more_laps()
    {
        var result = Compare(Laps(85), Laps(84.7));

        Assert.Equal(SetupVerdict.NeedMoreLaps, result.Verdict);
        Assert.Equal((3, 3), (result.MoreBefore, result.MoreAfter));
    }

    [Fact]
    public void A_gap_that_needs_too_many_laps_is_too_close() => Assert.Equal(SetupVerdict.TooClose, Compare(Laps(85, 3), Laps(84.8, 3)).Verdict);

    [Fact]
    public void Half_the_spread_over_15_laps_is_steadier()
    {
        Assert.Equal(SetupVerdict.Steadier, Compare([.. Laps(85), .. Laps(85)], [.. Laps(85, 0.4), .. Laps(85, 0.4)]).Verdict);
        Assert.NotEqual(SetupVerdict.Steadier, Compare(Laps(85), Laps(85, 0.4)).Verdict);
    }

    [Fact]
    public void Spins_and_cool_down_laps_count_as_slow()
    {
        var clean = Compare(Laps(85), Laps(84.5));
        var result = Compare(Laps(85), [.. Laps(84.5), Lap(95), Lap(95, 51)]);

        Assert.Equal(2, result.After.SlowLaps);
        Assert.Equal(10, result.After.Laps);
        Assert.Equal(clean.After.TypicalSeconds, result.After.TypicalSeconds);
        Assert.Equal(clean.Verdict, result.Verdict);
    }

    [Fact]
    public void Invalid_laps_stay_out()
    {
        var result = Compare(Laps(85), [.. Laps(85), Lap(80) with { IsValid = false }]);

        Assert.Equal(1, result.After.InvalidLaps);
        Assert.Equal(10, result.After.Laps);
        Assert.Equal(0, result.After.SlowLaps);
        Assert.Equal(85, result.After.TypicalSeconds!.Value, 3);
    }

    [Fact]
    public void Fuel_and_tyre_age_dont_make_a_winner()
    {
        var fuel = SetupComparer.Compare(Laps(85, fuel: 10), Laps(85.6, fuel: 30), new LapCorrection(0.03, new Dictionary<string, double>()));
        Assert.Equal(SetupVerdict.NoBigDifference, fuel.Verdict);
        Assert.Equal(0, fuel.Difference!.Value, 3);
        Assert.Equal(85.3, fuel.Before.TypicalSeconds!.Value, 3); // at the fuel between the two, so it still looks like a lap driven

        var age = SetupComparer.Compare(Laps(85, age: 2), Laps(85.5, age: 12), new LapCorrection(0, new Dictionary<string, double> { ["Medium"] = 0.05 }));
        Assert.Equal(0, age.Difference!.Value, 3);
    }

    [Fact]
    public void Softs_against_hards_cant_be_compared()
    {
        Assert.Equal(SetupVerdict.NothingComparable, Compare(Laps(85, compound: "Soft"), Laps(86, compound: "Hard")).Verdict);
        Assert.Equal(SetupVerdict.NothingComparable, Compare(Laps(85), Laps(95, weather: WeatherBucket.Wet)).Verdict);
        Assert.Equal(SetupVerdict.NothingComparable, Compare(Laps(85), Laps(86, kind: TestKind.Race)).Verdict);
    }

    [Fact]
    public void Groups_are_weighted_by_their_laps()
    {
        var result = Compare([.. Laps(85), .. Laps(85), .. Laps(86, compound: "Hard")], [.. Laps(84.4), .. Laps(84.4), .. Laps(86, compound: "Hard")]);

        Assert.Equal(-0.4, result.Difference!.Value, 0.001);
        Assert.Equal(30, result.Before.Laps);
    }

    [Fact]
    public void A_few_laps_on_the_same_tyres_ask_for_more_on_them()
    {
        var result = Compare(Laps(85, compound: "Soft"), [.. Laps(85, compound: "Soft").Take(2), .. Laps(86).Take(1)]);

        Assert.Equal(SetupVerdict.NeedLaps, result.Verdict);
        Assert.Equal((0, 6), (result.MoreBefore, result.MoreAfter));
        Assert.Equal(new LapGroup("Soft", WeatherBucket.Dry, TestKind.TimeTrial), result.Where);
        Assert.Equal((10, 2, 1), (result.Before.Laps, result.After.Laps, result.After.OtherLaps));
    }

    [Theory]
    [InlineData(10, 0, 3, 0)]
    [InlineData(10, 0, 3, 30)]
    [InlineData(10, 0, 0, 10)]
    [InlineData(10, 0, 2, 1)]
    [InlineData(3, 10, 3, 2)]
    [InlineData(2, 2, 2, 2)]
    [InlineData(5, 0, 0, 0)]
    public void Driving_the_laps_asked_for_gives_a_verdict(int softsBefore, int mediumsBefore, int softsAfter, int mediumsAfter)
    {
        static IEnumerable<SetupLap> Some(int laps, string compound) =>
            Enumerable.Range(0, laps).Select(n => Lap(85 + Offsets[n % Offsets.Length], n + 1) with { Compound = compound });
        List<SetupLap> before = [.. Some(softsBefore, "Soft"), .. Some(mediumsBefore, "Medium")];
        List<SetupLap> after = [.. Some(softsAfter, "Soft"), .. Some(mediumsAfter, "Medium")];

        var asked = Compare(before, after);
        Assert.True(asked.Verdict is SetupVerdict.NeedLaps or SetupVerdict.NothingComparable);
        Assert.InRange(asked.MoreBefore + asked.MoreAfter, 1, 12);
        before.AddRange(Some(asked.MoreBefore, asked.Where!.Value.Compound));
        after.AddRange(Some(asked.MoreAfter, asked.Where!.Value.Compound));

        var result = Compare(before, after);
        Assert.False(result.Verdict is SetupVerdict.NeedLaps or SetupVerdict.NothingComparable);
        Assert.NotNull(result.Difference);
    }

    [Fact]
    public void Laps_are_asked_for_where_the_fewest_are_missing()
    {
        // Three and three on Softs, but ten on Mediums already: three more there settle it, against five and five.
        var result = Compare([.. Laps(85, compound: "Soft").Take(3), .. Laps(86)], [.. Laps(85, compound: "Soft").Take(3), .. Laps(86).Take(2)]);

        Assert.Equal(SetupVerdict.NeedLaps, result.Verdict);
        Assert.Equal("Medium", result.Where!.Value.Compound);
        Assert.Equal((0, 3), (result.MoreBefore, result.MoreAfter));
    }

    [Fact]
    public void Two_laps_on_other_tyres_cant_be_compared_either()
    {
        var result = Compare(Laps(85, compound: "Soft"), [.. Laps(86).Take(2)]);

        Assert.Equal(SetupVerdict.NothingComparable, result.Verdict);
        Assert.Equal((0, 8), (result.MoreBefore, result.MoreAfter));
        Assert.Equal(("Soft", "Medium"), (result.Where!.Value.Compound, result.Apart!.Value.Compound));
    }

    [Fact]
    public void Learning_the_track_is_noted()
    {
        Assert.True(Compare(Laps(85, session: 0), Laps(84.5, session: 1)).LearnedTheTrack);
        Assert.False(Compare([.. Laps(85, session: 0), .. Laps(85, session: 2)], Laps(84.5, session: 1)).LearnedTheTrack);
        Assert.False(Compare(Laps(85, session: 1), Laps(84.5, session: 0)).LearnedTheTrack);
    }

    [Fact]
    public void A_hot_track_is_noted()
    {
        Assert.Equal(15, Compare(Laps(85, temperature: 25), Laps(85, temperature: 40)).TemperatureGap);
        Assert.Equal(-15, Compare(Laps(85, temperature: 40), Laps(85, temperature: 25)).TemperatureGap);
        Assert.Null(Compare(Laps(85, temperature: 25), Laps(85, temperature: 33)).TemperatureGap);
        Assert.Null(Compare(Laps(85, temperature: null), Laps(85, temperature: 33)).TemperatureGap);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    public void Identical_setups_rarely_get_a_winner(int laps)
    {
        var random = new Random(1);
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        List<SetupLap> Drive() => [.. Enumerable.Range(1, laps).Select(n => Lap(85 + 0.3 * Normal(), n))];

        const int tests = 2000;
        var winners = Enumerable.Range(0, tests)
            .Count(_ => Compare(Drive(), Drive()).Verdict is SetupVerdict.Faster or SetupVerdict.Slower or SetupVerdict.Steadier);

        Assert.InRange((double)winners / tests, 0.01, 0.15);
    }

    /// <summary>The same laps split over compounds: a group of three must not look certain because its laps happen to lie close.</summary>
    [Theory]
    [InlineData(5, 5)]
    [InlineData(8, 3)]
    [InlineData(10, 3, 3)]
    [InlineData(3, 3, 3)]
    public void Laps_split_over_tyres_dont_make_winners(params int[] groups)
    {
        const int tests = 3000;
        var random = new Random(2);
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        List<SetupLap> Drive(double centre) => [.. groups.SelectMany((laps, g) =>
            Enumerable.Range(1, laps).Select(n => Lap(centre + g + 0.3 * Normal(), n) with { Compound = $"C{g}" }))];

        var alike = Enumerable.Range(0, tests).Count(_ => Compare(Drive(85), Drive(85)).Verdict is SetupVerdict.Faster or SetupVerdict.Slower or SetupVerdict.Steadier);
        var better = Enumerable.Range(0, tests).Count(_ => Compare(Drive(85), Drive(84.5)).Verdict is SetupVerdict.Faster);

        Assert.InRange((double)alike / tests, 0, 0.1);
        Assert.InRange((double)better / tests, 0.65, 1);
    }

    [Fact]
    public void No_laps_at_all()
    {
        var result = Compare([], []);

        Assert.Equal(SetupVerdict.NeedLaps, result.Verdict);
        Assert.Equal((8, 8), (result.MoreBefore, result.MoreAfter));
        Assert.Null(result.Difference);
        Assert.Null(result.Before.TypicalSeconds);
        Assert.Null(result.Before.WearPerLap);
        Assert.False(result.LearnedTheTrack);
    }
}
