using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using F1Telemetry.App.Services;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Formatting;
using F1Telemetry.Core.Localization;
using F1Telemetry.Core.Models;

namespace F1Telemetry.App.ViewModels;

/// <summary>A lap of the open session: its times, how far it is off the best, and whether it is picked to compare.</summary>
public sealed partial class LapRowViewModel(LapKey key) : ObservableObject
{
    public LapKey Key { get; } = key;

    public string Label { get; } = $"L{key.LapNumber}";

    [ObservableProperty] public partial LapRecord Lap { get; private set; } = new() { LapNumber = key.LapNumber };

    [ObservableProperty] public partial Chip LapTime { get; private set; } = Chip.Empty;

    [ObservableProperty] public partial Chip S1 { get; private set; } = Chip.Empty;

    [ObservableProperty] public partial Chip S2 { get; private set; } = Chip.Empty;

    [ObservableProperty] public partial Chip S3 { get; private set; } = Chip.Empty;

    /// <summary>"+0.166", "BEST", or a lap's kind with its gap: "PIT +8.9".</summary>
    [ObservableProperty] public partial string Gap { get; private set; } = "—";

    [ObservableProperty] public partial IBrush GapBrush { get; private set; } = Palette.TextLo;

    /// <summary>The bar, 0 to 1.</summary>
    [ObservableProperty] public partial double Share { get; private set; }

    /// <summary>The tyre's colour; null for a hatched bar.</summary>
    [ObservableProperty] public partial IBrush? BarBrush { get; private set; }

    /// <summary>A lap that says nothing about pace.</summary>
    [ObservableProperty] public partial bool IsHatched { get; private set; }

    [ObservableProperty] public partial string Position { get; private set; } = "—";

    /// <summary>"A" to "D" when it is picked, else "+".</summary>
    [ObservableProperty] public partial string Mark { get; private set; } = "+";

    [ObservableProperty] public partial IBrush MarkBrush { get; private set; } = Palette.TextHi;

    [ObservableProperty] public partial IBrush MarkFill { get; private set; } = Palette.Transparent;

    [ObservableProperty] public partial IBrush MarkEdge { get; private set; } = Palette.Divider;

    /// <summary>It is picked, or there is room for another.</summary>
    [ObservableProperty] public partial bool CanMark { get; private set; } = true;

    [ObservableProperty] public partial string MarkTip { get; private set; } = "";

    public void Show(LapRecord lap, LapGaps gaps)
    {
        Lap = lap;
        var (time, gap) = (TimeFormat.Lap(lap.LapTimeMs), gaps.GapMs(lap) / 1000);
        var best = gap == 0 && lap.IsValid;
        LapTime = !lap.HasTime ? Chip.Empty : best ? Chip.Filled(time, Palette.SessionBest) : lap.IsValid ? Chip.Plain(time, Palette.TextHi) : Chip.Outlined(time, Palette.Danger);
        (S1, S2, S3) = (Sector(lap.Sector1Ms, lap.IsBestSector1), Sector(lap.Sector2Ms, lap.IsBestSector2), Sector(lap.Sector3Ms, lap.IsBestSector3));
        Position = lap.CarPosition is { } p ? $"P{p}" : "—";

        IsHatched = lap.LapType != LapType.Regular;
        Share = gaps.Share(lap);
        BarBrush = IsHatched ? null : Palette.Compound(lap.Compound);
        var kind = lap.LapType switch { LapType.Regular => "", LapType.Pit => Loc.T("PIT"), LapType.SafetyCar => "SC", LapType.RedFlag => Loc.T("RED"), _ => "VSC" };
        var off = gap is { } s ? ComparedFigure.Signed(s, IsHatched ? "0.0" : "0.000") : IsHatched ? "" : "—";
        Gap = best ? Loc.T("Best").ToUpper(CultureInfo.CurrentCulture) : $"{kind} {off}".Trim();
        GapBrush = best ? Palette.SessionBest : gap is null ? Palette.TextLo : Palette.TextMid;

        static Chip Sector(uint ms, bool isBest) => ms == 0 ? Chip.Empty : isBest ? Chip.Filled(TimeFormat.Sector(ms), Palette.SessionBest) : Chip.Plain(TimeFormat.Sector(ms), Palette.TextMid);
    }

