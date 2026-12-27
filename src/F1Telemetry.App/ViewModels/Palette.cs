using Avalonia.Media;
using Avalonia.Media.Immutable;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

/// <summary>Code-side copy of the design tokens in Theme/Tokens.axaml (status colours used by view models).</summary>
public static class Palette
{
    // The shades, for controls and charts that need the colour itself.
    public const string Bg0Hex = "#07090C";
    public const string ChromeHex = "#0C0D10";
    public const string PanelHex = "#131316";
    public const string RaisedHex = "#1A1A1E";
    public const string SelectedHex = "#222228";
    public const string DividerHex = "#26262B";
    public const string LineHex = "#32323A";
    public const string LineStrongHex = "#4A4A53";
    public const string TextHiHex = "#F2F5F7";
    public const string TextMidHex = "#C9C9CF";
    public const string TextLoHex = "#9A9AA3";
    public const string DangerHex = "#FF5A6A";

    public static readonly IBrush Transparent = Brushes.Transparent;
    public static readonly IBrush Panel = Brush(PanelHex);
    public static readonly IBrush Raised = Brush(RaisedHex);
    public static readonly IBrush Divider = Brush(DividerHex);
    public static readonly IBrush LineStrong = Brush(LineStrongHex);
    public static readonly IBrush TextHi = Brush(TextHiHex);
    public static readonly IBrush TextMid = Brush(TextMidHex);
    public static readonly IBrush TextLo = Brush(TextLoHex);
    public static readonly IBrush OnColor = Brush(Bg0Hex);
    public static readonly IBrush Brand = Brush("#E10600");
    public static readonly IBrush SessionBest = Brush("#C77DFF");
    public static readonly IBrush Faster = Brush("#2EE88F");
    public static readonly IBrush Slower = Brush("#FFC23D");
    public static readonly IBrush Danger = Brush(DangerHex);
    public static readonly IBrush Info = Brush("#4DB5FF");
    public static readonly IBrush InfoTint = Brush("#0E2236");
    public static readonly IBrush Selected = Brush(SelectedHex);
    public static readonly IBrush Orange = Brush("#FF8A3D");

    /// <summary>ERS deploy modes None, Medium, Hotlap, Overtake: one blue ramp, lighter = more power.</summary>
    public static readonly string[] DeployModeHex = ["#3A3A42", "#1F5FD0", "#3DA5F5", "#EAF7FF"];

    /// <summary>None drawn as a thin line: its fill would vanish into the tarmac.</summary>
    public const string DeployNoneLineHex = "#5C5C66";
    public static readonly IBrush DeployNoneLine = Brush(DeployNoneLineHex);
    private static readonly IBrush[] DeployModeBrushes = [.. DeployModeHex.Select(Brush)];

    public static IBrush DeployMode(int mode) => mode is >= 0 and < 4 ? DeployModeBrushes[mode] : LineStrong;

    /// <summary>Text on a <see cref="DeployMode"/> fill: light on the two dark steps, dark on the two light ones.</summary>
    public static IBrush OnDeployMode(int mode) => mode is 2 or 3 ? OnColor : TextHi;

    /// <summary>Race A / race B in the comparison tab (validated colour-blind safe on the dark panel).</summary>
    /// <summary>A colour faded into a panel: <paramref name="share"/> of it (0–1), the rest the panel's.</summary>
    public static string FadedHex(string hex, double share)
    {
        var (color, panel) = (Color.Parse(hex), Color.Parse(PanelHex));
        byte Mix(byte a, byte b) => (byte)Math.Round(a * share + b * (1 - share));
        return $"#{Mix(color.R, panel.R):X2}{Mix(color.G, panel.G):X2}{Mix(color.B, panel.B):X2}";
    }

    /// <summary>The picked laps' colours, A to D. Purple isn't one of them: it means the best.</summary>
    public static readonly IReadOnlyList<string> LapHex = [TextHiHex, "#3DA5F5", "#FF8A3D", "#FF7AC6"];

    public const string RaceAHex = "#3593DA";
    public const string RaceBHex = "#E06A1F";
    public static readonly IBrush RaceA = Brush(RaceAHex);
    public static readonly IBrush RaceB = Brush(RaceBHex);

    private static readonly Dictionary<uint, IBrush> TeamBrushes = [];

    /// <summary>Car damage page bands for bodywork and gearbox/engine: &lt;10 green, 10–29 amber, 30–49 orange, 50+ red.</summary>
    public static IBrush Damage(double percent) => percent switch
    {
        >= 50 => Danger,
        >= 30 => Orange,
        >= 10 => Slower,
        _ => Faster,
    };

    /// <summary>Tyre wear on the damage page, same thresholds as <see cref="Wear"/>: &lt;35 green, 35–55 amber, &gt;55 red.</summary>
    public static IBrush TyreWear(double wear) => wear switch
    {
        > 55 => Danger,
        >= 35 => Slower,
        _ => Faster,
    };

    /// <summary>Battery charge: 50 %+ green, 20–49 % amber, under 20 % red.</summary>
    public static IBrush Ers(double percent) => percent switch
    {
        >= 50 => Faster,
        >= 20 => Slower,
        _ => Danger,
    };

    /// <summary>Team colour stripe (UI thread only; brushes are cached per colour).</summary>
    public static IBrush Team(uint? rgb)
    {
        if (rgb is not { } value)
        {
            return LineStrong;
        }

        if (!TeamBrushes.TryGetValue(value, out var brush))
        {
            TeamBrushes[value] = brush = new ImmutableSolidColorBrush(Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value));
        }

        return brush;
    }

    public static IBrush Compound(string compound) => compound switch
    {
        "Soft" => Brush("#FF4545"),
        "Medium" => Brush("#FFD12E"),
        "Hard" => TextHi,
        "Inter" => Faster,
        "Wet" => Brush("#3D8BFF"),
        _ => TextLo,
    };

    public static string CompoundLetter(string compound) => compound switch
    {
        "Soft" => "S",
        "Medium" => "M",
        "Hard" => "H",
        "Inter" => "I",
        "Wet" => "W",
        _ => "?",
    };

    public static IBrush TextFor(DeltaColor color) => color switch
    {
        DeltaColor.SessionBest => SessionBest,
        DeltaColor.PersonalBest => Faster,
        DeltaColor.Slower => Slower,
        _ => TextHi,
    };

    /// <summary>Tyre wear bands from the template: &lt;35% normal, 35–55% amber outline, &gt;55% red fill ("box").</summary>
    public static (IBrush Background, IBrush Foreground, IBrush Border) Wear(double wear) => wear switch
    {
        > 55 => (Danger, OnColor, Danger),
        >= 35 => (Raised, Slower, Slower),
        _ => (Raised, TextHi, Raised),
    };

    private static IBrush Brush(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
}

/// <summary>
/// Status chip. Status is never colour alone: filled = session best / faster / warning, outlined = slower,
/// plain = neutral; deltas also carry a ▲/▼ sign.
/// </summary>
public sealed record Chip(string Text, IBrush Background, IBrush Foreground, IBrush Border)
{
    public static Chip Filled(string text, IBrush color) => new(text, color, Palette.OnColor, color);
    public static Chip Outlined(string text, IBrush color) => new(text, Palette.Transparent, color, color);
    public static Chip Plain(string text, IBrush color) => new(text, Palette.Transparent, color, Palette.Transparent);
    public static Chip Empty { get; } = Plain("—", Palette.TextLo);
}
