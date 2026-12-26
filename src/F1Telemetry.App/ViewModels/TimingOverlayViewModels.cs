using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol.Lookups;
using F1Telemetry.Protocol.Packets;

namespace F1Telemetry.App.ViewModels;

/// <summary>
/// TV-style qualifying box: position and the reference lap on top; three colour-only sector bars; the lap
/// time below them. For 4 s after a split the sector's time and its gap to the reference (coloured text) replace the
/// running time; at the line the finished lap time is shown with its gap.
/// </summary>
public sealed partial class SectorBoxOverlayViewModel : OverlayViewModelBase
{
    [ObservableProperty] public partial string Position { get; set; } = "–";
    [ObservableProperty] public partial IBrush PositionBackground { get; set; } = Palette.Brand;
    [ObservableProperty] public partial IBrush PositionForeground { get; set; } = Brushes.White;
    [ObservableProperty] public partial string ReferenceLabel { get; set; } = "";
    [ObservableProperty] public partial string ReferenceTime { get; set; } = "";
    [ObservableProperty] public partial SectorMark Sector1 { get; set; }
    [ObservableProperty] public partial SectorMark Sector2 { get; set; }
    [ObservableProperty] public partial SectorMark Sector3 { get; set; }
    [ObservableProperty] public partial double Progress1 { get; set; }
    [ObservableProperty] public partial double Progress2 { get; set; }
    [ObservableProperty] public partial double Progress3 { get; set; }
    [ObservableProperty] public partial string LapTime { get; set; } = "0:00.000";
    [ObservableProperty] public partial IBrush LapTimeBrush { get; set; } = Palette.TextHi;
    [ObservableProperty] public partial bool IsInvalid { get; set; }
    [ObservableProperty] public partial bool ShowLapTime { get; set; } = true;
    [ObservableProperty] public partial bool ShowSplit { get; set; }
    [ObservableProperty] public partial string SplitLabel { get; set; } = "";
    [ObservableProperty] public partial string SplitTime { get; set; } = "";
    [ObservableProperty] public partial bool HasDelta { get; set; }
    [ObservableProperty] public partial string Delta { get; set; } = "";
    [ObservableProperty] public partial IBrush DeltaBrush { get; set; } = Palette.TextHi;

    /// <summary>What the sector gap compares against (settings).</summary>
    public SectorReference Reference { get; set; } = SectorReference.SessionBest;

    /// <param name="qualifying">Qualifying-type session: a lap that beats everyone is "provisional pole", otherwise "fastest lap".</param>
    public void Update(SectorBoxSnapshot box, bool qualifying)
    {
        var bySession = Reference == SectorReference.SessionBest;
        var reference = bySession ? box.SessionBest : box.PersonalBest;
        var newBest = box is { IsFinished: true, LapIsSessionBest: true };

        Position = box.Position > 0 ? $"P{box.Position}" : "–";
        (PositionBackground, PositionForeground) = newBest ? (Palette.SessionBest, Palette.OnColor) : (Palette.Brand, Brushes.White);
        (ReferenceLabel, ReferenceTime) = newBest
            ? (qualifying ? "PROVISIONAL POLE" : "FASTEST LAP", "")
            : reference is null
                ? ("", "")
                : (bySession ? $"P1 {reference.Code}" : "PB", TimeFormat.Lap(reference.LapMs));

        Sector1 = box.Sectors[0];
        Sector2 = box.Sectors[1];
        Sector3 = box.Sectors[2];
        Progress1 = Sector1 == SectorMark.Live ? box.LiveProgress : 0;
        Progress2 = Sector2 == SectorMark.Live ? box.LiveProgress : 0;
        Progress3 = Sector3 == SectorMark.Live ? box.LiveProgress : 0;

        LapTime = box.LapTimeMs > 0 ? TimeFormat.Lap(box.LapTimeMs) : "0:00.000";
        IsInvalid = box.IsInvalid;
        LapTimeBrush = box switch
        {
            { IsInvalid: true } => Palette.TextLo,
            { IsFinished: false } => Palette.TextHi,
            { LapIsSessionBest: true } => Palette.SessionBest,
            { LapIsPersonalBest: true } => Palette.Faster,
            _ => Palette.Slower,
        };

        // A sector split (4 s) replaces the running time; the finished lap keeps its lap time next to the gap.
        var split = box.LastSplit;
        ShowSplit = split is not null && !box.IsFinished;
        ShowLapTime = !ShowSplit;
        SplitLabel = split is null ? "" : $"S{split.Sector}";
        SplitTime = split is null ? "" : TimeFormat.Sector(split.SectorMs);

        var delta = split is null ? null : bySession ? split.DeltaToSessionBestMs : split.DeltaToPersonalBestMs;
        if (box.IsInvalid)
        {
            (HasDelta, Delta, DeltaBrush) = (true, "INVALID", Palette.Danger);
        }
        else if (delta is { } ms)
        {
            var colour = split!.Sector == 3 && box.LapIsSessionBest ? Palette.SessionBest : ms < 0 ? Palette.Faster : Palette.Slower;
            (HasDelta, Delta, DeltaBrush) = (true, TimeFormat.Delta(ms).Replace('-', '−'), colour);
        }
        else
        {
            (HasDelta, Delta, DeltaBrush) = (false, "", Palette.TextHi);
        }
    }

