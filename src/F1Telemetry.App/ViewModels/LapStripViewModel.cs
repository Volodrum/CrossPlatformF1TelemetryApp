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
using F1Telemetry.Protocol.Lookups;

namespace F1Telemetry.App.ViewModels;

/// <summary>A picked lap with what was recorded on it.</summary>
/// <param name="TyreAge">Laps the set had done before it; null when the set isn't known.</param>
public sealed record PickedLap(LapKey Key, string Label, RecordingInfo Recording, LapRecord Lap, int? TyreAge, IReadOnlyList<TelemetrySample> Samples);

/// <summary>A lap of the open session as a box: how far it is off the best, and whether it is picked.</summary>
public sealed partial class LapBoxViewModel(LapKey key) : ObservableObject
{
    public LapKey Key { get; } = key;

    public string Label { get; } = $"L{key.LapNumber}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Time), nameof(TimeBrush), nameof(IsHatched))]
    public partial LapRecord Lap { get; private set; } = new() { LapNumber = key.LapNumber };

    /// <summary>The bar under the time, 0 to 1.</summary>
    [ObservableProperty] public partial double Share { get; private set; }

    /// <summary>"A" to "D" when it is picked, else empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPicked), nameof(ShowBest))]
    public partial string Letter { get; private set; } = "";

    [ObservableProperty] public partial IBrush Edge { get; private set; } = Palette.Divider;

    /// <summary>A click does something: it is picked, or there is room for another.</summary>
    [ObservableProperty] public partial bool CanClick { get; private set; } = true;

    [ObservableProperty] public partial string Tip { get; private set; } = "";

    private double? _gapMs;

    public string Time => TimeFormat.Lap(Lap.LapTimeMs);

    public IBrush TimeBrush => !Lap.IsValid && Lap.HasTime ? Palette.Danger : IsBest ? Palette.SessionBest : Palette.TextMid;

    /// <summary>The lap the others' bars are measured from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeBrush), nameof(ShowBest))]
    public partial bool IsBest { get; private set; }

    public bool IsPicked => Letter.Length > 0;

    /// <summary>The word gives way to the letter: the time stays purple.</summary>
    public bool ShowBest => IsBest && !IsPicked;

    /// <summary>A lap that says nothing about pace: in the pits, behind a safety car, or stopped.</summary>
    public bool IsHatched => Lap.LapType != LapType.Regular;

    public void Show(LapRecord lap, LapGaps gaps)
    {
        (Lap, Share, _gapMs) = (lap, gaps.Share(lap), gaps.GapMs(lap));
        IsBest = _gapMs == 0 && lap.IsValid;
        WriteTip();
    }

    public void Show(LapPicks picks)
    {
        var at = picks.IndexOf(Key);
        Letter = at < 0 ? "" : LapStripViewModel.Letter(at);
        Edge = at < 0 ? Palette.Divider : LapStripViewModel.Brush(at);
        CanClick = at >= 0 || !picks.IsFull;
        WriteTip();
    }

    private void WriteTip()
    {
        var lines = new List<string>();
        if (Lap.LapType != LapType.Regular)
        {
            lines.Add(Loc.T(Lap.LapType switch
            {
                LapType.Pit => "A lap with a pit stop", LapType.SafetyCar => "A lap behind the safety car", LapType.RedFlag => "A lap under a red flag", _ => "A lap under the virtual safety car",
            }));
        }

        if (Lap.HasTime && !Lap.IsValid)
        {
            lines.Add(Loc.T("An invalid lap"));
        }

        if (IsBest)
        {
            lines.Add(Loc.T("The session's best lap"));
        }
        else if (_gapMs is > 0 and var gap)
        {
            lines.Add(Loc.F("{0} s off the session's best lap", (gap / 1000).ToString("0.000", CultureInfo.InvariantCulture)));
        }

        lines.Add(Loc.T(!CanClick ? "Take a lap off first: up to four can be compared." : IsPicked ? "Click to take it off." : "Click to compare it."));
        Tip = string.Join("\n", lines);
    }
}

/// <summary>A picked lap as a card: its time and gap to lap A, and at the mouse what the driver was doing there.</summary>
public sealed partial class LapCardViewModel : ObservableObject
{
    private readonly int _at;
    private readonly string _lapGap;

