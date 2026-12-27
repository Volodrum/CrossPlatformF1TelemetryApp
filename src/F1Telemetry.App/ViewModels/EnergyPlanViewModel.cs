using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Energy;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Models;
using Microsoft.Extensions.Logging;

namespace F1Telemetry.App.ViewModels;

/// <summary>
/// The ERS lap plan of the hub's energy page: qualifying (one fast lap from a full battery, built on the ticked sessions'
/// fastest lap) or race (a lap that deploys what it harvests, so every lap of the race can run it, built on their typical
/// lap), simulated on the track's car model. Energies are in percent of the battery.
/// </summary>
public sealed partial class EnergyPlanViewModel(ILogger<EnergyPlanViewModel> log) : ObservableObject
{
    private PlanInputs? _inputs;

    // The lap and basis of the plan on show (the kind may already have changed while the next plan computes).
    private LapProfile? _shownLap;
    private string _shownBasis = "";
    private readonly Dictionary<PlanKind, PlanResult> _results = [];
    private int _version;

    [ObservableProperty] public partial PlanKind Kind { get; set; } = PlanKind.Race;
    [ObservableProperty] public partial PlanResult? Result { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool CanPlan { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial string Basis { get; set; } = "";

    /// <summary>How many typical laps the plan is built on, and that they are of the session being driven when they are.</summary>
    [ObservableProperty] public partial string LapsText { get; set; } = "";

    [ObservableProperty] public partial string Predicted { get; set; } = "—";
    [ObservableProperty] public partial string Gain { get; set; } = "—";
    [ObservableProperty] public partial string BatteryNote { get; set; } = "";
    [ObservableProperty] public partial string EnergyNote { get; set; } = "";
    [ObservableProperty] public partial string BudgetNote { get; set; } = "";
    [ObservableProperty] public partial Chip? Confidence { get; set; }
    [ObservableProperty] public partial string ConfidenceNote { get; set; } = "";

    /// <summary>
    /// The plan on the racing line of the lap it is built on, a point every <see cref="LapProfile.Step"/> m with the plan's
    /// deploy mode and battery there, for the track map; null without a plan or a line (laps kept before the line was).
    /// </summary>
    [ObservableProperty] public partial IReadOnlyList<TelemetrySample>? MapLine { get; set; }

    /// <summary>The plan's deploy zones and the recharging between them, in the order they are driven.</summary>
    [ObservableProperty] public partial IReadOnlyList<StretchViewModel> Stretches { get; set; } = [];

    /// <summary>The battery at the line in %: what every race lap crosses it with, or a qualifying lap from its start to its end.</summary>
    [ObservableProperty] public partial string LineBattery { get; set; } = "—";

    public bool HasMap => MapLine is { Count: > 1 };

    /// <summary>There is a plan, but nothing to draw it on.</summary>
    public bool IsWithoutMap => HasPlan && !HasMap;

    /// <summary>
    /// The track's map: where the lap a plan is built on kept no racing line (hub sessions saved before it was), the plan
    /// is drawn on its centre line by lap distance instead. Set before <see cref="SetSessionAsync"/>.
    /// </summary>
    public Core.Tracks.TrackOutline? Outline { get; set; }

    public bool HasPlan => Result is not null;
    public bool IsQualifying => Kind == PlanKind.Qualifying;
    public bool IsRace => Kind == PlanKind.Race;

    /// <summary>The lap the current plan is built on.</summary>
    public LapProfile? Lap => _inputs is not { } inputs ? null : Kind == PlanKind.Race ? inputs.Race : inputs.Qualifying;

    /// <summary>Raised on the UI thread when <see cref="Result"/> changes (null when there is no plan).</summary>
    public event Action<PlanResult?>? PlanChanged;

    partial void OnKindChanged(PlanKind value)
    {
        OnPropertyChanged(nameof(IsQualifying));
        OnPropertyChanged(nameof(IsRace));
        _ = RecomputeAsync();
    }

    partial void OnMapLineChanged(IReadOnlyList<TelemetrySample>? value)
    {
        OnPropertyChanged(nameof(HasMap));
        OnPropertyChanged(nameof(IsWithoutMap));
    }

    partial void OnResultChanged(PlanResult? value)
    {
        OnPropertyChanged(nameof(HasPlan));
        OnPropertyChanged(nameof(IsWithoutMap));
        PlanChanged?.Invoke(value);
    }

    [RelayCommand]
    private void SetKind(PlanKind kind) => Kind = kind;

    /// <summary>Drops the plan; <paramref name="loading"/> shows it is being prepared (the session's laps load first).</summary>
    public void Clear(bool loading = false)
    {
        ++_version;
        _inputs = null;
        _results.Clear();
        CanPlan = false;
        IsBusy = loading;
        Show(null, "");
    }

    /// <summary>Plans the session from <paramref name="inputs"/>, or shows <paramref name="unavailable"/> when there are none.</summary>
    public Task SetSessionAsync(PlanInputs? inputs, string unavailable)
    {
        ++_version;
        _inputs = inputs;
        _results.Clear();
        CanPlan = inputs is not null;
        if (inputs is null)
        {
            IsBusy = false;
            Show(null, unavailable);
            return Task.CompletedTask;
        }

        return RecomputeAsync();
    }

    private async Task RecomputeAsync()
    {
        var version = ++_version;
        if (_inputs is not { } inputs || Lap is not { } lap)
        {
            return;
        }

        var kind = Kind;
        if (_results.TryGetValue(kind, out var cached))
        {
            IsBusy = false;
            Show(cached, "");
            return;
        }

        if (LapSimulator.Create(lap, inputs.Model, kind == PlanKind.Race ? LapSimulator.RaceReserve : 0) is not { } simulator)
        {
            IsBusy = false;
            Show(null, "The car model needs a straight-line fit and a deploy map first: a few more laps at this track.");
            return;
        }

        IsBusy = true;
        try
        {
            var result = await Task.Run(() => ErsOptimizer.Plan(simulator, kind));
            if (version == _version)
            {
                _results[kind] = result;
                Show(result, "");
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "ERS plan failed");
            if (version == _version)
            {
                Show(null, $"Could not make a plan: {ex.Message}");
            }
        }
        finally
        {
            if (version == _version)
            {
                IsBusy = false;
            }
        }
    }

    private void Show(PlanResult? result, string note)
    {
        Note = note;
        (_shownLap, _shownBasis) = result is null || _inputs is not { } inputs ? (null, "")
            : result.Plan.Kind == PlanKind.Race ? (inputs.Race, inputs.RaceBasis) : (inputs.Qualifying, inputs.QualifyingBasis);
        Render(result); // before Result: PlanChanged listeners read the texts
        Result = result;
    }

    /// <summary>Fills the texts and the map from <paramref name="shown"/>.</summary>
    private void Render(PlanResult? shown)
    {
        if (shown is not { } result || _shownLap is not { } lap)
        {
            (Basis, LapsText) = ("", "");
            (MapLine, Stretches, LineBattery) = (null, [], "—");
            return;
        }

        var plan = result.Plan;
        string E(double joules) => EnergyText.WithUnit(joules, EnergyUnit.Percent);

        Basis = _shownBasis;
        LapsText = _inputs is { } inputs ? (inputs.RaceLaps == 1 ? "1 LAP" : $"{inputs.RaceLaps} LAPS") + (inputs.IsDriven ? " · THIS SESSION" : "") : "";
        Predicted = TimeFormat.Lap(result.PredictedSeconds(lap.ActualSeconds) * 1000);
        MapLine = Line(lap, plan, Outline);
        Stretches = [.. PlanStretches.Of(plan, lap.Length).Select(s => new StretchViewModel(s, lap.Length, s.Zone is { } zone ? Driven(lap, zone) : ""))];
        string Percent(double joules) => EnergyText.Format(joules, EnergyUnit.Percent);
        LineBattery = plan.Kind == PlanKind.Race ? $"{Percent(plan.LineStore)} %" : $"{Percent(plan.StartStore)} → {Percent(plan.EndStore)} %";
        Gain = (result.Gain >= 0 ? "−" : "+") + Math.Abs(result.Gain).ToString("0.000", CultureInfo.InvariantCulture) + " s";
        BatteryNote = plan.Kind == PlanKind.Qualifying
            ? "Charge the battery full on the out-lap; the lap may end empty."
            : plan.CrossesLine
                ? $"Cross the line with {E(plan.LineStore)} every lap. The last zone runs on across the line: the speed built out of the last corner carries down the straight, so the plan counts it on the next lap, with what is left in the battery there. The plan never takes the battery below {E(LapSimulator.RaceReserve)}: room for a lap not driven exactly to plan."
                : $"Cross the line with {E(plan.StartStore)} every lap. The plan never takes the battery below {E(LapSimulator.RaceReserve)}: room for a lap not driven exactly to plan.";
        EnergyNote = plan.Kind == PlanKind.Qualifying
            ? $"Deploys {E(plan.Deployed)}: the full battery plus what the lap harvests."
            : $"Harvest {E(plan.Harvested)} and deploy {E(plan.Deployed)} on every lap: the same energy each lap, so every race lap runs this plan.";

        static string S(double seconds) => seconds.ToString("0.00", CultureInfo.InvariantCulture);
        var oneMj = E(ErsOptimizer.OneMj);
        BudgetNote = (result.AttackGain, result.RecoverCost, plan.Kind) switch
        {
            (_, _, PlanKind.Qualifying) => "Qualifying spends everything: there is nothing to save for.",
            ({ } attack, { } recover, _) => $"Spending {oneMj} more on one lap gains about {S(attack)} s; winning it back costs about {S(recover)} s.",
            ({ } attack, null, _) => $"Spending {oneMj} more on one lap gains about {S(attack)} s.",
            (null, { } recover, _) => $"The battery has no {oneMj} to spare at the line; winning {oneMj} back costs about {S(recover)} s.",
            _ => $"Neither spending nor winning back {oneMj} fits this lap.",
        };

        var check = result.Check;
        var error = Math.Abs(check.Error).ToString("0.00", CultureInfo.InvariantCulture);
        Confidence = check.IsTrusted ? Chip.Filled($"MODEL ±{error} s", Palette.Faster) : Chip.Outlined("LOW CONFIDENCE", Palette.Slower);
        ConfidenceNote = check.IsTrusted
            ? $"Your modes, with the deploy map's output, replay the lap within {error} s."
            : $"Your modes, with the deploy map's output, replay the lap {error} s {(check.Error > 0 ? "slow" : "fast")}: the map "
              + $"{(check.MapEndStore > check.ActualEndStore ? "credits your modes with less" : "credits your modes with more")} energy than they gave. "
              + "Treat the gains as a direction, and record more laps here.";
    }

    /// <summary>The deploy mode most of a zone was driven in; empty when none of it was flat out.</summary>
    private static string Driven(LapProfile lap, ZonePlan zone) =>
        lap.Segments.Where(s => s.FullThrottle && zone.Contains(s.From)).CountBy(s => s.Mode).OrderByDescending(m => m.Value).ThenBy(m => m.Key)
            .Select(m => DeployModes.Name(m.Key)).FirstOrDefault() ?? "";

    /// <summary>
    /// The lap's racing line carrying the plan's mode and battery at every boundary, or the track map's centre line when
    /// the lap kept none; null when there is neither.
    /// </summary>
    private static List<TelemetrySample>? Line(LapProfile lap, LapPlan plan, Core.Tracks.TrackOutline? outline)
    {
        if (plan.Modes.Length == 0)
        {
            return null;
        }

        var (x, z) = lap.LineX is { } lineX && lap.LineZ is { } lineZ ? (lineX, lineZ)
            : outline?.AlongCenterline(LapProfile.Step, lap.Segments.Count + 1) is { } centre ? centre
            : (null, null);
        if (x is null || z is null)
        {
            return null;
        }

        var points = new List<TelemetrySample>(x.Length);
        for (var i = 0; i < x.Length; i++)
        {
            // Boundary i starts segment i (the last one ends the last segment): its mode, and the battery there
            // (Stores[k] is the battery at the end of segment k).
            var segment = Math.Clamp(i, 0, plan.Modes.Length - 1);
            var store = i == 0 || plan.Stores.Length == 0 ? plan.LineStore : plan.Stores[Math.Min(i - 1, plan.Stores.Length - 1)];
            points.Add(new TelemetrySample
            {
                LapNumber = 1, LapDistance = i * LapProfile.Step, WorldPosX = x[i], WorldPosZ = z[i],
                ErsDeployMode = plan.Modes[segment], ErsStoreEnergy = store,
            });
        }

        return points;
    }
}
