using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>One figure of the strip over a session's tabs.</summary>
public sealed class SessionFact(string label, MainTab tab) : KeyFact(label)
{
    public MainTab Tab { get; } = tab;

    public override object Opens => Tab;
}

/// <summary>The open session's key facts: a race's result and stops, any other session's longest run and its tyre wear.</summary>
public sealed class SessionFactsViewModel
{
    private readonly SessionFact _best = new("BEST LAP", MainTab.Laps);
    private readonly SessionFact _pace = new("CLEAN PACE", MainTab.Strategy);
    private readonly SessionFact _third = new("FINISHED", MainTab.Strategy);
    private readonly SessionFact _fourth = new("PIT STOPS", MainTab.Strategy);

    public SessionFactsViewModel() => All = [_best, _pace, _third, _fourth];

    /// <summary>As they stand on the strip.</summary>
    public IReadOnlyList<SessionFact> All { get; }

    /// <param name="isLive">It is still being driven.</param>
    public void Show(SessionFacts facts, int sessionType, bool isLive)
    {
        if (facts.Best is { } best)
        {
            _best.Show(TimeFormat.Lap(best.LapTimeMs), $"L{best.LapNumber} · {Palette.CompoundLetter(best.Compound)}");
        }
        else
        {
            _best.ShowNone("No lap that counts has a time");
        }

        if (facts.CleanLaps > 0)
        {
            _pace.Show(TimeFormat.Lap(facts.CleanPaceMs), Laps(facts.CleanLaps));
        }
        else
        {
            _pace.ShowNone("No clean lap: pit and safety car laps are left out");
        }

        if (SessionTypes.IsRace(sessionType))
        {
            ShowRace(facts, isLive);
        }
        else
        {
            ShowRun(facts);
        }
    }

    private void ShowRace(SessionFacts facts, bool isLive)
    {
        _third.Label = isLive ? "POSITION" : "FINISHED";
        if (facts.Position is { } position)
        {
            _third.Show($"P{position}", facts.FirstLapPosition is { } first ? $"P{first} after lap 1" : "");
        }
        else
        {
            _third.ShowNone("No lap has a position");
        }

        _fourth.Label = "PIT STOPS";
        if (facts.Stops is { } stops)
        {
            _fourth.Show($"{stops}", facts.StopLossSeconds is { } loss ? $"{loss:0.0} s lost" : "");
        }
        else
        {
            _fourth.ShowNone("No lap has a time");
        }
    }

    private void ShowRun(SessionFacts facts)
    {
        _third.Label = "LONGEST RUN";
        if (facts.LongestRun is { } run)
        {
            _third.Show(Laps(facts.LongestRunLaps), Palette.CompoundLetter(run.Compound));
        }
        else
        {
            _third.ShowNone("No lap has a time");
        }

        _fourth.Label = "TYRE WEAR";
        if (facts.WorstWearPerLap > 0)
        {
            _fourth.Show($"{facts.WorstWearPerLap:0.0} % per lap", WheelValues.Names[facts.WorstWheel].ToLowerInvariant());
        }
        else
        {
            _fourth.ShowNone("No clean lap in the longest run to measure the wear on");
        }
    }

    private static string Laps(int count) => count == 1 ? "1 lap" : $"{count} laps";
}
