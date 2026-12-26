using System.Text.RegularExpressions;
using F1Telemetry.Core.Localization;

namespace F1Telemetry.Tests;

/// <summary><see cref="Loc"/> is app-wide state: these tests switch it, so they never run alongside other tests.</summary>
[CollectionDefinition(nameof(LocalizationTests), DisableParallelization = true)]
public sealed class LocalizationCollection;

[Collection(nameof(LocalizationTests))]
public sealed partial class LocalizationTests
{
    private static void InUkrainian(Action test)
    {
        try
        {
            Loc.Use(Loc.Ukrainian);
            test();
        }
        finally
        {
            Loc.Use(Loc.English);
        }
    }

    [Fact]
    public void English_leaves_every_text_alone()
    {
        Loc.Use(Loc.English);

        Assert.Equal("Start / stop recording", Loc.T("Start / stop recording"));
        Assert.Equal("12 laps", Loc.T("12 laps"));
    }

    [Fact]
    public void Ukrainian_translates_whole_texts_and_keeps_unknown_ones() => InUkrainian(() =>
    {
        Assert.Equal("Почати / зупинити запис", Loc.T("Start / stop recording"));
        Assert.Equal("Monza", Loc.T("Monza"));
        Assert.Equal("1:23.456", Loc.T("1:23.456"));
    });

    [Theory]
    [InlineData("1 lap", "1 коло")]
    [InlineData("3 laps", "3 кола")]
    [InlineData("5 laps", "5 кіл")]
    [InlineData("11 laps", "11 кіл")]
    [InlineData("21 laps", "21 коло")]
    [InlineData("24 laps", "24 кола")]
    public void Counts_agree_with_their_number(string english, string ukrainian) => InUkrainian(() => Assert.Equal(ukrainian, Loc.T(english)));

    [Theory]
    [InlineData("RACE PLAN #2", "ПЛАН ГОНКИ #2")]
    [InlineData("START FUEL · PLAN #2", "ПАЛЬНЕ НА СТАРТІ · ПЛАН #2")]
    [InlineData("13.0 laps", "13.0 кіл")]
    [InlineData("Save 0.15 kg every lap (8 %) to reach the flag.", "Економте 0.15 кг щокола (8 %), щоб доїхати до фінішу.")]
    [InlineData("SHOW 5 MORE", "ПОКАЗАТИ ЩЕ 5")]
    [InlineData("9 RUNS LEFT FOR BETTER PLANS", "ЩЕ 9 ЗАЇЗДІВ ДЛЯ КРАЩИХ ПЛАНІВ")]
    public void The_hubs_texts_are_translated(string english, string ukrainian) => InUkrainian(() => Assert.Equal(ukrainian, Loc.T(english)));

    [Fact]
    public void Labels_built_of_parts_are_translated_part_by_part() => InUkrainian(() =>
    {
        Assert.Equal("Monza · Гонка · 12 кіл", Loc.T("Monza · Race · 12 laps"));
        Assert.Equal("Жоден план із не більше ніж 2 піт-стопами не тримає кожен комплект у межах ресурсу на 12 кіл з доступними комплектами (Soft і Medium).",
            Loc.T("No plan with up to 2 stops keeps every set within its tyre life over 12 laps with the sets available (soft and medium)."));
    });

    [Fact]
    public void The_fuel_guide_with_its_note_on_short_runs_is_translated() => InUkrainian(() =>
    {
        var text = Loc.T("one run of 3+ laps on the soft (15 laps from 25 kg) (2 shorter runs on the soft left out: a run of 1–2 laps after an out-lap starts on a full battery), typical F1 value used");
        Assert.StartsWith("один заїзд з 3+ кіл на ", text);
        Assert.Contains("(15 кіл з 25 кг)", text);
        Assert.Contains("коротші заїзди", text);
        Assert.EndsWith("використано типове значення F1", text);
        Assert.Equal("1 / 2 ЗАЇЗДІВ", Loc.T("1 / 2 RUNS"));
        Assert.Equal("ТИП СЕСІЇ", Loc.T("SESSION TYPE"));
    });

    [Fact]
    public void What_saving_the_settings_did_is_translated() => InUkrainian(() =>
    {
        Assert.Equal("Збережено о 3:36:19 PM.", Loc.T("Saved 3:36:19 PM."));
        Assert.Equal("Збережено о 15:36:19. Тепер застосунок слухає UDP-порт 20778.", Loc.T("Saved 15:36:19. Now listening on UDP port 20778."));
        Assert.Equal("Збережено о 15:36:19. Не вдалося слухати UDP-порт 20778: його використовує інша програма. Перезапустіть застосунок, щоб застосувати межу зносу.",
            Loc.T("Saved 15:36:19. Can't listen on UDP port 20778: another program is using it. Restart the app to apply the wear limit."));
    });

    [Fact]
    public void Capitals_find_their_key_in_any_case() => InUkrainian(() =>
    {
        Assert.Equal("ПЛАН ГОНКИ", Loc.T("RACE PLAN"));
        Assert.Equal("МОДЕЛЬ БОЛІДА · MONZA · F1 26 · ВИВЧЕНО ЗА 30 КОЛАМИ", Loc.T("CAR MODEL · MONZA · F1 26 · LEARNED FROM 30 LAPS"));
    });

    [Fact]
    public void Spacing_around_a_text_is_kept() => InUkrainian(() => Assert.Equal(" · макс. ", Loc.T(" · top ")));

    [Fact]
    public void Plural_forms_follow_the_Ukrainian_rule()
    {
        Assert.Equal(0, Loc.UkrainianForm(1));
        Assert.Equal(0, Loc.UkrainianForm(101));
        Assert.Equal(1, Loc.UkrainianForm(2));
        Assert.Equal(1, Loc.UkrainianForm(34));
        Assert.Equal(2, Loc.UkrainianForm(11));
        Assert.Equal(2, Loc.UkrainianForm(14));
        Assert.Equal(2, Loc.UkrainianForm(0));
        Assert.Equal(1, Loc.UkrainianForm(2.5));
    }

    [Fact]
    public void Every_translation_fills_only_holes_its_key_has()
    {
        var table = typeof(Loc).GetMethod("Load", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [Loc.Ukrainian]) as Dictionary<string, string>;

        Assert.NotNull(table);
        Assert.True(table.Count > 500, $"only {table.Count} Ukrainian texts loaded");
        foreach (var (key, value) in table)
        {
            var holes = Hole().Matches(key).Select(m => m.Groups[1].Value).ToHashSet();
            foreach (Match slot in Hole().Matches(value))
            {
                Assert.True(holes.Contains(slot.Groups[1].Value), $"\"{value}\" fills hole {slot.Groups[1].Value}, which \"{key}\" doesn't have");
            }
        }
    }

    [GeneratedRegex(@"\{(\d+)(?:\|[^{}]*)?\}")]
    private static partial Regex Hole();
}
