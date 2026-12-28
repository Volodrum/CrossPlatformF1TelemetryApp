using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Localization;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

/// <summary>A figure of this session over the others' and the difference.</summary>
/// <param name="Others">"others 2.10"; empty when there is nobody to compare with.</param>
/// <param name="Difference">Empty when either side is missing.</param>
public sealed record ComparedFigure(string Value, string Unit, string Others, string Difference, IBrush Brush, string? Tip)
{
    public bool HasOthers => Others.Length > 0;

    /// <param name="round">To what is shown, so that the difference is the one between the two numbers on screen.</param>
    /// <param name="difference">From the rounded values: this session's and the others'.</param>
    /// <param name="moreIsWorse">A higher figure is the worse one.</param>
    /// <param name="others">Null: nobody to compare with, so not even a dash.</param>
    public static ComparedFigure Of(double? own, Compared? others, string unit, Func<double, double> round, Func<double, string> text, Func<double, double, string> difference,
        string? tip, string? whyNone, bool moreIsWorse = true)
    {
        var (mine, theirs) = (own is { } o ? round(o) : (double?)null, others?.Value is { } t ? round(t) : (double?)null);
        var lines = new List<string>();
        if (mine is null && whyNone is not null)
        {
            lines.Add(Loc.T(whyNone));
        }

        if (tip is not null)
        {
            lines.Add(tip);
        }

        if (others is { Value: null })
        {
            lines.Add(Loc.T(others.WhyNone));
        }

        var gap = (mine - theirs) switch { null => 0, var d => Math.Sign(Math.Round(d.Value, 6)) };
        return new ComparedFigure(
            mine is { } m ? text(m) : "—",
            unit,
            others is null ? "" : theirs is { } shown ? Loc.F("others {0}", text(shown)) : Loc.T("others —"),
            mine is null || theirs is null ? "" : gap == 0 ? "±0" : difference(mine.Value, theirs.Value),
            gap == 0 ? Palette.TextLo : gap > 0 == moreIsWorse ? Palette.Slower : Palette.Faster,
            lines.Count > 0 ? string.Join("\n", lines) : null);
    }

    public static string Signed(double value, string format) => value.ToString($"+{format};−{format}", CultureInfo.InvariantCulture);
}

/// <summary>The others' side of a figure, and why it is missing when it is.</summary>
public sealed record Compared(double? Value, string WhyNone);

/// <summary>A stint and what it says about its tyre.</summary>
public sealed class StintRowViewModel
{
    public StintRowViewModel(StintComparison row, LapRecord? first, FuelEffect fuelEffect, bool hasOthers)
    {
        var stint = row.Stint;
        Stint = row;
        Name = $"{stint.Compound.ToUpperInvariant()} {(first is { ActualCompound: not "Unknown" } ? first.ActualCompound : "")}".Trim();
        Laps = Loc.F("L{0} · {1} clean", $"{stint.StartLap}–{stint.EndLap}", row.CleanLaps);
        Note = hasOthers && row.Others is null ? "First run on this tyre here" : "";

        const string noClean = "No clean lap in this stint: pit, safety car and out-laps don't count.";
        const string notMeasured = "Your other sessions here couldn't measure it.";
        var wear = stint.AverageWearPerLap;
        var worst = Enumerable.Range(0, WheelValues.Names.Length).MaxBy(i => wear[i]);
        var otherLengths = row.FromOtherLengths ? "\n" + Loc.T("Your other sessions ran this tyre only at other race lengths.") : "";
        Compared? Others(double? value) => row.Others is null ? null : new Compared(value, notMeasured);

        Figures =
        [
            ComparedFigure.Of(row.Own.CleanPace, Others(row.Others?.CleanPace), "", v => Math.Round(v, 3), v => TimeFormat.Lap(v * 1000), (a, b) => ComparedFigure.Signed(a - b, "0.000"),
                Loc.T("The average of the clean laps.") + (row.Others is null ? "" : "\n" + Loc.T("The others' is for the same laps: the same tyre age and fuel.") + " " + Loc.T("Weather and track conditions aren't corrected for.")), noClean),
            ComparedFigure.Of(row.Own.SlowerPerLap, Others(row.Others?.SlowerPerLap), "s", v => Math.Round(v, 3), v => ComparedFigure.Signed(v, "0.000"), (a, b) => ComparedFigure.Signed(a - b, "0.000"),
                Loc.F("What each lap on the tyre adds, without the fuel's part: {0} s/kg, {1}.", fuelEffect.SecondsPerKg.ToString("0.000", CultureInfo.InvariantCulture), fuelEffect.Basis) + otherLengths,
                row.CleanLaps == 0 ? noClean : row.CleanLaps < 2 ? "Needs 2 clean laps or more in the stint." : "The clean laps are too uneven to say."),
            ComparedFigure.Of(row.Own.WearPerLap, Others(row.Others?.WearPerLap), row.Own.WearPerLap is null ? "" : $"% {WheelValues.ShortNames[worst]}", v => Math.Round(v, 2), v => v.ToString("0.00", CultureInfo.InvariantCulture),
                (a, b) => Math.Round((a / b - 1) * 100) is var p && p == 0 ? "±0 %" : ComparedFigure.Signed(p, "0") + " %",
                row.Own.WearPerLap is null ? null : Loc.F("Per lap, of the most worn tyre: {0}.", Loc.T(WheelValues.Names[worst].ToLowerInvariant())) + otherLengths, row.CleanLaps == 0 ? noClean : "No tyre wear was recorded."),
            ComparedFigure.Of(row.Own.LifeLaps, Others(row.Others?.LifeLaps), row.Own.LifeLaps is null ? "" : "laps", Math.Floor, v => v.ToString("0", CultureInfo.InvariantCulture), (a, b) => ComparedFigure.Signed(a - b, "0"),
                Loc.T("Laps from a fresh set until the most worn tyre reaches the wear limit.") + otherLengths, row.CleanLaps == 0 ? noClean : "No tyre wear was recorded.", moreIsWorse: false),
        ];
    }