    public void Show(LapPicks picks)
    {
        var at = picks.IndexOf(Key);
        (Mark, MarkBrush, MarkFill, MarkEdge) = at < 0
            ? ("+", Palette.TextHi, Palette.Transparent, Palette.Divider)
            : (LapStripViewModel.Letter(at), Palette.OnColor, LapStripViewModel.Brush(at), LapStripViewModel.Brush(at));
        CanMark = at >= 0 || !picks.IsFull;
        MarkTip = !CanMark ? "Take a lap off first: up to four can be compared." : at >= 0 ? "Click to take it off." : "Click to compare it.";
    }
}

/// <summary>A stint's laps under its heading.</summary>
public sealed partial class LapGroupViewModel(int number, string compound) : ObservableObject
{
    private StintRowViewModel? _figures;

    public int Number { get; } = number;

    public string Compound { get; } = compound;

    /// <summary>"Stint 1 · MEDIUM C3".</summary>
    [ObservableProperty] public partial string Title { get; private set; } = "";

    /// <summary>"L1–6 · clean pace 1:24.766 · +0.180 s a lap": the figures are STINTS' own, and come when they are worked out.</summary>
    [ObservableProperty] public partial string Detail { get; private set; } = "";

    public ObservableCollection<LapRowViewModel> Rows { get; } = [];

    public void Show(IReadOnlyList<LapRowViewModel> rows)
    {
        LapTableViewModel.Sync(Rows, rows);
        var first = rows[0].Lap;
        var tyre = first.Compound == "Unknown" ? "" : $"{first.Compound.ToUpperInvariant()} {(first.ActualCompound == "Unknown" ? "" : first.ActualCompound)}".Trim();
        Title = tyre.Length > 0 ? Loc.F("Stint {0} · {1}", Number, tyre) : Loc.F("Stint {0}", Number);
        WriteDetail();
    }

    public void Show(StintRowViewModel? figures)
    {
        _figures = figures;
        WriteDetail();
    }

    private void WriteDetail()
    {
        List<string> parts = [Rows.Count == 1 ? Rows[0].Label : $"L{Rows[0].Lap.LapNumber}–{Rows[^1].Lap.LapNumber}"];
        if (_figures?.Stint.Own.CleanPace is not null)
        {
            parts.Add(Loc.F("clean pace {0}", _figures.Figures[0].Value));
        }

        if (_figures?.Stint.Own.SlowerPerLap is not null)
        {
            parts.Add(Loc.F("{0} s a lap", _figures.Figures[1].Value));
        }

        Detail = string.Join(" · ", parts);
    }
}

/// <summary>A picked lap in the bar over the table.</summary>
public sealed record ComparedLap(LapKey Key, string Letter, string Label, IBrush Brush);

/// <summary>LAPS: the open session's laps by stint, and the ones picked to compare. The picks are the lap page's own.</summary>
public sealed partial class LapTableViewModel : ObservableObject
{
    private readonly PickedLaps _picked;
    private RecordingInfo? _recording;

    public LapTableViewModel(PickedLaps picked)
    {
        _picked = picked;
        picked.Changed += ShowPicks;
    }

    /// <summary>All laps, in the order they were driven.</summary>
    public ObservableCollection<LapRowViewModel> Rows { get; } = [];

