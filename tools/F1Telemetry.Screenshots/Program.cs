using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using F1Telemetry.App;
using F1Telemetry.App.Controls;
using F1Telemetry.App.Services;
using F1Telemetry.App.ViewModels;
using F1Telemetry.App.Views;
using F1Telemetry.App.Views.Overlays;
using F1Telemetry.Core.Analytics;
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Localization;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Simulation;
using Microsoft.Extensions.DependencyInjection;
using LapPlan = F1Telemetry.Core.Energy.LapPlan;
using LapProfile = F1Telemetry.Core.Energy.LapProfile;
using PlanKind = F1Telemetry.Core.Energy.PlanKind;

// Usage: f1telemetry-screenshots <output-folder> [--overlays]
// Renders offscreen only (no windows appear): seeds a simulated race into a temporary database, drives the real
// view models, and captures each main-window tab plus the HUD overlays in preview state.
// --overlays: only the HUD overlay boards (no seeding, a few seconds).
// --lap: only the lap page (03…), with its checks; --lap-picks: picking laps on it, with real clicks (03p…).
// --hub: only the hub's pages (14, 24–35), with their checks; --hub-pages and --hub-tune run half of it each.
// --hub-looks, --hub-figures, --hub-ers, --hub-live, --hub-tracks and --hub-speed: --hub-pages in six parts, how the pages
// look at both window sizes, what their figures do, which sessions the ERS plan uses, a race being driven and the game's
// tyre sets, going from track to track, and how long opening a track takes.
// --session: only the session's pages (01–23, 36–39), with their checks; --session-looks, --session-acts, --session-links
// and --session-list run a part of it each. The parts can run at the same time.
// --hub-empty: only the hub without any recording (31), its library filled from a file.
// --plans <database>: no pictures: on a copy of a real database, every track's ERS plan as the hub's page has it against the
// overlay's first plan from the same battery, and every session read through the list. The app has to be closed for the copy.
var overlaysOnly = args.Contains("--overlays");
var lapPicks = args.Contains("--lap-picks");
var lapOnly = args.Contains("--lap") || lapPicks;
var hubLooks = args.Contains("--hub-looks");
var hubFigures = args.Contains("--hub-figures");
var hubErs = args.Contains("--hub-ers");
var hubLive = args.Contains("--hub-live");
var hubTracks = args.Contains("--hub-tracks");
var hubSpeed = args.Contains("--hub-speed");
var hubPages = args.Contains("--hub-pages") || hubLooks || hubFigures || hubErs || hubLive || hubTracks || hubSpeed;
var hubTune = args.Contains("--hub-tune");
var hubOnly = args.Contains("--hub") || hubPages || hubTune;
var sessionLooks = args.Contains("--session-looks");
var sessionActs = args.Contains("--session-acts");
var sessionLinks = args.Contains("--session-links");
var sessionList = args.Contains("--session-list");
var sessionOnly = args.Contains("--session") || sessionLooks || sessionActs || sessionLinks || sessionList;
// The parts share the machine when they run at the same time: a time measured then may be this much longer.
var slow = args.Contains("--alone") ? 1 : 4;
var hubEmpty = args.Contains("--hub-empty");
var database = args.SkipWhile(a => a != "--plans").Skip(1).FirstOrDefault();
var output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && a != database) ?? "screenshots");
Directory.CreateDirectory(output);
var dataDir = Path.Combine(Path.GetTempPath(), "f1tel-shots-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("F1TELEMETRY_DATA_DIR", dataDir);
if (database is not null)
{
    // The database, what it hasn't written into it yet, and the settings beside it (which sessions are ticked).
    Directory.CreateDirectory(dataDir);
    try
    {
        File.Copy(database, Path.Combine(dataDir, "telemetry.duckdb"));
        foreach (var (from, to) in new[] { (database + ".wal", "telemetry.duckdb.wal"), (Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database))!, "settings.json"), "settings.json") })
        {
            if (File.Exists(from))
            {
                File.Copy(from, Path.Combine(dataDir, to));
            }
        }
    }
    catch (IOException ex)
    {
        Console.WriteLine($"FAILED can't copy the database, is the app open? {ex.Message}");
        Environment.ExitCode = 2;
        return;
    }
}

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .With(App.CyrillicFallback)
    .SetupWithoutStarting();

void Pump(Task? task = null, int minMs = 0)
{
    var until = DateTime.UtcNow.AddMilliseconds(minMs);
    while ((task is not null && !task.IsCompleted) || DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    task?.GetAwaiter().GetResult();
    Dispatcher.UIThread.RunJobs();
}

// Waits for something worked out in the background, however busy the machine is.
void PumpUntil(Func<bool> done, int seconds = 60)
{
    for (var end = DateTime.UtcNow.AddSeconds(seconds); !done() && DateTime.UtcNow < end;)
    {
        Pump(minMs: 50);
    }

    Pump(minMs: 200);
}

void Capture(Window window, string name)
{
    Pump(minMs: 300);
    var frame = window.CaptureRenderedFrame();
    var path = Path.Combine(output, name + ".png");
    frame?.Save(path);
    Console.WriteLine(frame is null ? $"FAILED {name}" : $"saved {path}");
}

// --frames: the data guide's six animations side by side, as a numbered PNG sequence of one loop (12 frames a second),
// to be put together into a GIF or video (ffmpeg -framerate 12 -i frame-%03d.png …).
if (args.Contains("--frames"))
{
    var kinds = new (F1Telemetry.Core.Analytics.GuideKind Kind, string? Compound, string Title)[]
    {
        (F1Telemetry.Core.Analytics.GuideKind.LongRun, "Soft", "LONG RUN"), (F1Telemetry.Core.Analytics.GuideKind.TwoCompounds, null, "TWO COMPOUNDS, ONE SESSION"),
        (F1Telemetry.Core.Analytics.GuideKind.FuelLoads, null, "SAME TYRE, TWO FUEL LOADS"), (F1Telemetry.Core.Analytics.GuideKind.Cliff, null, "TYRE CLIFF"),
        (F1Telemetry.Core.Analytics.GuideKind.PitStop, null, "PIT STOP LOSS"), (F1Telemetry.Core.Analytics.GuideKind.SafetyCar, null, "STOP UNDER A SAFETY CAR"),
    };
    var pictures = new List<GuideIllustration>();
    var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(16) };
    foreach (var (kind, compound, title) in kinds)
    {
        var picture = new GuideIllustration { Kind = kind, Compound = compound, Phase = 0, Width = 360 };
        pictures.Add(picture);
        grid.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse(Palette.PanelHex)),
            BorderBrush = new SolidColorBrush(Color.Parse(Palette.DividerHex)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14),
            Margin = new Thickness(8),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = title, Classes = { "h2" } },
                    picture,
                },
            },
        });
    }

    var frameWindow = new Window { Width = 1240, Height = 470, Background = new SolidColorBrush(Color.Parse(Palette.Bg0Hex)), Content = grid };
    frameWindow.Show();
    Pump(minMs: 300);
    const int frames = 54; // one 4.5 s loop at 12 frames a second
    for (var f = 0; f < frames; f++)
    {
        foreach (var picture in pictures)
        {
            picture.Phase = (double)f / frames;
        }

        Pump(minMs: 20);
        frameWindow.CaptureRenderedFrame()?.Save(Path.Combine(output, $"frame-{f:000}.png"));
    }

    Console.WriteLine($"saved {frames} frames to {output}");
    return;
}

var services = App.ConfigureServices();
var settings = services.GetRequiredService<SettingsService>();
settings.Load();

// --lang uk: the pages in that language; every text shown without a translation is listed in loc-missing.txt.
if (args.SkipWhile(a => a != "--lang").Skip(1).FirstOrDefault() is { } language)
{
    F1Telemetry.Core.Localization.Loc.Use(language);
    settings.Current.Language = language;
    var missing = new SortedSet<string>(StringComparer.Ordinal);
    F1Telemetry.Core.Localization.Loc.Missing += text =>
    {
        lock (missing)
        {
            missing.Add(text.Replace("\n", "\\n"));
        }
    };
    AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        lock (missing)
        {
            File.WriteAllLines(Path.Combine(output, "loc-missing.txt"), missing);
        }
    };
}
settings.Current.ListenOnStartup = false;
settings.Current.TelemetryMode = GameFormat.F1_26;
// Sample controller bindings, drawn as DualSense icons (no pad is opened here).
settings.Current.StartStopPadButton = "Touchpad+Start";
settings.Current.ToggleOverlaysPadButton = "Touchpad+Back";
settings.Current.StrategyPagePadButton = "Misc1+DPadRight";
services.GetRequiredService<GamepadService>().Family = F1Telemetry.Core.Input.PadFamily.DualSense;

var runtime = services.GetRequiredService<TelemetryRuntime>();
Pump(runtime.InitializeAsync());
var hub = services.GetRequiredService<LiveDataHub>();
var overlays = services.GetRequiredService<OverlayManager>();
var vm = services.GetRequiredService<MainWindowViewModel>();
var picked = services.GetRequiredService<PickedLaps>();

void Seed(SimulationOptions options, string description, TimeSpan? stopAt = null)
{
    foreach (var datagram in new SessionSimulator(options).Generate())
    {
        if (datagram.Time > stopAt)
        {
            break;
        }

        if (PacketParser.Parse(datagram.Data) is { IsSuccess: true, Packet: { } packet })
        {
            runtime.Engine.Process(packet);
            if (!runtime.Recorder.IsRecording && runtime.Engine.Session is { TrackId: >= 0 })
            {
                runtime.Recorder.Start(description);
            }
        }
    }
}

if (hubEmpty)
{
    CaptureEmptyHub();
    return;
}

if (database is not null)
{
    CheckRealData();
    return;
}

if (!overlaysOnly)
{
    CaptureMainWindow();
    if (hubOnly || sessionOnly)
    {
        return;
    }
}

void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "ok " : "FAILED ") + what);
    if (!ok)
    {
        Environment.ExitCode = 1;
    }
}

// The shades: Tokens.axaml and its copy for code agree, and are the series' (docs/superpowers/specs/2026-12-26-series-look-design.md).
void CheckPalette()
{
    foreach (var (name, want) in new[]
             {
                 ("Bg0", "#07090C"), ("Chrome", "#0C0D10"), ("Panel", "#131316"), ("Card", "#131316"), ("Raised", "#1A1A1E"), ("Selected", "#222228"), ("Divider", "#26262B"),
                 ("Line", "#32323A"), ("LineStrong", "#4A4A53"), ("TextHi", "#F2F5F7"), ("TextMid", "#C9C9CF"), ("TextLo", "#9A9AA3"), ("Danger", "#FF5A6A"),
                 ("OnColor", "#07090C"),
             })
    {
        var token = Application.Current!.TryGetResource(name + "Brush", null, out var value) && value is ISolidColorBrush brush
            ? $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}" : "none";
        var code = typeof(Palette).GetField(name + "Hex")?.GetValue(null) as string;
        Check(token == want && (code ?? want) == want && (code is not null || name is "Card" or "OnColor"), $"shade {name}: {token} in the tokens, {code ?? "none"} in code, {want} wanted");
    }

    foreach (var (mode, name, want) in new[] { (0, "ErsNone", "#3A3A42"), (1, "ErsMedium", "#1F5FD0"), (2, "ErsHotlap", "#3DA5F5"), (3, "ErsOvertake", "#EAF7FF") })
    {
        var token = Application.Current!.TryGetResource(name + "Color", null, out var value) && value is Color colour ? $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}" : "none";
        Check(token == want && Palette.DeployModeHex[mode] == want, $"deploy mode {name}: {token} in the tokens, {Palette.DeployModeHex[mode]} in code, {want} wanted");
    }
}

// A tyre badge's letter stands in the middle of its ring, by the pixels drawn. S, H and I look the same turned half round, so the
// middle of their ink is the middle of the letter; M and W only from side to side.
void CheckBadges()
{
    var badges = new[] { 20, 22, 24, 26, 34 }.SelectMany(size => new[] { "Soft", "Hard", "Inter", "Medium", "Wet" }.Select(c => new CompoundBadge { Compound = c, Width = size, Height = size })).ToList();
    var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
    row.Children.AddRange(badges);
    var window = new Window { Width = 700, Height = 60, Content = row, Background = new SolidColorBrush(Color.Parse(Palette.Bg0Hex)) };
    window.Show();
    Pump(minMs: 200);
    using var frame = window.CaptureRenderedFrame()!;
    var stride = frame.PixelSize.Width * 4;
    var pixels = new byte[stride * frame.PixelSize.Height];
    var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
    frame.CopyPixels(new PixelRect(frame.PixelSize), pin.AddrOfPinnedObject(), pixels.Length, stride);
    pin.Free();
    var off = new List<string>();
    var worst = 0.0;
    foreach (var badge in badges)
    {
        var centre = badge.TranslatePoint(new Point(badge.Width / 2, badge.Height / 2), window)!.Value;
        var inside = badge.Width / 2 - 1 - Math.Max(2.5, badge.Width * 0.11) - 1;
        double ink = 0, x = 0, y = 0;
        for (var py = (int)(centre.Y - inside); py <= centre.Y + inside; py++)
        {
            for (var px = (int)(centre.X - inside); px <= centre.X + inside; px++)
            {
                var (dx, dy) = (px + 0.5 - centre.X, py + 0.5 - centre.Y);
                if (dx * dx + dy * dy < inside * inside)
                {
                    var at = py * stride + px * 4;
                    var lit = Math.Max(0, pixels[at] + pixels[at + 1] + pixels[at + 2] - 28);
                    (ink, x, y) = (ink + lit, x + lit * dx, y + lit * dy);
                }
            }
        }

        var (right, down) = (x / ink, badge.Compound is "Medium" or "Wet" ? 0 : y / ink);
        worst = Math.Max(worst, Math.Max(Math.Abs(right), Math.Abs(down)));
        if (!(Math.Abs(right) < 0.25 && Math.Abs(down) < 0.25))
        {
            off.Add($"{badge.Compound} {badge.Width:0} px by {right:0.00}, {down:0.00}");
        }
    }

    Capture(window, "40-tyre-badges");
    window.Close();
    Check(off.Count == 0, $"the letters of {badges.Count} tyre badges stand in the middle of their rings, {worst:0.00} px off at most{(off.Count == 0 ? "" : ": " + string.Join("; ", off))}");
}

// The timing tower: as long as it is set, its gaps as coloured text, and its settings on its own line of OVERLAYS only.
void CheckTower()
{
    var tower = overlays.TimingTower;
    var row = vm.Settings.Overlays.Single(o => o.Kind == OverlayKind.TimingTower);
    overlays.EditMode = true;
    var view = new TimingTowerOverlayView { DataContext = tower };
    var window = new Window { Width = 400, Height = 900, Content = new StackPanel { Children = { view } } };
    window.Show();
    (int Ahead, int Behind) before = (row.CarsAhead, row.CarsBehind);
    Check(before == (3, 2) && !row.WholeField && tower.Rows.Count == 6, $"tower starts with three ahead and two behind: {before}, {tower.Rows.Count} rows");

    row.CarsAhead = 5;
    row.CarsBehind = 4;
    Pump(minMs: 100);
    Check(tower.Rows.Count == 10 && Math.Abs(view.Bounds.Width - 300) < 1 && Math.Abs(view.Bounds.Height - 334) <= 2, $"tower with 5 ahead and 4 behind: {tower.Rows.Count} rows, {view.Bounds.Width:0} x {view.Bounds.Height:0}");
    Check(overlays.SizeOf(OverlayKind.TimingTower) == new Size(300, 334), $"tower size for the presets: {overlays.SizeOf(OverlayKind.TimingTower)}");
    var texts = view.GetVisualDescendants().OfType<TextBlock>().ToList();
    var gaps = tower.Rows.Select(r => texts.SingleOrDefault(t => t.DataContext == r && t.Name == "Gap")).ToList();
    Check(gaps.All(g => g is { FontWeight: FontWeight.Medium, FontSize: 19 } && g.FindAncestorOfType<Border>() is { Name: "Row" }), "tower gaps are medium weight with nothing filled behind them");
    Check(gaps.All(g => g is not null && g.DesiredSize.Width <= g.FindAncestorOfType<Grid>()!.ColumnDefinitions[4].ActualWidth), "tower gaps fit their column");
    TextBlock Gap(string code) => gaps[tower.Rows.IndexOf(tower.Rows.Single(r => r.Code == code))]!;
    Check(Gap("RUS").Text == "−0.644" && Gap("RUS").Foreground == Palette.Faster, $"car ahead within a second is green text: {Gap("RUS").Text}");
    Check(Gap("ALO").Text == "+0.812" && Gap("ALO").Foreground == Palette.Slower, $"car behind within a second is amber text: {Gap("ALO").Text}");
    Check(Gap("GAS").Foreground == Palette.Info, $"a car in the pits is blue text: {Gap("GAS").Text}");
    Check(texts.Any(t => t.Text == "ALO" && t.Foreground == Palette.SessionBest), "the fastest lap's driver is purple");

    row.WholeField = true;
    Pump(minMs: 100);
    Check(tower.Rows.Count == 22 && Math.Abs(view.Bounds.Height - 694) <= 2, $"tower with the whole field: {tower.Rows.Count} rows, {view.Bounds.Height:0} high");
    var area = new PixelRect(0, 0, 1920, 1040);
    var size = overlays.SizeOf(OverlayKind.TimingTower);
    var corner = OverlayManager.PresetPosition(area, 1, 1, size, OverlayPreset.BottomRight);
    Check(corner.Y >= 0 && corner.Y + size.Height <= area.Bottom && corner.X + size.Width <= area.Right, $"the whole field at the bottom right stays on the screen: {corner}");
    row.WholeField = false;
    Check(tower.Rows.Count == 10 && row is { CarsAhead: 5, CarsBehind: 4 }, "the whole field off goes back to 5 and 4");

    settings.Current.TowerAhead = 99;
    settings.Current.TowerBehind = -4;
    settings.Save();
    Check(tower is { CarsAhead: 21, CarsBehind: 0 }, $"numbers out of range in the settings are brought back: {tower.CarsAhead}, {tower.CarsBehind}");
    (settings.Current.TowerAhead, settings.Current.TowerBehind) = (5, 4);
    (row.CarsAhead, row.CarsBehind) = before;
    settings.Save();
    window.Close();

    var page = new Window { Width = 1300, Height = 1000, Content = new OverlaysView { DataContext = vm.Settings } };
    page.Show();
    Pump(minMs: 200);
    foreach (var label in new[] { "CARS AHEAD", "CARS BEHIND", "WHOLE FIELD" })
    {
        var shown = page.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == F1Telemetry.Core.Localization.Loc.T(label) && t.IsEffectivelyVisible).ToList();
        Check(shown is [{ DataContext: OverlaySettingsViewModel { Kind: OverlayKind.TimingTower } }], $"{label} is on the tower's line only");
    }

    page.Close();
    vm.Settings.PreviewToggleArea = null; // the closed page can no longer say where its switch is
    overlays.EditMode = false;
}

// Every overlay: its width, the size its presets count on, and no text cut off or outside it, with sample data and without any.
void CheckOverlays()
{
    overlays.EditMode = true;
    var damage = new TrackConditionsOverlayViewModel();
    damage.LoadPreview();
    damage.TogglePage();
    foreach (var (name, view, kind, width) in new (string, Control, OverlayKind?, double)[]
             {
                 ("lap timing", new LapTimingOverlayView { DataContext = overlays.LapTiming }, OverlayKind.LapTiming, 500),
                 ("delta", new DeltaOverlayView { DataContext = overlays.Delta }, OverlayKind.Delta, 280),
                 ("input trace", new InputTraceOverlayView { DataContext = overlays.Inputs }, OverlayKind.Inputs, 552),
                 ("radar", new RadarOverlayView { DataContext = overlays.Radar, Width = 240, Height = 240 }, OverlayKind.Radar, 240),
                 ("conditions", new TrackConditionsOverlayView { DataContext = overlays.TrackConditions }, OverlayKind.TrackConditions, 330),
                 ("damage page", new TrackConditionsOverlayView { DataContext = damage }, null, 330),
                 ("sector box", new SectorBoxOverlayView { DataContext = overlays.SectorBox }, OverlayKind.SectorBox, 400),
                 ("ERS plan", new ErsPlanOverlayView { DataContext = overlays.ErsPlan }, OverlayKind.ErsPlan, 280),
                 ("timing tower", new TimingTowerOverlayView { DataContext = overlays.TimingTower }, OverlayKind.TimingTower, 300),
             })
    {
        var window = new Window { SizeToContent = SizeToContent.WidthAndHeight, Content = view };
        window.Show();
        Pump(minMs: 60);
        var size = view.Bounds.Size;
        var preset = kind is { } k ? overlays.SizeOf(k) : new Size(width, size.Height);
        Check(Math.Abs(size.Width - width) < 1 && Math.Abs(preset.Width - size.Width) < 1 && Math.Abs(preset.Height - size.Height) <= 4,
            $"{name} is {size.Width:0} x {size.Height:0} ({width} wide wanted, presets count on {preset.Width:0} x {preset.Height:0})");
        CheckTexts(view, name);
        if (view.DataContext is TrackConditionsOverlayViewModel { ShowDamage: true } page)
        {
            page.Update(page.Damage!.Value with { DrsFault = true, ErsFault = true, EngineBlown = true });
            Pump(minMs: 40);
            CheckTexts(view, name + " with three faults");
        }
        else if (view.DataContext is TrackConditionsOverlayViewModel strategy)
        {
            strategy.Update(new StrategySnapshot("Medium", 9, new WheelValues(18, 38, 15, 16), "FR", 38, 14.2, 18.45, 9.6, 9.8, 1.9,
                F1Telemetry.Protocol.Packets.PitStatus.None, F1Telemetry.Protocol.Packets.DriverStatus.FlyingLap, true, true));
            Pump(minMs: 40);
            CheckTexts(view, name + " with an invalid lap");
        }

        var vmBase = (OverlayViewModelBase)view.DataContext!;
        vmBase.Reset();
        Pump(minMs: 40);
        CheckTexts(view, name + " without data");
        vmBase.LoadPreview();
        window.Close();
    }

    overlays.EditMode = false;
}

void CheckTexts(Control view, string name)
{
    var cut = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Where(t =>
    {
        var left = t.TranslatePoint(default, view)!.Value.X;
        return (t.TextWrapping == TextWrapping.NoWrap ? t.TextLayout.WidthIncludingTrailingWhitespace : t.TextLayout.Width) > t.Bounds.Width + 1 || left < 0 || left + t.Bounds.Width > view.Bounds.Width;
    }).Select(t => t.Text).ToList();
    Check(cut.Count == 0, $"{name}: every text fits{(cut.Count > 0 ? ", but not " + string.Join(", ", cut) : "")}");
}

// Nothing recorded, one setup from a file: the setups pages must still open.
void CaptureEmptyHub()
{
    Pump(vm.Hub.Tune.LoadAsync());
    CheckCard("without a setup", "Setups arrive with your first recording.", "", null);
    var setup = new F1Telemetry.Protocol.Packets.CarSetup(24, 18, 100, 25, -3.4f, -1.9f, 0.03f, 0.13f, 32, 10, 5, 15, 22, 49, 99, 56, 50,
        new F1Telemetry.Protocol.Tyres<float>(24.1f, 24.1f, 28.2f, 28.2f), 6, 10);
    Pump(runtime.Store.ImportSetupsAsync([new F1Telemetry.Core.Setups.NewSetup(GameFormat.F1_26, 11, "Monza", "From a friend", "", setup)]));
    var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
    window.Show();
    Pump(vm.InitializeAsync(), 300);
    vm.SelectedTab = MainTab.Setups;
    Pump(vm.Hub.LoadAsync(), 300);
    Check(vm.Hub.Tracks.Count == 0 && vm.Hub.TrackTitle == "Track hub" && !vm.Hub.HasOpenTrack, "without a recording the list is empty and no track is open");
    Capture(window, "30-hub-nothing-yet");
    vm.Hub.Page = HubPage.Library;
    Pump(minMs: 500);
    Capture(window, "31-hub-no-recordings");
    Check(vm.Setups.Rows.Count == 1, "an imported setup is listed without any recording");
    vm.Hub.Page = HubPage.Tune;
    Pump(minMs: 500);
    Check(vm.Hub.Tune.HasSetups && vm.Hub.Tune.SelectedStart is not null, "an imported setup can be tuned without any recording");
    CheckLiveTune(window);
}

// The real demo source on the pipeline's own thread, recorded with the TUNE page open: what the game has now fills in,
// the laps arrive when the recording ends, and a test is a setup of the library like any other.
void CheckLiveTune(Window window)
{
    var tune = vm.Hub.Tune;
    void Until(Func<bool> done, int seconds)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); !done() && DateTime.UtcNow < end;)
        {
            Pump(minMs: 50);
        }
    }

    Check(!tune.HasGame, "no column for the game while it sends nothing");
    tune.Sliders[0].Value = 2;
    Pump(runtime.SetModeAsync(GameFormat.F1_26));
    Pump(runtime.StartSourceAsync(SourceKind.Demo));
    Until(() => runtime.Engine.Session is { TrackId: >= 0 } && tune.HasGame, 20);
    Check(tune.HasGame && tune.Values.All(v => v.InGame is not null), "the game's own values appear while the page is open");
    runtime.Recorder.Start("Demo");
    Pump(minMs: 5000);
    var track = runtime.Engine.Session!.TrackId;
    runtime.Recorder.Stop();
    Until(() => tune.StartOptions.Any(o => o.Entry.TrackId == track && o.Runs.Count > 0), 10);
    Check(tune.StartOptions.Any(o => o.Entry.TrackId == track && o.Runs.Count > 0), "a recording that ends shows up without leaving the page");
    Check(tune.Sliders[0].Position == 2, "and the sliders stay where they were");
    Pump(runtime.StopSourceAsync());

    tune.SelectedStart = tune.StartOptions.First(o => o.Entry.TrackId == track && o.Runs.Count > 0);
    tune.Sliders[0].Value = 1;
    Pump(minMs: 200);
    Pump(tune.StartTestCommand.ExecuteAsync(null), 300);
    var tested = tune.SelectedTest!.Tested.Id;
    vm.Hub.Page = HubPage.Library;
    Pump(minMs: 500);
    var row = vm.Setups.Rows.Single(r => r.Entry.Id == tested);
    Check(row.Subtitle.Contains("to test") && row.Version == vm.Setups.Rows.Count(r => r.Entry.TrackId == track), $"the tested setup is the library's next version ({row.Name}, {row.Subtitle})");
    vm.Setups.SelectedSetup = row;
    Pump(vm.Setups.RemoveCommand.ExecuteAsync(null));
    Pump(vm.Setups.RemoveCommand.ExecuteAsync(null));
    vm.Hub.Page = HubPage.Tune;
    Pump(minMs: 500);
    Check(!tune.HasTest && tune.TestOptions.Count == 0 && tune.Status == "", "removing it there removes the test");
}

