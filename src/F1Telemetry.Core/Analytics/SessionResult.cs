using F1Telemetry.Core.Models;

namespace F1Telemetry.Core.Analytics;

/// <summary>Laps run in a row on one set of tyres.</summary>
public sealed record TyreRun(string Compound, int Laps);

/// <summary>What tells one session from another in a list.</summary>
/// <param name="Position">At the end of the last lap that has one, as <see cref="SessionFacts.Position"/>.</param>
/// <param name="Tyres">The sets in the order they were run.</param>
public sealed record SessionResult(int? Position, IReadOnlyList<TyreRun> Tyres)
{
    public static SessionResult None { get; } = new(null, []);

    public static SessionResult Of(IReadOnlyList<LapRecord> laps)
    {
        var tyres = new List<TyreRun>();
        LapRecord? previous = null;
        foreach (var lap in LapClassifier.BackfillCompounds(laps))
        {
            // A lap whose tyres weren't sent was run on the set before it.
            if (!LapClassifier.IsKnown(lap.Compound))
            {
                if (tyres.Count > 0)
                {
                    tyres[^1] = tyres[^1] with { Laps = tyres[^1].Laps + 1 };
                }

                continue;
            }

            if (previous is null || LapClassifier.StintChanged(previous, lap))
            {
                tyres.Add(new TyreRun(lap.Compound, 1));
            }
            else
            {
                tyres[^1] = tyres[^1] with { Laps = tyres[^1].Laps + 1 };
            }

            previous = lap;
        }

        return new SessionResult(laps.LastOrDefault(l => l.CarPosition is not null)?.CarPosition, tyres);
    }

    public bool Equals(SessionResult? other) => other is not null && Position == other.Position && Tyres.SequenceEqual(other.Tyres);

    public override int GetHashCode() => HashCode.Combine(Position, Tyres.Count);
}