    public LapCardViewModel(PickedLap lap, int at, LapRecord reference)
    {
        (_at, Key, Label, Lap) = (at, lap.Key, lap.Label, lap.Lap);
        Time = TimeFormat.Lap(lap.Lap.LapTimeMs);
        Sectors = [.. new[] { lap.Lap.Sector1Ms, lap.Lap.Sector2Ms, lap.Lap.Sector3Ms }.Select(ms => TimeFormat.Sector(ms))];
        _lapGap = at == 0 ? "REF" : lap.Lap.HasTime && reference.HasTime ? TraceCatalog.TimeGap(((double)lap.Lap.LapTimeMs - reference.LapTimeMs) / 1000) : "—";
        var tyre = $"{lap.Lap.Compound} {(lap.Lap.ActualCompound == "Unknown" ? "" : lap.Lap.ActualCompound)}".Trim();
        var session = Loc.F("{0} · #{1} · {2}", SessionTypes.Name(lap.Recording.SessionType), lap.Recording.Id, lap.Recording.StartTime.LocalDateTime.ToString("g", CultureInfo.CurrentCulture));
        Tip = string.Join("\n", (string[])
        [
            lap.TyreAge switch { null => Loc.F("Tyres: {0}", tyre), 0 => Loc.F("Tyres: {0}, new set", tyre), 1 => Loc.F("Tyres: {0}, 1 lap old", tyre), var age => Loc.F("Tyres: {0}, {1} laps old", tyre, age) },
            session, .. at == 0 ? (string[])[] : [Loc.T("Click to measure the others against it.")],
        ]);
        Read([], null);
    }

    public LapKey Key { get; }

    public LapRecord Lap { get; }

    public string Letter => LapStripViewModel.Letter(_at);

    public string Color => Palette.LapHex[_at];

    public IBrush Brush => LapStripViewModel.Brush(_at);

    /// <summary>"L14"; with its recording when that is another one ("L1 #4").</summary>
    public string Label { get; }

    public string Time { get; }

    public IReadOnlyList<string> Sectors { get; }

    public string Tip { get; }

    /// <summary>The mouse is on the graphs: the card says what they do there.</summary>
    [ObservableProperty] public partial bool IsReading { get; private set; }

    [ObservableProperty] public partial string Gap { get; private set; } = "";
    [ObservableProperty] public partial IBrush GapBrush { get; private set; } = Palette.TextLo;
    [ObservableProperty] public partial string Speed { get; private set; } = "—";
    [ObservableProperty] public partial string Gear { get; private set; } = "—";

    /// <summary>0 to 1.</summary>
    [ObservableProperty] public partial double Throttle { get; private set; }

    /// <summary>0 to 1.</summary>
    [ObservableProperty] public partial double Brake { get; private set; }

    /// <summary>−1 (left) to 1.</summary>
    [ObservableProperty] public partial double Steering { get; private set; }

    /// <param name="driving">The DRIVING tab's graphs, so that a card and a cell never disagree.</param>
    public void Read(IReadOnlyList<TraceRow> driving, double? x)
    {
        TraceRow? Row(string name) => driving.FirstOrDefault(r => r.Name == name);
        double Share(string name) => x is { } at && Row(name)?.ValueAt(_at, at) is { } percent ? Math.Clamp(percent / 100, -1, 1) : 0;

        IsReading = x is not null;
        Gap = x is null ? _lapGap : Row("Delta")?.TextAt(_at, x) ?? "—";
        GapBrush = Gap[0] switch { '−' => Palette.Faster, '+' => Palette.Slower, _ => Palette.TextLo };
        Speed = Row("Speed")?.TextAt(_at, x) is { Length: > 0 } speed ? speed : "—";
        Gear = Row("Gear")?.TextAt(_at, x) is { Length: > 0 } gear ? gear : "—";
        (Throttle, Brake, Steering) = (Math.Max(0, Share("Throttle")), Math.Max(0, Share("Brake")), Share("Steering"));
    }
}

/// <summary>The top of the lap page: a card for each picked lap, then a box for each lap of the session.</summary>
public sealed partial class LapStripViewModel(PickedLaps picked) : ObservableObject
{
    private double _width;