void CaptureMainWindow()
{
// Two finished 12-lap races at Monza for the strategy tab and its race plans: one stop against two.
Seed(new SimulationOptions
{
    Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(11), TrackId = 11, Laps = 12, PitLaps = [6], TickRateHz = 30, Seed = 11, SessionUid = 1001,
}, "One stop");
runtime.Recorder.Stop();
Seed(new SimulationOptions
{
    Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(11), TrackId = 11, Laps = 12, PitLaps = [4, 8], TickRateHz = 30, Seed = 12, SessionUid = 1002,
}, "Two stops");
runtime.Recorder.Stop();

// Seed: 6 simulated laps at Monza (pit on lap 3), recorded; stop mid-lap 6 so the live view has a lap in progress.
Seed(new SimulationOptions
{
    Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(11), TrackId = 11, Laps = 6, PitOnLap = 3, TickRateHz = 30, Seed = 7, SessionUid = 1003,
}, "Screenshot seed", stopAt: TimeSpan.FromSeconds(5 * 86 + 40));

Pump(runtime.Store.FlushAsync(), 400);

var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
window.Show();
Pump(vm.InitializeAsync(), 600);

if (!hubOnly)
{
    CaptureSessionPages(window);
    if (lapOnly)
    {
        return;
    }
}

if (!sessionOnly)
{
    CaptureHub(window);
}

if (!hubOnly)
{
    vm.SelectedTab = MainTab.Laps;

    // Not recording: the toolbar's quiet START button (solid red is kept for a recording in progress).
    runtime.Recorder.Stop();
    Pump(runtime.Store.FlushAsync(), 600);
    PumpUntil(() => !sessionOnly || vm.StatusMessage.StartsWith("Recording #3 finished", StringComparison.Ordinal), 20);
    Check(vm.StatusMessage == "Recording #3 finished · 5 laps · not saved to the hub" || !sessionOnly, $"what a finished recording has is said ({vm.StatusMessage})");
    Capture(window, "01-idle");
    if (sessionActs)
    {
        CheckLiveList();
    }
}

if (hubPages || sessionOnly)
{
    return;
}

CaptureTune(window);
}

void CaptureSessionPages(Window window)
{
if (sessionActs || sessionLinks || sessionList)
{
    CheckSessionActs(window);
    return;
}

if (!lapPicks)
{
    // The README's pair: a finished race with four laps picked, and the four open with the mouse on their graphs.
    vm.SelectedRecording = vm.Sessions.Rows.Last();
    PumpUntil(() => vm.Session.Table.Rows.Count == 12, 20);
    vm.SelectedTab = MainTab.Laps;
    foreach (var number in new[] { 8, 2, 5, 11 })
    {
        vm.Session.Table.ToggleCommand.Execute(vm.Session.Laps.Single(l => l.Lap.LapNumber == number));
    }

    Capture(window, "02-laps");
    vm.Session.Table.OpenComparedCommand.Execute(null);
    PumpUntil(() => vm.SelectedTab == MainTab.LapDetail && window.GetVisualDescendants().OfType<TelemetryPlot>().Any(p => p.IsEffectivelyVisible));
    Pump(minMs: 1000);
    var speed = window.GetVisualDescendants().OfType<TelemetryPlot>().Where(p => p.IsEffectivelyVisible).ElementAt(1);
    window.MouseMove(speed.TranslatePoint(new Point(speed.Bounds.Width * 0.45, speed.Bounds.Height / 2), window)!.Value, Avalonia.Input.RawInputModifiers.None);
    Capture(window, "03-lap-detail");
    window.MouseMove(new Point(2, 2), Avalonia.Input.RawInputModifiers.None);
}

vm.SelectedRecording = vm.Sessions.Rows.FirstOrDefault();
var clicked = System.Diagnostics.Stopwatch.StartNew();
PumpUntil(() => vm.Session.Table.Rows.Count > 0, 20);
Check(vm.Session.Table.Rows.Count == vm.Session.ClassifiedLaps.Count && vm.Session.Table.Rows.All(r => r.Key.RecordingId == vm.SelectedRecording?.Info.Id),
    $"the session clicked has its laps ({vm.Session.Table.Rows.Count} after {clicked.ElapsedMilliseconds} ms)");
vm.SelectedTab = MainTab.Laps;
Capture(window, "02b-laps-live");

if (vm.Session.Laps.FirstOrDefault(l => l.Lap.LapNumber == 2) is { } lap)
{
    vm.Session.Table.OpenCommand.Execute(lap);
    Pump(minMs: 1500);
}

vm.SelectedTab = MainTab.LapDetail;
if (!lapPicks)
{
    Capture(window, "03a-lap-alone");
    CheckLapPage(window);
}

if (!sessionLooks && (lapPicks || !lapOnly))
{
    CheckLapPicks(window);
}

if (lapOnly)
{
    return;
}

vm.SelectedTab = MainTab.Stints;
PumpUntil(() => vm.Session.Stints.Rows.Count > 0, 20);
Capture(window, "04-stints");
if (window.GetVisualDescendants().OfType<StintsView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } stintsScroll)
{
    // The position chart sits at the bottom of STINTS.
    stintsScroll.Offset = stintsScroll.Offset.WithY(10_000);
    Capture(window, "05-position");
    stintsScroll.Offset = default;
}

// Settings is a page opened from the toolbar; the controls table is at its top.
vm.IsSettingsOpen = true;
Capture(window, "12-controller");
vm.IsSettingsOpen = false;

// Overlays have their own page in the rail.
vm.SelectedTab = MainTab.Overlays;
Capture(window, "06-overlays");
if (window.GetVisualDescendants().OfType<OverlaysView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } overlaysScroll)
{
    // The overlays further down carry the segmented options (sector box GAP TO, timing tower RACE GAP).
    overlaysScroll.Offset = overlaysScroll.Offset.WithY(10_000);
    Capture(window, "06b-overlay-options");
    overlaysScroll.Offset = default;
}

vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Description == "Two stops");
Pump(vm.Session.RefreshAsync(), 300);
vm.SelectedTab = MainTab.Stints;
PumpUntil(() => vm.Session.Stints.Rows.Count == 3, 20);
Capture(window, "11-stints-two-stops");

// The game picker at the top of the rail.
if (window.FindControl<Button>("GameButton") is { Flyout: { } games } gameButton)
{
    games.ShowAt(gameButton);
    Capture(window, "21-game-picker");
    games.Hide();
}

// Energy: the one-stop race's typical lap on the map, its summary and trace. Sessions ticked for the plans by an earlier version
// are not in it.
vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Description == "One stop");
settings.Current.EnergyPools[AppSettings.EnergyPoolKey(GameFormat.F1_26, 11)] = [.. vm.Sessions.Rows.Where(r => r.Description is "One stop" or "Two stops").Select(r => r.Info.Id)];
vm.SelectedTab = MainTab.Energy;
Pump(vm.ActivateEnergyAsync(), 1500);
Capture(window, "13-energy");
CheckSessionOnly(window);
if (!sessionLooks)
{
    CheckSessionActs(window);
}
}

// SESSION says what happened: no plan, guide or car model, no pages inside its tabs, and the open session alone.
void CheckSessionOnly(Window window)
{
    // Only the open tab is in the window, so each is looked at in turn.
    T Tab<T>(MainTab tab) where T : UserControl
    {
        vm.SelectedTab = tab;
        PumpUntil(() => window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible));
        return window.GetVisualDescendants().OfType<T>().Single();
    }

    foreach (var open in new Func<UserControl>[] { () => Tab<StintsView>(MainTab.Stints), () => Tab<EnergyView>(MainTab.Energy) })
    {
        var tab = open();
        var moved = tab.GetVisualDescendants().Where(v => v is RacePlansPanel or CarModelPanel or NextRunCard or ErsSessionsButton).Select(v => v.GetType().Name).Distinct().ToList();
        Check(moved.Count == 0, $"{tab.GetType().Name} has no plan, guide or car model{(moved.Count == 0 ? "" : $": found {string.Join(", ", moved)}")}");
        List<string> switches = [.. tab.GetVisualDescendants().OfType<Button>().Select(b => b.Content).OfType<string>()];
        string[] expected = tab is EnergyView ? ["% BATTERY", "MJ"] : ["THE TRACK'S PLANS"];
        Check(switches.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)) || Loc.Language != "en" && switches.Count == expected.Length,
            $"{tab.GetType().Name} has no pages of its own, only what is expected ({(switches.Count == 0 ? "no buttons" : string.Join(", ", switches))})");
    }

    var energyTab = window.GetVisualDescendants().OfType<EnergyView>().Single();
    var energy = vm.Energy;
    var typical = energy.Laps.Count(l => l.InSession);
    Check(typical > 0 && energy.MapTitle == $"YOUR SESSION · {typical} LAPS AVERAGED", $"ENERGY is the open session alone, also with others ticked before ({energy.MapTitle})");

    // Megajoules or percent, over all of the page.
    string Units() => string.Join(" | ", energy.Harvested, energy.StartLevel, energy.Laps[0].Harvested, energy.Trace!.Title);
    var units = energyTab.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, energy.SetUnitCommand)).ToList();
    energy.Unit = EnergyUnit.Mj;
    var before = Units().Split(" | ");
    Check(units.Count == 2 && units.All(b => b.IsEffectivelyVisible), "the switch between MJ and % is on the page");
    units.Single(b => (EnergyUnit)b.CommandParameter! == EnergyUnit.Percent).Command!.Execute(EnergyUnit.Percent);
    var after = Units().Split(" | ");
    Check(before.Zip(after).All(p => p.First != p.Second), $"and changes the summary, the table and the trace ({Units()})");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 200);
        CheckNothingCut(energyTab, $"ENERGY at {width} px");
        Capture(window, width == 1440 ? "13c-energy-percent" : "13b-energy-small");
        if (width == 1100)
        {
            var scroll = energyTab.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroll.Offset = scroll.Offset.WithY(10_000);
            Capture(window, "13d-energy-small-laps");
            var headings = energyTab.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LapHeadings");
            var top = headings.TranslatePoint(default, scroll)!.Value.Y;
            Check(scroll.Offset.Y > 300 && Math.Abs(top) < 1 && headings.Background is ISolidColorBrush { Color.A: 255 } && Texts(headings).Contains(Loc.T("HARVESTED")),
                $"scrolled down by {scroll.Offset.Y:0} px, LAP BY LAP's headings stay at the top ({top:0} px)");
            scroll.Offset = default;
            Pump();
        }

        CheckDrivenMap(energyTab, $"ENERGY at {width} px");
    }

    energy.Unit = EnergyUnit.Mj;
}

// The texts on show in a view.
List<string?> Texts(Control view) => [.. view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

// ENERGY's map is the hub's, with the open session's typical lap as it was driven.
void CheckDrivenMap(Control energyTab, string where)
{
    var map = energyTab.GetVisualDescendants().OfType<DeployMap>().Single();
    var area = new Rect(map.Bounds.Size);
    var stretches = map.Stretches!;
    var zones = stretches.Where(s => s.Deploys).ToList();
    var tags = map.TagRects;
    Check(map.IsEffectivelyVisible && ReferenceEquals(stretches, vm.Energy.Stretches) && zones.Count > 0 && map.Line is { Count: > 100 } && area.Width > 600 && area.Height > 300,
        $"{where}: the map has the session's typical lap ({stretches.Count} stretches, {zones.Count} deploy) and room for it ({area.Width:0} x {area.Height:0})");
    Check(zones.All(s => s.Letter is "M" or "H" or "O" && System.Text.RegularExpressions.Regex.IsMatch(s.Tag, "^[0-9]+%$")), $"{where}: a tag has the mode and the battery, no zone ({string.Join(", ", zones.Select(s => $"{s.Letter} {s.Tag}"))})");
    Check(tags.Count > 0 && tags.All(area.Contains) && !tags.Where((t, i) => tags.Skip(i + 1).Any(t.Intersects)).Any(), $"{where}: {tags.Count} tags for {zones.Count} stretches, on the map and apart");
    Check(stretches.All(s => s.Rows.Select(r => r.Label).SequenceEqual(["BATTERY", "FROM", "UNTIL"])), $"{where}: the details have the battery at both ends, where it starts and where it ends");

    // Pointed at, not called: the middle of the first tag.
    var window = (Window)TopLevel.GetTopLevel(map)!;
    var at = map.TranslatePoint(tags[0].Center, window)!.Value;
    window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
    Pump();
    Check(map.Shown is { Deploys: true } shown && area.Contains(map.PopupRect) && map.PopupRect.Width > 100 && Texts(map).Contains(shown.Rows[0].Value),
        $"{where}: pointing at a tag shows {map.Shown?.Title}, {string.Join(", ", map.Shown?.Rows.Select(r => $"{r.Label} {r.Value}") ?? [])}");
    if (where.Contains("1440"))
    {
        Capture(window, "13e-energy-pointed");
    }

    window.MouseMove(new Point(2, 2), Avalonia.Input.RawInputModifiers.None);
    Pump();
    Check(map.Shown is null, $"{where}: and they go with the mouse");
    var scroll = energyTab.GetVisualDescendants().OfType<ScrollViewer>().First();
    var figures = energyTab.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Figures");
    Check(map.Bounds.Width >= scroll.Viewport.Width - 12 && figures.TranslatePoint(new Point(0, figures.Bounds.Height), window)!.Value.Y < map.TranslatePoint(default, window)!.Value.Y,
        $"{where}: nothing stands beside the map, the session's figures are over it ({map.Bounds.Width:0} of {scroll.Viewport.Width:0} px)");
    var legend = energyTab.GetVisualDescendants().OfType<DeployLegend>().Single();
    var texts = Texts(legend);
    Check(legend.TranslatePoint(default, map)!.Value.Y >= map.Bounds.Height - 1 && texts.Contains(Loc.T("START LINE")) && texts.Count == 5, $"{where}: the key stands under the map ({string.Join(", ", texts)})");
}

void CheckSessionActs(Window window)
{
    if (!sessionLinks && !sessionList)
    {
        CheckStints(window);
        CheckLapTable(window);
        CheckSessionFacts(window);
        CheckSessionFollows();
        CheckDeleteBox(window);
    }

    if (!sessionActs && !sessionList)
    {
        CheckSessionLinks(window);
    }

    if (!sessionActs && !sessionLinks)
    {
        CheckSessionList(window);
    }
}

// The sidebar: sessions under their tracks, which fold, and which keys and clicks move through; how fast a long list is there.
void CheckSessionList(Window window)
{
    var list = vm.Sessions;
    SeedOtherTrack();
    Pump(runtime.Store.FlushAsync());
    Pump(list.RefreshAsync(), 300);
    vm.SelectedTab = MainTab.Laps;
    Check(list.Groups.Select(g => g.Title).SequenceEqual(["MONZA · F1 26", "SPA · F1 26"]) && list.Groups.Select(g => g.Count).SequenceEqual([3, 1]),
        $"the sessions stand under their tracks, the newest first ({string.Join(", ", list.Groups.Select(g => $"{g.Title} {g.Count}"))})");
    Check(list.Groups.Select(g => g.IsOpen).SequenceEqual([true, false]), "at first only the newest track is open");

    var panel = window.GetVisualDescendants().OfType<SessionListPanel>().Single();
    ListBoxItem Item(object item) => panel.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext == item && i.IsEffectivelyVisible);
    void Click(Control view)
    {
        var at = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Pump(minMs: 200);
    }

    var one = list.Rows.First(r => r.Description == "One stop");
    var live = list.Rows.First(r => r.IsLive);
    var spa = list.Groups[1];
    var texts = Texts(Item(one));
    var best = F1Telemetry.Core.Formatting.TimeFormat.Lap(one.Entry.BestLapMs);
    Check(texts.Contains(Loc.T("Race"), StringComparer.CurrentCultureIgnoreCase) && texts.Contains(Loc.T("NOT SAVED")) && texts.Contains(Loc.T("12 laps")) && texts.Contains(best) && one.When == one.Info.StartTime.LocalDateTime.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        $"a row has the session, what the hub has of it, its laps and best lap ({string.Join(" | ", texts)})");
    Check(one.Tip.Contains("#1", StringComparison.Ordinal), $"its number is in the tooltip ({one.Tip.ReplaceLineEndings(" / ")})");
    var lastYear = new RecordingItemViewModel(one.Entry with { Recording = one.Info with { StartTime = new DateTimeOffset(DateTime.Now.Year - 1, 12, 26, 20, 29, 0, TimeSpan.Zero) } });
    Check(lastYear.When == $"26 Dec {DateTime.Now.Year - 1}", $"one of another year has the year in place of the time ({lastYear.When})");
    Check(Texts(Item(live)).Contains(Loc.T("LIVE")) && !Texts(Item(live)).Contains(Loc.T("RECORDING")), "the session being recorded has its LIVE plate");

    // A track by its shape, a race and a qualifying by the position, every session by its tyres.
    TrackThumb Shape(object item) => Item(item).GetVisualDescendants().OfType<TrackThumb>().Single();
    PumpUntil(() => list.Groups.All(g => g.Outline is not null), 10);
    var name = Item(list.Groups[0]).GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == list.Groups[0].Title);
    Check(list.Groups.All(g => Shape(g) is { IsEffectivelyVisible: true, Outline.Centerline.Count: > 10 }) && Shape(list.Groups[0]).TranslatePoint(default, window)!.Value.X < name.TranslatePoint(default, window)!.Value.X,
        "a track's shape stands before its name");

    // A track's heading and its sessions start and end on the same lines.
    double Left(Control inside) => inside.TranslatePoint(default, panel)!.Value.X;
    double Right(Control inside) => inside.TranslatePoint(new Point(inside.Bounds.Width, 0), panel)!.Value.X;
    var heading = Item(list.Groups[0]).GetVisualDescendants().OfType<PathIcon>().First().FindAncestorOfType<Grid>()!;
    var count = Item(list.Groups[0]).GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == $"{list.Groups[0].Count}");
    var row = (Control)Item(one).GetVisualDescendants().OfType<TyreStrip>().Single();
    Check(Math.Abs(Left(heading) - Left(row)) < 1.5 && Math.Abs(Right(count) - Right(row)) < 1.5,
        $"a track's heading has the margins of its sessions (left {Left(heading):0.0} and {Left(row):0.0}, right {Right(count):0.0} and {Right(row):0.0})");
    var shape = spa.Outline;
    spa.Outline = null;
    Pump(minMs: 50);
    Check(!Item(spa).GetVisualDescendants().OfType<TrackThumb>().Any(t => t.IsEffectivelyVisible), "a track without a map has none");
    spa.Outline = shape;
    vm.SelectedRecording = one;
    PumpUntil(() => vm.Session.Recording?.Id == one.Info.Id && vm.Session.Laps.Count == 12, 20);
    var finished = F1Telemetry.Core.Analytics.SessionFacts.Of(vm.Session.ClassifiedLaps, null).Position;
    Check(finished > 0 && Texts(Item(one)).Contains($"P{finished}") && vm.Session.Facts.All.Any(f => f.Value == $"P{finished}"), $"a race has the position FINISHED shows ({one.PositionText})");
    var strip = Item(one).GetVisualDescendants().OfType<TyreStrip>().Single();
    var runs = one.Entry.Result.Tyres;
    Check(strip.IsEffectivelyVisible && runs.Count == 2 && strip.Parts.Count == 2 && Math.Abs(strip.Parts[0].Width / strip.Parts[1].Width - (double)runs[0].Laps / runs[1].Laps) < 0.02 && Math.Abs(strip.Parts[1].Right - strip.Bounds.Width) < 0.5,
        $"its tyres are a strip, as long as the laps on each ({string.Join(", ", strip.Parts.Select(p => $"{p.Width:0}"))} px for {one.TyresTip})");
    Check(one.TyresTip == string.Join(" · ", runs.Select(r => $"{r.Compound} {r.Laps}")) && ToolTip.GetTip(strip.FindAncestorOfType<Border>()!) as string == one.TyresTip, "with their names in the tooltip");
    var noRace = new RecordingItemViewModel(one.Entry with { Recording = one.Info with { SessionType = 1 } });
    Check(noRace is { HasPosition: false, HasTyres: true }, "a practice has its tyres and no position");
    foreach (var (width, height) in new[] { (1440, 900), (1100, 700) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 200);
        CheckNothingCut(panel, $"the sessions list at {width} px");
    }

    Capture(window, "38s-session-list-small");
    (window.Width, window.Height) = (1440, 900);
    vm.SelectedRecording = list.Rows.First(r => r.Description == "Two stops");
    Pump(minMs: 300);
    Capture(window, "38-session-list");

    // Folding, by click; what is folded stays so, and the open session stays open.
    Click(Item(spa));
    Check(spa.IsOpen && vm.SelectedRecording?.Description == "Two stops", "a click on a track opens it and leaves the session");
    Click(Item(spa));
    Check(!spa.IsOpen, "another click folds it");
    var monza = list.Groups[0];
    Click(Item(monza));
    Pump(list.RefreshAsync(), 200);
    Check(!monza.IsOpen && !spa.IsOpen && list.Groups[0] == monza && vm.SelectedRecording?.Description == "Two stops" && vm.Session.Recording?.Id == vm.SelectedRecording.Info.Id,
        "what is folded stays so when the list is read again, with the session in it still open");
    Click(Item(monza));
    Check(Item(vm.SelectedRecording!).IsSelected, "unfolded, the open session is marked again");
    vm.SelectedRecording = spa.Rows[0];
    Pump(minMs: 200);
    Check(spa.IsOpen && Item(spa.Rows[0]).IsSelected, "a session's track opens with it");

    // Up and Down go from session to session, over the tracks' titles.
    var order = list.Groups.SelectMany(g => g.Rows).ToList();
    Click(Item(order[^2]));
    Check(vm.SelectedRecording == order[^2], "a click opens a session");
    window.KeyPress(Avalonia.Input.Key.Down, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.ArrowDown, null);
    Pump(minMs: 200);
    Check(vm.SelectedRecording == order[^1], $"Down goes to the next track's session ({vm.SelectedRecording?.Tip.ReplaceLineEndings(" / ")})");
    window.KeyPress(Avalonia.Input.Key.Up, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.ArrowUp, null);
    Pump(minMs: 200);
    Check(vm.SelectedRecording == order[^2], "and Up back");

    // A saved session's recording is deleted while it is open.
    var read = runtime.Hub.SessionsAsync(GameFormat.F1_26, 11);
    Pump(read);
    Pump(runtime.Hub.SaveAsync([read.Result.Single(s => s.Recording?.Id == one.Info.Id)]));
    vm.SelectedRecording = one;
    PumpUntil(() => one.Entry.Saved is not null && vm.Session.Recording?.Id == one.Info.Id && vm.Session.Stints.Rows.Count == 2, 20);
    List<string> Shown() =>
    [
        vm.Session.Header, vm.Session.HeaderPlate, vm.Session.HeaderDetail,
        .. vm.Session.Laps.Select(l => $"{l.Label} {l.LapTime.Text} {l.S1.Text} {l.S2.Text} {l.S3.Text} {l.Gap} {l.Position}"),
        .. vm.Session.Table.Groups.Select(g => $"{g.Title} {g.Detail}"),
        vm.Session.Stints.Title,
        .. vm.Session.Stints.Rows.Select(s => $"{s.Name} {s.Laps} {string.Join(" ", s.Figures)}"),
        .. vm.Session.Stints.Stops.Select(s => $"{s.Laps} {s.Loss}"),
        $"{vm.Session.Stints.Fuel}",
    ];
    var shown = Shown();
    vm.DeleteRecordingCommand.Execute(one);
    Pump(vm.ConfirmDeleteCommand.ExecuteAsync(null), 100);
    var deleted = vm.StatusMessage;
    PumpUntil(() => vm.Session.IsHubOnly, 20);
    Check(vm.SelectedRecording == one && one.Entry.Status == F1Telemetry.Core.Hub.HubStatus.HubOnly && Texts(Item(one)).Contains(Loc.T("HUB ONLY")) && deleted.StartsWith("Deleted recording #1", StringComparison.Ordinal),
        $"a saved session stays open when its recording is deleted, as HUB ONLY ({deleted}, {vm.SelectedRecording?.Status.Text})");
    Check(one is { HasPosition: true, HasTyres: true } && one.TyresTip == string.Join(" · ", runs.Select(r => $"{r.Compound} {r.Laps}")), "with the position and the tyres the hub kept");
    PumpUntil(() => Shown().SequenceEqual(shown), 10);
    Check(shown.Count > 15 && Shown().SequenceEqual(shown), $"with the laps, stints and pit stops it had ({shown.Count} lines, not {string.Join(" / ", Shown().Except(shown))})");
    Check(vm.Session.PositionChart is { XIsTime: false, Series: [var positions] } && positions.X.SequenceEqual(vm.Session.ClassifiedLaps.Where(l => l.CarPosition is not null).Select(l => (double)l.LapNumber)), "its positions have one point a lap");
    Check(vm.Strip is { CanSave: false, HasHub: true } && vm.Strip.Status.Text == "HUB ONLY", "its strip says so and has nothing to save");
    const string lapsOnly = "The recording was deleted: only its lap times are kept.";
    var lapRow = window.GetVisualDescendants().OfType<LapsView>().Single().GetVisualDescendants().OfType<Button>().First(b => b.Name == "Row");
    Click(lapRow);
    Check(!vm.IsLapOpen && picked.Picks.Laps.Count == 0 && ToolTip.GetTip(lapRow) as string == lapsOnly, "a lap of it can't be opened, and its row says why");
    Check(!vm.Session.Table.CanCompare && !window.GetVisualDescendants().OfType<LapsView>().Single().GetVisualDescendants().Any(v => v is Control { Name: "Mark" or "CompareBar", IsEffectivelyVisible: true }), "it has no COMPARE column");
    var delete = panel.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, vm.DeleteRecordingCommand));
    Check(!delete.IsEffectivelyEnabled && ToolTip.GetTip(delete) as string == "Kept only in the hub. Remove it there, on SESSIONS." && ToolTip.GetShowOnDisabled(delete), "it can't be deleted here, and the button says where");
    Capture(window, "39-session-hub-only");
    vm.SelectedTab = MainTab.Energy;
    Pump(minMs: 300);
    CheckNothingCut(window.GetVisualDescendants().OfType<EnergyView>().Single(), "ENERGY of a hub-only session");
    Check(vm.Energy is { HasData: false } && Texts(window.GetVisualDescendants().OfType<EnergyView>().Single()).Contains(Loc.T("The recording was deleted: the battery's trace went with it. The hub keeps what the ERS plan uses.")), $"ENERGY says what is left ({vm.Energy.EmptyText})");
    vm.SelectedTab = MainTab.Stints;
    Pump(minMs: 300);
    var keptStints = window.GetVisualDescendants().OfType<StintsView>().Single();
    CheckNothingCut(keptStints, "STINTS of a hub-only session");
    Check(vm.Session.Stints is { Rows: [{ Figures: [{ HasOthers: true }, ..] }, _], Stops.Count: 1, Fuel.HasOthers: true } && vm.Session.PositionChart is not null, "STINTS of a hub-only session has its stints, stop and fuel beside the others' and its positions");
    Capture(window, "39b-session-hub-only-stints");

    // From the hub's row, with another session open.
    vm.SelectedRecording = list.Rows.First(r => r.Description == "Two stops");
    Check(delete.IsEffectivelyEnabled, "another session can be deleted");
    Pump(vm.Hub.ShowTrackAsync(GameFormat.F1_26, 11));
    var hubRow = vm.Hub.Sessions.Single(s => !s.Session.HasRecording);
    vm.Hub.OpenSessionCommand.Execute(hubRow);
    PumpUntil(() => vm.Session.IsHubOnly, 20);
    Check(vm.SelectedRecording == one && vm.SelectedTab == MainTab.Laps && Waited(() => Shown().SequenceEqual(shown)), "OPEN on its row in the hub shows it");

    bool Waited(Func<bool> done)
    {
        PumpUntil(done, 10);
        return done();
    }

    // A long list: the rows at once, what the hub has and the laps after.
    var start = DateTimeOffset.UtcNow.AddDays(-30);
    for (var i = 0; i < 300; i++)
    {
        var id = runtime.Store.BeginRecording(new NewRecording($"many{i}", "Many", i % 20, $"Track {i % 20}", 15, GameFormat.F1_26));
        runtime.Store.UpdateRecording(id, startTime: start.AddHours(-i), endTime: start.AddHours(-i).AddMinutes(20));
        for (var lap = 1; lap <= 10; lap++)
        {
            runtime.Store.UpsertLap(id, new LapRecord { LapNumber = lap, LapTimeMs = (uint)(90_000 + lap * 60 + i), Sector1Ms = 30_000, Sector2Ms = 30_000, Sector3Ms = 30_000, Compound = "Medium", ActualCompound = "C3" });
        }
    }

    Pump(runtime.Store.FlushAsync());
    var many = 0;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var reading = list.RefreshAsync();
    while ((many = list.Rows.Count(r => r.Description == "Many")) < 300 && clock.ElapsedMilliseconds < 10_000)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(1);
    }

    var rows = clock.ElapsedMilliseconds;
    Pump(reading);
    var details = clock.ElapsedMilliseconds;
    Check(many == 300 && rows < 300 * slow && details < 2000 * slow && list.Rows.All(r => r.HasDetails), $"300 more recordings are listed after {rows} ms, their laps after {details} ms");
}

