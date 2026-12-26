using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Energy;

namespace F1Telemetry.App.ViewModels;

/// <summary>One figure of the strip over a track's pages. A click opens the page it is read from.</summary>
public sealed partial class HubFact(string label, HubPage page) : ObservableObject
{
    public const string Loading = "…";
    public const string None = "—";

    public string Label { get; } = label;

    public HubPage Page { get; } = page;

    [ObservableProperty] public partial string Value { get; private set; } = Loading;

    [ObservableProperty] public partial string Note { get; private set; } = "";

    /// <summary>Why there is no figure; null when there is one.</summary>
    [ObservableProperty] public partial string? Tip { get; private set; }

    public void Show(string value, string note) => (Value, Note, Tip) = (value, note, null);

    public void ShowNone(string reason) => (Value, Note, Tip) = (None, "", reason.Length > 0 ? reason : null);

    public void ShowLoading() => (Value, Note, Tip) = (Loading, "", null);
}

/// <summary>
/// The key facts of the open track. Each is read from the view model of its page whenever that changes, so a race length
/// picked there changes it here too; until its page is loaded for the track it shows "…".
/// </summary>
public sealed class HubFactsViewModel
{
    private readonly RacePlansViewModel _plans;
    private readonly FuelViewModel _fuel;
    private readonly EnergyPlanViewModel _energy;
    private readonly HashSet<HubFact> _ready = [];
    private (int Done, int Total, int Left) _measured;

    public HubFactsViewModel(RacePlansViewModel plans, FuelViewModel fuel, EnergyPlanViewModel energy)
    {
        (_plans, _fuel, _energy) = (plans, fuel, energy);
        All = [Plan, Fuel, Ers, Measured];
        plans.Plans.CollectionChanged += (_, _) => Refresh(Plan);
        Follow(plans, Plan);
        Follow(fuel, Fuel);
        Follow(energy, Ers);
    }

    public HubFact Plan { get; } = new("BEST RACE PLAN", HubPage.Strategy);
    public HubFact Fuel { get; } = new("RACE FUEL", HubPage.Fuel);
    public HubFact Ers { get; } = new("ERS PLAN", HubPage.Energy);
    public HubFact Measured { get; } = new("MEASURED", HubPage.Guide);

    /// <summary>As they stand on the strip.</summary>
    public IReadOnlyList<HubFact> All { get; }

    /// <summary>The track is read again: what is on show stays until each page is loaded.</summary>
    public void Hold() => _ready.Clear();

    /// <summary>Another track: nothing is known until each page is loaded.</summary>
    public void Clear()
    {
        _ready.Clear();
        foreach (var fact in All)
        {
            fact.ShowLoading();
        }
    }

    /// <summary>The fact's page is loaded.</summary>
    public void Ready(HubFact fact)
    {
        _ready.Add(fact);
        Refresh(fact);
    }

    public void Fail(HubFact fact, string reason)
    {
        _ready.Remove(fact);
        fact.ShowNone(reason);
    }

    /// <summary>How much of what the plans rest on is measured, and the runs left to drive.</summary>
    public void SetMeasured(int done, int total, int left)
    {
        _measured = (done, total, left);
        Refresh(Measured);
    }

    private void Follow(INotifyPropertyChanged page, HubFact fact) => page.PropertyChanged += (_, _) => Refresh(fact);

    private void Refresh(HubFact fact)
    {
        if (!_ready.Contains(fact))
        {
            return;
        }

        if (fact == Plan)
        {
            if (_plans.HasPlans && _plans.Plans.FirstOrDefault() is { } best)
            {
                fact.Show(best.Time, string.Join(" · ", best.Plan.Stints.Select(s => $"{Palette.CompoundLetter(s.Compound)}{s.Laps}")));
            }
            else
            {
                fact.ShowNone(_plans.Problem);
            }
        }
        else if (fact == Fuel)
        {
            if (_fuel.HasRacePlan)
            {
                fact.Show(_fuel.RaceStart, _fuel.RaceLaps == 1 ? "1 lap" : $"{_fuel.RaceLaps} laps");
            }
            else
            {
                fact.ShowNone(_fuel.RaceEmpty.Length > 0 ? _fuel.RaceEmpty : _fuel.Empty);
            }
        }
        else if (fact == Ers)
        {
            if (_energy.IsBusy)
            {
                fact.ShowLoading();
            }
            else if (_energy.HasPlan)
            {
                fact.Show(_energy.Gain, _energy.Kind == PlanKind.Qualifying ? "a qualifying lap" : "a race lap");
            }
            else
            {
                fact.ShowNone(_energy.Note);
            }
        }
        else if (_measured.Total > 0)
        {
            fact.Show($"{_measured.Done} / {_measured.Total}", _measured.Left switch
            {
                0 => "everything measured",
                1 => "1 run to drive",
                var left => $"{left} runs to drive",
            });
        }
        else
        {
            fact.ShowNone("");
        }
    }
}