    public ObservableCollection<LapGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompared))]
    public partial IReadOnlyList<ComparedLap> Compared { get; private set; } = [];

    public bool HasCompared => Compared.Count > 0;

    /// <summary>There is telemetry to compare: not when the recording was deleted.</summary>
    [ObservableProperty] public partial bool CanCompare { get; private set; }

    /// <summary>Raised to open the lap page with the picked laps.</summary>
    public event Action<RecordingInfo>? Opened;

    /// <summary>The laps of a session; rows of laps already shown stay what they are, so a recording that goes on doesn't rebuild the page.</summary>
    /// <param name="saved">It is kept only in the hub.</param>
    public void Show(RecordingInfo? recording, IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis, bool saved)
    {
        (_recording, CanCompare) = (recording, recording is not null && !saved);
        var paceLaps = analysis?.PaceLaps.Select(l => l.LapNumber) ?? laps.Where(l => l.LapType == LapType.Regular).Select(l => l.LapNumber);
        var gaps = LapGaps.Of(laps, paceLaps.ToHashSet());
        var before = Rows.ToDictionary(r => r.Key);
        var rows = laps.Select(lap =>
        {
            var key = new LapKey(recording!.Id, lap.LapNumber);
            var row = before.GetValueOrDefault(key) ?? new LapRowViewModel(key);
            row.Show(lap, gaps);
            return row;
        }).ToList();
        Sync(Rows, rows);

        // Stints as STINTS counts them; without any the tyres' own runs.
        var runs = new List<(int Stint, List<LapRowViewModel> Rows)>();
        foreach (var row in rows)
        {
            var stint = analysis?.Stints.FirstOrDefault(s => row.Lap.LapNumber >= s.StartLap && row.Lap.LapNumber <= s.EndLap)?.StintNumber ?? 0;
            if (runs.Count == 0 || runs[^1].Stint != stint || (stint == 0 && runs[^1].Rows[0].Lap.Compound != row.Lap.Compound))
            {
                runs.Add((stint, []));
            }

            runs[^1].Rows.Add(row);
        }

        var groups = new List<LapGroupViewModel>();
        foreach (var (stint, its) in runs)
        {
            var (number, compound) = (stint > 0 ? stint : groups.Count + 1, its[0].Lap.Compound);
            var group = Groups.ElementAtOrDefault(groups.Count) is { } shown && shown.Number == number && shown.Compound == compound && shown.Rows.FirstOrDefault()?.Key == its[0].Key
                ? shown
                : new LapGroupViewModel(number, compound);
            group.Show(its);
            groups.Add(group);
        }

        Sync(Groups, groups);
        ShowPicks();
    }

    /// <summary>STINTS' figures for the headings.</summary>
    public void Show(IReadOnlyList<StintRowViewModel> stints)
    {
        foreach (var group in Groups)
        {
            group.Show(stints.FirstOrDefault(s => s.Stint.Stint.StintNumber == group.Number));
        }
    }

    private void ShowPicks()
    {
        var picks = _picked.Picks;
        foreach (var row in Rows)
        {
            row.Show(picks);
        }

        Compared = [.. picks.Laps.Select((l, at) => new ComparedLap(l, LapStripViewModel.Letter(at), l.RecordingId == _recording?.Id ? $"L{l.LapNumber}" : $"#{l.RecordingId} L{l.LapNumber}", LapStripViewModel.Brush(at)))];
    }

    /// <summary>+ picks a lap, its letter takes it off, also the last one.</summary>
    [RelayCommand]
    private void Toggle(LapRowViewModel row)
    {
        if (CanCompare)
        {
            _picked.Picks = _picked.Picks.IndexOf(row.Key) >= 0 ? _picked.Picks.Remove(row.Key) : _picked.Picks.Add(row.Key);
        }
    }

    [RelayCommand]
    private void TakeOff(ComparedLap lap) => _picked.Picks = _picked.Picks.Remove(lap.Key);

    /// <summary>Opens the picked laps.</summary>
    [RelayCommand]
    private void OpenCompared()
    {
        if (CanCompare && HasCompared)
        {
            Opened?.Invoke(_recording!);
        }
    }

    /// <summary>Opens one lap alone.</summary>
    [RelayCommand]
    private void Open(LapRowViewModel row)
    {
        if (CanCompare)
        {
            _picked.Picks = LapPicks.Of(row.Key);
            Opened?.Invoke(_recording!);
        }
    }

    /// <summary>Makes a shown list the wanted one, touching only what differs.</summary>
    internal static void Sync<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted) where T : class
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i >= shown.Count)
            {
                shown.Add(wanted[i]);
            }
            else if (!ReferenceEquals(shown[i], wanted[i]))
            {
                shown[i] = wanted[i];
            }
        }

        while (shown.Count > wanted.Count)
        {
            shown.RemoveAt(shown.Count - 1);
        }
    }
}