// From a session to its track in the hub and back: the strip under its title, SAVE FIRST…, and OPEN on the hub's rows.
void CheckSessionLinks(Window window)
{
    var hub = vm.Hub;
    var spa = SeedOtherTrack();
    Pump(runtime.Store.FlushAsync());
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
    var two = vm.Sessions.Rows.First(r => r.Description == "Two stops");
    var one = vm.Sessions.Rows.First(r => r.Description == "One stop");
    vm.SelectedRecording = two;
    vm.SelectedTab = MainTab.Laps;
    Pump(vm.Session.RefreshAsync(), 300);
    var header = window.GetVisualDescendants().OfType<SessionHeader>().Single();
    Check(vm.Strip.HubText == "MONZA IN THE HUB" && vm.Strip.HasHub && vm.Strip.Status.Text == "NOT SAVED" && vm.Strip is { CanSave: true, SaveText: "SAVE TO THE HUB…" },
        $"the strip says what the hub has ({vm.Strip.Status.Text}, {vm.Strip.HubText}, {vm.Strip.SaveText})");
    PumpUntil(() => !vm.Strip.IsMeasuring, 20);
    Check(!vm.Strip.HasMeasured, "a session that added nothing to the data guide names nothing");
    vm.SelectedRecording = one;
    PumpUntil(() => vm.Strip.HasMeasured, 20);
    var (chip, measured) = (header.GetVisualDescendants().OfType<ContentControl>().First(c => c.Content == vm.Strip.Status), header.GetVisualDescendants().OfType<WrapPanel>().Single(w => w.Classes.Contains("measured")));
    Check(vm.Strip.Measured.Any(m => m.Title == "Hard long run") && vm.Strip.FirstMeasured.Length > 0,
        $"the strip names what was measured in the session ({string.Join(" · ", vm.Strip.Measured.Select(m => m.Title))})");
    (window.Width, window.Height) = (1100, 900);
    Pump(minMs: 300);
    CheckNothingCut(header, "the session's title in a narrow, high window");
    Check(measured.Bounds.Y >= chip.Bounds.Bottom, "what was measured has its own line in a narrow window with the height for it");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        foreach (var tab in new[] { MainTab.Laps, MainTab.Stints, MainTab.Energy })
        {
            vm.SelectedTab = tab;
            Pump(minMs: 400);
            Check(header.IsEffectivelyVisible && header.Bounds.Height > 60, $"the title and the strip stand over {tab} at {width} px ({header.Bounds.Height:0} px high)");
            CheckNothingCut(header, $"the session's title over {tab} at {width} px");
        }

        vm.SelectedTab = MainTab.Laps;
        Pump(minMs: 300);
        CheckNothingCut(window.GetVisualDescendants().OfType<LapsView>().Single(), $"the lap list at {width} px");
        var names = measured.GetVisualDescendants().OfType<WrapPanel>().Single();
        Check(measured.Bounds.Y < chip.Bounds.Bottom && chip.Bounds.Width < 150 && names.IsEffectivelyVisible == width > 1200, $"what was measured stands beside the chip at {width} px, {(width > 1200 ? "by name" : "only how much")}");
        Capture(window, width == 1440 ? "37-session-strip" : "37s-session-strip-small");
    }

    (window.Width, window.Height) = (1440, 900);
    vm.SelectedRecording = two;
    PumpUntil(() => vm.Session.Recording?.Id == two.Info.Id && vm.Session.Laps.Count > 2, 20);
    vm.Session.Table.OpenCommand.Execute(vm.Session.Laps.First(l => l.Lap.LapNumber == 2));
    Pump(minMs: 600);
    Check(vm.IsLapOpen && !header.IsEffectivelyVisible, "an open lap takes the title's room");
    vm.BackToLapsCommand.Execute(null);

    // A session of one untimed lap measured nothing, and what the one before measured isn't shown for it.
    var untimed = runtime.Store.BeginRecording(new NewRecording("untimed", "Out lap", 11, "Monza", 1, GameFormat.F1_26));
    runtime.Store.UpsertLap(untimed, new LapRecord { LapNumber = 1, Compound = "Soft", ActualCompound = "C4" });
    runtime.Store.EndRecording(untimed);
    Pump(runtime.Store.FlushAsync());
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
    vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Info.Id == untimed);
    Check(!vm.Strip.HasMeasured, "what the session before measured goes with it");
    PumpUntil(() => !vm.Strip.IsMeasuring);
    Check(!vm.Strip.IsMeasuring && !vm.Strip.HasMeasured && !vm.Strip.CanSave, "a session of one untimed lap measured nothing");
    vm.SelectedRecording = vm.Sessions.Rows.First(r => r.IsLive);
    Pump(minMs: 200);
    Check(!vm.Strip.IsMeasuring && !vm.Strip.HasMeasured, "nothing is worked out while a session is being recorded");
    Pump(runtime.DeleteRecordingAsync(vm.Sessions.Rows.First(r => r.Info.Id == untimed).Info), 300);
    two = vm.Sessions.Rows.First(r => r.Info.Id == two.Info.Id);
    vm.SelectedRecording = two;

    // What the strip offers follows from the session.
    var entry = two.Entry;
    F1Telemetry.Core.Hub.SessionEntry Like(int laps, bool live = false, int track = 11, F1Telemetry.Core.Hub.HubSession? saved = null) => new(entry.Recording! with { TrackId = track }, saved, laps, 0, live);
    vm.Strip.Show(Like(12, live: true));
    Check(!vm.Strip.CanSave && vm.Strip.Status.Text == "RECORDING", "nothing to save while it is recorded");
    vm.Strip.Show(Like(0));
    Check(!vm.Strip.CanSave && vm.Strip.HasHub, "nothing to save without a timed lap");
    vm.Strip.Show(Like(12, track: -1));
    Check(!vm.Strip.HasHub && !vm.Strip.CanSave, "no hub link without a track");
    vm.Strip.Show(null);
    Check(!vm.Strip.HasSession, "no strip without a session");
    vm.Strip.Show(entry);

    // The hub on another track's STRATEGY, then its LIBRARY: the link opens Monza there, with nothing of Spa on the way.
    void Settled() => PumpUntil(() => !hub.IsFilling && !hub.IsBusy && hub.Facts.All.All(f => f.Value != "…"));
    vm.SelectedTab = MainTab.Setups;
    Pump(minMs: 300);
    Settled();
    hub.OpenTrackCommand.Execute(hub.Tracks.First(t => t.Track.TrackId == 10));
    hub.Page = HubPage.Strategy;
    Settled();
    List<string> Facts() => [.. hub.Facts.All.Select(f => $"{f.Label} {f.Value} {f.Note}")];
    var other = Facts();
    hub.Page = HubPage.Library;
    vm.SelectedTab = MainTab.Laps;
    Pump(minMs: 200);
    var opening = vm.OpenInHubCommand.ExecuteAsync(null);
    var wrong = new List<string>();
    for (var i = 0; i < 400 && (!opening.IsCompleted || hub.IsFilling); i++)
    {
        wrong.AddRange(Facts().Where(f => other.Contains(f) && !f.Contains('…')));
        wrong.AddRange(hub.Sessions.Where(s => s.Session.Info.TrackId == 10).Select(s => s.Title));
        Pump(minMs: 5);
    }

    Settled();
    Check(vm.IsSetupsActive && hub.Current?.Track.TrackId == 11 && hub.Page == HubPage.Strategy && wrong.Count == 0,
        $"MONZA IN THE HUB opens Monza on the page last open, with nothing of the track before ({hub.TrackTitle}, {hub.Page}, {string.Join(" | ", wrong.Distinct())})");

    // SAVE TO THE HUB…: only this session ticked, whatever was ticked before, and nothing saved until the confirm.
    int Saved()
    {
        var read = runtime.Store.GetHubSessionsAsync();
        Pump(read);
        return read.Result.Count;
    }

    hub.Page = HubPage.Sessions;
    hub.TickUnsavedCommand.Execute(null);
    vm.SelectedTab = MainTab.Stints;
    Pump(minMs: 200);
    Pump(vm.SaveToHubCommand.ExecuteAsync(null));
    PumpUntil(() => hub.IsPreviewing);
    var ticked = hub.Sessions.Where(s => s.IsChecked).ToList();
    Check(vm.IsSetupsActive && hub is { Page: HubPage.Sessions, IsPreviewing: true } && ticked is [var only] && only.Session.Recording!.Id == two.Info.Id && hub.PreviewTitle.StartsWith("SAVE 1 TO THE HUB", StringComparison.Ordinal) && Saved() == 0,
        $"SAVE TO THE HUB… opens its preview and saves nothing yet ({ticked.Count} ticked, {hub.PreviewTitle}, {Saved()} saved)");
    Pump(hub.ConfirmSaveCommand.ExecuteAsync(null));
    vm.SelectedTab = MainTab.Laps;
    PumpUntil(() => vm.Strip.Status.Text == "SAVED");
    Check(vm.Strip is { CanSave: false } && vm.Strip.Status.Text == "SAVED" && Saved() == 1, $"once confirmed the session is {vm.Strip.Status.Text} and its button is gone");
    vm.Strip.Show(new F1Telemetry.Core.Hub.SessionEntry(two.Entry.Recording, two.Entry.Saved, 16, 0, false));
    Check(vm.Strip is { CanSave: true, SaveText: "UPDATE IN THE HUB…" } && vm.Strip.Status.Text == "CHANGED", "one with laps since then can be updated");
    vm.Strip.Show(two.Entry);

    // SAVE FIRST… in the question before a delete.
    vm.DeleteRecordingCommand.Execute(one);
    Pump(vm.SaveToHubCommand.ExecuteAsync(vm.PendingDelete));
    PumpUntil(() => hub.IsPreviewing);
    Check(vm.PendingDelete is null && hub.Sessions.Where(s => s.IsChecked).Select(s => s.Session.Recording!.Id).SequenceEqual([one.Info.Id]), "SAVE FIRST… closes the question and previews saving that session");
    Pump(hub.ShowTrackAsync(GameFormat.F1_26, 10));
    Check(!hub.IsPreviewing && hub.Current?.Track.TrackId == 10, "going to another track leaves the preview");

    // OPEN on a row.
    Pump(hub.ShowTrackAsync(GameFormat.F1_26, 11));
    Settled();
    vm.SelectedTab = MainTab.Setups;
    Pump(minMs: 200);
    var row = hub.Sessions.First(s => s.Session.Recording?.Id == one.Info.Id);
    var open = window.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, hub.OpenSessionCommand) && b.IsEffectivelyVisible).ToList();
    Check(open.Count == hub.Sessions.Count, $"every session has an OPEN button ({open.Count})");
    hub.OpenSessionCommand.Execute(row);
    Pump(minMs: 500);
    Check(vm.IsSessionActive && vm.SelectedTab == MainTab.Laps && vm.SelectedRecording?.Info.Id == one.Info.Id && vm.Session.Recording?.Id == one.Info.Id, "OPEN shows that session's laps");

    Pump(runtime.Hub.RemoveAsync([two.Entry.Saved!]));
    Pump(runtime.DeleteRecordingAsync(vm.Sessions.Rows.First(r => r.Info.Id == spa).Info), 800);
}

// What a delete loses, by what the hub has of the session.
void CheckDeleteBox(Window window)
{
    vm.SelectedTab = MainTab.Laps;
    (window.Width, window.Height) = (1100, 700);
    var row = vm.Sessions.Rows.First(r => r.Description == "One stop");
    vm.SelectedRecording = row;
    var read = runtime.Hub.SessionsAsync(GameFormat.F1_26, 11);
    Pump(read);
    var entry = row.Entry;
    Pump(runtime.Hub.SaveAsync([read.Result.Single(s => s.Recording?.Id == row.Info.Id)]));
    PumpUntil(() => row.Entry.Saved is not null);
    var saved = row.Entry;
    foreach (var (status, shown, text, first) in new[]
             {
                 ("saved", saved, "Telemetry and raw captures go. The hub keeps its laps, setups and what the plans use.", false),
                 ("changed", saved with { TimedLaps = 16 }, "The hub keeps the 12 laps it was saved with. The 4 laps since then go.", false),
                 ("unsaved", entry, "Not in the hub: the plans lose its 12 laps, and its runs leave the setup library.", true),
             })
    {
        // The record's status is worked out when it is made: a changed copy needs a new one.
        row.Update(new F1Telemetry.Core.Hub.SessionEntry(shown.Recording, shown.Saved, shown.TimedLaps, shown.BestLapMs, false));
        vm.DeleteRecordingCommand.Execute(row);
        Pump(minMs: 200);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Check(row.DeleteWarning == text && texts.Contains(Loc.T(text)) && texts.Contains(Loc.T("This can't be undone.")), $"deleting a {status} session: {row.DeleteWarning}");
        Check(texts.Contains(Loc.T("SAVE FIRST…")) == first, $"and it {(first ? "can" : "need not")} be saved first");
        CheckNothingCut(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "DeleteBox"), $"the question before deleting a {status} session");
        Capture(window, $"36-delete-{status}");
        vm.CancelDeleteCommand.Execute(null);
    }

    Pump(runtime.Hub.RemoveAsync([saved.Saved!]), 800);
    (window.Width, window.Height) = (1440, 900);
}

// LAPS: the laps by stint, how far each is off the best, and + to pick the ones to compare, at both window sizes.
void CheckLapTable(Window window)
{
    var table = vm.Session.Table;
    void Select(string description, int laps)
    {
        vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Description == description);
        vm.SelectedTab = MainTab.Laps;
        PumpUntil(() => vm.Session.Recording?.Id == vm.SelectedRecording.Info.Id && table.Rows.Count == laps, 20);
        PumpUntil(() => vm.Session.Stints.Rows.Count == table.Groups.Count, 20);
        Pump(minMs: 200);
    }

    Select("Two stops", 12);
    var view = window.GetVisualDescendants().OfType<LapsView>().Single();
    List<Button> Named(string name) => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == name && b.IsEffectivelyVisible)];
    Button Row(int lap) => Named("Row").Single(b => b.DataContext is LapRowViewModel r && r.Lap.LapNumber == lap);
    Button Mark(int lap) => Named("Mark").Single(b => b.DataContext is LapRowViewModel r && r.Lap.LapNumber == lap);
    void Click(Visual target, double share = 0.5)
    {
        (target as Control)?.BringIntoView();
        Pump(minMs: 50);
        var at = target.TranslatePoint(new Point(target.Bounds.Width * share, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Pump(minMs: 100);
    }

    string Picks() => string.Join(" ", picked.Picks.Laps.Select((l, i) => $"{(char)('A' + i)}L{l.LapNumber}"));
    void Key(Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical)
    {
        window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, physical, null);
        window.KeyRelease(key, Avalonia.Input.RawInputModifiers.None, physical, null);
        Pump(minMs: 100);
    }

    // The headings: tyre, laps, and STINTS' own figures.
    var stints = vm.Session.Stints.Rows;
    Check(table.Groups.Count == 3 && table.Groups.Zip(stints).All(p => p.First.Title == Loc.F("Stint {0} · {1}", p.First.Number, p.Second.Name) && p.First.Rows.Count == p.Second.Stint.Stint.LapCount
            && p.First.Detail == $"L{p.Second.Stint.Stint.StartLap}–{p.Second.Stint.Stint.EndLap} · {Loc.F("clean pace {0}", p.Second.Figures[0].Value)} · {Loc.F("{0} s a lap", p.Second.Figures[1].Value)}"),
        $"the laps stand under their stints, with STINTS' figures ({string.Join(" | ", table.Groups.Select(g => $"{g.Title} {g.Detail}"))})");

    // The bars.
    var gaps = LapGaps.Of(vm.Session.ClassifiedLaps, vm.Session.Analysis!.PaceLaps.Select(l => l.LapNumber).ToHashSet());
    var bars = view.GetVisualDescendants().OfType<GapBar>().ToDictionary(b => ((LapRowViewModel)b.DataContext!).Lap.LapNumber);
    var off = table.Rows.Where(r => Math.Abs(bars[r.Lap.LapNumber].BarWidth(500 + 86) - 500 * gaps.Share(r.Lap)) > 0.01 || (!r.IsHatched && ((ISolidColorBrush)bars[r.Lap.LapNumber].Fill!).Color != ((ISolidColorBrush)Palette.Compound(r.Lap.Compound)).Color)).ToList();
    Check(bars.Count == 12 && off.Count == 0, $"a bar for every lap, as long as its gap and in its tyre's colour ({string.Join(" ", table.Rows.Select(r => $"{r.Label} {r.Gap}"))})");
    Check(table.Rows.Count(r => r.Gap == Loc.T("Best").ToUpperInvariant()) == 1 && table.Rows.Where(r => r.IsHatched).Select(r => r.Lap.LapNumber).SequenceEqual(vm.Session.ClassifiedLaps.Where(l => l.LapType != LapType.Regular).Select(l => l.LapNumber))
        && table.Rows.Where(r => r.IsHatched).All(r => r.Gap.StartsWith(Loc.T("PIT") + " +", StringComparison.Ordinal)), "one lap is the best; laps with a stop are hatched and say PIT");

    // Picking.
    Check(!table.HasCompared && Named("Compared").Count == 0 && Named("OpenCompared").Count == 0, "at first nothing is picked");
    var tableAt = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "LapScroll").TranslatePoint(default, window);
    foreach (var lap in new[] { 3, 10, 2 })
    {
        Click(Mark(lap));
    }

    Check(Picks() == "AL3 BL10 CL2" && !vm.IsLapOpen && table.Rows.Where(r => r.Mark != "+").Select(r => $"{r.Mark}{r.Label}").SequenceEqual(["CL2", "AL3", "BL10"])
        && table.Rows.Where(r => r.Mark != "+").All(r => ReferenceEquals(r.MarkFill, LapStripViewModel.Brush(r.Mark[0] - 'A'))), $"+ picks laps, in the letters and colours of the lap page ({Picks()})");
    Check(view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "LapScroll").TranslatePoint(default, window) == tableAt, "the table doesn't move when a lap is picked");
    Click(Mark(5));
    Check(Named("Mark").Count(b => !b.Classes.Contains("full")) == 4 && Named("Compared").Count == 4, "with four picked no other can be added");
    Click(Mark(6));
    Check(Picks() == "AL3 BL10 CL2 DL5" && !vm.IsLapOpen, $"a click on a + that is off does nothing ({Picks()})");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 300);
        CheckNothingCut(view, $"LAPS with four picked at {width} px");
        Capture(window, $"42-laps-compare-{width}");
    }

    Click(Mark(10));
    Check(Picks() == "AL3 BL2 CL5", "a click on a letter takes its lap off, and the others move up");
    Click(Named("OpenCompared").Single());
    PumpUntil(() => vm.LapDetail.Strip.Cards.Count == 3 && !vm.LapDetail.IsLoading, 20);
    Check(vm.IsLapOpen && vm.LapDetail.Strip.Cards.Select(c => c.Letter + c.Label).SequenceEqual(["AL3", "BL2", "CL5"]), "the bar opens the picked laps");
    Key(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
    Check(!vm.IsLapOpen && Picks() == "AL3 BL2 CL5" && Named("Compared").Count == 3, "Esc comes back to the same picks");
    Click(Named("Compared")[0]);
    Click(Mark(2));
    Click(Mark(5));
    Check(Picks().Length == 0 && !vm.IsLapOpen, "the last one can be taken off here too");

    // A click elsewhere on a row opens that lap alone, and so does Enter; Down and Up go from lap to lap.
    Click(Mark(3));
    Click(Row(7), 0.1);
    PumpUntil(() => vm.LapDetail.Strip.Cards.Count == 1 && !vm.LapDetail.IsLoading, 20);
    Check(vm.IsLapOpen && Picks() == "AL7", $"a click on a row opens that lap alone ({Picks()})");
    Key(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
    Row(4).Focus(Avalonia.Input.NavigationMethod.Tab);
    Key(Avalonia.Input.Key.Down, Avalonia.Input.PhysicalKey.ArrowDown);
    Key(Avalonia.Input.Key.Down, Avalonia.Input.PhysicalKey.ArrowDown);
    Key(Avalonia.Input.Key.Up, Avalonia.Input.PhysicalKey.ArrowUp);
    Key(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
    Check(vm.IsLapOpen && Picks() == "AL5", $"Down, Up and Enter open a lap without the mouse ({Picks()})");
    Key(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);

    // The recording read again leaves the rows, their focus and the scroll where they are.
    (window.Width, window.Height) = (1100, 700);
    Pump(minMs: 200);
    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "LapScroll");
    var second = Named("Row")[4];
    double Top(Visual v) => v.TranslatePoint(default, scroll)!.Value.Y;
    scroll.Offset = new Vector(0, 34 + 4 * 36 + 34 + 60);
    Pump(minMs: 200);
    var headings = view.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "StintHeading").ToList();
    Check(Math.Abs(Top(headings[1])) < 1 && Top(headings[0]) + headings[0].Bounds.Height <= 1 && Top(headings[2]) > 34, $"scrolled through the second stint, its heading stays at the top ({string.Join(" ", headings.Select(h => $"{Top(h):0}"))})");
    Capture(window, "42b-laps-scrolled");
    var offset = scroll.Offset;
    Pump(vm.Session.RefreshAsync(), 200);
    Check(scroll.Offset == offset && ReferenceEquals(Named("Row")[4], second), "read again, the table stays where it was");
    scroll.Offset = default;
    (window.Width, window.Height) = (1440, 900);

    // Another session clears the picks.
    Click(Mark(3));
    Select("One stop", 12);
    Check(picked.Picks.Laps.Count == 0 && !table.HasCompared, "another session starts without picks");
}

// STINTS: a session's stints, stops and fuel over the others' at its track, at both window sizes; alone at a track; a tyre first run there.
void CheckStints(Window window)
{
    var stints = vm.Session.Stints;
    var two = vm.Sessions.Rows.First(r => r.Description == "Two stops");
    vm.SelectedRecording = two;
    vm.SelectedTab = MainTab.Stints;
    PumpUntil(() => vm.Session.Recording?.Id == two.Info.Id && stints.Rows.Count == 3, 20);
    Pump(minMs: 200);
    var page = window.GetVisualDescendants().OfType<StintsView>().Single();
    List<string> Texts() => [.. page.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
    Check(window.GetVisualDescendants().OfType<TabItem>().Any(t => t.IsEffectivelyVisible && t.IsSelected && t.Header as string == "STINTS"), "the tab is STINTS");
    foreach (var name in new[] { "strategy", "stints", "position" })
    {
        Check(StartupOptions.Parse(["--tab", name]).Tab == MainTab.Stints, $"--tab {name} opens it");
    }

    var pump = runtime.Analysis.CompareWithOthersAsync(two.Info, null);
    Pump(pump);
    var all = pump.Result!;
    Check(all.OtherSessions == 2 && stints.Title == "Stints beside your 2 other sessions here", $"it is compared with the other two at Monza ({stints.Title})");
    foreach (var (row, own) in stints.Rows.Zip(all.Stints))
    {
        // Every shown difference is the one between the two shown figures, in the colour of what it means.
        Check(row.Figures.Count == 4 && row.Figures.All(f => f.HasOthers && f.Value != "—" && f.Tip is not null), $"{row.Name} {row.Laps}: {string.Join(" | ", row.Figures.Select(f => $"{f.Value} {f.Unit} / {f.Others} {f.Difference}"))}");
        Check(row.Laps == Loc.F("L{0} · {1} clean", $"{own.Stint.StartLap}–{own.Stint.EndLap}", own.CleanLaps), $"with its laps ({row.Laps})");
        var (mine, theirs) = (Math.Round(own.Own.CleanPace!.Value, 3), Math.Round(own.Others!.CleanPace!.Value, 3));
        var pace = row.Figures[0];
        Check(pace.Value == F1Telemetry.Core.Formatting.TimeFormat.Lap(mine * 1000) && pace.Others.EndsWith(F1Telemetry.Core.Formatting.TimeFormat.Lap(theirs * 1000), StringComparison.Ordinal)
            && pace.Difference == (mine == theirs ? "±0" : ComparedFigure.Signed(mine - theirs, "0.000"))
            && pace.Brush == (mine == theirs ? Palette.TextLo : mine > theirs ? Palette.Slower : Palette.Faster), $"and a difference that is the shown figures' ({pace.Difference})");
        Check(row.Figures[1].Tip!.Contains(all.FuelEffect.SecondsPerKg.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) && row.Figures[1].Tip!.Contains(Loc.T(all.FuelEffect.Basis), StringComparison.Ordinal), $"the fuel effect used and where it is from ({row.Figures[1].Tip})");
        Check(row.Figures[0].Tip!.Contains(Loc.T("Weather and track conditions aren't corrected for."), StringComparison.Ordinal), "and what isn't corrected for");
    }

    Check(stints.Stops.Count == 2 && stints.Stops.All(s => s.Loss.HasOthers && s.Loss.Tip is not null), $"the stops beside the others' ({string.Join(" | ", stints.Stops.Select(s => $"{s.Laps} {s.Loss.Value} {s.Loss.Others} {s.Loss.Difference}: {s.Loss.Tip}"))})");
    Check(stints.Fuel is { HasOthers: true, Value: not "—" }, $"and the fuel ({stints.Fuel})");
    Check(vm.Session.PositionChart!.Series is [{ Color: var white }] && white == Palette.TextHiHex, "the position line is white");
    Check(page.GetVisualDescendants().OfType<TextBox>().All(b => !b.IsEffectivelyVisible) && !page.GetVisualDescendants().OfType<NumericUpDown>().Any(), "no fuel calculator");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 200);
        CheckNothingCut(page, $"STINTS at {width} px");
        Capture(window, $"41-stints-{width}");
    }

    // The race plans of this track.
    vm.Hub.Page = HubPage.Library;
    page.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Plans").Command!.Execute(null);
    PumpUntil(() => vm.IsSetupsActive && vm.Hub.Current?.Track.TrackId == 11 && !vm.Hub.IsBusy && !vm.Hub.IsFilling, 20);
    Check(vm.IsSetupsActive && vm.Hub.Current?.Track.TrackId == 11 && vm.Hub.Page == HubPage.Strategy, $"THE TRACK'S PLANS opens them ({vm.Hub.TrackTitle}, {vm.Hub.Page})");

    // The only session at a track.
    var spa = SeedOtherTrack();
    Pump(runtime.Store.FlushAsync());
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
    vm.SelectedTab = MainTab.Stints;
    vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == spa);
    Check(stints.Rows.Count == 0 || stints.Rows.Count == 2, "nothing of the session before stays");
    PumpUntil(() => stints.Rows.Count == 2, 20);
    Pump(minMs: 200);
    page = window.GetVisualDescendants().OfType<StintsView>().Single();
    Check(stints.IsAlone && stints.Rows.SelectMany(r => r.Figures).Append(stints.Fuel!).All(f => !f.HasOthers && f.Difference.Length == 0) && Texts().Contains(Loc.T("The next session you drive here will be compared with this one.")) && !stints.Rows.Any(r => r.HasNote),
        $"alone at its track it has only its own figures, and says what comes ({string.Join(" | ", stints.Rows.SelectMany(r => r.Figures).Select(f => f.Value))})");
    CheckNothingCut(page, "STINTS of the only session at a track");
    Capture(window, "41b-stints-alone");
    Pump(runtime.DeleteRecordingAsync(vm.Sessions.Rows.Single(r => r.Info.Id == spa).Info), 300);

    // What the seeds don't have: a tyre first run here with one clean lap, equal figures, and a better one.
    var made = new StintsViewModel();
    var (first, same) = (all.Stints[0], all.Stints[1]);
    made.Show(all with
    {
        Stints =
        [
            first with { CleanLaps = 1, Own = first.Own with { SlowerPerLap = null }, Others = null, OtherSessions = 0 },
            same with { Own = new(85.0001, 0.1, 2, 20.1), Others = new(85.0004, 0.2, 1, 20.9) },
        ],
    }, vm.Session.ClassifiedLaps);
    Check(made.Rows[0] is { Note: "First run on this tyre here", Figures: [{ HasOthers: false, Value: not "—" }, { Value: "—", Tip: { } why }, _, _] } && why.Contains(Loc.T("Needs 2 clean laps or more in the stint."), StringComparison.Ordinal), "a tyre first run here says so, and a dash why it is one");
    Check(made.Rows[1].Figures.Select(f => f.Difference).SequenceEqual(["±0", "−0.100", "+100 %", "±0"])
        && made.Rows[1].Figures.Select(f => f.Brush).SequenceEqual([Palette.TextLo, Palette.Faster, Palette.Slower, Palette.TextLo]), $"equal figures have no colour, a worse one is amber and a better one green ({string.Join(" ", made.Rows[1].Figures.Select(f => f.Difference))})");
    (window.Width, window.Height) = (1440, 900);
}