    public override void LoadPreview() => Update(new SectorBoxSnapshot
    {
        Position = 3,
        LapTimeMs = 63_448,
        Sectors = [SectorMark.SessionBest, SectorMark.Slower, SectorMark.Live],
        LiveProgress = 0.55,
        LastSplit = new SectorSplit(2, 27_905, 50, -123),
        SessionBest = new ReferenceLap(4, "NOR", 72_310, 23_386, 27_771),
        PersonalBest = new ReferenceLap(0, "YOU", 72_604, 23_450, 27_880),
    }, qualifying: true);

    public override void Reset() => Update(new SectorBoxSnapshot(), qualifying: false);
}

/// <summary>One row of the timing tower. Kept alive between updates so the 20 Hz refresh only changes values.</summary>
public sealed partial class TowerRowViewModel : ObservableObject
{
    /// <summary>Height of a full battery's fill: the gauge is 18 px inside its 1 px frame.</summary>
    public const double ErsBarHeight = 16;

    [ObservableProperty] public partial string Position { get; set; } = "";
    [ObservableProperty] public partial IBrush PositionBrush { get; set; } = Palette.TextMid;
    [ObservableProperty] public partial IBrush PositionBackground { get; set; } = Palette.Raised;
    [ObservableProperty] public partial IBrush TeamBrush { get; set; } = Palette.LineStrong;
    [ObservableProperty] public partial string Code { get; set; } = "";
    [ObservableProperty] public partial IBrush CodeBrush { get; set; } = Palette.TextHi;
    [ObservableProperty] public partial string Gap { get; set; } = "";
    [ObservableProperty] public partial IBrush GapBrush { get; set; } = Palette.TextHi;
    [ObservableProperty] public partial string Compound { get; set; } = "Unknown";
    [ObservableProperty] public partial string TyreAge { get; set; } = "";
    [ObservableProperty] public partial bool HasErs { get; set; }
    [ObservableProperty] public partial IBrush ErsBrush { get; set; } = Palette.TextLo;
    [ObservableProperty] public partial double ErsFill { get; set; }
    [ObservableProperty] public partial bool HasPenalty { get; set; }
    [ObservableProperty] public partial string Penalty { get; set; } = "";
    [ObservableProperty] public partial IBrush PenaltyBrush { get; set; } = Palette.Danger;
    [ObservableProperty] public partial bool HasWarningBadge { get; set; }
    [ObservableProperty] public partial string WarningBadge { get; set; } = "";
    [ObservableProperty] public partial IBrush RowBackground { get; set; } = Palette.Transparent;

