using System.Globalization;
using Avalonia.Media;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Energy;

namespace F1Telemetry.App.ViewModels;

/// <summary>One figure of a stretch's details.</summary>
public sealed record StretchRow(string Label, string Value, IBrush Brush);

/// <summary>A deploy zone, or a recharging stretch between two, on the energy page's map: its tag and its details. The battery is in %.</summary>
/// <param name="driven">The deploy mode most of the zone was driven in; empty for a recharging stretch.</param>
public sealed class StretchViewModel(PlanStretch stretch, double lapLength, string driven)
{
    public PlanStretch Stretch { get; } = stretch;

    public bool IsZone => Stretch.Zone is not null;

    public string Letter => DeployModes.Letter(Stretch.Mode);

    public IBrush Fill => Palette.DeployMode(Stretch.Mode);

    public IBrush Foreground => Palette.OnDeployMode(Stretch.Mode);

    /// <summary>"Z1 45%": the zone and the battery it starts with.</summary>
    public string Tag => IsZone ? $"Z{Stretch.Number} {EnergyText.Format(Stretch.StartStore, EnergyUnit.Percent)}%" : "";

    public string Title => IsZone ? $"Z{Stretch.Number} · {Name(Stretch.Mode)}" : "RECHARGE";

    /// <summary>The colour along the top of the details.</summary>
    public IBrush Edge => IsZone ? Fill : Palette.Faster;

    public IReadOnlyList<StretchRow> Rows { get; } = [.. Figures(stretch, lapLength, driven)];

    private static IEnumerable<StretchRow> Figures(PlanStretch stretch, double lapLength, string driven)
    {
        // Past the line the lap's kilometres start again.
        string Km(double at) => EnergyText.Km(lapLength > 0 && at > lapLength ? at - lapLength : at);
        StretchRow Row(string label, string value) => new(label, value, Palette.TextHi);

        yield return Row("BATTERY", $"{EnergyText.Format(stretch.StartStore, EnergyUnit.Percent)} → {EnergyText.Format(stretch.EndStore, EnergyUnit.Percent)} %");
        if (stretch.Zone is not { } zone)
        {
            yield break;
        }

        yield return new StretchRow("GAIN", (zone.Gain is > -0.0005 and < 0.0005 ? "" : zone.Gain > 0 ? "−" : "+") + Math.Abs(zone.Gain).ToString("0.000", CultureInfo.InvariantCulture) + " s",
            zone.Gain >= 0.0005 ? Palette.Faster : zone.Gain <= -0.0005 ? Palette.Slower : Palette.TextMid);
        if (driven.Length > 0)
        {
            yield return Row("YOU RAN", driven.ToUpperInvariant());
        }

        yield return Row("PRESS AT", Km(stretch.From));
        if (stretch is { SwitchAt: { } at, Then: { } then })
        {
            yield return Row($"{Name(then)} FROM", Km(at));
            if (then == DeployModes.None)
            {
                yield break;
            }
        }

        yield return Row("UNTIL", Km(stretch.To));
    }

    private static string Name(int mode) => DeployModes.Name(mode).ToUpperInvariant();
}