// What is saved, relabelled or left by a crash elsewhere shows in the sessions at once, and an open lap stays open.
// The four figures over the tabs: a race's and another session's, what they open, and the room they leave in a small window.
void CheckSessionFacts(Window window)
{
    List<string> Facts() => [.. vm.Session.Facts.All.Select(f => $"{f.Label} {f.Value} {f.Note}".TrimEnd())];
    void Relabel(long id, int type, string name)
    {
        var read = runtime.Hub.SessionsAsync(GameFormat.F1_26, 11);
        Pump(read);
        Pump(runtime.Hub.SetSessionTypeAsync(read.Result.Single(s => s.Recording?.Id == id), type));
        PumpUntil(() => vm.Session.HeaderPlate == name, 10);
    }

    var race = vm.Sessions.Rows.First(r => r.Description == "One stop");
    vm.SelectedRecording = race;
    vm.SelectedTab = MainTab.Laps;
    PumpUntil(() => vm.Session.HeaderDetail == "12 laps" && vm.Session.Facts.All[0].Note == "L8 · H", 20);
    PumpUntil(() => vm.Session.Stints.Stops.Count == 1, 20);
    var lost = vm.Session.Stints.Stops[0].Loss.Value;
    Check(Facts() is ["BEST LAP 1:24.133 L8 · H", _, "FINISHED P3 P4 after lap 1", var stops] && Facts()[1].EndsWith("9 laps", StringComparison.Ordinal) && stops == $"PIT STOPS 1 {lost} s lost", $"a race's facts ({string.Join(" | ", Facts())})");

    var header = window.GetVisualDescendants().OfType<SessionHeader>().Single();
    foreach (var (width, height) in new[] { (1440, 900), (1100, 700) })
    {
        (window.Width, window.Height) = (width, height);
        PumpUntil(() => !vm.Strip.IsMeasuring && vm.Strip.HasMeasured, 20);
        Pump(minMs: 200);
        CheckNothingCut(header, $"the title, strip and facts at {width} px");
        Capture(window, $"40-session-facts-{width}");
        if (height == 700)
        {
            var laps = window.GetVisualDescendants().OfType<LapsView>().Single().GetVisualDescendants().OfType<ScrollViewer>().Single();
            var whole = laps.GetVisualDescendants().OfType<Button>().Count(i => i.Name == "Row" && i.TranslatePoint(new Point(0, i.Bounds.Height), laps) is { } end && end.Y <= laps.Bounds.Height);
            Check(header.Bounds.Height <= 150, $"title, strip and facts are at most 150 px high in a small window ({header.Bounds.Height:0})");
            Check(whole >= 6, $"at least 6 laps are on screen in a small window ({whole})");
        }
    }

    (window.Width, window.Height) = (1440, 900);
    Pump(minMs: 200);
    foreach (var (index, tab) in new[] { (1, MainTab.Stints), (0, MainTab.Laps), (3, MainTab.Stints) })
    {
        var fact = header.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == vm.Session.Facts.All[index]);
        fact.Command!.Execute(fact.CommandParameter);
        Pump(minMs: 100);
        Check(vm.SelectedTab == tab, $"{vm.Session.Facts.All[index].Label} opens {tab}");
    }

    vm.SelectedTab = MainTab.Laps;
    Relabel(race.Info.Id, 1, "Practice 1");
    Check(Facts() is ["BEST LAP 1:24.133 L8 · H", _, "LONGEST RUN 6 laps M", var wear] && wear.StartsWith("TYRE WEAR ", StringComparison.Ordinal) && wear.EndsWith(" % per lap front right", StringComparison.Ordinal), $"another session's facts ({string.Join(" | ", Facts())})");
    CheckNothingCut(header, "a practice session's facts");
    Capture(window, "40b-session-facts-practice");
    Relabel(race.Info.Id, 15, "Race");

    var live = vm.Sessions.Rows.First(r => r.IsLive);
    vm.SelectedRecording = live;
    PumpUntil(() => vm.Session.HeaderDetail == "5 laps", 20);
    Check(vm.Session.Facts.All is [_, _, { Label: "POSITION" }, { Label: "PIT STOPS" }], $"a race being driven has a position ({string.Join(" | ", Facts())})");
    var noStop = new SessionFactsViewModel();
    noStop.Show(F1Telemetry.Core.Analytics.SessionFacts.Of([.. vm.Session.ClassifiedLaps.Take(2)], null), 15, isLive: false);
    Check(noStop.All[3] is { Label: "PIT STOPS", Value: "0", Note: "", Tip: null }, "no stop has no note");
    vm.Session.Table.OpenCommand.Execute(vm.Session.Laps[1]);
    PumpUntil(() => vm.IsLapOpen, 10);
    Pump(minMs: 100);
    Check(!header.IsEffectivelyVisible, "the facts are hidden while a lap is open");
    vm.SelectedTab = MainTab.Laps;

    var empty = runtime.Store.BeginRecording(new NewRecording("empty", "Empty", 11, "Monza", 1, GameFormat.F1_26));
    Pump(runtime.Store.FlushAsync());
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
    vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Info.Id == empty);
    PumpUntil(() => vm.Session.Recording?.Id == empty && vm.Session.Facts.All[0].Value == "—", 20);
    Check(vm.Session.Facts.All.All(f => f is { Value: "—", Note: "", Tip.Length: > 0 }), $"a figure there isn't has its reason ({string.Join(" | ", vm.Session.Facts.All.Select(f => $"{f.Value} {f.Tip}"))})");
    vm.SelectedRecording = race;
    Pump(runtime.DeleteRecordingAsync(vm.Sessions.Rows.First(r => r.Info.Id == empty).Info));
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
}

// A recording started before its session is known, and saved while it runs: its row, track and strip follow the driving.
void CheckLiveList()
{
    using var game = new SessionSimulator(new SimulationOptions
    {
        Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(10), TrackId = 10, Laps = 6, TickRateHz = 30, Seed = 31, SessionUid = 1031,
    }).Generate().GetEnumerator();
    var timed = 0;
    runtime.Engine.LapsUpdated += driven => timed = driven.Count(l => l.HasTime);
    void Drive(int laps)
    {
        while ((runtime.Engine.Session?.SessionUid != 1031 || timed < laps) && game.MoveNext())
        {
            if (PacketParser.Parse(game.Current.Data) is { IsSuccess: true, Packet: { } packet })
            {
                runtime.Engine.Process(packet);
            }
        }
    }

    vm.SelectedTab = MainTab.Laps;
    runtime.Recorder.Start("Early");
    PumpUntil(() => vm.SelectedRecording is { IsLive: true, HasDetails: true }, 20);
    var row = vm.SelectedRecording!;
    string Group() => vm.Sessions.Groups.FirstOrDefault(g => g.Rows.Contains(row)) is { } group ? $"{group.Title}{(group.IsOpen ? "" : ", folded")}" : "none";
    Drive(2);
    PumpUntil(() => Group() == "SPA · F1 26" && row.Entry.TimedLaps == 2 && vm.Session.HeaderDetail == "2 laps", 20);
    Check(Group() == "SPA · F1 26" && vm.SelectedRecording == row && vm.Sessions.Rows.Count(r => r.IsLive) == 1, $"a recording started before its session moves to its track, open ({Group()})");
    Check(vm.Strip is { HasHub: true, HubText: "SPA IN THE HUB" }, $"and the strip opens that track ({vm.Strip.HubText})");
    Check(row.Laps == "2 laps" && vm.Session.HeaderDetail == "2 laps", $"its laps are counted as they are driven ({row.Laps}, {vm.Session.HeaderDetail})");

    var read = runtime.Hub.SessionsAsync(GameFormat.F1_26, 10);
    Pump(read);
    Pump(runtime.Hub.SaveAsync([read.Result.Single(s => s.Recording?.Id == row.Info.Id)]));
    PumpUntil(() => row.Entry.Saved is not null, 20);
    Drive(4);
    PumpUntil(() => row.Entry.TimedLaps == 4 && vm.Session.HeaderDetail == "4 laps", 20);
    Check(row.Entry.TimedLaps == 4 && row.StatusTip == vm.Strip.StatusTip && !row.StatusTip.StartsWith("In the hub", StringComparison.Ordinal), $"saved while it runs, laps driven since aren't called saved ({row.Laps}, {row.Entry.Status}: {vm.Strip.StatusTip})");
    runtime.Recorder.Stop();
    PumpUntil(() => !row.IsLive, 20);
}

void CheckSessionFollows()
{
    F1Telemetry.Core.Hub.TrackSession Of(long id)
    {
        var read = runtime.Hub.SessionsAsync(GameFormat.F1_26, 11);
        Pump(read);
        return read.Result.Single(s => s.Recording?.Id == id);
    }

    var race = vm.Sessions.Rows.First(r => r.Description == "One stop");
    vm.SelectedRecording = race;
    vm.SelectedTab = MainTab.Laps;
    Pump(vm.Session.RefreshAsync(), 200);
    vm.Session.Table.OpenCommand.Execute(vm.Session.Laps.First(l => l.Lap.LapNumber == 2));
    Pump(minMs: 1000);
    Check(vm.IsLapOpen, "a lap is open");
    Pump(runtime.Hub.SaveAsync([Of(race.Info.Id)]), 800);
    Check(vm.IsLapOpen && vm.SelectedRecording == race, "saving its session in the hub leaves the lap open");
    Pump(runtime.Hub.SetSessionTypeAsync(Of(race.Info.Id), 5));
    PumpUntil(() => vm.Session.HeaderPlate == "Qualifying 1", 10);
    Check(vm.IsLapOpen && vm.SelectedRecording == race, "so does another session type");
    Check(race.Title == "Monza · Qualifying 1" && vm.Session.HeaderPlate == "Qualifying 1", $"the type picked in the hub is on the session's row and title ({race.Title}, {vm.Session.HeaderPlate})");
    Pump(runtime.Hub.SetSessionTypeAsync(Of(race.Info.Id), 15), 800);
    Pump(runtime.Hub.RemoveAsync([Of(race.Info.Id).Saved!]), 800);

    // Cut off by a crash: no end time for ever.
    var crashed = runtime.Store.BeginRecording(new NewRecording("crash", "Crashed", 11, "Monza", 1, GameFormat.F1_26));
    Pump(runtime.Store.FlushAsync());
    Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 300);
    var live = vm.Sessions.Rows.Where(r => r.IsLive).Select(r => r.Description).ToList();
    Check(vm.Sessions.Rows.Any(r => r.Info.Id == crashed && r.Info.EndTime is null) && live is ["Screenshot seed"], $"only the recording running now is LIVE ({string.Join(", ", live)})");
    vm.DeleteRecordingCommand.Execute(vm.Sessions.Rows.First(r => r.Info.Id == crashed));
    Pump(vm.ConfirmDeleteCommand.ExecuteAsync(null), 500);
    Check(vm.Sessions.Rows.All(r => r.Info.Id != crashed) && vm.SelectedRecording == race && vm.IsLapOpen, "it can be deleted, and the open lap stays open");

    // Stopped on lap 6: five laps have a time, in the title as in the hub, and the lap list shows all six.
    vm.SelectedRecording = vm.Sessions.Rows.First(r => r.Description == "Screenshot seed");
    Pump(vm.Session.RefreshAsync(), 300);
    Pump(vm.Hub.LoadAsync(), 300);
    var detail = vm.Hub.Sessions.First(s => s.Session.Recording?.Id == vm.SelectedRecording!.Info.Id).Detail;
    Check(vm.Session.HeaderDetail == "5 laps" && vm.Session.Laps.Count == 6 && detail.StartsWith("5 laps", StringComparison.Ordinal),
        $"laps are counted the same everywhere ({vm.Session.HeaderDetail}, {vm.Session.Laps.Count} rows, {detail})");
}

void CaptureHub(Window window)
{
    SeedOtherTrack();
// Track hub: Monza's sessions, none saved yet; the preview of saving them; then saved, with the strategy and ERS plans
// the hub gives.
vm.SelectedTab = MainTab.Setups;
Pump(vm.Hub.LoadAsync(), 1500);
Capture(window, "24-hub-sessions");
vm.Hub.TickUnsavedCommand.Execute(null);
Pump(vm.Hub.SaveCommand.ExecuteAsync(null), 1500);
Capture(window, "25-hub-preview");
Pump(vm.Hub.ConfirmSaveCommand.ExecuteAsync(null), 1500);
Capture(window, "26-hub-saved");
vm.Hub.TickSavedCommand.Execute(null);
Pump(vm.Hub.DeleteRecordingsCommand.ExecuteAsync(null), 300); // the first click arms it
Pump(vm.Hub.DeleteRecordingsCommand.ExecuteAsync(null), 1500);
Capture(window, "29-hub-recordings-deleted");
vm.Hub.Page = HubPage.Strategy;
Pump(minMs: 2000);
vm.Hub.Plans.SelectPlanCommand.Execute(vm.Hub.Plans.Plans[1]);
Capture(window, "27-hub-strategy");
var strategyPage = window.GetVisualDescendants().OfType<RacePlansPanel>().First(p => p.IsEffectivelyVisible);
strategyPage.GetVisualDescendants().OfType<FuelSourcesPanel>().First().IsOpen = true;
Pump(minMs: 100);
strategyPage.FindAncestorOfType<ScrollViewer>()!.Offset = new Vector(0, 10_000);
Pump(minMs: 100);
Check(strategyPage.FindAncestorOfType<ScrollViewer>()!.Offset.Y > 0, "the strategy page scrolls to where the fuel comes from");
Capture(window, "27b-hub-strategy-end"); // the lap times and where the fuel numbers come from
strategyPage.GetVisualDescendants().OfType<FuelSourcesPanel>().First().IsOpen = false;
strategyPage.FindAncestorOfType<ScrollViewer>()!.Offset = default;
vm.Hub.Plans.SelectPlanCommand.Execute(vm.Hub.Plans.Plans[0]);
vm.Hub.Page = HubPage.Energy;
DeployMap? ShownMap() => window.GetVisualDescendants().OfType<DeployMap>().FirstOrDefault(m => m.IsEffectivelyVisible);
PumpUntil(() => ShownMap()?.Stretches?.Any(s => s.Stretch.Zone is not null) == true); // the plan is computed in the background
Capture(window, "28-hub-energy");
var deployMap = ShownMap()!;
deployMap.Show(deployMap.Stretches!.First(s => s.Stretch.Zone is not null));
Capture(window, "28b-hub-energy-zone"); // a zone's details over the map
deployMap.Show(null);
// The hub's data guide: both guides of the track, one score, and what is left to drive by session.
vm.Hub.Page = HubPage.Guide;
Pump(minMs: 300);
PumpUntil(() => !vm.Hub.IsFilling && vm.Hub.Facts.All.All(f => f.Value != "…"));
Capture(window, "28c-hub-data-guide");

// Setups: the three Monza setups the races ran (a new front wing at each stop), the newest compared with the one before.
vm.Hub.Page = HubPage.Library;
Pump(vm.Setups.LoadAsync(), 800);
foreach (var row in vm.Setups.Rows.Take(2))
{
    row.IsChecked = true;
}

vm.Setups.Rows[0].Favourite = true;
Capture(window, "14-setups");
if (hubTune)
{
    vm.Hub.Status = ""; // opening tracks clears it in the whole run: the line under the pages takes their height
}
else
{
    CheckHub(window);
}
}

// A race at another track two days before: the hub's list has a second row, with figures of its own.
long SeedOtherTrack(int laps = 8)
{
    var start = DateTimeOffset.UtcNow.AddDays(-2);
    var id = runtime.Store.BeginRecording(new NewRecording($"spa{start.Ticks}", "Race", 10, "Spa", 15, GameFormat.F1_26));
    runtime.Store.UpdateRecording(id, startTime: start);
    for (var lap = 1; lap <= laps; lap++)
    {
        for (var i = 0; i < 40; i++)
        {
            runtime.Store.AppendSample(new TelemetrySample { RecordingId = id, LapNumber = lap, SessionTime = lap * 106 + i * 2.5, LapDistance = i * 175, Speed = 250, FuelInTank = 30 - lap * 2.1f - i * 0.05f });
        }

        var ms = (uint)(106_000 + lap * 60);
        runtime.Store.UpsertLap(id, new LapRecord { LapNumber = lap, LapTimeMs = ms, Sector1Ms = ms / 3, Sector2Ms = ms / 3, Sector3Ms = ms - ms / 3 * 2, Compound = lap <= 4 ? "Medium" : "Hard", ActualCompound = lap <= 4 ? "C3" : "C2", StintIndex = lap <= 4 ? 0 : 1 });
    }

    runtime.Store.EndRecording(id);
    runtime.Store.UpdateRecording(id, endTime: start.AddMinutes(20));
    return id;
}

// Ten time trial laps on a setup, around a lap time: enough for the tuner to judge it.
void SeedTimeTrial(F1Telemetry.Protocol.Packets.CarSetup setup, double seconds, DateTimeOffset start, string compound = "Soft")
{
    var id = runtime.Store.BeginRecording(new NewRecording($"tt{start.Ticks}", "Time trial", 11, "Monza", 18, GameFormat.F1_26));
    runtime.Store.UpdateRecording(id, startTime: start);
    runtime.Store.AppendSetup(id, new SetupChange(1, 0, setup, new SessionConditions(0, 34, 25)));
    double[] offsets = [.3, -.2, .1, 6, 0, .2, -.3, -.1, .2, 0, -.2];
    for (var lap = 1; lap <= offsets.Length; lap++)
    {
        var time = seconds + offsets[lap - 1];
        for (var i = 0; i < 4; i++)
        {
            runtime.Store.AppendSample(new TelemetrySample { RecordingId = id, LapNumber = lap, SessionTime = lap * 100 + i * 20, Speed = 338 - i, FuelInTank = 10 });
        }

        var ms = (uint)Math.Round(time * 1000);
        runtime.Store.UpsertLap(id, new LapRecord { LapNumber = lap, LapTimeMs = ms, Sector1Ms = ms / 3, Sector2Ms = ms / 3, Sector3Ms = ms - ms / 3 * 2, Compound = compound, ActualCompound = compound == "Soft" ? "C5" : "C4", StintIndex = 0 });
    }

    runtime.Store.EndRecording(id);
    runtime.Store.UpdateRecording(id, endTime: start.AddMinutes(20));
}

