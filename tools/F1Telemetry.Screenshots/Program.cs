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
using F1Telemetry.Core.Engine;
using F1Telemetry.Core.Models;
using F1Telemetry.Protocol;
using F1Telemetry.Simulation;
using Microsoft.Extensions.DependencyInjection;

// Usage: f1telemetry-screenshots <output-folder> [--overlays]
// Renders offscreen only (no windows appear): seeds a simulated race into a temporary database, drives the real
// view models, and captures each main-window tab plus the HUD overlays in preview state.
// --overlays: only the HUD overlay boards (no seeding, a few seconds).
// --lap: only the lap page (03…), with its checks.
// --hub: only the hub's pages (14, 24–33), with their checks.
// --hub-empty: only the hub without any recording (31), its library filled from a file.
var overlaysOnly = args.Contains("--overlays");
var lapOnly = args.Contains("--lap");
var hubOnly = args.Contains("--hub");
var hubEmpty = args.Contains("--hub-empty");
var output = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "screenshots");
Directory.CreateDirectory(output);
var dataDir = Path.Combine(Path.GetTempPath(), "f1tel-shots-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("F1TELEMETRY_DATA_DIR", dataDir);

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
            Background = new SolidColorBrush(Color.Parse("#101216")),
            BorderBrush = new SolidColorBrush(Color.Parse("#22262E")),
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

    var frameWindow = new Window { Width = 1240, Height = 470, Background = new SolidColorBrush(Color.Parse("#07080A")), Content = grid };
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

if (!overlaysOnly)
{
    CaptureMainWindow();
    if (hubOnly)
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

// Nothing recorded, one setup from a file: the setups pages must still open.
void CaptureEmptyHub()
{
    var setup = new F1Telemetry.Protocol.Packets.CarSetup(24, 18, 100, 25, -3.4f, -1.9f, 0.03f, 0.13f, 32, 10, 5, 15, 22, 49, 99, 56, 50,
        new F1Telemetry.Protocol.Tyres<float>(24.1f, 24.1f, 28.2f, 28.2f), 6, 10);
    Pump(runtime.Store.ImportSetupsAsync([new F1Telemetry.Core.Setups.NewSetup(GameFormat.F1_26, 11, "Monza", "From a friend", "", setup)]));
    var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
    window.Show();
    Pump(vm.InitializeAsync(), 300);
    vm.SelectedTab = MainTab.Setups;
    Pump(vm.Hub.LoadAsync(), 300);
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

CaptureHub(window);
if (!hubOnly)
{
    vm.SelectedTab = MainTab.Laps;

    // Not recording: the toolbar's quiet START button (solid red is kept for a recording in progress).
    runtime.Recorder.Stop();
    Pump(runtime.Store.FlushAsync(), 600);
    Capture(window, "01-idle");
}

CaptureTune(window);
}

void CaptureSessionPages(Window window)
{
vm.SelectedRecording = vm.Recordings.FirstOrDefault();
Pump(vm.Session.RefreshAsync(), 300);
vm.SelectedTab = MainTab.Laps;
Capture(window, "02-laps");

if (vm.Session.Laps.FirstOrDefault(l => l.Lap.LapNumber == 2) is { } lap)
{
    vm.Session.SelectedLap = lap;
    Pump(minMs: 1500);
}

vm.SelectedTab = MainTab.LapDetail;
Capture(window, "03-lap-detail");
CheckLapPage(window);
if (lapOnly)
{
    return;
}

vm.SelectedTab = MainTab.Strategy;
Capture(window, "04-strategy");
if (window.GetVisualDescendants().OfType<StrategyView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } strategyScroll)
{
    // The position chart sits at the bottom of the strategy tab.
    strategyScroll.Offset = strategyScroll.Offset.WithY(10_000);
    Capture(window, "05-position");
    strategyScroll.Offset = default;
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

vm.SelectedRecording = vm.Recordings.First(r => r.Description == "Two stops");
Pump(vm.Session.RefreshAsync(), 300);
vm.SelectedTab = MainTab.Strategy;
Capture(window, "11-strategy-two-stops");

// Race plans and the data guide: the strategy tab's other pages, built from all three Monza recordings.
Pump(minMs: 1500);
vm.Session.StrategyPage = StrategyPage.Plans;
Capture(window, "18-race-plans");
if (window.GetVisualDescendants().OfType<StrategyView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>()
        .FirstOrDefault(s => s.IsEffectivelyVisible) is { } plansScroll)
{
    // The plans' lap-time chart at the bottom: the three plans on one chart, then one chart each.
    plansScroll.Offset = plansScroll.Offset.WithY(10_000);
    Capture(window, "18b-race-plans-chart");
    vm.Session.Plans.SplitChart = true;
    Pump(minMs: 500);
    plansScroll.Offset = plansScroll.Offset.WithY(10_000);
    Capture(window, "18c-race-plans-split");
    vm.Session.Plans.SplitChart = false;
    plansScroll.Offset = default;
}

vm.Session.StrategyPage = StrategyPage.Guide;
Capture(window, "20-data-guide");
if (window.GetVisualDescendants().OfType<StrategyView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>()
        .FirstOrDefault(s => s.IsEffectivelyVisible) is { } guideScroll)
{
    guideScroll.Offset = guideScroll.Offset.WithY(10_000); // the race group and the measured cards
    Capture(window, "20b-data-guide-cards");
    guideScroll.Offset = default;
}
vm.Session.StrategyPage = StrategyPage.Session;

// The game picker at the top of the rail.
if (window.FindControl<Button>("GameButton") is { Flyout: { } games } gameButton)
{
    games.ShowAt(gameButton);
    Capture(window, "21-game-picker");
    games.Hide();
}

// Energy: the one-stop race's battery map, lap summary and trace, with the two-stop race's typical laps added.
vm.SelectedRecording = vm.Recordings.First(r => r.Description == "One stop");
settings.Current.SetEnergyPool(GameFormat.F1_26, 11, vm.Recordings.Where(r => r.Description is "One stop" or "Two stops").Select(r => r.Info.Id));
vm.SelectedTab = MainTab.Energy;
Pump(vm.ActivateEnergyAsync(), 1500);
Capture(window, "13-energy");
Pump(minMs: 2000); // the plan is computed in the background
vm.Energy.Page = EnergyPage.Plan;
Capture(window, "15-energy-plan");
vm.Energy.Page = EnergyPage.Guide;
Capture(window, "30-energy-guide");
vm.Energy.Page = EnergyPage.Session;
}

void CaptureHub(Window window)
{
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
Capture(window, "27-hub-strategy");
vm.Hub.Page = HubPage.Fuel;
Pump(minMs: 2000);
Capture(window, "27b-hub-fuel");
if (window.GetVisualDescendants().OfType<HubView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>()
        .FirstOrDefault(s => s.IsEffectivelyVisible) is { } fuelScroll)
{
    fuelScroll.Offset = fuelScroll.Offset.WithY(10_000); // the race and qualifying fuel, and the runs
    Capture(window, "27c-hub-fuel-runs");
    fuelScroll.Offset = default;
}

vm.Hub.Page = HubPage.Energy;
Pump(minMs: 4000); // the plan is computed in the background
Capture(window, "28-hub-energy");
if (window.GetVisualDescendants().OfType<HubView>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>()
        .FirstOrDefault(s => s.IsEffectivelyVisible) is { } hubScroll)
{
    hubScroll.Offset = hubScroll.Offset.WithY(10_000); // the deploy mode per zone under the plan
    Capture(window, "28b-hub-energy-zones");
    hubScroll.Offset = default;
}

// The hub's data guide: both guides of the track, one score, and what is left to drive by session.
vm.Hub.Page = HubPage.Guide;
Pump(minMs: 4000);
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
CheckHubHeader(window);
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
        Check(scrolls.Count == 2 && scrolls.All(s => s.Extent.Height <= s.Viewport.Height + 0.5),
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
    SeedTimeTrial(tune.SelectedTest!.Tested.Setup, 82.1, DateTimeOffset.UtcNow.AddHours(-1));
    Pump(tune.LoadAsync());
    Settle();
    Check(tune.Verdict == "KEEP IT" && tune.Notes.Count == 1, $"half a second is kept, with a word about learning the track ({tune.Verdict}, {tune.Notes.Count} note)");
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
    Check(vm.Setups.Status == "" && tune.Status == "", "no errors on the way");
}

// The two groups of the hub's top row: one page selected over both, the track picker off on the setups pages, and
// everything inside a small window.
void CheckHubHeader(Window window)
{
    var view = window.GetVisualDescendants().OfType<HubView>().First();
    var picker = view.GetVisualDescendants().OfType<ComboBox>().First(c => ReferenceEquals(c.ItemsSource, vm.Hub.Tracks));
    List<Button> Pages() => [.. view.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, vm.Hub.SetPageCommand))];
    double Right(Visual v) => v.TranslatePoint(new Point(v.Bounds.Width, 0), window)!.Value.X;
    double Left(Visual v) => v.TranslatePoint(default, window)!.Value.X;
    (window.Width, window.Height) = (1100, 700);
    foreach (var page in Enum.GetValues<HubPage>().Where(p => Pages().Any(b => Equals(b.CommandParameter, p))))
    {
        vm.Hub.Page = page;
        Pump(minMs: 200);
        Check(Pages().Count(b => b.Classes.Contains("selected")) == 1, $"one page is selected on {page}");
        Check(picker.IsEffectivelyVisible && picker.IsEffectivelyEnabled == (page < HubPage.Tune), $"the track picker is {(page < HubPage.Tune ? "on" : "off")} on {page}");
    }

    var pages = Pages();
    var gaps = pages.Zip(pages.Skip(1)).Min(p => Left(p.Second) - Right(p.First));
    Check(Right(pages[^1]) <= window.Width - 20 && gaps >= 0 && Right(picker) <= Left(pages[0]),
        $"the top row fits 1100 px (ends at {Right(pages[^1]):0}, picker {picker.Bounds.Width:0} px)");
    Capture(window, "30-hub-small");
    (window.Width, window.Height) = (1440, 900);
    Pump(minMs: 200);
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

    bool HasDelta() => page.Tabs[0].Rows.Any(r => r.Name == "Delta");
    int Lap() => page.SelectedLap!.Lap!.LapNumber;
    var rows = window.GetVisualDescendants().OfType<LapDetailView>().First().GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Rows");
    Expect(rows.Viewport.Height >= 502, $"six rows fit without scrolling ({rows.Viewport.Height:0} px)");
    Expect(page.BandSectors.Count == 3 && page.BandCorners.Count > 0, $"three sectors, {page.BandCorners.Count} corners");
    Expect(HasDelta(), "lap 2 is compared with the best lap");

    page.ChartSync.SetXRange(window, 500, 1500);
    page.ChartSync.SetCursor(window, 700);
    Capture(window, "03b-lap-zoom");

    // Held →: three laps on at once, only the last one loads; the zoom stays.
    Press(Avalonia.Input.Key.Right, 3);
    Expect(Lap() == 5, "→ three times from lap 2 selects lap 5");
    Settle();
    var fifth = vm.Session.Laps.First(l => l.Lap.LapNumber == 5).Lap;
    Expect(page.LapTime == F1Telemetry.Core.Formatting.TimeFormat.Lap(fifth.LapTimeMs), "lap 5 is on the page");
    Expect(page.ChartSync.XRange is { Left: 500, Right: 1500 }, "the zoom stays from lap to lap");

    var best = page.LapOptions.First(o => o.Lap!.IsBestLap).Lap!.LapNumber;
    Press(Avalonia.Input.Key.Left, 4);
    Settle();
    Expect(Lap() == 1, "← four times goes back to lap 1");
    Press(Avalonia.Input.Key.Left);
    Expect(Lap() == 1, "← on the first lap does nothing");
    Press(Avalonia.Input.Key.Right, best - 1);
    Settle();
    Expect(Lap() == best && !HasDelta(), $"the best lap ({best}) isn't compared with itself");
    Press(best == 1 ? Avalonia.Input.Key.Right : Avalonia.Input.Key.Left);
    Settle();
    Expect(HasDelta(), "the lap next to it is compared with it again");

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
    Press(Avalonia.Input.Key.D3);
    Capture(window, "03f-lap-energy");
    Press(Avalonia.Input.Key.D4);
    Capture(window, "03g-lap-health");
    Press(Avalonia.Input.Key.D5);
    Capture(window, "03h-lap-trajectory");
    Press(Avalonia.Input.Key.D1);
    page.SelectedXAxis = LapDetailViewModel.XAxisOptions[1];
    page.ChartSync.SetCursor(window, 30);
    rows.Offset = default;
    Capture(window, "03i-lap-time-axis");
    page.SelectedXAxis = LapDetailViewModel.XAxisOptions[0];

    // The keys go on working after a click whose target then goes away: a button at the end of the laps, a replaced row.
    page.SelectedLap = page.LapOptions[^2];
    Settle();
    var next = window.GetVisualDescendants().OfType<Button>().First(b => ReferenceEquals(b.Command, page.StepCommand) && Equals(Convert.ToInt32(b.CommandParameter), 1));
    Click(next);
    Settle();
    Expect(ReferenceEquals(page.SelectedLap, page.LapOptions[^1]), "› opens the last lap");
    Press(Avalonia.Input.Key.Left);
    Settle();
    Expect(ReferenceEquals(page.SelectedLap, page.LapOptions[^2]), "← works after › reached the last lap");
    Click(rows.GetVisualDescendants().OfType<F1Telemetry.App.Controls.TelemetryPlot>().First());
    Press(Avalonia.Input.Key.D2);
    Pump(minMs: 100);
    Press(Avalonia.Input.Key.D1);
    Pump(minMs: 100);
    Expect(page.SelectedTab?.Name == "DRIVING", "the number keys work after a click on a row");

    // The lap being driven: no lap time, not every sector.
    page.SelectedLap = page.LapOptions[^1];
    Settle();
    Expect(Lap() == 6 && page.HasData && page.BandSectors.Count < 3, $"the lap being driven opens, with {page.BandSectors.Count} finished sectors");
    Capture(window, "03j-lap-live");

    page.SelectedLap = page.LapOptions.First(o => o.Lap!.LapNumber == 2);
    Settle();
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

if (lapOnly)
{
    return;
}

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
            Background = new SolidColorBrush(Color.Parse("#101216")),
            Padding = new Thickness(8),
            Child = new GuideIllustration { Kind = kind, Compound = compound, Phase = phase, Width = 240 },
        });
    }

    film.Children.Add(row);
}

var filmBoard = new Window { Width = 1080, Height = 780, Background = new SolidColorBrush(Color.Parse("#07080A")), Content = film };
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
            Background = new SolidColorBrush(Color.Parse("#101216")),
            Padding = new Thickness(8),
            Child = new GuideIllustration { Kind = kind, Mode = mode, Phase = phase, Width = 240 },
        });
    }

    energyFilm.Children.Add(row);
}

var energyFilmBoard = new Window { Width = 1080, Height = 1040, Background = new SolidColorBrush(Color.Parse("#07080A")), Content = energyFilm };
energyFilmBoard.Show();
Capture(energyFilmBoard, "31-energy-guide-animations");

// The ERS PLAN overlay in preview: Overtake wanted while the car runs Medium, so the switch is called out.
overlays.ErsPlan.LoadPreview();
var ersBoard = new Window
{
    Width = 360,
    Height = 160,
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
    Background = new SolidColorBrush(Color.Parse("#101216")),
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