    public StintComparison Stint { get; }

    public string Compound => Stint.Stint.Compound;

    /// <summary>"MEDIUM C3".</summary>
    public string Name { get; }

    public string Laps { get; }

    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    /// <summary>Clean pace, slower each lap, wear, tyre life.</summary>
    public IReadOnlyList<ComparedFigure> Figures { get; }
}

public sealed class StopRowViewModel
{
    public StopRowViewModel(StopComparison row, bool hasOthers)
    {
        Stop = row.Stop;
        var behind = Stop.Neutralisation switch { Neutralisation.SafetyCar => "Under a safety car, as the others' stops here.", Neutralisation.VirtualSafetyCar => "Under a virtual safety car, as the others' stops here.", _ => null };
        var tip = Stop.PitLaneSeconds is { } lane
            ? Loc.T($"Pit lane {lane:0.0} s · stationary {Stop.StationarySeconds ?? 0:0.0} s")
            : Loc.T("Pit-lane timer not recorded (older recording)");
        Loss = ComparedFigure.Of(Stop.LossSeconds, hasOthers ? new Compared(row.OthersLoss, "Your other sessions here have no stop like this one.") : null, "s lost", v => Math.Round(v, 1),
            v => v.ToString("0.0", CultureInfo.InvariantCulture), (a, b) => ComparedFigure.Signed(a - b, "0.0"), behind is null || row.OthersLoss is null ? tip : $"{tip}\n{Loc.T(behind)}", null);
    }

    public PitStopAnalysis Stop { get; }

    public string Laps => $"L{Stop.InLap}–{Stop.OutLap}";

    public string FromCompound => Stop.FromCompound;

    public string ToCompound => Stop.ToCompound;

    /// <summary>"SC" or "VSC" when it was made under one.</summary>
    public string Behind => Stop.Neutralisation switch { Neutralisation.SafetyCar => "SC", Neutralisation.VirtualSafetyCar => "VSC", _ => "" };

    public ComparedFigure Loss { get; }
}

/// <summary>The open session's stints, stops and fuel beside the other sessions at its track.</summary>
public sealed partial class StintsViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsAlone))]
    public partial SessionComparison? Comparison { get; private set; }

    [ObservableProperty] public partial IReadOnlyList<StintRowViewModel> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStops))]
    public partial IReadOnlyList<StopRowViewModel> Stops { get; private set; } = [];

    [ObservableProperty] public partial ComparedFigure? Fuel { get; private set; }

    public bool HasStops => Stops.Count > 0;

    /// <summary>The first session at the track.</summary>
    public bool IsAlone => Comparison is { OtherSessions: 0 };

    public string Title => Comparison?.OtherSessions switch
    {
        null or 0 => "Stints",
        1 => "Stints beside your other session here",
        var others => $"Stints beside your {others} other sessions here",
    };

    public void Show(SessionComparison? comparison, IReadOnlyList<LapRecord> laps)
    {
        var hasOthers = comparison is { OtherSessions: > 0 };
        Rows = [.. (comparison?.Stints ?? []).Select(s => new StintRowViewModel(s, laps.FirstOrDefault(l => l.LapNumber == s.Stint.StartLap), comparison!.FuelEffect, hasOthers))];
        Stops = [.. (comparison?.Stops ?? []).Select(s => new StopRowViewModel(s, hasOthers))];
        Fuel = comparison is null ? null : ComparedFigure.Of(comparison.FuelPerLap, hasOthers ? new Compared(comparison.OthersFuelPerLap, "Your other sessions here couldn't measure it.") : null,
            "kg a lap", v => Math.Round(v, 2), v => v.ToString("0.00", CultureInfo.InvariantCulture), (a, b) => ComparedFigure.Signed(a - b, "0.00"), null, "No clean lap to measure the fuel on.");
        Comparison = comparison;
    }
}