// The TUNE page: a change on the sliders, its test, and what the laps say.
void CaptureTune(Window window)
{
    var tune = vm.Hub.Tune;
    void Settle()
    {
        Pump(minMs: 150);
        for (var i = 0; tune.IsComparing && i < 100; i++)
        {
            Pump(minMs: 50);
        }

        Pump(minMs: 150);
    }

    void Fits(string what)
    {
        var scrolls = window.GetVisualDescendants().OfType<TuneView>().First().GetVisualDescendants().OfType<ScrollViewer>()
            .Where(s => s.IsEffectivelyVisible && s.FindAncestorOfType<ComboBox>() is null && s.TemplatedParent is null).ToList();
        Check(scrolls.Count == 3 && scrolls.All(s => s.Extent.Height <= s.Viewport.Height + 0.5),
            $"{what} needs no scrolling ({string.Join(", ", scrolls.Select(s => $"{s.Extent.Height:0} of {s.Viewport.Height:0} px"))})");
    }

    void Small(string name)
    {
        (window.Width, window.Height) = (1100, 700);
        Capture(window, name);
        (window.Width, window.Height) = (1440, 900);
        Pump(minMs: 200);
    }

    vm.SelectedTab = MainTab.Setups;
    Pump(vm.Hub.LoadAsync(), 300);
    vm.Hub.Page = HubPage.Tune;
    Pump(tune.LoadAsync());
    Settle();
    Check(tune.SelectedStart!.Entry.Setup.SameSettings(runtime.Engine.CurrentSetup!.Setup), $"the page opens on the setup in the game ({tune.SelectedStart.Name})");
    var next = $"Monza · v{tune.StartOptions.Count(o => o.Entry.TrackId == 11 && o.Entry.Format == GameFormat.F1_26) + 1}";

    var first = tune.StartOptions.Single(o => o.Name == "Monza · v1");
    SeedTimeTrial(first.Entry.Setup, 82.6, DateTimeOffset.UtcNow.AddHours(-3));
    Pump(tune.LoadAsync());
    tune.SelectedStart = tune.StartOptions.Single(o => o.Name == "Monza · v1");
    Settle();
    Check(!tune.StartTestCommand.CanExecute(null), "nothing to test while every slider is in the middle");
    CheckCard("without a test", "Change how the car feels, then test it on your own laps.", "", null);

    var slider = window.GetVisualDescendants().OfType<Slider>().First(s => s.IsEffectivelyVisible && s.DataContext == tune.Sliders[0]);
    slider.Focus();
    for (var i = 0; i < 2; i++)
    {
        window.KeyPress(Avalonia.Input.Key.Right, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
        window.KeyRelease(Avalonia.Input.Key.Right, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
    }

    Settle();
    Check(tune.Sliders[0].Position == 2 && string.Join(", ", tune.Values.Select(v => $"{v.Label} {v.Before} {v.After}")) == "Differential on throttle 100 90 %, Rear suspension 10 9",
        $"→ twice asks for two values ({string.Join(", ", tune.Values.Select(v => $"{v.Label} {v.Before} {v.After}"))})");
    Check(tune.SetBack.Count == 1 && tune.SetBack[0].Label == "Front wing", "the front wing the game has now has to go back");
    Capture(window, "32-tune");
    Fits("a change");
    Small("32s-tune-small");

    Pump(tune.StartTestCommand.ExecuteAsync(null));
    Settle();
    Check(tune.HasTest && tune.VerdictDetail == $"Drive 8 more on {next}.", $"a new test asks for laps ({tune.VerdictDetail})");
    CheckCard("at the start of a test", $"Testing {next}", "0 / 8 laps", 0);
    SeedTimeTrial(tune.SelectedTest!.Tested.Setup, 82.1, DateTimeOffset.UtcNow.AddHours(-1));
    Pump(tune.LoadAsync());
    Settle();
    Check(tune.Verdict == "KEEP IT" && tune.Notes.Count == 1, $"half a second is kept, with a word about learning the track ({tune.Verdict}, {tune.Notes.Count} note)");
    CheckCard("with a verdict", next, "KEEP IT", null);
    Capture(window, "33-tune-result");
    Fits("a result");
    Small("33s-tune-result-small");

    tune.Sliders[0].Value = 1;
    Settle();
    Check(!tune.HasTest && !tune.HasResult && tune.StartTestCommand.CanExecute(null), "another position is not tested yet");
    tune.Sliders[0].Value = 2;
    Settle();
    Check(tune.HasTest && tune.HasResult, "back at the tested position the result is there again");

    // A second test, driven on other tyres: the first one's verdict must not stand under its title, not even for a moment.
    var kept = tune.SelectedTest;
    tune.Sliders[0].Value = 1;
    Settle();
    Pump(tune.StartTestCommand.ExecuteAsync(null));
    Settle();
    var other = tune.SelectedTest!;
    SeedTimeTrial(other.Tested.Setup, 82.4, DateTimeOffset.UtcNow.AddMinutes(-30), "Medium");
    Pump(tune.LoadAsync());
    Settle();
    Check(tune.Verdict == "NOTHING TO COMPARE YET" && tune.VerdictDetail == "Your laps on the two setups were on different tyres."
          && tune.Notes.Contains("Drive them on Softs in time trial, so they can be compared.") && tune.Notes.Any(n => n.StartsWith("Drive 8 more on ")),
        $"laps on other tyres: why, and what to drive ({tune.VerdictDetail} {string.Join(" ", tune.Notes)})");
    CheckCard("with the starting setup to drive again or more laps on the tested one", $"Testing {other.Name}", "0 / 8 laps", 0);
    Pump(vm.Setups.LoadAsync());
    Check(vm.Hub.Tune.SetupCount == vm.Setups.Rows.Count, $"the card counts the library's setups ({vm.Hub.Tune.SetupCount} of {vm.Setups.Rows.Count})");
    Capture(window, "35-tune-other-tyres");
    Fits("a result with nothing to compare");
    tune.SelectedTest = tune.TestOptions.Single(t => t.Test.Id == kept!.Test.Id);
    Check(tune.Verdict == "" && !tune.HasResult, $"another test starts without the last one's verdict ({tune.Verdict})");
    Settle();
    Check(tune.Verdict == "KEEP IT", "and gets its own");

    // A rear wing of 3 has no third step down, and the game is at another track than this setup's.
    // And one that a step of "turning in" makes into the setup the game has.
    var inGame = runtime.Engine.CurrentSetup!.Setup;
    Pump(runtime.Store.ImportSetupsAsync(
    [
        new F1Telemetry.Core.Setups.NewSetup(GameFormat.F1_26, 10, "Spa", "Low", "", first.Entry.Setup with { RearWing = 3 }),
        new F1Telemetry.Core.Setups.NewSetup(GameFormat.F1_26, 11, "Monza", "Lazy", "", inGame with { OffThrottle = 30 }),
    ]));
    Pump(tune.LoadAsync());
    tune.SelectedStart = tune.StartOptions.Single(o => o.Name == "Lazy");
    tune.Sliders[1].Value = 1;
    Settle();
    Check(tune.Values.Count == 1 && tune.Values[0].InGameText == "25 ✓" && !tune.HasSetBack && tune.GameNote == "",
        $"a value entered in the game is ticked ({string.Join(", ", tune.Values.Select(v => v.InGameText))})");
    tune.SelectedStart = tune.StartOptions.Single(o => o.Name == "Low");
    Settle();
    var fast = window.GetVisualDescendants().OfType<Slider>().First(s => s.IsEffectivelyVisible && s.DataContext == tune.Sliders[2]);
    fast.Value = -3;
    Settle();
    Check(tune.Sliders[2].Position == -2 && fast.Value == -2 && tune.Sliders[2].Stopped.Length > 0, $"the slider ends at its last useful position ({fast.Value}: {tune.Sliders[2].Stopped})");
    Check(tune.GameNote == "The game is at Monza. Laps count only at Spa.", tune.GameNote);
    foreach (var s in tune.Sliders.Where(s => s.Slider != F1Telemetry.Core.Setups.TuneSlider.FastCorners))
    {
        s.Value = 3;
    }

    Settle();
    Check(tune.SeveralMoved, "several sliders at once are pointed out");
    Capture(window, "34-tune-everything");
    // A setup renamed in the library: the card follows once the typing has stopped, not at every key.
    tune.SelectedStart = tune.StartOptions.Single(o => o.Entry.Id == kept!.Test.StartSetupId);
    Settle();
    var loads = 0;
    tune.StartOptions.CollectionChanged += (_, e) => loads += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;
    Pump(vm.Setups.LoadAsync());
    vm.Setups.SelectedSetup = vm.Setups.Rows.First(r => r.Entry.Id == tune.SelectedTest!.Tested.Id);
    foreach (var typed in new[] { "Q", "Qu", "Qui", "Quick" })
    {
        vm.Setups.EditName = typed;
        Pump(minMs: 50);
    }

    Pump(minMs: 1200);
    Settle();
    Check(tune.CardTitle.Contains("Quick") && loads == 1, $"a renamed setup reaches the card after {loads} reading ({tune.CardTitle})");
    Check(vm.Setups.Status == "" && tune.Status == "", "no errors on the way");
}

// The hub's frame at the usual and the smallest window: the track list, the tabs, the key facts and the setups card, and no
// text cut off on any page.
void CheckHub(Window window)
{
    var hub = vm.Hub;
    var view = window.GetVisualDescendants().OfType<HubView>().First();
    List<Button> Tabs() => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tab") && b.IsEffectivelyVisible)];
    List<Button> Rows() => [.. view.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, hub.OpenTrackCommand))];
    (int, int)[] sizes = hubFigures || hubErs || hubLive || hubTracks || hubSpeed ? [] : [(1440, 900), (1100, 700)];
    foreach (var (width, height) in sizes)
    {
        (window.Width, window.Height) = (width, height);
        foreach (var page in Enum.GetValues<HubPage>())
        {
            hub.Page = page;
            Settle();
            var where = $"{page} at {width} px";
            var setups = page is HubPage.Tune or HubPage.Library;
            Check(hub.Tracks.Count > 1 && Rows().Count == hub.Tracks.Count && hub.Tracks.Count(t => t.IsOpen) == (setups ? 0 : 1),
                $"{where}: a row per track, {(setups ? "none" : "one")} open");
            Check(Tabs().Count == (setups ? 2 : 4) && Tabs().Count(t => t.Classes.Contains("selected")) == 1, $"{where}: {Tabs().Count} tabs, one selected");
            CheckNothingCut(view, where);
            if (page == HubPage.Energy)
            {
                CheckEnergyPage(window, view, where);
            }
            else if (page == HubPage.Strategy)
            {
                CheckStrategyPage(window, view, where);
            }
            else if (page == HubPage.Guide)
            {
                CheckGuidePage(window, view, where);
            }
        }

        foreach (var row in Rows())
        {
            var thumb = row.GetVisualDescendants().OfType<TrackThumb>().First();
            var text = row.GetVisualDescendants().OfType<TextBlock>().Max(t => t.TranslatePoint(new Point(t.TextLayout.Width, 0), row)!.Value.X);
            Check(thumb.Outline is not null && text <= thumb.TranslatePoint(default, row)!.Value.X, $"{((HubTrackRowViewModel)row.DataContext!).Name}'s texts end before its outline at {width} px");
        }

        var list = view.GetVisualDescendants().OfType<HubTracksPanel>().First().GetVisualDescendants().OfType<ScrollViewer>().First();
        Check(list.Viewport.Height >= 3 * 66, $"three tracks stay visible at {height} px ({list.Viewport.Height:0} px)");
        var picture = view.GetVisualDescendants().OfType<HubSetupsCard>().First().GetVisualDescendants().OfType<MiddleLine>().Count(m => m.IsEffectivelyVisible);
        Check(picture == (height < 760 ? 0 : 4), $"the card shows {picture} sliders at {height} px");
        hub.Page = HubPage.Sessions;
        Settle();
        var table = view.GetVisualDescendants().OfType<HubSessionsPanel>().First().GetVisualDescendants().OfType<ScrollViewer>()
            .First(v => v.IsEffectivelyVisible && v.TemplatedParent is null);
        Check(table.Viewport.Height >= 120, $"two sessions stay visible at {height} px ({table.Viewport.Height:0} px)");
    }

    if (hubLooks)
    {
        return;
    }

    if (hubErs)
    {
        CheckErsSessions(window, view);
        return;
    }

    if (hubLive)
    {
        CheckHubLive(window, view);
        return;
    }

    if (hubSpeed)
    {
        hub.Page = HubPage.Sessions;
        Settle();
        MeasureOpening(hub.Tracks.First(t => t.IsOpen), hub.Tracks.First(t => !t.IsOpen));
        return;
    }

    (window.Width, window.Height) = (1100, 700);

    // A plan without a racing line or a track map: its figures stay, and the map says what to record.
    hub.Page = HubPage.Energy;
    Settle();
    var drawn = hub.EnergyPlan.MapLine;
    hub.EnergyPlan.MapLine = null;
    Pump(minMs: 50);
    var energyTexts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
    Check(energyTexts.Contains(hub.EnergyPlan.Predicted) && energyTexts.Any(t => t == Loc.T("No racing line or track map here yet. Record a session at this track and the plan is drawn on it."))
          && !view.GetVisualDescendants().OfType<DeployMap>().Any(m => m.IsEffectivelyVisible), "without a racing line the plan's figures stay and the map says what to record");
    hub.EnergyPlan.MapLine = drawn;

    hub.Page = HubPage.Sessions;
    Settle();
    Capture(window, "30-hub-small");
    (window.Width, window.Height) = (1440, 900);
    if (!hubTracks)
    {
        CheckFacts(view);
    }

    if (!hubTracks && !hubFigures)
    {
        CheckErsSessions(window, view);
    }

    if (hubFigures)
    {
        return;
    }

    // Coming back to the hub: the figures stay while they are read again.
    var known = Facts();
    var again = hub.LoadAsync();
    Pump(again);
    Check(hub.IsFilling && known.SequenceEqual(Facts()), $"the figures stay on show while the hub reads them again ({string.Join(" | ", Facts())})");
    Settle();
    Check(known.SequenceEqual(Facts()), "and are the same afterwards");

    // From the library back to the track page last open, at the track clicked.
    var other = hub.Tracks.First(t => !t.IsOpen);
    var first = hub.Tracks.First(t => t.IsOpen);
    hub.Page = HubPage.Strategy;
    hub.Page = HubPage.Library;
    hub.OpenTrackCommand.Execute(other);
    Settle();
    Check(hub.Page == HubPage.Strategy && other.IsOpen && !first.IsOpen, "a track clicked on LIBRARY opens on the page last open");
    foreach (var track in hub.Tracks.ToList())
    {
        hub.OpenTrackCommand.Execute(track);
        Settle();
        Check(track.Info.Sessions == hub.Sessions.Count, $"{track.Name}: {track.Info.Sessions} sessions in its row, {hub.Sessions.Count} on its page");
    }

    // Two tracks opened at once: only the second one's figures are left.
    hub.OpenTrackCommand.Execute(other);
    hub.OpenTrackCommand.Execute(first);
    hub.OpenTrackCommand.Execute(other);
    Settle();
    var quick = Facts();
    hub.OpenTrackCommand.Execute(first);
    Settle();
    var firstFacts = Facts();
    hub.OpenTrackCommand.Execute(other);
    Settle();
    Check(quick.SequenceEqual(Facts()) && !quick.SequenceEqual(firstFacts), $"tracks opened quickly leave no other track's figures ({string.Join(" | ", quick)})");
    hub.OpenTrackCommand.Execute(first);
    hub.Page = HubPage.Sessions;
    Settle();
    if (!hubTracks)
    {
        MeasureOpening(first, other);
    }

    hub.OpenTrackCommand.Execute(first);
    Settle();

    // A race length picked for a session that isn't saved: the plans offer it at once, and it stays.
    hub.OpenTrackCommand.Execute(other);
    Settle();
    HubSessionRowViewModel Unsaved() => hub.Sessions.First(s => !s.Session.IsSaved);
    var was = Unsaved().Length;
    foreach (var pick in new[] { F1Telemetry.Protocol.Lookups.RaceLengths.Long, 0 })
    {
        Unsaved().Length = HubSessionRowViewModel.LengthOptions.Single(o => o.Length == pick);
        Pump(minMs: 300);
        Settle();
        var offered = hub.Plans.RaceLengthOptions.Any(o => o.Length == F1Telemetry.Protocol.Lookups.RaceLengths.Long);
        Pump(hub.LoadAsync());
        Settle();
        Check(Unsaved().Length!.Length == pick && offered == (pick != 0), $"{Unsaved().Length!.Label} picked for a session not saved stays (it was {was!.Label}), and the plans offer it at once");
    }

    hub.OpenTrackCommand.Execute(first);
    Settle();

    void MeasureOpening(HubTrackRowViewModel first, HubTrackRowViewModel other) =>
        Console.WriteLine($"opening a track, until its last figure is there: {Opening(first, other):0} ms at {first.Name}, {Opening(other, first):0} ms at {other.Name} (median of 5)");

    double Opening(HubTrackRowViewModel track, HubTrackRowViewModel from)
    {
        var times = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            hub.OpenTrackCommand.Execute(from);
            Settle();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            hub.OpenTrackCommand.Execute(track);
            do
            {
                Pump(minMs: 1);
            }
            while ((hub.IsFilling || hub.Facts.All.Any(f => f.Value == "…")) && watch.ElapsedMilliseconds < 20_000);
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        return times.Order().ElementAt(2);
    }

    List<string> Facts() => [.. hub.Facts.All.Select(f => $"{f.Label} {f.Value} {f.Note}")];

    void Settle()
    {
        Pump(minMs: 150);
        for (var i = 0; (hub.Facts.All.Any(f => f.Value == "…") || hub.IsFilling) && i < 200; i++)
        {
            Pump(minMs: 50);
        }

        Pump(minMs: 100);
    }

    // Each key fact is what its page says, also after an input there was changed.
    void CheckFacts(HubView shown)
    {
        void Same(string when)
        {
            var (plans, fuel, ers, facts) = (hub.Plans, hub.Plans.Fuel, hub.EnergyPlan, hub.Facts);
            var picked = plans.SelectedPlan;
            Check(picked is null ? facts.Plan.Label == "RACE PLAN" && facts.Plan.Value == "—"
                    : facts.Plan.Label == $"RACE PLAN {picked.RankText}" && facts.Plan.Value == picked.Time && plans.Plans.Count(p => p.IsPicked) == 1 && picked.IsPicked
                      && picked.Plan.Stints.Sum(s => s.Laps) == plans.RaceLaps && plans.ShownPlans.Contains(picked),
                $"race plan {when}: {facts.Plan.Label}, {facts.Plan.Value}, {facts.Plan.Note}");
            var expected = plans.FuelModel!.PlanRace(plans.RaceLaps, picked?.Plan.StopCount ?? 0, fuel.OverLaps)!;
            Check(facts.Fuel.Value == fuel.StartLaps && facts.Fuel.Note == fuel.StartKg && facts.Fuel.Page == HubPage.Strategy
                  && fuel.StartLaps == FormattableString.Invariant($"{expected.StartLaps:0.0} laps") && fuel.StartKg == FormattableString.Invariant($"{expected.StartKg:0.0} kg")
                  && fuel.Title == (picked is null ? "START FUEL" : $"START FUEL · PLAN {picked.RankText}"),
                $"race fuel {when}: {fuel.Title}, {facts.Fuel.Value}, {facts.Fuel.Note}. {fuel.Message}");
            Check(facts.Ers.Value == ers.Gain && facts.Ers.Value != "—", $"ERS plan {when}: {facts.Ers.Value}, {facts.Ers.Note}");
            Check(facts.Measured.Note.StartsWith(hub.Todo.Count.ToString()) && hub.GuideScore == facts.Measured.Value,
                $"measured {when}: {facts.Measured.Value}, {facts.Measured.Note}");
            Check(hub.Tracks.First(t => t.IsOpen).Detail.EndsWith(facts.Measured.Value.Replace(" ", "")), $"and its row says the same: {hub.Tracks.First(t => t.IsOpen).Detail}");
        }

        hub.Page = HubPage.Guide;
        Settle();
        Same("as opened");
        var (length, laps, before) = (hub.Plans.SelectedRaceLength, hub.Plans.RaceLaps, hub.Facts.Fuel.Value);
        hub.Plans.SelectedRaceLength = hub.Plans.RaceLengthOptions.FirstOrDefault(o => o != length) ?? length;
        Pump(minMs: 1500);
        Same("at another race length");
        hub.Plans.SelectedRaceLength = length;
        Pump(minMs: 1000);
        hub.Plans.RaceLaps = laps + 4;
        Same("four laps longer");
        Check(before != hub.Facts.Fuel.Value, "and the fuel did change");
        hub.Plans.RaceLaps = 4;
        Check(!hub.Plans.HasPlans && hub.Plans.Problem.Length > 0, $"four laps are too short for a plan: {hub.Plans.Problem}");
        Same("without a plan");
        hub.Plans.RaceLaps = laps;

        // Another plan, more and less fuel, and back to the best once the picked plan can't be driven.
        hub.Plans.SelectPlanCommand.Execute(hub.Plans.Plans[1]);
        Same("on the second plan");
        Check(hub.Facts.Plan.Label == "RACE PLAN #2", "the strip follows the picked plan");
        foreach (var over in new[] { -1.0, 0.0, 2.5 })
        {
            hub.Plans.Fuel.OverLaps = over;
            Same($"with {over} laps over the distance");
        }

        Pump(hub.LoadAsync());
        Settle();
        Check(hub.Plans.SelectedPlan?.Rank == 2 && hub.Plans.Fuel.OverLaps == 2.5, $"the plan stays picked when the track is read again ({hub.Facts.Plan.Label})");

        // Another race set up, a look at a session and back: the hub is read again, and the race is still the same one.
        (string, int, string?, string?, string) Setup() => ($"{hub.Plans.SelectedRaceLength?.Label}", hub.Plans.RaceLaps, hub.Plans.SelectedStart?.Label, hub.Plans.SelectedPlan?.Mix, hub.Facts.Fuel.Value + hub.Facts.Fuel.Note);
        var other = hub.Plans.RaceLengthOptions.FirstOrDefault(o => o != hub.Plans.SelectedRaceLength) ?? new RaceLengthOption(F1Telemetry.Protocol.Lookups.RaceLengths.Medium, "MEDIUM");
        if (!hub.Plans.RaceLengthOptions.Contains(other))
        {
            hub.Plans.RaceLengthOptions.Add(other); // the seeded sessions have no length
        }

        hub.Plans.SelectedRaceLength = other;
        Pump(minMs: 1500);
        hub.Plans.RaceLaps = laps + 8;
        hub.Plans.SelectPlanCommand.Execute(hub.Plans.Plans[1]);
        var asSet = Setup();
        Pump(hub.LoadAsync());
        Settle();
        Check(Setup() == asSet, $"the race stays as set when the track is read again: {asSet}, then {Setup()}");
        Same("read again");
        hub.Plans.SelectedRaceLength = hub.Plans.RaceLengthOptions.First(o => o.Length == length!.Length);
        Pump(minMs: 1500);
        hub.Plans.RaceLaps = laps;
        hub.Plans.Fuel.OverLaps = 1;
        var last = hub.Plans.Plans[^1];
        hub.Plans.SelectPlanCommand.Execute(last);
        Same("on the last plan");
        Check(hub.Plans.ShownPlans.Count == Math.Min(4, hub.Plans.Plans.Count) && hub.Plans.ShownPlans[^1] == last, $"the three best and the picked one are listed: {string.Join(" ", hub.Plans.ShownPlans.Select(p => p.RankText))}, {hub.Plans.MorePlansText}");
        hub.Plans.ShowAllPlans = true;
        Check(hub.Plans.ShownPlans.SequenceEqual(hub.Plans.Plans) && hub.Plans.MorePlansText == "SHOW FEWER", "and all of them when asked");
        var (medium, hard) = (hub.Plans.MediumSets, hub.Plans.HardSets);
        hub.Plans.SetsFromGame = false; // the race being recorded has its own
        hub.Plans.SelectPlanCommand.Execute(last = hub.Plans.Plans[^1]);
        hub.Plans.MediumSets = last.Plan.Stints.Count(s => s.Compound == "Medium") > 1 ? 1 : medium;
        hub.Plans.HardSets = last.Plan.Stints.Count(s => s.Compound == "Hard") > 1 ? 1 : hard;
        Check(hub.Plans.SelectedPlan?.Rank == 1 && hub.Plans.Plans.All(p => p.Mix != last.Mix), $"with too few sets for {last.Mix} the best plan is picked");
        Same("with fewer sets");
        (hub.Plans.MediumSets, hub.Plans.HardSets, hub.Plans.ShowAllPlans, hub.Plans.SetsFromGame) = (medium, hard, false, true);
        Pump(minMs: 1000);

        // A distance nobody touched is the longest race recorded, also once a longer one is.
        Pump(hub.Plans.LoadTrackAsync(GameFormat.F1_26, 10, "Spa"));
        var shorter = hub.Plans.RaceLaps;
        var longer = SeedOtherTrack(laps: 11);
        Pump(runtime.Store.FlushAsync());
        Pump(hub.Plans.LoadTrackAsync(GameFormat.F1_26, 10, "Spa"));
        Check((shorter, hub.Plans.RaceLaps) == (8, 11), $"a longer race recorded is the distance offered: {shorter}, then {hub.Plans.RaceLaps} laps");
        Pump(runtime.Store.DeleteRecordingAsync(longer));
        Pump(hub.Plans.LoadTrackAsync(GameFormat.F1_26, 11, "Monza"));
        Same("back at the track");
        var pages = shown.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is HubFact && b.IsEffectivelyVisible).ToList();
        Check(pages.Count == 4 && pages.All(b => ReferenceEquals(b.Command, hub.SetPageCommand) && Equals(b.CommandParameter, ((HubFact)b.DataContext!).Page)), "each fact opens its page");
    }
}

// The data guide: what to drive told by pictures, the next run large and a card for every other one, and what is measured closed at the bottom.
void CheckGuidePage(Window window, HubView view, string where)
{
    var hub = vm.Hub;
    var panel = view.GetVisualDescendants().OfType<HubGuidePanel>().First();
    var scroll = panel.FindAncestorOfType<ScrollViewer>()!;
    List<GuideIllustration> Pictures() => [.. panel.GetVisualDescendants().OfType<GuideIllustration>().Where(p => p.IsEffectivelyVisible)];
    Rect Area(Visual v) => new(v.TranslatePoint(default, scroll)!.Value, v.Bounds.Size);
    var next = hub.NextRun;
    Check(next is not null && hub.TodoRest.Count + 1 == hub.Todo.Count && !hub.TodoRest.Contains(next!), $"{where}: the next run is {next?.Item.Title}, and {hub.TodoRest.Count} others");
    var all = hub.TodoRest.Append(next!).Concat(hub.Optional).Concat(hub.MeasuredRows).ToList();
    Check(all.Distinct().Count() == all.Count, $"{where}: nothing is on the page twice ({all.Count} items)");
    var open = Pictures();
    Check(!hub.ShowMeasured && open.Count == hub.Todo.Count + hub.Optional.Count, $"{where}: a picture for every run still to drive ({open.Count} of {hub.Todo.Count + hub.Optional.Count}), and what is measured is closed at first");
    var sentences = panel.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && (t.Text ?? "").Split(' ').Length > 6).ToList();
    Check(sentences.Count <= 1, $"{where}: one sentence to read, the next run's ({sentences.Count})");
    var cards = open.Skip(1).Select(p => p.FindAncestorOfType<Border>()!).ToList();
    var row = cards.Where(c => Math.Abs(Area(c).Y - Area(cards.FirstOrDefault() ?? c).Y) < 1).ToList();
    Check(row.Count == (window.Width < 1440 ? 2 : 3) && Math.Abs(Area(row[^1]).Right - Area(panel).Right) < 1.5, $"{where}: {row.Count} cards side by side, as wide as the page");
    Check(window.Width < 1440 || (row.Count > 0 && row.All(c => Area(c).Bottom <= scroll.Viewport.Height + 0.5)), $"{where}: the next run and a row of cards on the first screen");
    Check(open[0].IsAnimating && open.Skip(1).All(p => !p.IsAnimating), $"{where}: the next run's picture moves, the others stand still");
    if (cards.Count > 0)
    {
        cards[0].BringIntoView();
        Pump(minMs: 50);
        window.MouseMove(cards[0].TranslatePoint(new Point(60, 60), window)!.Value, Avalonia.Input.RawInputModifiers.None);
        Pump(minMs: 50);
        Check(open[1].IsAnimating && open.Skip(2).All(p => !p.IsAnimating), $"{where}: pointing at a card sets its picture moving");
        window.MouseMove(new Point(2, 2), Avalonia.Input.RawInputModifiers.None);
        scroll.Offset = default;
    }

    hub.ShowMeasured = true;
    Pump(minMs: 100);
    Check(Pictures().Count == all.Count, $"{where}: what is measured when asked");
    CheckNothingCut(view, where + ", what is measured open");
    scroll.Offset = scroll.Offset.WithY(10_000);
    Pump(minMs: 50);
    Capture(window, window.Width < 1440 ? "28g-hub-data-guide-small-end" : "28e-hub-data-guide-end");
    (hub.ShowMeasured, scroll.Offset) = (false, default);
    Pump(minMs: 100);
    if (window.Width < 1440)
    {
        Capture(window, "28f-hub-data-guide-small");
    }

    // Nothing left to drive: the title says so. Without the race's guide (it could not be read) it doesn't.
    GuideItem Item(string title, GuideState state, bool optional = false) => new(title, state, "2 stints", "Drive it.", "Why.", GuideSession.Practice, optional);
    var energy = new DataGuide([Item("Three", GuideState.Done)]);
    hub.ShowGuides(new DataGuide([Item("One", GuideState.Done), Item("Two", GuideState.Missing, true)]), energy);
    Pump(minMs: 100);
    Check(hub.NextRun is null && hub.Todo.Count == 0 && hub.Optional.Count == 1 && hub.GuideScore == "2 / 2" && Pictures().Count == 1 && hub.TodoTitle == "EVERYTHING IS MEASURED", $"{where}: with everything measured the title says so");
    hub.ShowGuides(null, energy);
    Check(hub.TodoTitle.Length == 0, $"{where}: but not when half of it could not be read");
    hub.ShowGuides();
    Pump(minMs: 100);
}

// The strategy page: the plans and their fuel on the first screen, a plan picked with a click or the keyboard.
void CheckStrategyPage(Window window, HubView view, string where)
{
    var plans = vm.Hub.Plans;
    var panel = view.GetVisualDescendants().OfType<RacePlansPanel>().First();
    var scroll = panel.FindAncestorOfType<ScrollViewer>()!;
    var card = panel.GetVisualDescendants().OfType<StartFuelCard>().Single();
    List<Button> Rows() => [.. panel.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is PlanRowViewModel && b.IsEffectivelyVisible)];
    bool OnScreen(Visual v) => v.TranslatePoint(new Point(0, v.Bounds.Height), scroll)!.Value.Y <= scroll.Viewport.Height + 0.5;
    Check(Rows().Count == 3 && card.IsEffectivelyVisible && (window.Width < 1440 || (Rows().All(OnScreen) && OnScreen(card))), $"{where}: {Rows().Count} plans and the start fuel{(window.Width < 1440 ? "" : " on the first screen")}");
    bool Edge(Button row) => row.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "PART_Edge" && b.IsEffectivelyVisible);

    var second = Rows()[1];
    var at = second.TranslatePoint(new Point(second.Bounds.Width - 20, second.Bounds.Height / 2), window)!.Value;
    window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
    window.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    window.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 100);
    bool Open(Button row) => row.GetVisualDescendants().OfType<TextBlock>().Any(t => t.DataContext is PlanStopViewModel && t.IsEffectivelyVisible);
    Check(plans.SelectedPlan?.Rank == 2 && Open(Rows()[1]) && !Open(Rows()[0]) && !Open(Rows()[2]), $"{where}: a click anywhere on the second plan picks it and opens its stops");
    Check(Edge(Rows()[1]) && !Edge(Rows()[0]) && !Edge(Rows()[2]), $"{where}: and gives it alone the red edge");
    var chart = plans.PlanChart!;
    Check(chart.Series.Count == 3 && chart.Series.Count(s => s.Line == ChartLine.Solid) == 1 && chart.Series[1].Line == ChartLine.Solid && chart.Series[1].LineWidth > chart.Series[0].LineWidth,
        $"{where}: the chart draws the picked plan solid, the others dashed");
    Rows()[0].Focus(Avalonia.Input.NavigationMethod.Tab);
    window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
    window.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
    Pump(minMs: 100);
    Check(plans.SelectedPlan?.Rank == 1, $"{where}: and Enter picks the plan in focus");

    var sources = panel.GetVisualDescendants().OfType<FuelSourcesPanel>().Single();
    bool SourcesOpen() => sources.GetVisualDescendants().OfType<TextBlock>().Any(t => t.DataContext is FuelBurnCardViewModel && t.IsEffectivelyVisible);
    Check(sources.IsEffectivelyVisible && !SourcesOpen(), $"{where}: where the fuel comes from is closed at first");
    plans.ShowAllPlans = true;
    sources.IsOpen = true;
    Pump(minMs: 100);
    Check(Rows().Count == plans.Plans.Count && SourcesOpen(), $"{where}: every plan and the fuel's sources when asked");
    plans.SelectPlanCommand.Execute(plans.Plans[^1]);
    Pump(minMs: 100);
    Check(plans.PlanChart!.Series.Count == 4 && plans.PlanChart.Series[3].Line == ChartLine.Solid, $"{where}: a plan further down joins the chart when picked");
    CheckNothingCut(view, where + ", everything open");
    scroll.Offset = scroll.Offset.WithY(10_000);
    if (window.Width < 1440)
    {
        Capture(window, "27d-hub-strategy-small-end");
    }

    (plans.ShowAllPlans, sources.IsOpen, scroll.Offset) = (false, false, default);
    plans.SelectPlanCommand.Execute(plans.Plans[0]);
    Pump(minMs: 100);
    if (window.Width < 1440)
    {
        Capture(window, "27c-hub-strategy-small");
    }
}