    /// <summary>The line under the row: red and thicker under the last car that goes through in qualifying.</summary>
    [ObservableProperty] public partial IBrush RowLine { get; set; } = Palette.Divider;

    [ObservableProperty] public partial Thickness RowLineThickness { get; set; } = new(0, 0, 0, 1);

    public void Apply(TowerRow row)
    {
        Position = row.Position.ToString();
        (PositionBackground, PositionBrush) = row.IsPlayer ? (Palette.TextHi, Palette.OnColor) : (Palette.Raised, Palette.TextMid);
        TeamBrush = Palette.Team(row.TeamColour);
        Code = row.Code;
        CodeBrush = row.HasFastestLap ? Palette.SessionBest : Palette.TextHi;
        Gap = row.Gap;
        GapBrush = row.Tone switch
        {
            GapTone.Ahead => Palette.Faster,
            GapTone.Threat => Palette.Slower,
            GapTone.Pit => Palette.Info,
            GapTone.Muted or GapTone.Out => Palette.TextLo,
            _ => Palette.TextHi,
        };
        Compound = row.Compound.ToString();
        TyreAge = row.Compound == VisualCompound.Unknown ? "" : row.TyreAgeLaps.ToString();
        HasErs = row.ErsPercent is not null;
        ErsBrush = row.ErsPercent is { } e ? Palette.Ers(e) : Palette.TextLo;
        ErsFill = Math.Clamp((row.ErsPercent ?? 0) / 100, 0, 1) * ErsBarHeight;
        HasPenalty = row.Penalty is not null;
        Penalty = row.Penalty ?? "";
        PenaltyBrush = row.PenaltyKind == PenaltyChip.Warnings ? Palette.Slower : Palette.Danger;
        HasWarningBadge = row.WarningBadge is not null;
        WarningBadge = row.WarningBadge ?? "";
        RowBackground = row.IsPlayer ? Palette.Selected : Palette.Transparent;
        (RowLine, RowLineThickness) = row.CutoffBelow ? (Palette.Danger, new Thickness(0, 0, 0, 2)) : (Palette.Divider, new Thickness(0, 0, 0, 1));
    }
}

/// <summary>Compact tower of the cars around the player, as long as the driver set it: gap, tyre and age, battery, penalties.</summary>
public sealed partial class TimingTowerOverlayViewModel : OverlayViewModelBase
{
    [ObservableProperty] public partial string Title { get; set; } = TowerBoard.Empty.Title;
    [ObservableProperty] public partial string Counter { get; set; } = "";
    [ObservableProperty] public partial string CounterTotal { get; set; } = "";
    [ObservableProperty] public partial string Mode { get; set; } = "";

    public ObservableCollection<TowerRowViewModel> Rows { get; } = [];

    /// <summary>Race gap column (settings).</summary>
    public TowerGapMode GapMode { get; set; } = TowerGapMode.GapToMe;

    /// <summary>Cars shown ahead of the player and behind (settings).</summary>
    public int CarsAhead { get; set; } = TimingTower.Ahead;

    public int CarsBehind { get; set; } = TimingTower.Behind;

    /// <summary>Every car, whatever the two numbers say (settings).</summary>
    public bool WholeField { get; set; }

    /// <summary>The overlay's height: its rows on show, or as many as it was set to while there is nothing to show.</summary>
    public double Height => 34 + 30 * (Rows.Count > 0 ? Rows.Count : WholeField ? TimingTower.MaxEachWay + 1 : CarsAhead + 1 + CarsBehind);

    public void Update(FieldSnapshot field) => Show(WholeField
        ? TimingTower.Build(field, GapMode, field.Cars.Count, field.Cars.Count)
        : TimingTower.Build(field, GapMode, CarsAhead, CarsBehind));

