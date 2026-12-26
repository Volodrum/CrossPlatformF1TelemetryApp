using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>What one kind of lap burns at the track, as a card.</summary>
/// <param name="IsUsed">The race fuel is worked out from it.</param>
public sealed record FuelBurnCardViewModel(string Title, string Subtitle, FuelBurn? Burn, string Tip, bool IsUsed = false)
{
    public string Value => Burn is null ? "—" : Inv($"{Burn.KgPerLap:0.00}");

    public string Detail => Burn is null
        ? "Not driven yet"
        : $"{Count(Burn.Laps, "lap")} · {Count(Burn.Runs, "run")} · {Count(Burn.Sessions, "session")}";

    public string Range => Burn is null ? "" : Inv($"{Burn.Low:0.00}–{Burn.High:0.00} kg");

    public bool FromOtherLengths => Burn?.FromOtherLengths == true;

    public bool HasBurn => Burn is not null;

    public IBrush ValueBrush => Burn is null ? Palette.TextLo : Palette.TextHi;

    internal static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    internal static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A race run or a practice race run at the track.</summary>
public sealed record FuelRunRowViewModel(FuelRun Run)
{
    public string Session => $"{SessionTypes.Name(Run.Session.Recording.SessionType)} · {Run.Session.Recording.StartTime.LocalDateTime.ToString("d MMM · HH:mm", CultureInfo.InvariantCulture)}";

    public string LapRange => Run.StartLap == Run.EndLap ? $"L{Run.StartLap}" : $"L{Run.StartLap}–{Run.EndLap}";

    public string Compound => Run.Compound;

    /// <summary>What its laps were: "OUT · 8 RACE PACE · 1 SC · IN".</summary>
    public string Laps
    {
        get
        {
            int Of(FuelLapKind kind) => Run.Laps.Count(l => l.Kind == kind);
            var parts = new List<string>();
            if (Of(FuelLapKind.OutLap) > 0)
            {
                parts.Add("OUT");
            }

            parts.Add($"{Of(FuelLapKind.Push)} RACE PACE");
            if (Of(FuelLapKind.CoolDown) is > 0 and var cool)
            {
                parts.Add($"{cool} COOL-DOWN");
            }

            if (Of(FuelLapKind.SafetyCar) is > 0 and var sc)
            {
                parts.Add($"{sc} SC");
            }

            if (Of(FuelLapKind.InLap) > 0)
            {
                parts.Add("IN");
            }

            return string.Join(" · ", parts);
        }
    }

    public string StartFuel => Run.StartFuelKg > 0 ? FuelBurnCardViewModel.Inv($"{Run.StartFuelKg:0.0}") : "—";

    public string Burn => Run.PushKgPerLap > 0 ? FuelBurnCardViewModel.Inv($"{Run.PushKgPerLap:0.00}") : "—";

    public string Why => Run.Why;
}

/// <summary>
/// The start fuel of the race plan picked on <see cref="RacePlansViewModel"/>, and the burns it is worked out from. It has
/// no track, race length or race laps of its own: everything is read from the plans, so the two can't disagree.
/// </summary>
public sealed partial class FuelViewModel(RacePlansViewModel plans) : ObservableObject
{
    private FuelModel? _listed;

    /// <summary>Laps of fuel over the race distance; below zero, laps' worth to save on the way.</summary>
    [ObservableProperty] public partial double OverLaps { get; set; } = 1;

    [ObservableProperty] public partial bool HasFuel { get; private set; }

    /// <summary>"START FUEL · PLAN #2".</summary>
    [ObservableProperty] public partial string Title { get; private set; } = "START FUEL";

    [ObservableProperty] public partial string StartLaps { get; private set; } = "—";
    [ObservableProperty] public partial string StartKg { get; private set; } = "";

    /// <summary>What is left at the flag, what to save on the way, or what to drive when nothing is measured.</summary>
    [ObservableProperty] public partial string Message { get; private set; } = "";

    [ObservableProperty] public partial IBrush MessageBrush { get; private set; } = Palette.TextMid;

    /// <summary>Set when the burn isn't from races at the length planned for.</summary>
    [ObservableProperty] public partial string Source { get; private set; } = "";

    /// <summary>Where the figure comes from, for the page's ⓘ.</summary>
    [ObservableProperty] public partial string Basis { get; private set; } = "";

    public ObservableCollection<FuelBurnCardViewModel> Cards { get; } = [];