    public ObservableCollection<LapBoxViewModel> Boxes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTakeOff))]
    public partial IReadOnlyList<LapCardViewModel> Cards { get; private set; } = [];

    /// <summary>One lap always stays.</summary>
    public bool CanTakeOff => Cards.Count > 1;

    /// <summary>The cards leave out the inputs' bars and the sectors.</summary>
    [ObservableProperty] public partial bool IsNarrow { get; private set; }

    [ObservableProperty] public partial double CardWidth { get; private set; } = LapStripLayout.Card;

    [ObservableProperty] public partial int Columns { get; private set; } = 1;

    [ObservableProperty] public partial bool Scrolls { get; private set; }

    /// <summary>Of all the boxes, with the gaps between them.</summary>
    [ObservableProperty] public partial double BoxesWidth { get; private set; }

    /// <summary>Raised when the boxes should be scrolled to the picked ones: to all of them (true), or to the last one.</summary>
    public event Action<bool>? RevealRequested;

    public static string Letter(int at) => ((char)('A' + at)).ToString();

    private static readonly IBrush[] Brushes = [.. Palette.LapHex.Select(hex => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(hex)))];

    public static IBrush Brush(int at) => Brushes[at];

    /// <summary>The laps of the open session; boxes of laps already shown stay what they are.</summary>
    /// <param name="paceLaps">See <see cref="LapGaps.Of"/>.</param>
    public void ShowLaps(long recordingId, IReadOnlyList<LapRecord> laps, IReadOnlySet<int> paceLaps)
    {
        var gaps = LapGaps.Of(laps, paceLaps);
        for (var i = 0; i < laps.Count; i++)
        {
            var key = new LapKey(recordingId, laps[i].LapNumber);
            if (i >= Boxes.Count || Boxes[i].Key != key)
            {
                var box = new LapBoxViewModel(key);
                box.Show(picked.Picks);
                if (i < Boxes.Count)
                {
                    Boxes[i] = box;
                }
                else
                {
                    Boxes.Add(box);
                }
            }

            Boxes[i].Show(laps[i], gaps);
        }

        while (Boxes.Count > laps.Count)
        {
            Boxes.RemoveAt(Boxes.Count - 1);
        }

        Fit();
    }

    /// <summary>The boxes follow a click at once; the cards come with their laps' graphs.</summary>
    public void ShowPicks()
    {
        foreach (var box in Boxes)
        {
            box.Show(picked.Picks);
        }

        RevealRequested?.Invoke(false);
    }

    public void ShowCards(IReadOnlyList<PickedLap> laps)
    {
        var before = Cards.Count;
        Cards = [.. laps.Select((lap, i) => new LapCardViewModel(lap, i, laps[0].Lap))];
        Fit();
        if (Cards.Count != before)
        {
            RevealRequested?.Invoke(true); // the boxes have more or less room now
        }
    }

    /// <summary>What the cards say at the mouse.</summary>
    public void Read(IReadOnlyList<TraceRow> driving, double? x)
    {
        foreach (var card in Cards)
        {
            card.Read(driving, x);
        }
    }

    /// <summary>The page is opened: every picked lap should be in view.</summary>
    public void RevealAll() => RevealRequested?.Invoke(true);

    /// <summary>The strip's width on screen.</summary>
    public void Fit(double width)
    {
        _width = width;
        Fit();
    }

    private void Fit()
    {
        if (_width <= 0)
        {
            return;
        }

        IsNarrow = LapStripLayout.NarrowCards(_width, Cards.Count);
        CardWidth = IsNarrow ? LapStripLayout.NarrowCard : LapStripLayout.Card;
        var layout = LapStripLayout.Boxes(_width - Cards.Count * (CardWidth + LapStripLayout.Gap), Boxes.Count);
        var before = (Columns, BoxesWidth);
        Columns = Math.Max(1, (Boxes.Count + layout.Lines - 1) / layout.Lines);
        BoxesWidth = Columns * layout.BoxWidth + (Columns - 1) * LapStripLayout.BoxGap;
        Scrolls = layout.Scrolls;
        if (before != (Columns, BoxesWidth))
        {
            RevealRequested?.Invoke(true);
        }
    }

    /// <summary>A click on a box: picks the lap, or takes it off unless it is the only one.</summary>
    [RelayCommand]
    private void Toggle(LapBoxViewModel box) => TakeOffOrAdd(box.Key);

    private void TakeOffOrAdd(LapKey lap)
    {
        if (picked.Picks.IndexOf(lap) < 0)
        {
            picked.Picks = picked.Picks.Add(lap);
        }
        else if (picked.Picks.Laps.Count > 1)
        {
            picked.Picks = picked.Picks.Remove(lap);
        }
    }

    [RelayCommand]
    private void MakeReference(LapCardViewModel card) => picked.Picks = picked.Picks.MakeReference(card.Key);

    [RelayCommand]
    private void TakeOff(LapCardViewModel card)
    {
        if (picked.Picks.IndexOf(card.Key) >= 0)
        {
            TakeOffOrAdd(card.Key);
        }
    }
}