// The energy page: all of it on one screen, a tag on every zone and a popup for every stretch, pointed at with the mouse.
void CheckEnergyPage(Window window, HubView view, string where)
{
    var plan = vm.Hub.EnergyPlan;
    var map = view.GetVisualDescendants().OfType<DeployMap>().First();
    var scroll = map.FindAncestorOfType<ScrollViewer>()!;
    Check(plan.HasPlan && map.IsEffectivelyVisible && map.Bounds.Height >= 290, $"{where}: a map {map.Bounds.Width:0} x {map.Bounds.Height:0} px");
    Check(window.Width < 1440 || scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"{where}: all of it without scrolling ({scroll.Extent.Height:0} of {scroll.Viewport.Height:0} px)");
    if (window.Width < 1440)
    {
        Capture(window, "28j-hub-energy-small-start");
    }

    scroll.Offset = scroll.Offset.WithY(10_000);
    Pump(minMs: 50);
    CheckMap(map, where);
    CheckNothingCut(view, where + ", scrolled to its end");
    string[] Texts() => [.. view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
    Check(!Texts().Any(t => t.Contains("MJ")), $"{where}: the battery in % everywhere");

    // With the mouse: over a zone it shows, off it goes; a click keeps it until the next one elsewhere.
    scroll.Offset = new Vector(0, map.TranslatePoint(default, (Visual)scroll.Content!)!.Value.Y);
    Pump(minMs: 50);
    var zones = map.Stretches!.Where(s => s.Stretch.Zone is not null).ToList();
    var on = map.TranslatePoint(map.TagRects[0].Center, window)!.Value;
    var off = map.TranslatePoint(new Point(3, 3), window)!.Value;
    window.MouseMove(on, Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 50);
    Check(map.Shown == zones[0] && map.Child!.IsEffectivelyVisible, $"{where}: pointing at {zones[0].Tag} shows {map.Shown?.Title}");
    CheckNothingCut(view, where + ", with a zone's details");
    if (window.Width < 1440)
    {
        Capture(window, "28d-hub-energy-small");
    }

    window.MouseMove(off, Avalonia.Input.RawInputModifiers.None);
    Check(map.Shown is null && !map.Child!.IsVisible, $"{where}: and leaving it hides them");
    Tap(on);
    window.MouseMove(off, Avalonia.Input.RawInputModifiers.None);
    Check(map.Shown == zones[0], $"{where}: a click keeps them");
    Tap(off);
    Check(map.Shown is null, $"{where}: until the next click elsewhere");
    scroll.Offset = default;

    void Tap(Point at)
    {
        window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    }
}

// --plans: the hub's ERS plans against the overlay's, and every session of the list opened.
void CheckRealData()
{
    var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
    window.Show();
    Pump(vm.InitializeAsync(), 600);
    var (page, plan) = (vm.Hub, vm.Hub.EnergyPlan);
    var overlay = services.GetRequiredService<ErsPlanService>();
    vm.SelectedTab = MainTab.Setups;
    Pump(page.LoadAsync(), 200);
    page.Page = HubPage.Energy;
    ulong uid = 90_000;
    foreach (var row in page.Tracks.ToList())
    {
        page.OpenTrackCommand.Execute(row);
        PumpUntil(() => row.IsOpen && !page.IsFilling && !page.IsBusy && !plan.IsBusy && page.Facts.All.All(f => f.Value != "…"));
        var at = $"{row.Name} ({F1Telemetry.Core.Games.GameCatalog.FormatName(row.Track.Format)})";
        plan.SetKindCommand.Execute(PlanKind.Race);
        PumpUntil(() => !plan.IsBusy && plan.Result?.Plan.Kind is PlanKind.Race or null);
        var race = plan.Result?.Plan;

        // The game starts a race at the track, the car at the line with the battery the page's plan has there.
        foreach (var datagram in new SessionSimulator(new SimulationOptions { Format = row.Track.Format, Track = runtime.Tracks.ForTrackId(11), TrackId = (sbyte)row.Track.TrackId, Laps = 1, SessionUid = ++uid }).Generate())
        {
            if (PacketParser.Parse(datagram.Data) is { IsSuccess: true, Packet: { } packet })
            {
                runtime.Engine.Process(packet);
            }

            if (runtime.Engine.Session is { } session && session.TrackId == row.Track.TrackId && session.Format == row.Track.Format)
            {
                break;
            }
        }

        Battery(race?.LineStore ?? 0);
        Pump(minMs: 200);
        PumpUntil(() => overlay.Status != "Learning the car model for this track…" && (race is null || overlay.Plan is not null));
        if (race is null)
        {
            Check(overlay.Plan is null, $"{at}: no plan on the page ({plan.Note}), nor on the overlay ({overlay.Status})");
            continue;
        }

        Console.WriteLine($"   {at}: {page.ErsSessionsText}, {plan.LapsText}; {overlay.Status}");
        Compare(at, race, overlay.Plan);

        plan.SetKindCommand.Execute(PlanKind.Qualifying);
        PumpUntil(() => !plan.IsBusy && plan.Result?.Plan.Kind == PlanKind.Qualifying);
        Battery(plan.Result?.Plan.StartStore ?? 0);
        while (overlay.Kind != PlanKind.Qualifying)
        {
            overlay.NextMode();
            Pump(minMs: 300);
        }

        PumpUntil(() => overlay.Plan?.Kind == PlanKind.Qualifying);
        Compare(at, plan.Result!.Plan, overlay.Plan);
    }

    // Every session opens, on every tab, with the laps the list says it has.
    Pump(vm.Sessions.RefreshAsync(), 500);
    var (all, kept, wrong) = (0, 0, new List<string>());
    foreach (var row in vm.Sessions.Groups.SelectMany(g => g.Rows).ToList())
    {
        vm.SelectedTab = MainTab.Laps;
        vm.SelectedRecording = row;
        PumpUntil(() => vm.Session.Recording?.Id == row.Info.Id && vm.Session.Laps.Count(l => l.Lap.HasTime) >= row.Entry.TimedLaps, 20);
        var laps = vm.Session.Laps.Count(l => l.Lap.HasTime);
        if (laps != row.Entry.TimedLaps || (row.IsHubOnly && laps != row.Entry.Saved!.Laps))
        {
            wrong.Add($"{row.Title} {row.When}: {laps} laps shown, {row.Entry.TimedLaps} in the list, {row.Entry.Saved?.Laps} in the hub");
        }

        vm.SelectedTab = MainTab.Stints;
        Pump(minMs: 50);
        vm.SelectedTab = MainTab.Energy;
        Pump(vm.ActivateEnergyAsync(), 50);
        (all, kept) = (all + 1, kept + (row.IsHubOnly ? 1 : 0));
    }

    Check(wrong.Count == 0, $"{all} sessions opened, {kept} of them only in the hub, with their laps{string.Concat(wrong.Select(w => "; " + w))}");
    var errors = Directory.EnumerateFiles(Path.Combine(dataDir, "logs")).SelectMany(ReadShared).Where(l => l.Contains("[ERR", StringComparison.Ordinal) || l.Contains("[CRIT", StringComparison.Ordinal) || l.Contains("Exception", StringComparison.Ordinal)).ToList();
    Check(errors.Count == 0, $"and no error in the log{string.Concat(errors.Take(5).Select(l => "; " + l))}");

    static IEnumerable<string> ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd().Split('\n');
    }

    // What the game last said of the car; only packets set it otherwise.
    void Battery(double joules) => typeof(LiveDataHub).GetProperty(nameof(LiveDataHub.LastSample))!
        .SetValue(services.GetRequiredService<LiveDataHub>(), new TelemetrySample { ErsStoreEnergy = (float)joules });

    // Zone by zone, the modes of every 25 m. Past the line up to the first corner exit the overlay plans again from the battery there.
    void Compare(string at, LapPlan page, LapPlan? live)
    {
        var differ = live is null ? page.Zones.Count : page.Zones.Count(zone => Enumerable.Range(0, Math.Min(page.Modes.Length, live.Modes.Length))
            .Any(i => i * LapProfile.Step is var d && d >= zone.From && d < zone.To && page.Modes[i] != live.Modes[i]));
        var after = live is null || !page.CrossesLine ? 0 : Enumerable.Range(0, Math.Min(page.Modes.Length, live.Modes.Length))
            .Count(i => i * LapProfile.Step < page.Zones[^1].EndOnLap && page.Modes[i] != live.Modes[i]);
        Check(differ == 0 && live is not null, $"{at}, {page.Kind}: {page.Zones.Count} zones, {differ} differ; from {page.LineStore / 1e6:0.00} MJ, the overlay from {live?.StartStore / 1e6:0.00} MJ"
            + (after > 0 ? $"; {after * LapProfile.Step:0} m after the line differ" : ""));
        Console.WriteLine($"      {string.Join(" | ", page.Zones.Select(z => $"{z.From:0}-{z.EndOnLap:0} {z.Choice.Describe()}"))}");
        if (differ > 0 && live is not null)
        {
            Console.WriteLine($"      overlay: {string.Join(" | ", live.Zones.Select(z => $"{z.From:0}-{z.EndOnLap:0} {z.Choice.Describe()}"))}");
        }
    }
}

// Which sessions the ERS plan is built on: the hub's page and the overlay plan on the same ones.
void CheckErsSessions(Window window, HubView view)
{
    var (hub, plan) = (vm.Hub, vm.Hub.EnergyPlan);
    var overlay = services.GetRequiredService<ErsPlanService>();
    hub.Page = HubPage.Energy;
    int PlanLaps() => int.TryParse(plan.LapsText.Split(' ')[0], out var laps) ? laps : 0;
    string OverlaySays(int sessions) => $"Based on the hub's ENERGY page: {(sessions == 1 ? "1 session" : $"{sessions} sessions")}, {PlanLaps()} typical laps.";
    void Until(int sessions) => PumpUntil(() => !hub.IsFilling && !plan.IsBusy && plan.HasPlan && hub.ErsSessionsText.StartsWith($"{sessions} OF", StringComparison.Ordinal) && overlay.Status == OverlaySays(sessions), 30);
    var finished = hub.ErsSessions.Where(s => !s.IsLive).ToList();
    var all = finished.Count;
    Until(all);

    Check(all >= 2 && hub.ErsSessionsText == $"{all} OF {all} SESSIONS" && finished.All(s => s is { IsTicked: true, CanTick: true }), $"every finished session is ticked at first ({hub.ErsSessionsText})");
    Check(hub.ErsSessions.Count == all + 1 && hub.ErsSessions.Single(s => s.IsLive) is { IsTicked: false, CanTick: false, Detail: "joins when it ends" }, "the one being recorded is listed without a tick");
    Check(finished.Sum(s => int.TryParse(s.Detail.Split(' ')[0], out var laps) ? laps : 0) == PlanLaps() && PlanLaps() > 0, $"each says what it brings: {string.Join(" + ", finished.Select(s => s.Detail))} = {plan.LapsText}");
    Check(overlay.Status == OverlaySays(all), $"the overlay plans on the same laps ({overlay.Status})");

    var button = view.GetVisualDescendants().OfType<ErsSessionsButton>().Single(b => b.IsEffectivelyVisible).GetVisualDescendants().OfType<Button>().First();
    var flyout = (Flyout)button.Flyout!;
    flyout.ShowAt(button);
    Pump(minMs: 300);
    var list = (Control)flyout.Content!;
    var boxes = list.GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible).ToList();
    Check(boxes.Count == all && boxes.All(b => b.IsChecked == true), $"its list has a tick for each finished session ({boxes.Count})");
    CheckNothingCut(list, "the list of sessions");
    Capture(window, "28i-hub-ers-sessions");

    var (basis, score, laps, budget) = (plan.Basis, hub.GuideScore, PlanLaps(), plan.BudgetNote);
    boxes[0].IsChecked = false;
    Until(all - 1);
    Check(hub.ErsSessionsText == $"{all - 1} OF {all} SESSIONS" && plan.Basis != basis && PlanLaps() < laps, $"unticking one leaves its laps out: {hub.ErsSessionsText}, {plan.LapsText}, {plan.Basis}");
    Check(overlay.Status == OverlaySays(all - 1) && overlay.Plan is not null, $"for the overlay too ({overlay.Status})");
    Check(hub.GuideScore == score, $"what is measured stays ({hub.GuideScore})");
    foreach (var box in boxes.Skip(1))
    {
        Pump(minMs: 100);
        box.IsChecked = !box.IsEffectivelyEnabled;
    }

    Until(1);
    Check(hub.ErsSessionsText == $"1 OF {all} SESSIONS" && boxes.Single(b => b.IsChecked == true) is { IsEffectivelyEnabled: false } && finished.Single(s => s.IsTicked) is { CanTick: false }, $"the last tick can't be taken away ({hub.ErsSessionsText})");
    Pump(hub.LoadAsync());
    Until(1);
    Check(hub.ErsSessionsText == $"1 OF {all} SESSIONS", "the ticks stay when the track is read again");
    foreach (var row in hub.ErsSessions.Where(s => !s.IsLive && !s.IsTicked).ToList())
    {
        row.IsTicked = true;
    }

    Until(all);
    Check(plan.Basis == basis && PlanLaps() == laps && overlay.Status == OverlaySays(all), $"ticked again, the plan is the one before ({plan.LapsText})");
    flyout.Hide();
    Pump(minMs: 100);

    // The row, the popup and the page's help.
    var lapsShown = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == Loc.T(plan.LapsText));
    Check(plan.LapsText == $"{laps} LAPS" && ToolTip.GetTip(lapsShown) is string tip && (tip == plan.Basis || tip == Loc.T(plan.Basis)), $"the row says from how many laps ({lapsShown.Text}), its tip how they are used");
    Check(plan.Stretches.All(s => s.Rows.Any(r => r.Label == "YOU RAN") == s.Deploys), $"a zone says what was run in it: {string.Join(", ", plan.Stretches.Where(s => s.Deploys).Select(s => s.Rows.First(r => r.Label == "YOU RAN").Value))}");
    Check(budget.Length > 0 && hub.PageHelp.Contains(budget), "the page's help has the battle budget");
    CheckOnThisSession();

    var model = view.GetVisualDescendants().OfType<CarModelPanel>().Single(p => p.IsEffectivelyVisible);
    Check(!model.IsOpen && hub.CarModel is { HasModel: true, DeployChart: null, AlongLapChart: null }, "what the car model learned is closed at first, its charts not built");
    var mapHeight = view.GetVisualDescendants().OfType<DeployMap>().Single(m => m.IsEffectivelyVisible).Bounds.Height;
    model.IsOpen = true;
    Pump(minMs: 400);
    var charts = model.GetVisualDescendants().OfType<TelemetryPlot>().Count(p => p.IsEffectivelyVisible);
    Check(charts == 2 && hub.CarModel.Fits.Count > 0, $"opened, it has {hub.CarModel.Fits.Count} fits and {charts} charts");
    Check(Math.Abs(view.GetVisualDescendants().OfType<DeployMap>().Single(m => m.IsEffectivelyVisible).Bounds.Height - mapHeight) < 1, "and the map keeps its size");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 200);
        CheckNothingCut(view, $"the car model at {width} px");
    }

    var page = model.FindAncestorOfType<ScrollViewer>()!;
    page.Offset = new Vector(0, model.TranslatePoint(default, (Visual)page.Content!)!.Value.Y);
    Pump(minMs: 200);
    Capture(window, "28h-hub-car-model");
    model.IsOpen = false;
    Pump(minMs: 100);

    // The game goes on to the next session while recording: the one that ended joins, on the page and for the overlay.
    Seed(new SimulationOptions
    {
        Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(11), TrackId = 11, Laps = 2, TickRateHz = 30, Seed = 41, SessionUid = 1041,
    }, "Next");
    Until(all + 1);
    Check(hub.ErsSessionsText == $"{all + 1} OF {all + 1} SESSIONS" && overlay.Status == OverlaySays(all + 1), $"a session that ended by the game going on to the next joins both ({hub.ErsSessionsText}; {overlay.Status})");

    // With too few laps in the ticked sessions, the plan is on the one being driven, and says so.
    void CheckOnThisSession()
    {
        var sessions = runtime.Hub.SessionsAsync(GameFormat.F1_26, 11);
        Pump(sessions);
        var live = sessions.Result.Where(s => s.Recording is { } r && r.Id == runtime.Recorder.ActiveRecordingId).ToList();
        var carModel = runtime.Hub.BuildErsModelAsync(GameFormat.F1_26, 11);
        Pump(carModel);
        var driven = runtime.Hub.ErsPlanLapsAsync(carModel.Result, live, [], runtime.Recorder.ActiveRecordingId);
        Pump(driven);
        var own = new EnergyPlanViewModel(services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EnergyPlanViewModel>>());
        Pump(own.SetSessionAsync(driven.Result.ToInputs(carModel.Result), driven.Result.Unavailable));
        Check(own.LapsText == $"{driven.Result.DrivenLaps} LAPS · THIS SESSION" && driven.Result.DrivenLaps >= 3, $"on the session being driven it says so ({own.LapsText})");
    }
}

// A race being driven, and the tyre sets the game sent: the plans start on its set and are read again after a lap; then the
// sets a qualifying left, until the race of that weekend is recorded.
void CheckHubLive(Window window, HubView view)
{
    var (hub, plans) = (vm.Hub, vm.Hub.Plans);
    var live = runtime.Recorder.ActiveRecordingId!.Value;
    void Settled() => PumpUntil(() => !hub.IsFilling && !hub.IsBusy && hub.Facts.All.All(f => f.Value != "…"));
    void Read()
    {
        Pump(hub.LoadAsync(), 100);
        Settled();
    }

    void Record(SimulationOptions options, string name)
    {
        Seed(options with { Format = GameFormat.F1_26, Track = runtime.Tracks.ForTrackId(11), TrackId = 11, TickRateHz = 30 }, name);
        runtime.Recorder.Stop();
        Pump(runtime.Store.FlushAsync(), 300);
        Read();
    }

    RacePlansPanel Panel() => view.GetVisualDescendants().OfType<RacePlansPanel>().Single(p => p.IsEffectivelyVisible);
    WrapPanel Setup() => Panel().GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Name == "Setup");
    ToggleSwitch? Switch() => Setup().GetVisualDescendants().OfType<ToggleSwitch>().SingleOrDefault(t => t.IsEffectivelyVisible);
    int Counts() => Setup().GetVisualDescendants().OfType<CompoundBadge>().Count(b => b.IsEffectivelyVisible);
    string Shown() => string.Join(" ", Switch()?.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text?.Length > 0).Select(t => t.Text).Distinct() ?? []);

    // The race being recorded: a long one of 6 laps, the finished ones here have no length.
    runtime.Store.UpdateRecording(live, sessionLength: F1Telemetry.Protocol.Lookups.RaceLengths.Long);
    Pump(runtime.Store.FlushAsync());
    (plans.SoftSets, plans.MediumSets, plans.HardSets) = (5, 2, 1);
    hub.Page = HubPage.Strategy;
    Read();
    Check(plans.SelectedStart is { } start && start.Label.StartsWith("FITTED: ", StringComparison.Ordinal) && plans.UsesGameSets, $"a race being recorded starts on the set fitted ({plans.SelectedStart?.Label})");
    Check(plans.SetsSource.StartsWith("SETS FROM GAME · Race · ", StringComparison.Ordinal), $"and is planned on its own sets ({plans.SetsSource}: {plans.GameSets})");
    Check(plans.SelectedRaceLength?.Length == F1Telemetry.Protocol.Lookups.RaceLengths.Long, $"for its own length ({plans.SelectedRaceLength?.Label}, {plans.RaceLaps} laps)");
    CheckNothingCut(view, "the strategy of a race being driven");

    // After a lap the page on screen is read again, and nothing else.
    var read = new Dictionary<string, int> { ["sessions"] = 0, ["strategy"] = 0, ["energy"] = 0 };
    hub.Sessions.CollectionChanged += (_, e) => read["sessions"] += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;
    plans.Compounds.CollectionChanged += (_, e) => read["strategy"] += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;
    hub.PropertyChanged += (_, e) => read["energy"] += e.PropertyName == nameof(HubViewModel.ErsSessions) ? 1 : 0;
    string After(Action? before = null)
    {
        foreach (var key in read.Keys.ToList())
        {
            read[key] = 0;
        }

        before?.Invoke();
        Pump(hub.FollowLapAsync(), 300);
        return string.Join(", ", read.Where(r => r.Value > 0).Select(r => $"{r.Key} {r.Value}"));
    }

    hub.LiveReread = TimeSpan.Zero;
    plans.SelectedRaceLength = plans.RaceLengthOptions.Single(o => o.Length == 0);
    Pump(minMs: 500);
    plans.RaceLaps = 14;
    plans.SelectPlanCommand.Execute(plans.Plans[1]);
    var picked = plans.SelectedPlan!.Mix;
    Check(After() == "strategy 1", $"after a lap STRATEGY is read again, on its own ({string.Join(", ", read)})");
    Check(plans is { RaceLaps: 14, SelectedRaceLength.Length: 0, SoftSets: 5, MediumSets: 2, HardSets: 1 } && plans.SelectedPlan?.Mix == picked && plans.SelectedStart?.Label.StartsWith("FITTED: ", StringComparison.Ordinal) == true,
        $"with the race as it was set up ({plans.RaceLaps} laps, {plans.SelectedRaceLength?.Label}, {plans.SelectedPlan?.Mix})");
    hub.LiveReread = TimeSpan.FromMinutes(1);
    Check(After() == "", "but not twice within a minute");
    hub.LiveReread = TimeSpan.Zero;
    Check(After(() => hub.IsShown = false) == "", "nor while another page of the app is on screen");
    hub.IsShown = true;

    hub.Page = HubPage.Energy;
    Pump(minMs: 100);
    Settled();
    Check(After() == "energy 1", $"ENERGY, when it is on screen ({string.Join(", ", read)})");
    PumpUntil(() => !hub.EnergyPlan.IsBusy);
    hub.Page = HubPage.Sessions;
    Pump(minMs: 100);
    hub.Sessions[^1].IsChecked = true;
    Check(After() == "sessions 1" && hub.Sessions[^1].IsChecked, $"SESSIONS, its ticks kept ({string.Join(", ", read)})");
    Pump(hub.SaveCommand.ExecuteAsync(null), 300);
    Check(hub.IsPreviewing && After() == "" && hub.IsPreviewing, "nothing with the preview of a save open");
    hub.CancelPreviewCommand.Execute(null);
    hub.OpenTrackCommand.Execute(hub.Tracks.First(t => !t.IsOpen));
    Settled();
    Check(After() == "", "and nothing at a track that isn't being driven");
    hub.OpenTrackCommand.Execute(hub.Tracks.First(t => !t.IsOpen));
    Settled();
    hub.Page = HubPage.Strategy;

    // The race over, the sets typed in are back.
    runtime.Recorder.Stop();
    Pump(runtime.Store.FlushAsync(), 300);
    Read();
    Check(plans is { HasGameSets: false, UsesCounts: true, SoftSets: 5, MediumSets: 2, HardSets: 1 } && plans.SelectedStart?.Set is null && Switch() is null,
        $"the race recorded, its sets are gone and the ones typed in are back ({plans.SoftSets}, {plans.MediumSets}, {plans.HardSets}, {plans.SelectedStart?.Label})");

    Record(new SimulationOptions { SessionType = 5, Laps = 3, PitLaps = [2], Seed = 21, SessionUid = 1021 }, "Qualifying");
    var source = $"SETS FROM GAME · Qualifying 1 · {DateTime.Now.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)}";
    Check(plans.SetsSource == source && Shown() == Loc.T(source) && plans.UsesGameSets && Counts() == 0, $"after a qualifying the row names it ({Shown()}: {plans.GameSets})");
    Check(plans.SelectedStart?.Set is null && plans.StartChoices.Any(c => c.Label.StartsWith("FITTED: ", StringComparison.Ordinal)) && plans.StartChoices.Any(c => c is { ManualWear: false } && c.Label.StartsWith("USED ", StringComparison.Ordinal)),
        $"the race can start on its fitted and used sets ({string.Join(", ", plans.StartChoices.Select(c => c.Label))})");
    foreach (var (width, height) in new[] { (1100, 700), (1440, 900) })
    {
        (window.Width, window.Height) = (width, height);
        Pump(minMs: 200);
        CheckNothingCut(view, $"the game's sets at {width} px");
        var over = Setup().GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.TranslatePoint(new Point(t.Bounds.Width, 0), Setup())!.Value.X > Setup().Bounds.Width + 0.5).Select(t => t.Text);
        Check(!over.Any(), $"and the whole row is inside its panel{string.Concat(over.Select(t => ", not " + t))}");
        Capture(window, width == 1440 ? "27c-hub-strategy-game-sets" : "27c-hub-strategy-game-sets-small");
    }

    // While a practice or qualifying is driven the fitted set wears: it stays picked, whatever its wear.
    plans.SelectedStart = plans.StartChoices.First(c => c.Label.StartsWith("FITTED: ", StringComparison.Ordinal));
    var (fitted, qualifying) = (plans.SelectedStart.Label, runtime.Store.GetRecordingsAsync());
    Pump(qualifying);
    var snapshots = runtime.Store.GetTyreSetsAsync(qualifying.Result[0].Id);
    Pump(snapshots);
    var last = snapshots.Result[^1];
    runtime.Store.AppendTyreSets(qualifying.Result[0].Id, last with { SessionTime = last.SessionTime + 90, Sets = [.. last.Sets.Select((s, i) => i == last.FittedIndex ? s with { Wear = (byte)(s.Wear + 9) } : s)] });
    Pump(runtime.Store.FlushAsync());
    Read();
    Check(plans.SelectedStart?.Label is { } worn && worn != fitted && worn.StartsWith("FITTED: ", StringComparison.Ordinal), $"the fitted set stays picked while it wears ({fitted}, {plans.SelectedStart?.Label})");
    plans.SelectedStart = plans.StartChoices[0];

    Switch()!.IsChecked = false;
    Pump(minMs: 200);
    Check(plans is { UsesCounts: true, SoftSets: 5 } && Counts() == 3, $"its switch goes to the counts ({Counts()} compounds)");
    Switch()!.IsChecked = true;
    Pump(minMs: 200);
    Check(plans.UsesGameSets && Counts() == 0, "and back");

    Record(new SimulationOptions { Laps = 4, PitLaps = [2], Seed = 22, SessionUid = 1022 }, "Race");
    Check(plans is { HasGameSets: false, UsesCounts: true, SoftSets: 5, MediumSets: 2, HardSets: 1 } && Counts() == 3, "and with that weekend's race recorded the counts are back again, unchanged");
}