    private void Show(TowerBoard board)
    {
        Title = board.Title;
        Counter = board.Counter;
        CounterTotal = board.CounterTotal;
        Mode = board.Mode;

        while (Rows.Count > board.Rows.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        for (var i = 0; i < board.Rows.Count; i++)
        {
            if (i == Rows.Count)
            {
                Rows.Add(new TowerRowViewModel());
            }

            Rows[i].Apply(board.Rows[i]);
        }
    }

    /// <summary>A full F1 26 grid with the player seventh, so the tower's length can be judged while it is set.</summary>
    public override void LoadPreview()
    {
        const uint Leader = 20_000;
        var cars = new List<CarTiming>();
        void Car(string code, uint team, int gapMs, VisualCompound compound, int age, double? ers, int penalty = 0, int warnings = 0,
            PitStatus pit = PitStatus.None, int driveThroughs = 0, int stopGos = 0)
        {
            var toLeader = (uint)(Leader + gapMs);
            cars.Add(new CarTiming
            {
                CarIndex = cars.Count + 1,
                Position = cars.Count + 1,
                Code = code,
                TeamColour = team,
                IsPlayer = code == "YOU",
                DeltaToLeaderMs = toLeader,
                DeltaToCarInFrontMs = cars.Count == 0 ? 0 : toLeader - cars[^1].DeltaToLeaderMs,
                TotalDistance = 50_000,
                CurrentLap = 14,
                PitStatus = pit,
                ResultStatus = ResultStatus.Active,
                Compound = compound,
                TyreAgeLaps = age,
                ErsPercent = ers,
                PenaltySeconds = penalty,
                TrackLimitWarnings = warnings,
                UnservedDriveThroughs = driveThroughs,
                UnservedStopGos = stopGos,
            });
        }

        Car("VER", 0x3671C6, -14_210, VisualCompound.Medium, 14, 62);
        Car("NOR", 0xFF8000, -9_874, VisualCompound.Medium, 13, 55);
        Car("HAM", 0xE8002D, -6_103, VisualCompound.Hard, 9, 40);
        Car("PIA", 0xFF8000, -3_412, VisualCompound.Medium, 14, 71);
        Car("LEC", 0xE8002D, -1_905, VisualCompound.Hard, 8, 38, penalty: 5, warnings: 2);
        Car("RUS", 0x27F4D2, -644, VisualCompound.Medium, 14, 12, driveThroughs: 1);
        Car("YOU", 0xE8002D, 0, VisualCompound.Medium, 14, 54, warnings: 1);
        Car("ALO", 0x229971, 812, VisualCompound.Soft, 3, 88);
        Car("GAS", 0x0093CC, 2_307, VisualCompound.Hard, 0, null, penalty: 10, pit: PitStatus.Pitting, stopGos: 1);
        Car("SAI", 0x64C4FF, 4_771, VisualCompound.Medium, 12, 66);
        Car("ALB", 0x64C4FF, 6_020, VisualCompound.Medium, 12, 30);
        Car("HAD", 0x3671C6, 8_954, VisualCompound.Hard, 7, 51);
        Car("LAW", 0x6692FF, 11_438, VisualCompound.Medium, 15, 18);
        Car("OCO", 0xB6BABD, 13_902, VisualCompound.Hard, 9, 77);
        Car("BEA", 0xB6BABD, 15_216, VisualCompound.Medium, 14, 60);
        Car("HUL", 0xE5173F, 18_847, VisualCompound.Hard, 6, 42);
        Car("BOR", 0xE5173F, 21_533, VisualCompound.Medium, 13, 35);
        Car("STR", 0x229971, 24_106, VisualCompound.Soft, 4, 80);
        Car("COL", 0x0093CC, 27_719, VisualCompound.Medium, 15, 22);
        Car("PER", 0xCFD3D8, 33_048, VisualCompound.Hard, 8, 58);
        Car("BOT", 0xCFD3D8, 36_512, VisualCompound.Hard, 8, 47);
        Car("LIN", 0x6692FF, 41_260, VisualCompound.Medium, 16, 33);
        Update(new FieldSnapshot(cars, 7, 15, 30, 0, 5000) { FastestLap = new ReferenceLap(8, "ALO", 91_447, 0, 0) });
    }

    public override void Reset() => Show(TowerBoard.Empty);
}