    /// <summary>The races and practice race runs, newest first.</summary>
    public ObservableCollection<FuelRunRowViewModel> Runs { get; } = [];

    [ObservableProperty] public partial bool HasRuns { get; private set; }

    private static string Inv(FormattableString text) => FuelBurnCardViewModel.Inv(text);

    partial void OnOverLapsChanged(double value) => Update();

    /// <summary>Works the fuel out again; the plans call it whenever they, or the plan picked, changed.</summary>
    internal void Update()
    {
        List(plans.FuelModel);
        var picked = plans.SelectedPlan;
        var fuel = plans.FuelModel?.PlanRace(plans.RaceLaps, picked?.Plan.StopCount ?? 0, OverLaps);
        Title = picked is null ? "START FUEL" : $"START FUEL · PLAN {picked.RankText}";
        if (fuel is null)
        {
            (StartLaps, StartKg, Source, Basis) = ("—", "", "", "");
            Message = "No race pace recorded here yet. Drive 5 laps or more at race pace in practice.";
            MessageBrush = Palette.Slower;
            HasFuel = false;
            return;
        }

        StartLaps = Inv($"{fuel.StartLaps:0.0} laps");
        StartKg = Inv($"{fuel.StartKg:0.0} kg");
        Message = fuel.SaveKgPerLap > 0 ? Inv($"Save {fuel.SaveKgPerLap:0.00} kg every lap ({fuel.SavePercent:0} %) to reach the flag.")
            : OverLaps > 0 ? Inv($"Reaches the flag with {fuel.SpareKg:0.0} kg spare.")
            : "Exactly to the flag, nothing spare.";
        MessageBrush = fuel.SaveKgPerLap > 0 ? Palette.Slower : Palette.TextMid;
        Source = (fuel.FromRaceSims, fuel.FromOtherLengths) switch
        {
            (true, true) => "From practice race runs at other race lengths: no race recorded here yet.",
            (true, false) => "From practice race runs: no race recorded here yet.",
            (false, true) => "From other race lengths: none driven at this one.",
            _ => "",
        };
        Basis = Inv($"Fuel: a lap at race pace burns {fuel.BurnKgPerLap:0.00} kg here.") + " " + (
            fuel.StopSavingKg > 0 ? Inv($"A pit stop saves {fuel.StopSavingKg:0.00} kg, as the laps into and out of the pits burn less.")
            : plans.FuelModel is { RaceInLap: not null, RaceOutLap: not null } ? "The pit laps recorded here burnt no less than race laps, so a stop saves nothing."
            : "No race with a stop recorded here yet, so every plan shows the same fuel.");
        HasFuel = true;
    }

    /// <summary>The cards and the runs of a model, once.</summary>
    private void List(FuelModel? model)
    {
        if (ReferenceEquals(model, _listed))
        {
            return;
        }

        _listed = model;
        Cards.Clear();
        Runs.Clear();
        foreach (var run in (model?.Runs ?? []).Where(r => r.Kind is FuelRunKind.Race or FuelRunKind.RaceSim)
                     .OrderByDescending(r => r.Session.Recording.StartTime).ThenBy(r => r.StartLap))
        {
            Runs.Add(new FuelRunRowViewModel(run));
        }

        HasRuns = Runs.Count > 0;
        if (model is null)
        {
            return;
        }

        Cards.Add(new("RACE PACE", "RACES", model.Race,
            "Green-flag laps of the races: what the race fuel is planned with. Safety car laps and pit laps are left out.", IsUsed: model.Race is not null));
        Cards.Add(new("RACE PACE", "PRACTICE RACE RUNS", model.RaceSim,
            "Laps at race pace of the practice runs driven like a race: 5 laps or more at a steady pace, or 3 or more on a heavy tank. They plan the race fuel until a race is recorded here.",
            IsUsed: model.Race is null && model.RaceSim is not null));
        Cards.Add(new("SAFETY CAR LAP", "SC & VSC", model.SafetyCar,
            "A lap behind a safety car or virtual safety car: what one saves against a racing lap."));
        Cards.Add(new("LAP INTO THE PITS", "RACES", model.RaceInLap,
            "The lap that ends in the pits in a race. Stops under a safety car are left out."));
        Cards.Add(new("LAP OUT OF THE PITS", "RACES", model.RaceOutLap,
            "The first lap after a stop in a race. Stops under a safety car are left out."));
    }
}