// A map's tags stay on it and apart; every stretch's details stay on it and off the stretch.
void CheckMap(DeployMap map, string where)
{
    var area = new Rect(map.Bounds.Size);
    var tags = map.TagRects;
    var zones = map.Stretches!.Count(s => s.Stretch.Zone is not null);
    Check(tags.Count == zones && zones > 0 && tags.All(area.Contains) && !tags.Where((t, i) => tags.Skip(i + 1).Any(t.Intersects)).Any(),
        $"{where}: {tags.Count} tags for {zones} zones, on the map and apart");
    var bad = new List<string>();
    foreach (var stretch in map.Stretches!)
    {
        map.Show(stretch);
        Pump();
        var covered = map.PointsOf(stretch).Count(map.PopupRect.Contains);
        if (map.PopupRect.Width < 100 || !area.Contains(map.PopupRect) || covered > 0)
        {
            bad.Add($"{stretch.Title} at {map.PopupRect} covers {covered} points");
        }
    }

    map.Show(null);
    Check(bad.Count == 0, $"{where}: {map.Stretches!.Count} popups on the map and off their stretch{(bad.Count > 0 ? ", but not " + string.Join(" | ", bad) : "")}");
}

// The deploy map on a long, a round and a crowded track, with seven zones spread over the lap and one across the line.
void CheckDeployMap()
{
    foreach (var (id, name) in new[] { (11, "monza"), (10, "spa"), (5, "monaco") })
    {
        var outline = runtime.Tracks.ForTrackId(id)!;
        var centre = outline.Centerline;
        var length = Enumerable.Range(0, centre.Count).Sum(i => Math.Sqrt(Math.Pow(centre[(i + 1) % centre.Count].X - centre[i].X, 2) + Math.Pow(centre[(i + 1) % centre.Count].Z - centre[i].Z, 2)));
        var count = (int)(length / F1Telemetry.Core.Energy.LapProfile.Step);
        var lap = count * F1Telemetry.Core.Energy.LapProfile.Step;
        var (x, z) = outline.AlongCenterline(F1Telemetry.Core.Energy.LapProfile.Step, count + 1)!.Value;
        var modes = new int[count];
        var zones = Enumerable.Range(0, 7).Select(i =>
        {
            var from = (int)((i + 0.4) * count / 7);
            var to = from + count / 11 + (i == 6 ? count / 30 : 0);
            var choice = new F1Telemetry.Core.Energy.DeployOption(1 + i % 3, 0, UntilFraction: i % 2 == 0 ? null : 2 / 3.0);
            for (var s = from; s < to; s++)
            {
                modes[s % count] = choice.UntilFraction is null || s - from < (to - from) * 2 / 3 ? choice.First : 0;
            }

            const double step = F1Telemetry.Core.Energy.LapProfile.Step;
            return new F1Telemetry.Core.Energy.ZonePlan(i + 1, from * step, to * step, choice, 2_000_000, 800_000, 10, 10.1) { LapLength = lap };
        }).ToList();
        var stores = Enumerable.Repeat(800_000.0, count).ToArray();
        var plan = new F1Telemetry.Core.Energy.LapPlan(F1Telemetry.Core.Energy.PlanKind.Race, 2_000_000, 2_000_000, 80, zones, modes, stores) { StartsAtLine = false };
        var stretches = F1Telemetry.Core.Energy.PlanStretches.Of(plan, lap).Select((s, i) => new StretchViewModel(s, lap, s.Zone is null ? "" : F1Telemetry.Core.Energy.DeployModes.Name(i % 4))).ToList();
        var line = Enumerable.Range(0, count + 1).Select(i => new TelemetrySample { LapDistance = i * F1Telemetry.Core.Energy.LapProfile.Step, WorldPosX = x[i], WorldPosZ = z[i] }).ToList();
        foreach (var (width, height) in new[] { (1016, 450), (676, 300) })
        {
            var popup = new ZonePopup();
            var map = new DeployMap { Outline = outline, Line = line, Stretches = stretches, Child = popup };
            var window = new Window { Width = width, Height = height, Content = map };
            window.Show();
            Pump(minMs: 50);
            CheckMap(map, $"{name} at {width} x {height}");
            map.Show(stretches.First(s => s.Stretch.Zone?.Number == 7));
            Capture(window, $"36-map-{name}{(width < 1000 ? "-small" : "")}");

            // Zoomed in round its middle, then back with a double click.
            var before = map.TagRects.ToList();
            for (var i = 0; i < 8; i++)
            {
                window.MouseWheel(new Point(width / 2.0, height / 2.0), new Vector(0, 1), Avalonia.Input.RawInputModifiers.None);
            }

            Pump();
            Check(map.TagRects.Count < before.Count || !map.TagRects.SequenceEqual(before), $"{name} at {width} px: the wheel zooms ({map.TagRects.Count} tags in view)");
            for (var i = 0; i < 2; i++)
            {
                window.MouseDown(new Point(3, 3), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                window.MouseUp(new Point(3, 3), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            }

            Pump();
            Check(map.TagRects.SequenceEqual(before) && map.Shown is null, $"{name} at {width} px: a double click shows all of it again");
            window.Close();
        }
    }
}

// The setups card beside the tuner it sums up.
void CheckCard(string when, string title, string count, int? segments)
{
    var tune = vm.Hub.Tune;
    Check(tune.CardTitle == title && tune.CardCount == count && tune.HasCardProgress == segments is not null && tune.CardSegments == (segments ?? 0),
        $"the setups card {when}: {tune.CardTitle} | {tune.CardCount} | {(tune.HasCardProgress ? tune.CardSegments : "no bar")}");
}

// Nothing leaves the view or is cut by what holds it, sideways: down, the pages scroll.
void CheckNothingCut(Control view, string where)
{
    var cut = new List<string>();
    foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.TextTrimming == TextTrimming.None
                 && !string.IsNullOrWhiteSpace(t.Text ?? t.Inlines?.Text)))
    {
        var needed = text.TextWrapping == TextWrapping.NoWrap ? text.TextLayout.WidthIncludingTrailingWhitespace : text.TextLayout.Width;
        var bad = needed > text.Bounds.Width + 1.5;
        for (var holder = text.GetVisualParent(); holder is not null && holder != view.GetVisualParent() && !bad; holder = holder.GetVisualParent())
        {
            // Sideways out of sight in something that scrolls sideways isn't cut.
            if (holder is ScrollViewer { HorizontalScrollBarVisibility: not Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } sideways && sideways.Extent.Width > sideways.Viewport.Width + 1)
            {
                break;
            }

            if ((holder.ClipToBounds || holder == view) && holder is not Avalonia.Controls.Presenters.ScrollContentPresenter { CanHorizontallyScroll: true } && holder.Bounds.Width > 0)
            {
                var left = text.TranslatePoint(default, holder)!.Value.X;
                bad = left < -1.5 || left + Math.Min(needed, text.Bounds.Width) > holder.Bounds.Width + 1.5;
            }
        }

        if (bad)
        {
            cut.Add((text.Text ?? text.Inlines?.Text)!.Trim());
        }
    }

    foreach (var box in view.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible && !b.AcceptsReturn && !string.IsNullOrEmpty(b.Text)))
    {
        if (box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault() is { } typed
            && box.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } room
            && typed.TextLayout.WidthIncludingTrailingWhitespace > room.Bounds.Width + 0.5)
        {
            cut.Add($"[{box.Text}]");
        }
    }

    Check(cut.Count == 0, $"{where}: every text fits{(cut.Count > 0 ? ", but not " + string.Join(" | ", cut.Distinct().Take(12)) : "")}");
}

// The lap page beyond its first screen: zoomed, scrolled, on another tab and in a small window; stepping from lap to lap
// with real key presses, against what the page must show then.
void CheckLapPage(Window window)
{
    var page = vm.LapDetail;
    var failed = new List<string>();
    void Expect(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok " : "FAILED ") + what);
        if (!ok)
        {
            failed.Add(what);
        }
    }

    void Click(Visual target)
    {
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    }

    void Press(Avalonia.Input.Key key, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
            window.KeyRelease(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
        }
    }

    void Settle()
    {
        Pump(minMs: 200);
        for (var i = 0; page.IsLoading && i < 50; i++)
        {
            Pump(minMs: 100);
        }

        Pump(minMs: 200);
    }

    bool HasDelta() => page.Tabs[0].Rows[0] is { Name: "Delta", Hint: "" } && page.Tabs[2].Rows.Single(r => r.Name == "Battery delta").Hint.Length == 0;
    int Lap() => picked.Picks.Laps[^1].LapNumber;
    void Pick(params int[] laps)
    {
        picked.Picks = LapPicks.Of([.. laps.Select(l => new LapKey(vm.Session.Recording!.Id, l))]);
        Settle();
    }

    var rows = window.GetVisualDescendants().OfType<LapDetailView>().First().GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Rows");
    Expect(page.BandSectors.Count == 3 && page.BandCorners.Count > 0, $"three sectors, {page.BandCorners.Count} corners");
    Expect(page.Strip.Cards is [{ Label: "L2" }] && !HasDelta(), "lap 2 opens alone");

    // Every graph of a tab: its height, its cells and the lines they point at.
    var band = window.GetVisualDescendants().OfType<LapBand>().Single();
    void CheckGraphs(string tab)
    {
        Pump(minMs: 100);
        var graphs = rows.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "Row").ToList();
        var wrong = new List<string>();
        foreach (var graph in graphs)
        {
            var trace = (TraceRow)graph.DataContext!;
            var (cells, plot, columns) = (graph.GetVisualDescendants().OfType<MarkCells>().Single(), graph.GetVisualDescendants().OfType<TelemetryPlot>().Single(), graph.GetVisualDescendants().OfType<Grid>().First());
            var axes = plot.GetVisualDescendants().OfType<ScottPlot.Avalonia.AvaPlot>().Single().Plot.Axes;
            var area = new ScottPlot.PixelRect(0, (float)plot.Bounds.Width, (float)plot.Bounds.Height, 0);
            var up = cells.TranslatePoint(default, graph)!.Value.Y - plot.TranslatePoint(default, graph)!.Value.Y;
            var numbers = trace.Marks.Where(m => m.Text.Length > 0).ToList();
            var off = numbers.Zip(cells.Tags, (m, t) => Math.Abs(t.Center.Y + up - axes.Left.GetPixel(m.Value, area))).DefaultIfEmpty(9).Max();
            if (graph.Bounds.Height != TraceCatalog.RowHeight || numbers.Count != cells.Tags.Count || off > 0.5 || trace.Values.Count < 3
                || !columns.ColumnDefinitions.Select(c => c.ActualWidth).SequenceEqual([142, columns.Bounds.Width - 244, 102]))
            {
                wrong.Add($"{trace.Name} ({graph.Bounds.Height:0.0} px high, {off:0.00} px off, {trace.Values.Count} values, {string.Join("/", columns.ColumnDefinitions.Select(c => c.ActualWidth))})");
            }

            if (page.BandCorners.Count > 0 && Math.Abs(band.TranslatePoint(new Point(band.PixelAt(page.BandCorners[0].X0) ?? -99, 0), graph)!.Value.X
                    - plot.TranslatePoint(new Point(axes.Bottom.GetPixel(page.BandCorners[0].X0, area), 0), graph)!.Value.X) > 0.5)
            {
                wrong.Add(trace.Name + " (its corners aren't under the band's)");
            }
        }

        Expect(graphs.Count == page.SelectedTab!.Rows.Count && wrong.Count == 0, $"{tab}: {graphs.Count} graphs of one height, each number at its line{(wrong.Count > 0 ? ", but not " + string.Join(" | ", wrong) : "")}");
        CheckNothingCut(rows, $"{tab}'s graphs");
    }

    CheckGraphs("one lap");
    Expect(new[] { page.Tabs[0].Rows[0], page.Tabs[2].Rows.Single(r => r.Name == "Battery delta") }.All(r => r.Hint == "Pick a second lap to see the gap" && r.Marks.Any(m => m.Value == 0)), "the gaps say how to get one");
    var alone = page.Tabs.Select(t => string.Join(",", t.Rows.Select(r => r.Name))).ToList();
    Pick(2, 1);
    Expect(HasDelta(), "a second lap has a gap");
    Expect(page.Tabs.Select(t => string.Join(",", t.Rows.Select(r => r.Name))).SequenceEqual(alone), "and no graph has moved");
    CheckGraphs("driving");
    var driving = page.Tabs[0].Rows;
    Expect(driving.Take(6).Select(r => r.Name).SequenceEqual(["Delta", "Speed", "Throttle", "Brake", "Gear", "Steering"]) && 6 * TraceCatalog.RowHeight <= rows.Viewport.Height, $"delta and the five inputs fit without scrolling (504 of {rows.Viewport.Height:0} px)");
    Expect(driving.Single(r => r.Name == "Race position").Marks.All(m => m.Value >= 1 || m.Text.Length == 0), "there is no P0");
    Expect(page.Tabs[2].Rows.Single(r => r.Name == "Deploy mode").Marks.Count == 4 && page.Tabs[2].Rows.Single(r => r.Name == "Overtake / aero").Marks.Count == 2, "a mode has a cell for each thing it can be");

    // The pointer on a chart: pointing redraws no trace, and Ctrl + wheel, a drag and a double-click move every row.
    var plots = rows.GetVisualDescendants().OfType<ScottPlot.Avalonia.AvaPlot>().ToList();
    var pointed = plots[1];
    Point On(double share) => pointed.TranslatePoint(new Point(pointed.Bounds.Width * share, pointed.Bounds.Height / 2), window)!.Value;
    int Drawn() => plots.Sum(p => p.Plot.RenderManager.RenderCount);
    (double Left, double Right) InView(ScottPlot.Avalonia.AvaPlot plot) => plot.Plot.Axes.GetLimits() is var limits ? (limits.Left, limits.Right) : default;
    // A row scrolled out of sight takes the shared range only when it comes back.
    List<ScottPlot.Avalonia.AvaPlot> OnScreen() => [.. plots.Where(p => p.TranslatePoint(default, rows) is { } at && at.Y + p.Bounds.Height > 0 && at.Y < rows.Viewport.Height)];
    bool Together() => OnScreen().All(p => InView(p) == InView(pointed));

    // In the app a chart is drawn on the render thread, here on this one. Draw one elsewhere, just moved and under the pointer:
    // an exception there would stop the whole window from being drawn.
    string DrawnElsewhere()
    {
        var (left, right) = InView(pointed);
        pointed.Plot.Axes.SetLimitsX(left + (right - left) * 0.1, right - (right - left) * 0.1);
        try
        {
            Task.Run(() =>
            {
                using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo((int)pointed.Bounds.Width, (int)pointed.Bounds.Height));
                pointed.Plot.Render(surface.Canvas, (int)pointed.Bounds.Width, (int)pointed.Bounds.Height);
            }).GetAwaiter().GetResult();
            return "";
        }
        catch (Exception e)
        {
            return $" ({e.GetType().Name}: {e.Message})";
        }
        finally
        {
            pointed.Plot.Axes.SetLimitsX(left, right);
        }
    }

    var values = page.Tabs[0].Rows[1].Values;
    window.MouseMove(On(0.4), Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 300);
    window.CaptureRenderedFrame();
    var (drawn, shown) = (Drawn(), values[0].Shown.Text);

    // A dot on each lap's line, at the cursor.
    var speedPlot = pointed.FindAncestorOfType<TelemetryPlot>()!;
    var dots = speedPlot.DotsAt(page.ChartSync.CursorX!.Value);
    var plotArea = new ScottPlot.PixelRect(0, (float)pointed.Bounds.Width, (float)pointed.Bounds.Height, 0);
    Expect(dots.Count == 2 && dots.Zip(speedPlot.Model!.Series).All(p => Math.Abs(p.First.At.Y - pointed.Plot.Axes.Left.GetPixel(p.Second.Y[F1Telemetry.Core.Analytics.LapTrace.NearestIndex(p.Second.X, page.ChartSync.CursorX!.Value)], plotArea)) < 3
        && Math.Abs(p.First.At.X - pointed.Bounds.Width * 0.4) < 1), $"each lap has its dot on its line ({string.Join(", ", dots.Select(d => $"{d.At.X:0};{d.At.Y:0}"))})");
    window.MouseMove(On(0.6), Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 100);
    window.CaptureRenderedFrame();
    Expect(Drawn() == drawn, $"pointing at a chart redraws no trace ({Drawn() - drawn} redrawn)");
    Expect(speedPlot.DotsAt(page.ChartSync.CursorX!.Value) is [{ } moved, ..] && Math.Abs(moved.At.X - pointed.Bounds.Width * 0.6) < 1, "the dots go with the cursor");
    Expect(ReferenceEquals(page.Tabs[0].Rows[1].Values, values) && values[0].Shown.Text != shown, $"the values follow the cursor in place ({shown}, {values[0].Shown.Text})");

    var whole = InView(pointed);
    window.MouseWheel(On(0.6), new Vector(0, 3), Avalonia.Input.RawInputModifiers.Control);
    Pump(minMs: 100);
    var zoomed = InView(pointed);
    var error = DrawnElsewhere();
    Expect(error == "", "a chart that was zoomed is drawn on another thread" + error);
    Expect(zoomed.Right - zoomed.Left < whole.Right - whole.Left && Together(), $"Ctrl + wheel zooms every row ({zoomed.Left:0} to {zoomed.Right:0} m)");
    window.CaptureRenderedFrame();
    Expect(Drawn() >= drawn + plots.Count(p => p.TranslatePoint(default, rows) is { Y: >= 0 } at && at.Y < rows.Viewport.Height), "a zoom redraws the rows on screen");

    window.MouseDown(On(0.6), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    window.MouseMove(On(0.5), Avalonia.Input.RawInputModifiers.LeftMouseButton);
    window.MouseUp(On(0.5), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 100);
    Expect(InView(pointed).Left > zoomed.Left && Together(), "a drag pans every row");

    window.MouseDown(On(0.5), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    window.MouseMove(On(20), Avalonia.Input.RawInputModifiers.LeftMouseButton);
    window.MouseUp(On(20), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    Pump(minMs: 100);
    Expect(InView(pointed).Left == whole.Left && Math.Abs(InView(pointed).Right - whole.Left - (zoomed.Right - zoomed.Left)) < 0.01 && Together(), "a drag past the start stops there, as wide as before");

    page.ChartSync.ShowAll();
    Pump(minMs: 600); // not a double-click with the last press
    Click(pointed);
    Click(pointed);
    Expect(InView(pointed) == whole && page.ChartSync.XRange is null && Together(), "a double-click shows the whole lap");

    var hidden = plots.Except(OnScreen()).ToList();
    var hiddenDrawn = hidden.Select(p => p.Plot.RenderManager.RenderCount).ToList();
    var hiddenViews = hidden.Select(InView).ToList();
    page.ChartSync.SetXRange(window, 500, 1500);
    page.ChartSync.SetCursor(window, 700);
    Capture(window, "03b-lap-zoom");
    var speedRow = page.Tabs[0].Rows.ToList().FindIndex(r => r.Name == "Speed");
    var speed = page.Tabs[0].Rows[speedRow].Chart.Series[^1];
    var line = plots[speedRow].Plot.GetPlottables().OfType<ThinLine>().LastOrDefault();
    Expect(line is { Drawn: > 2 } && line.Drawn < speed.X.Length / 3, $"zoomed in, the speed line is drawn from the points that show ({line?.Drawn} of {speed.X.Length})");
    var sample = speed.Y[F1Telemetry.Core.Analytics.LapTrace.NearestIndex(speed.X, 700)];
    var speedShown = page.Tabs[0].Rows[speedRow].Values[0].Shown.Text;
    Expect(speedShown.StartsWith(sample.ToString("0", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), $"the value at the cursor is the recorded one ({speedShown}, {sample})");
    Expect(hidden.Count > 0 && hidden.Select(p => p.Plot.RenderManager.RenderCount).SequenceEqual(hiddenDrawn) && hidden.Select(InView).SequenceEqual(hiddenViews), $"{hidden.Count} rows out of sight aren't touched by a zoom");
    rows.Offset = rows.Offset.WithY(10_000);
    Pump(minMs: 100);
    window.CaptureRenderedFrame();
    Expect(OnScreen().Contains(hidden[^1]) && hidden.Intersect(OnScreen()).All(p => InView(p) == (500, 1500)), "scrolled to, they show the shared range");
    rows.Offset = default;
    Pump(minMs: 100);

    // Held →: the last picked lap goes three on at once, over the one already picked, and only the last one loads; the zoom stays.
    Press(Avalonia.Input.Key.Right, 3);
    Expect(Lap() == 5 && picked.Picks.Laps[0].LapNumber == 2, "→ three times takes lap 1 past lap 2 to lap 5");
    Settle();
    var fifth = vm.Session.Laps.First(l => l.Lap.LapNumber == 5).Lap;
    Expect(page.Strip.Cards[1] is { Label: "L5" } card && card.Time == F1Telemetry.Core.Formatting.TimeFormat.Lap(fifth.LapTimeMs), "lap 5 is on the page");
    Expect(page.ChartSync.XRange is { Left: 500, Right: 1500 }, "the zoom stays from lap to lap");
    Press(Avalonia.Input.Key.Left, 4);
    Settle();
    Expect(Lap() == 1 && page.Strip.Cards[1].Label == "L1", "← goes back to lap 1 and stops there");

    page.ChartSync.ShowAll();
    page.ChartSync.SetCursor(window, 2200);
    rows.Offset = rows.Offset.WithY(10_000);
    Capture(window, "03c-lap-rows-below");
    var below = rows.Offset.Y;
    Press(Avalonia.Input.Key.Right);
    Settle();
    Expect(below > 0 && Math.Abs(rows.Offset.Y - below) < 1, "another lap keeps the rows where they were scrolled to");
    Press(Avalonia.Input.Key.Left);
    Settle();
    Press(Avalonia.Input.Key.D2);
    Pump(minMs: 100);
    Expect(page.SelectedTab?.Name == "TYRES" && rows.Offset.Y == 0, "2 opens the tyres at their first row");
    Capture(window, "03d-lap-tyres");
    CheckGraphs("tyres");
    Press(Avalonia.Input.Key.D3);
    Capture(window, "03f-lap-energy");
    CheckGraphs("energy");
    Press(Avalonia.Input.Key.D4);
    Capture(window, "03g-lap-health");
    CheckGraphs("health");
    Press(Avalonia.Input.Key.D5);
    Capture(window, "03h-lap-trajectory");
    Press(Avalonia.Input.Key.D1);
    var axis = window.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, page.SetAxisCommand)).ToList();
    Click(axis.Single(b => Equals(b.CommandParameter, XAxisMode.LapTime)));
    Pump(minMs: 100);
    Expect(page.IsTimeAxis && page.Tabs[0].Rows[1].Chart.XIsTime, "LAP TIME puts the graphs along the lap's time");
    page.ChartSync.SetCursor(window, 30);
    rows.Offset = default;
    Capture(window, "03i-lap-time-axis");
    Click(axis.Single(b => Equals(b.CommandParameter, XAxisMode.Distance)));
    Pump(minMs: 100);
    Expect(!page.IsTimeAxis, "DISTANCE puts them back");

    // The keys go on working after a click whose target then goes away: a card's ✕, a replaced row.
    Click(window.GetVisualDescendants().OfType<Button>().Last(b => b.Name == "TakeOff"));
    Settle();
    Press(Avalonia.Input.Key.Right);
    Settle();
    Expect(page.Strip.Cards is [{ Label: "L3" }], "→ works after a lap was taken off");
    Click(rows.GetVisualDescendants().OfType<F1Telemetry.App.Controls.TelemetryPlot>().First());
    Press(Avalonia.Input.Key.D2);
    Pump(minMs: 100);
    Press(Avalonia.Input.Key.D1);
    Pump(minMs: 100);
    Expect(page.SelectedTab?.Name == "DRIVING", "the number keys work after a click on a row");

    // The lap being driven: no lap time, and the sectors and corners of a whole one as far as it got.
    Pick(6);
    Expect(page.HasData && page.Strip.Cards[0].Time == "-" && page.BandCorners.Count > 0, $"the lap being driven opens, with {page.BandSectors.Count} sectors");
    Capture(window, "03j-lap-live");

    Pick(2, 1);
    (window.Width, window.Height) = (1100, 700);
    Capture(window, "03e-lap-small");
    (window.Width, window.Height) = (1440, 900);
    Press(Avalonia.Input.Key.Escape);
    Expect(vm.SelectedTab == MainTab.Laps && vm.ShowRecordings, "Esc goes back to the lap list, with the recordings beside it");
    vm.SelectedTab = MainTab.LapDetail;
    if (failed.Count > 0)
    {
        throw new InvalidOperationException("Lap page: " + string.Join("; ", failed));
    }
}

// Picking laps with real clicks: boxes, cards, laps of another session, and what the page does when laps come and go.
void CheckLapPicks(Window window)
{
    var page = vm.LapDetail;
    var strip = page.Strip;
    var open = vm.Session.Recording!;
    var view = window.GetVisualDescendants().OfType<LapDetailView>().First();
    void Click(Visual target)
    {
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    }

    void Press(Avalonia.Input.Key key)
    {
        window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
        window.KeyRelease(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
    }

    void Settle()
    {
        Pump(minMs: 100);
        PumpUntil(() => !page.IsLoading, 20);
    }

    List<Button> Named(string name) => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == name)];
    Button Box(int lap) => Named("Box").Single(b => ((LapBoxViewModel)b.DataContext!).Lap.LapNumber == lap);
    string Laps() => string.Join(" ", strip.Cards.Select(c => c.Letter + c.Label));
    var delta = page.Tabs[0].Rows;

    // The same laps in the same colours everywhere, once the page has settled.
    void Same(string when, string laps)
    {
        delta = page.Tabs[0].Rows;
        var colours = Palette.LapHex.Take(strip.Cards.Count).ToList();
        string[] labels = [.. strip.Cards.Select(c => c.Label)];
        var boxes = strip.Boxes.Where(b => b.Letter.Length > 0).OrderBy(b => b.Letter).Select(b => b.Letter + "L" + b.Lap.LapNumber);
        var own = strip.Cards.Where(c => c.Key.RecordingId == open.Id).Select(c => c.Letter + c.Label);
        Check(Laps() == laps && strip.Cards.Select(c => c.Color).SequenceEqual(colours) && boxes.SequenceEqual(own)
            && delta.All(r => r.Values.Where(v => v.Shown.Name.Length > 0).Select(v => v.Shown.Name).SequenceEqual(labels) && r.Chart.Series.Reverse().Select(s => s.Color).SequenceEqual(colours))
            && page.MapLaps.Select(l => l.Color).SequenceEqual(colours) && Named("Card").Count == colours.Count,
            $"{when}: {Laps()} on boxes, cards, lines, cells and map ({string.Join(" ", boxes)}; {string.Join(" ", delta[1].Values.Select(v => v.Shown.Name))})");
    }

    Settle();
    Same("lap 2 opens alone", "AL2");
    Click(Box(2));
    Settle();
    Same("a click on the last picked lap does nothing", "AL2");
    Click(Box(4));
    Settle();
    Click(Box(1));
    Settle();
    Same("clicks on two other boxes add them", "AL2 BL4 CL1");
    CheckNothingCut(view, "three laps picked");
    Capture(window, "03p-lap-three");

    // The cards without the mouse on the graphs, then with it.
    string Ms(uint ms) => F1Telemetry.Core.Formatting.TimeFormat.Sector(ms);
    LapRecord Lap(int number) => vm.Session.ClassifiedLaps.Single(l => l.LapNumber == number);
    Check(strip.Cards.All(c => !c.IsReading && c.Sectors.SequenceEqual([Ms(Lap(c.Key.LapNumber).Sector1Ms), Ms(Lap(c.Key.LapNumber).Sector2Ms), Ms(Lap(c.Key.LapNumber).Sector3Ms)])),
        $"the cards show the sector times ({string.Join(" ", strip.Cards[0].Sectors)})");
    double Gap(LapCardViewModel card) => double.Parse(card.Gap.Replace('−', '-').Replace("±", ""), System.Globalization.CultureInfo.InvariantCulture);
    Check(strip.Cards[0].Gap == "REF" && strip.Cards.Skip(1).All(c => Math.Abs(Gap(c) - ((double)Lap(c.Key.LapNumber).LapTimeMs - Lap(2).LapTimeMs) / 1000) < 0.0006), $"and the lap's gap to lap A ({string.Join(" ", strip.Cards.Select(c => c.Gap))})");
    page.ChartSync.SetCursor(window, 1500);
    Pump(minMs: 100);
    Check(strip.Cards.Select((c, i) => c.IsReading && c.Gap == delta[0].Values[i].Shown.Text && c.Speed == delta[1].Values[i].Shown.Text && c.Gear == delta[4].Values[i].Shown.Text).All(ok => ok)
        && strip.Cards.All(c => c.Throttle is >= 0 and <= 1 && c.Brake is >= 0 and <= 1 && c.Steering is >= -1 and <= 1), $"at the mouse they show what the cells do ({string.Join(" | ", strip.Cards.Select(c => $"{c.Gap} {c.Speed} {c.Gear} {c.Throttle:0.00}"))})");
    CheckNothingCut(view, "the cards at the mouse");
    Capture(window, "03q-lap-reading");
    Check(strip.Cards[1].Tip.Contains(F1Telemetry.Core.Localization.Loc.T(Lap(4).Compound)) && strip.Cards[1].Tip.Contains("#" + open.Id), $"a card's tip has the tyre, its age and the session ({strip.Cards[1].Tip.ReplaceLineEndings(" / ")})");

    // Four, then no more; another A; off again.
    page.ChartSync.SetXRange(window, 500, 1500);
    Click(Box(5));
    Settle();
    Same("a fourth lap", "AL2 BL4 CL1 DL5");
    CheckNothingCut(view, "four laps picked");
    var full = Box(3);
    Check(!full.IsEffectivelyEnabled && ToolTip.GetShowOnDisabled(full) && F1Telemetry.Core.Localization.Loc.T("Take a lap off first: up to four can be compared.") is var why && ((string)ToolTip.GetTip(full)!).Contains(why)
        && Box(4).IsEffectivelyEnabled, $"the other boxes can't be clicked and say why ({ToolTip.GetTip(full)})");
    Click(full);
    Settle();
    Same("a click on one does nothing", "AL2 BL4 CL1 DL5");
    Click(Named("Card")[2]);
    Settle();
    Same("a click on a card makes it A", "AL1 BL2 CL4 DL5");
    page.ChartSync.SetCursor(window, null);
    Pump(minMs: 100);
    Check(strip.Cards.Skip(1).All(c => Math.Abs(Gap(c) - ((double)Lap(c.Key.LapNumber).LapTimeMs - Lap(1).LapTimeMs) / 1000) < 0.0006), $"and the gaps are measured from it ({string.Join(" ", strip.Cards.Select(c => c.Gap))})");
    page.SelectedTab = page.Tabs[4];
    Capture(window, "03r-lap-trajectories");
    page.SelectedTab = page.Tabs[0];
    Click(Named("TakeOff")[1]);
    Settle();
    Same("✕ takes a lap off and the later ones move up", "AL1 BL4 CL5");
    Click(Box(5));
    Settle();
    Same("so does a click on its box", "AL1 BL4");
    Check(page.ChartSync.XRange is { Left: 500, Right: 1500 }, "the zoom stays through all of it");
    page.ChartSync.ShowAll();

    // Five clicks without waiting: the page ends where the last one left it.
    foreach (var lap in new[] { 2, 3, 4, 5, 2 })
    {
        Click(Box(lap));
    }

    Settle();
    Same("five clicks at once", "AL1 BL3 CL5");
    Check(delta[1].Values[1].Shown.Name == "L3" && strip.Cards.All(c => c.Time == F1Telemetry.Core.Formatting.TimeFormat.Lap(Lap(c.Key.LapNumber).LapTimeMs)), "each time belongs to its lap");

    // A lap of another session.
    var (corners, sectors) = (page.BandCorners.ToList(), page.BandSectors.Select(s => s.Label).ToList());
    Click(Named("Others").Single());
    PumpUntil(() => page.Others.Sessions.Count > 0, 20);
    var expected = vm.Sessions.Rows.Where(r => !r.IsHubOnly && r.Info.TrackId == open.TrackId && r.Info.Format == open.Format && r.Info.Id != open.Id).Select(r => r.Info).OrderByDescending(r => r.StartTime).Select(r => r.Id).ToList();
    Check(expected.Count >= 2 && page.Others.Sessions.Select(s => s.Recording.Id).SequenceEqual(expected), $"the other recordings of the track are listed, newest first ({string.Join(" · ", page.Others.Sessions.Select(s => s.Title))})");
    Capture(window, "03s-lap-other-sessions");
    var other = page.Others.Sessions[^1];
    Pump(page.Others.OpenCommand.ExecuteAsync(other), 200);
    Check(page.Others.Laps.Count == 12 && page.Others.Laps.Count(l => l.IsBest) == 1, $"then the laps of the one clicked ({page.Others.Laps.Count})");
    Capture(window, "03t-lap-other-laps");
    page.Others.PickCommand.Execute(page.Others.Laps[6]);
    Settle();
    Same("a lap of another session has a card and no box", $"AL1 BL3 CL5 DL7 #{other.Recording.Id}");
    CheckNothingCut(view, "a lap of another session picked");
    Capture(window, "03u-lap-of-another-session");
    Press(Avalonia.Input.Key.Right);
    Settle();
    Same("→ moves it in its own session", $"AL1 BL3 CL5 DL8 #{other.Recording.Id}");
    Press(Avalonia.Input.Key.Left);
    Settle();
    Click(Named("Card")[3]);
    Settle();
    Check(strip.Cards[0].Label == $"L7 #{other.Recording.Id}" && page.BandCorners.Select(c => (c.Number, c.X0)).SequenceEqual(corners.Select(c => (c.Number, c.X0))) && page.BandSectors.Select(s => s.Label).SequenceEqual(sectors),
        "the corners and sectors stay the open session's with it as A");

    // Recordings that go: a compared one, then the only one.
    void Drive(long recording, int lap)
    {
        foreach (var i in Enumerable.Range(0, 60))
        {
            runtime.Store.AppendSample(new TelemetrySample { RecordingId = recording, SessionTime = lap * 100 + i, LapNumber = lap, LapDistance = 5 + i * 96, Speed = 200 + i % 20, Gear = 5, Throttle = 1, WorldPosX = i, WorldPosZ = i });
        }
    }

    long Made(string name, int laps, Func<int, LapRecord>? like = null)
    {
        var id = runtime.Store.BeginRecording(new NewRecording("made-" + name, name, 11, "Monza", 15, GameFormat.F1_26));
        foreach (var lap in Enumerable.Range(1, laps))
        {
            Drive(id, lap);
            runtime.Store.UpsertLap(id, like?.Invoke(lap) ?? new LapRecord { LapNumber = lap, LapTimeMs = (uint)(84_000 + lap * 137 % 900), Sector1Ms = 27_000, Sector2Ms = 29_000, Sector3Ms = 28_000, Compound = "Medium", ActualCompound = "C4", StintIndex = 0 });
        }

        runtime.Store.EndRecording(id);
        Pump(runtime.Store.FlushAsync());
        Pump(vm.RefreshRecordingsCommand.ExecuteAsync(null), 200);
        return id;
    }

    void Delete(long id) => Pump(runtime.DeleteRecordingAsync(vm.Sessions.Rows.Single(r => r.Info.Id == id).Info), 300);
    var gone = Made("Gone", 3);
    picked.Picks = LapPicks.Of(new LapKey(open.Id, 2), new LapKey(gone, 1));
    Settle();
    Check(Laps() == $"AL2 BL1 #{gone}" && delta.Count > 0, $"a lap of a recording made since has its card ({Laps()})");
    Delete(gone);
    PumpUntil(() => strip.Cards.Count == 1, 20);
    Same("a deleted recording takes its lap along", "AL2");
    gone = Made("Gone too", 3);
    picked.Picks = LapPicks.Of(new LapKey(gone, 1));
    Settle();
    Check(Laps() == $"AL1 #{gone}" && page.HasData && vm.IsLapOpen, "a lap of another session can be the only one");
    Delete(gone);
    PumpUntil(() => vm.SelectedTab == MainTab.Laps, 20);
    Check(vm.SelectedTab == MainTab.Laps && picked.Picks.Laps.Count == 0, "without any lap left the page goes back to LAPS");

    // The recording runs on while a lap of it is open. In the app a timer reads it again every few seconds; no timer ticks here.
    void ReadAgain()
    {
        Pump(runtime.Store.FlushAsync());
        Pump(vm.Session.RefreshAsync());
    }

    void Open(int lap)
    {
        vm.Session.Table.OpenCommand.Execute(vm.Session.Laps.First(l => l.Lap.LapNumber == lap));
        Settle();
    }

    Open(2);
    Click(Box(3));
    Settle();
    page.ChartSync.SetXRange(window, 500, 1500);
    var (finished, time) = (Lap(6), 84_321u);
    runtime.Store.UpsertLap(open.Id, finished with { LapTimeMs = time, Sector1Ms = 27_000, Sector2Ms = 29_000, Sector3Ms = 28_321 });
    Drive(open.Id, 7);
    runtime.Store.UpsertLap(open.Id, new LapRecord { LapNumber = 7, Compound = finished.Compound, StintIndex = finished.StintIndex });
    ReadAgain();
    Settle();
    Same("a lap finished meanwhile adds a box and leaves the picks", "AL2 BL3");
    Check(strip.Boxes.Count == 7 && Lap(6).LapTimeMs == time && page.ChartSync.XRange is { Left: 500, Right: 1500 }, $"and the zoom ({strip.Boxes.Count} boxes)");
    Click(Box(7));
    Settle();
    runtime.Store.DiscardFrom(open.Id, 700, 7);
    ReadAgain();
    Settle();
    Same("a picked lap that is driven again leaves them", "AL2 BL3");

    // The recording runs on while a lap of an older session is open, compared with one of its own.
    var older = vm.Sessions.Rows.Last(r => !r.IsHubOnly && r.Info.TrackId == open.TrackId && r.Info.Id != open.Id && r.Info.EndTime is not null).Info;
    Check(vm.Session.Table.Rows.Count > 0, "LAPS has the open session's laps");
    vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == older.Id);
    Check(vm.Session.Table.Rows.Count == 0, "another session clicked: none of the last one's laps stay to be opened");
    PumpUntil(() => vm.Session.Recording?.Id == older.Id && vm.Session.Laps.Count > 0, 20);
    vm.SelectedTab = MainTab.Laps;
    Open(3);
    void PickLive(int lap)
    {
        Click(Named("Others").Single());
        PumpUntil(() => page.Others.Sessions.Any(s => s.Recording.Id == open.Id), 20);
        Pump(page.Others.OpenCommand.ExecuteAsync(page.Others.Sessions.Single(s => s.Recording.Id == open.Id)), 100);
        page.Others.PickCommand.Execute(page.Others.Laps.Single(l => l.Lap.LapNumber == lap));
        Settle();
    }

    PickLive(2);
    Check(Laps() == $"AL3 BL2 #{open.Id}", $"a lap of the recording running is compared with an older one ({Laps()})");
    Drive(open.Id, 7);
    runtime.Store.UpsertLap(open.Id, new LapRecord { LapNumber = 7, Compound = finished.Compound, StintIndex = finished.StintIndex });
    Pump(runtime.Store.FlushAsync());
    PickLive(7);
    Check(Laps() == $"AL3 BL2 #{open.Id} CL7 #{open.Id}", $"and one driven since ({Laps()})");
    if (strip.Cards.Count == 3)
    {
        runtime.Store.UpsertLap(open.Id, finished with { LapNumber = 7, LapTimeMs = 85_432, Sector1Ms = 27_000, Sector2Ms = 29_000, Sector3Ms = 29_432 });
        Pump(runtime.Store.FlushAsync());
        Pump(page.FollowLiveAsync());
        Settle();
        Check(strip.Cards[2].Time == F1Telemetry.Core.Formatting.TimeFormat.Lap(85_432), $"it gets its time when it is finished ({strip.Cards[2].Time})");
        Drive(open.Id, 8);
        runtime.Store.UpsertLap(open.Id, new LapRecord { LapNumber = 8, Compound = finished.Compound, StintIndex = finished.StintIndex });
        Pump(runtime.Store.FlushAsync());
        Pump(page.FollowLiveAsync());
        Press(Avalonia.Input.Key.Right);
        Settle();
        Check(Laps() == $"AL3 BL2 #{open.Id} CL8 #{open.Id}", $"→ gets to the lap after it ({Laps()})");
    }

    runtime.Store.DiscardFrom(open.Id, 700, 7);
    vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == open.Id);
    PumpUntil(() => vm.Session.Recording?.Id == open.Id && vm.Session.Laps.Count == 6, 20);

    // Sessions of 25 and 50 laps, with every kind of lap in them.
    static LapRecord Kind(int lap) => new()
    {
        LapNumber = lap, LapTimeMs = lap == 13 ? 0 : (uint)(84_000 + lap * 137 % 900 + (lap % 12 == 7 ? 22_000 : 0)), Sector1Ms = 27_000, Sector2Ms = 29_000, Sector3Ms = 28_000,
        IsValid = lap % 9 != 4, Compound = "Hard", ActualCompound = "C2", StintIndex = 0,
        LapType = lap switch { 7 => LapType.Pit, 19 => LapType.SafetyCar, 20 => LapType.VirtualSafetyCar, 21 => LapType.RedFlag, _ => LapType.Regular },
    };
    foreach (var laps in new[] { 25, 50 })
    {
        var id = Made(laps + " laps", laps, Kind);
        vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == id);
        PumpUntil(() => vm.Session.Recording?.Id == id && vm.Session.Laps.Count == laps, 20);
        CheckNothingCut(window.GetVisualDescendants().OfType<LapsView>().Single(), $"LAPS with {laps} laps of every kind");
        Capture(window, $"42c-laps-{laps}");
        if (laps == 50)
        {
            // From nothing to all rows laid out.
            var (table, info, all, analysis) = (vm.Session.Table, vm.Session.Recording!, vm.Session.ClassifiedLaps, vm.Session.Analysis);
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                table.Show(null, [], null, saved: false);
                window.UpdateLayout();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                table.Show(info, all, analysis, saved: false);
                window.UpdateLayout();
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            Check(times.Min() < 200 * slow, $"50 laps fill the page in {times.Min():0} ms ({string.Join(" ", times.Select(t => $"{t:0}"))})");
        }

        foreach (var width in new[] { 1440, 1100 })
        {
            (window.Width, window.Height) = (width, width == 1440 ? 900 : 700);
            vm.SelectedTab = MainTab.Laps;
            Open(laps - 4);
            for (var cards = 1; cards <= 4; cards++)
            {
                picked.Picks = LapPicks.Of([.. Enumerable.Range(0, cards).Select(i => new LapKey(id, laps - 4 + i))]);
                Settle();
                Pump(minMs: 100);
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "BoxScroll");
                var all = Named("Box");
                var inView = Enumerable.Range(laps - 4, cards).All(l => Box(l).TranslatePoint(default, scroll) is { } at && at.X > -1 && at.X + Box(l).Bounds.Width < scroll.Bounds.Width + 1);
                var where = $"{laps} laps, {cards} picked at {width} px";
                Check(all.Count == laps && all.Select(b => b.TranslatePoint(default, scroll)!.Value.Y).Distinct().Count() == 2 && inView && all.All(b => b.Bounds.Width >= 60),
                    $"{where}: two lines, the picked ones in view ({all[0].Bounds.Width:0.0} px a box, {scroll.Bounds.Width:0} px of {scroll.Extent.Width:0})");
                CheckNothingCut(view.GetVisualDescendants().OfType<LapStrip>().Single(), where);
                if (width == 1440 && laps == 25 && cards == 2)
                {
                    Check(scroll.Extent.Width <= scroll.Viewport.Width + 1, "25 laps fit without scrolling beside two picked ones");
                }

                if (cards is 2 or 4)
                {
                    Capture(window, $"03w-lap-{laps}-laps-{cards}-picked{(width == 1440 ? "" : "-small")}");
                }
            }
        }

        (window.Width, window.Height) = (1440, 900);
        Check(strip.Boxes.Where(b => b.IsHatched).Select(b => b.Lap.LapNumber).SequenceEqual([7, 8, 19, 20, 21]) && strip.Boxes.Where(b => ReferenceEquals(b.TimeBrush, Palette.Danger)).Select(b => b.Lap.LapNumber).SequenceEqual(Enumerable.Range(1, laps).Where(l => l % 9 == 4 && l != 13))
            && strip.Boxes.Count(b => b.IsBest) == 1, $"pit, safety car and red flag laps are hatched, invalid times red, one lap the best ({string.Join(" ", strip.Boxes.Where(b => b.IsHatched).Select(b => b.Label + b.Lap.LapType))}; {string.Join(" ", strip.Boxes.Where(b => ReferenceEquals(b.TimeBrush, Palette.Danger)).Select(b => b.Label))}; {strip.Boxes.Count(b => b.IsBest)})");
        vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == open.Id);
        Check(picked.Picks.Laps.Count == 0 && !vm.IsLapOpen, "another session starts without picked laps");
        Delete(id);
    }

    // A session without a valid lap.
    var invalid = Made("Invalid", 3, lap => new LapRecord { LapNumber = lap, LapTimeMs = (uint)(84_000 + lap), IsValid = false, Compound = "Soft", ActualCompound = "C5" });
    vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == invalid);
    PumpUntil(() => vm.Session.Recording?.Id == invalid && vm.Session.Laps.Count == 3, 20);
    Check(vm.Session.Table.Rows.All(r => r is { Gap: "—", Share: 0 }) && vm.Session.Table.Groups.Count == 1, "a session without a valid lap has no best, no gaps and no bars");
    CheckNothingCut(window.GetVisualDescendants().OfType<LapsView>().Single(), "LAPS without a valid lap");
    Open(1);
    Check(strip.Boxes.Count == 3 && strip.Boxes.All(b => !b.IsBest && b.Share == 0) && Laps() == "AL1", "a session without a valid lap opens, without gaps");
    CheckNothingCut(view, "a session without a valid lap");
    vm.SelectedRecording = vm.Sessions.Rows.Single(r => r.Info.Id == open.Id);
    Delete(invalid);
    PumpUntil(() => vm.Session.Recording?.Id == open.Id && vm.Session.Laps.Count == 6, 20);
    Open(2);
}

if (lapOnly)
{
    return;
}

CheckPalette();
CheckTower();
CheckBadges();
CheckOverlays();
CheckDeployMap();

// Overlays in preview state, on the worst-case bright background used in the design's overlay board.
overlays.LapTiming.LoadPreview();
overlays.Delta.LoadPreview();
overlays.Radar.LoadPreview();
overlays.TrackConditions.LoadPreview();
overlays.Inputs.LoadPreview();
var board = new Window
{
    Width = 1640,
    Height = 560,
    Background = new SolidColorBrush(Color.Parse("#8A929C")),
    Content = new StackPanel
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Spacing = 24,
        Margin = new Thickness(24),
        Children =
        {
            new StackPanel
            {
                Spacing = 24,
                Children =
                {
                    new LapTimingOverlayView { DataContext = overlays.LapTiming },
                    new InputTraceOverlayView { DataContext = overlays.Inputs, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left },
                },
            },
            new StackPanel
            {
                Spacing = 24,
                Children =
                {
                    new DeltaOverlayView { DataContext = overlays.Delta },
                    new RadarOverlayView { DataContext = overlays.Radar },
                },
            },
            new TrackConditionsOverlayView { DataContext = overlays.TrackConditions, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
        },
    },
};
board.Show();
Capture(board, "07-overlays");

// The overlays added for replacing the in-game HUD: tower, sector box, and the strategy overlay's damage page.
overlays.SectorBox.LoadPreview();
overlays.TimingTower.LoadPreview();
var damagePage = new TrackConditionsOverlayViewModel();
damagePage.LoadPreview();
damagePage.TogglePage();
var hudBoard = new Window
{
    Width = 1260,
    Height = 700,
    Background = new SolidColorBrush(Color.Parse("#8A929C")),
    Content = new StackPanel
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Spacing = 24,
        Margin = new Thickness(24),
        Children =
        {
            new TimingTowerOverlayView { DataContext = overlays.TimingTower, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
            new SectorBoxOverlayView { DataContext = overlays.SectorBox, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
            new TrackConditionsOverlayView { DataContext = damagePage, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
        },
    },
};
hudBoard.Show();
Capture(hudBoard, "08-hud-overlays");

// The damage page close up (2×), to check the car drawing.
var damageCloseUp = new TrackConditionsOverlayViewModel();
damageCloseUp.LoadPreview();
damageCloseUp.TogglePage();
var damageBoard = new Window
{
    Width = 800,
    Height = 1040,
    Background = new SolidColorBrush(Color.Parse("#8A929C")),
    Content = new LayoutTransformControl
    {
        LayoutTransform = new ScaleTransform(2, 2),
        Margin = new Thickness(24),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        Child = new TrackConditionsOverlayView { DataContext = damageCloseUp },
    },
};
damageBoard.Show();
Capture(damageBoard, "22-damage-page");

// The data guide's animations, each at four moments of its loop (left to right), so the motion can be checked here.
var film = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
foreach (var (kind, compound) in new[]
         {
             (F1Telemetry.Core.Analytics.GuideKind.LongRun, "Soft"), (F1Telemetry.Core.Analytics.GuideKind.TwoCompounds, (string?)null),
             (F1Telemetry.Core.Analytics.GuideKind.FuelLoads, null), (F1Telemetry.Core.Analytics.GuideKind.Cliff, null),
             (F1Telemetry.Core.Analytics.GuideKind.PitStop, null), (F1Telemetry.Core.Analytics.GuideKind.SafetyCar, null),
         })
{
    var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
    foreach (var phase in new[] { 0.15, 0.4, 0.62, 0.9 })
    {
        row.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse(Palette.PanelHex)),
            Padding = new Thickness(8),
            Child = new GuideIllustration { Kind = kind, Compound = compound, Phase = phase, Width = 240 },
        });
    }

    film.Children.Add(row);
}

var filmBoard = new Window { Width = 1080, Height = 780, Background = new SolidColorBrush(Color.Parse(Palette.Bg0Hex)), Content = film };
filmBoard.Show();
Capture(filmBoard, "23-guide-animations");

// The energy guide's animations, the same way.
var energyFilm = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
foreach (var (kind, mode) in new[]
         {
             (F1Telemetry.Core.Analytics.GuideKind.PowerLaps, (int?)null), (F1Telemetry.Core.Analytics.GuideKind.RaceRun, null),
             (F1Telemetry.Core.Analytics.GuideKind.ModeSpeeds, 2), (F1Telemetry.Core.Analytics.GuideKind.ModeStraights, null),
             (F1Telemetry.Core.Analytics.GuideKind.BrakingHarvest, null), (F1Telemetry.Core.Analytics.GuideKind.AeroStates, null),
             (F1Telemetry.Core.Analytics.GuideKind.FullBattery, null), (F1Telemetry.Core.Analytics.GuideKind.Replay, null),
         })
{
    var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
    foreach (var phase in new[] { 0.15, 0.4, 0.62, 0.9 })
    {
        row.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse(Palette.PanelHex)),
            Padding = new Thickness(8),
            Child = new GuideIllustration { Kind = kind, Mode = mode, Phase = phase, Width = 240 },
        });
    }

    energyFilm.Children.Add(row);
}

var energyFilmBoard = new Window { Width = 1080, Height = 1040, Background = new SolidColorBrush(Color.Parse(Palette.Bg0Hex)), Content = energyFilm };
energyFilmBoard.Show();
Capture(energyFilmBoard, "31-energy-guide-animations");

// The ERS PLAN overlay in preview: Overtake wanted while the car runs Medium, so the switch is called out.
overlays.ErsPlan.LoadPreview();
var ersBoard = new Window
{
    Width = 360,
    Height = 166,
    Background = new SolidColorBrush(Color.Parse("#8A929C")),
    Content = new ErsPlanOverlayView { DataContext = overlays.ErsPlan, Margin = new Thickness(24), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
};
ersBoard.Show();
Capture(ersBoard, "16-ers-plan-overlay");

// The radar where it sits while driving, over a road at its size on a 1080p screen. Left: a car closing on the left.
// Right: a car alongside on the right, with that edge of the screen darkened (the side shade).
Control Road(string title, RadarFrame frame)
{
    var radar = new RadarOverlayViewModel();
    radar.Update(frame);
    var shade = SideShadeCalculator.Compute(frame);
    return new Panel
    {
        Width = 760,
        Height = 428,
        ClipToBounds = true,
        Children =
        {
            new Border { Background = new SolidColorBrush(Color.Parse("#6FA0CF")) },
            new Border { Background = new SolidColorBrush(Color.Parse("#4F7A45")), Height = 250, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom },
            new Avalonia.Controls.Shapes.Polygon
            {
                Fill = new SolidColorBrush(Color.Parse("#4A4D55")),
                Points = [new Point(330, 178), new Point(430, 178), new Point(760, 428), new Point(0, 428)],
            },
            new Avalonia.Controls.Shapes.Polygon
            {
                Fill = new SolidColorBrush(Color.Parse("#E8E8E8")),
                Points = [new Point(378, 178), new Point(382, 178), new Point(392, 428), new Point(368, 428)],
            },
            new Border { Background = SideShadeWindow.Gradient(true), Opacity = shade.Left, Width = 760 * SideShadeWindow.WidthShare, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left },
            new Border { Background = SideShadeWindow.Gradient(false), Opacity = shade.Right, Width = 760 * SideShadeWindow.WidthShare, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right },
            new RadarOverlayView
            {
                DataContext = radar, Width = 200, Height = 200,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24),
            },
            new TextBlock
            {
                Text = title, Foreground = Brushes.White, FontWeight = FontWeight.Bold, FontSize = 15,
                Margin = new Thickness(14, 10), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            },
        },
    };
}

var radarBoard = new Window
{
    Width = 1568,
    Height = 476,
    Background = new SolidColorBrush(Color.Parse(Palette.PanelHex)),
    Content = new StackPanel
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Spacing = 24,
        Margin = new Thickness(24),
        Children =
        {
            Road("CAR CLOSING ON THE LEFT", new RadarFrame(
            [
                new RadarBlip(1, -2.8f, -6.5f, 2, 7.1f, RadarSeverity.Near),
                new RadarBlip(2, 0.5f, 15f, 0, 15f, RadarSeverity.Far),
                new RadarBlip(3, 0.3f, -18f, 0, 18f, RadarSeverity.Far),
            ], false, false, RadarCalculator.Range)),
            Road("CAR ALONGSIDE ON THE RIGHT", new RadarFrame(
            [
                new RadarBlip(1, 2.4f, 0.6f, 0, 2.5f, RadarSeverity.Danger),
                new RadarBlip(2, -1.4f, -10f, 3, 10.1f, RadarSeverity.Far),
            ], false, true, RadarCalculator.Range)),
        },
    },
};
radarBoard.Show();
Capture(radarBoard, "19-radar");

runtime.Recorder.Stop();
Pump(services.DisposeAsync().AsTask(), 200);
try
{
    Directory.Delete(dataDir, true);
}
catch (IOException)
{
}
