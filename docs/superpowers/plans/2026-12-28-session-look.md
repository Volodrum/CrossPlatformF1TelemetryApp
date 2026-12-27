# Session Look Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** SESSION's pages compare up to four laps by clicking them, have graphs that read as a table and zoom smoothly, and show what a session adds to the ones before it.

**Architecture:** Every rule that can be wrong without a window (picks, label numbers, line thinning, strip layout, the comparison with the others, driven stretches, results and tyres) goes into Core with unit tests; the views only draw them. The speed fix comes first, on the page as it is now, so its gain is measured alone. The lap page's rows then take a list of laps instead of a pair, and only after that do the dropdown lists give way to the strip.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, ScottPlot 5, SkiaSharp, DuckDB, xunit.v3.

**Spec:** [2026-12-28-session-look-design.md](../specs/2026-12-28-session-look-design.md), with pictures of the mock-up beside it.

## Global Constraints

- Works at 1440×900 and 1100×700, in English and Ukrainian, with nothing cut off.
- No new packages. Existing recordings, hub sessions and settings keep working; the database schema doesn't change.
- The recordings list shows at once; results and tyres fill in afterwards, as laps do today.
- Purple means "best" and nothing else. Lap colours: A white, B `#3DA5F5`, C `#FF8A3D`, D `#FF7AC6`.
- The hub's own pages, OVERLAYS, TUNE and LIBRARY don't change, nor does how the hub works out its figures.
- Nothing heavy is worked out for a page that isn't on screen while a recording runs.
- Every new text gets its Ukrainian in `Core/Localization/uk*.json`, in the words already used there; texts no longer shown are removed. Compounds and deploy modes stay in English.
- Each task also changes the README lines about what it changes.
- Tests go in `tests/F1Telemetry.Tests`, which references Core and Storage but not App. What needs a window is a `Check(…)` in the tool.
- Paths below: `Core` = `src/F1Telemetry.Core`, `App` = `src/F1Telemetry.App`, `Storage` = `src/F1Telemetry.Storage`, tool = `tools/F1Telemetry.Screenshots/Program.cs`.
- "The tool's session runs" means `--session` in both languages, each into its own folder, at the same time. Build once, then test with `--no-build --filter`.
- Branch `session-look`, cut from `session-and-hub`. Task commits are checkpoints, squashed at the end into one commit per part. Never push, merge or tag without the owner's OK.
- The owner's app may be open and locks its database. Never close it; the tests and the tool use their own data.

## Calls made here, not in the design

1. **The header's CLEAN PACE averages the same laps as STINTS.** Today it counts a race's standing-start lap and laps lost in traffic, which the hub's figures leave out. Left alone, a one-stint race would show two different clean paces on one page. The figure gets a little faster for races. (Task 5)
2. **BATTERY DELTA keeps its row like DELTA**, with the same "Pick a second lap to see the gap", so nothing moves on ENERGY either. (Task 3)
3. **On LAPS the last pick can be taken off** with its letter; on the lap page it can't, because the page would be empty. (Tasks 4 and 6)
4. **On LAPS two headings stay:** the column names, and under them the heading of the stint being scrolled through. (Task 6)
5. **On the driven map a mode run for less than 75 m joins the stretch before it** (today's rule for the map's battery tags: noise in an averaged lap), and a stretch ends at the start line. (Task 7)
6. **"Slowest clean lap" for the bars** is the slowest lap the pace figures use; slower laps fill the bar. (Task 4)

## Review Focus

1. **A recording runs while a lap is open:** a finished lap gets its box, the picks and the zoom stay, and a picked lap undone by a flashback leaves the picks. (Task 4)
2. **The recording of a picked lap is deleted:** its card goes and the others move up; with none left the page goes back to LAPS. No error, no empty graphs. (Task 4)
3. **Clicking boxes faster than laps load:** the last state wins; a card or a cell never shows one lap's name with another's values. (Task 4)
4. **A lap that isn't whole:** still being driven, no time, the car standing still or going backwards. It opens, draws, and says "—" for what it hasn't. (Tasks 2 and 4)
5. **A session without a valid timed lap:** no BEST anywhere, "—" for every gap, no bars, no crash. (Tasks 4 and 6)

## File Structure

| File | Responsibility |
|---|---|
| Create `Core/Analytics/SessionResult.cs` | A session's position and tyre runs |
| Create `Core/Analytics/LineThinner.cs`, `App/Controls/ThinLine.cs` | Which points of a line to draw; drawing them |
| Create `Core/Analytics/GraphScale.cs`, `App/Controls/MarkCells.cs` | A graph's numbers and range; the cells with pointers |
| Create `Core/Analytics/LapPicks.cs` (replaces `LapStepping.cs`), `App/Services/PickedLaps.cs` | The picking rules; the picks SESSION's pages share |
| Create `Core/Analytics/{LapStripLayout,LapGaps}.cs` | How boxes and cards share the width; bars off the best |
| Create `App/ViewModels/LapStripViewModel.cs`, `App/Views/LapStrip.axaml(.cs)` | Boxes, cards, + FROM ANOTHER SESSION |
| Create `Core/Analytics/SessionComparison.cs` | A session's stints, stops and fuel beside the others' |
| Rename `App/Views/StrategyView.axaml(.cs)` → `StintsView`, create `App/ViewModels/StintsViewModel.cs` | The STINTS tab |
| Create `App/Controls/Pinned.cs` | A heading that stays at the top of its scrolling group |
| Modify `App/ViewModels/{LapDetail,Session,Energy,SessionList,MainWindow,Stretch}ViewModel.cs`, `TraceRows.cs` | The pages on the new rules |
| Modify `App/Views/{LapDetailView,LapsView,EnergyView,SessionListPanel}.axaml`, `App/Controls/{TelemetryPlot,TrackMapControl,DeployMap}.cs` | Their looks |
| Modify `Core/{Models/Records,Hub/SessionList,Energy/PlanStretches,Recording/SessionAnalysisService}.cs`, `Storage/DuckDbTelemetryStore.cs` | Results in the lap summaries, driven stretches, the comparison's data |
| Modify the tool, `README.md`, `docs/screenshots/*`, `Core/Localization/uk*.json` | Checks, docs, texts |

---

### Task 0: Baseline

- [ ] **Step 1:** Run `dotnet test`. Expected: 450 tests pass. If not, stop and report which fail.
- [ ] **Step 2:** Run the tool's session runs into `<scratch>/look-before-en` and `-uk`. Expected: `saved …` lines, no `FAILED`. Keep both, with `loc-missing.txt`.
- [ ] **Step 3:** Run the measuring program (`<scratch>/lag`, mode `win`) on a copy of the owner's database, its `Measure("zooming, as now", …)` line alone. Expected: about 20 frames a second with two laps. Note the figure: Tasks 2 and 8 are held against it.

---

## Part 1: The list and the graphs

### Task 1: The list shows tracks, results and tyres

**Files:** Create `SessionResult.cs`. Modify `Records.cs`, `DuckDbTelemetryStore.cs`, `SessionList.cs`, `LapClassifier.cs`, `SessionListViewModel.cs`, `SessionListPanel.axaml`, the tool. Tests: `SessionResultTests.cs`, `LapSummaryTests.cs`, `SessionListTests.cs`.

**Interfaces — produces:**

```csharp
public sealed record TyreRun(string Compound, int Laps);
public sealed record SessionResult(int? Position, IReadOnlyList<TyreRun> Tyres)
{
    public static SessionResult None { get; }
    public static SessionResult Of(IReadOnlyList<LapRecord> laps);
}
// LapSummary gets:   public SessionResult Result { get; init; } = SessionResult.None;
// SessionEntry gets: public SessionResult Result { get; init; }   and
//                    public int? Position { get; }   // null unless a race or qualifying
```

- [ ] **Step 1: Write the failing tests.**
  - `The_position_is_the_one_FINISHED_shows`: laps with positions 5, 3, null → 3, equal to `SessionFacts.Of(laps, null).Position`.
  - `Tyres_are_runs_of_one_set`: Medium ×3 (stint 0), Medium ×2 (stint 1), Hard ×4 (stint 2) → `[(Medium, 3), (Medium, 2), (Hard, 4)]`; a lap with compound "Unknown" inside a run counts for that run.
  - `Only_a_race_and_a_qualifying_have_a_position`: session types 15 and 5 → 3; 1 (practice) and 18 (time trial) → null.
  - In `LapSummaryTests`: for both recordings `summaries[id].Result` has the same position and tyres as `SessionResult.Of(await analysis.GetClassifiedLapsAsync(recording, Ct))`.
  - In `SessionListTests`: an entry whose recording is gone has the result of its hub copy's `Strategy.Laps`.
- [ ] **Step 2:** Run the three classes. Expected: does not build.
- [ ] **Step 3:** Implement. Runs are cut with `LapClassifier.StintChanged` after `BackfillCompounds` (make it internal). `GetLapSummariesAsync` reads lap number, compound, stint index and position of the same laps in one more query over all recordings, and calls `SessionResult.Of` per recording. Compare `Result` by content where the list decides whether a row changed.
- [ ] **Step 4:** Run the classes. Expected: pass.
- [ ] **Step 5: Write the failing checks** in `CheckSessionList`: a track's heading has a `TrackThumb` with an outline before the name, and none for a track without a map; the race row says `RACE P<n>` with the number of the FINISHED fact, the practice row no position; a tyre strip's parts are as wide as their laps, in the tyres' colours, and its tooltip reads like `Medium 12 · Hard 13`; the hub-only row has both.
- [ ] **Step 6:** Implement the view (shape 34×22 px, strip 4 px high with 2 px between runs). Run the tool with `--session-list` in both languages. Expected: `ok`. Commit.

---

### Task 2: Zooming draws only what can be seen

**Files:** Create `LineThinner.cs`, `ThinLine.cs`. Modify `TelemetryPlot.cs`, the tool. Test: `LineThinnerTests.cs`.

**Interfaces — produces:**

```csharp
public static class LineThinner
{
    public const double Tolerance = 0.3; // px
    /// The points to draw, in order: those in view that move the line by more than the tolerance, and one on each side of the view.
    public static List<int> Keep(double[] x, double[] y, (double Left, double Right) view, double pixelsPerX, double pixelsPerY,
        bool step = false, double tolerance = Tolerance);
}
internal sealed class ThinLine(ChartSeries series) : IPlottable { internal int Drawn { get; } } // points in the last drawing
```

- [ ] **Step 1: Write the failing tests.**
  - `A_straight_line_needs_two_points`: 1,000 points of y = 2x → indices 0 and 999.
  - `No_point_left_out_is_further_than_the_tolerance`: 2,000 points of a sine with a one-sample spike → each point's distance to the kept line ≤ 0.3 px, the spike is kept, and fewer than a third of the points are.
  - `Only_the_view_is_kept`: the view 400–500 of 0–1,000 → first kept index is the last point before 400, last is the first after 500.
  - `Steps_stay_steps`: gears 3,3,3,4,4,5 with `step: true` → read back by "hold until the next point" every x gives the original value.
  - `A_car_going_backwards_is_drawn`: x 0,10,20,15,12,30 → the turning points 20 and 12 are kept.
  - `Odd_input`: no points → empty; one point → that one; a view beside the data → no exception; a NaN value is kept, so the line still breaks there.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement (Douglas–Peucker with a stack, on pixel distances). Run it. Expected: passes.
- [ ] **Step 3: Write the failing checks** in `CheckLapPage`: zoomed to a quarter of the lap, the speed line's `ThinLine.Drawn` is under a third of its samples; after a zoom no row outside the viewport is drawn again (its `RenderCount` stands still), and scrolled into view it shows the shared range; the value at the cursor is the full data's nearest sample.
- [ ] **Step 4:** Implement. A compact chart adds a `ThinLine` for each series that is a line; it draws with today's width, colour and dashes and keeps its thinned points until the view or the size changes. In `OnSharedRangeChanged` and `Rebuild`, a compact chart outside its scroll viewport only notes that it is out of date; `EffectiveViewportChanged` refreshes it. Keep what README says about the render thread: plots change only under `Plot.Sync`, and drawing touches no Avalonia object.
- [ ] **Step 5:** Run the tool's session runs and the measuring program. Expected: `ok`, the existing "drawn on another thread" check included, and **at least 45 frames a second** with two laps. If it is less, profile before changing anything, and don't raise the tolerance above 0.3 px. Commit with both figures.

---

### Task 3: Graphs of one height, with cells and up to four laps

**Files:** Create `GraphScale.cs`, `MarkCells.cs`. Modify `TraceRows.cs`, `ChartModel.cs`, `TelemetryPlot.cs`, `LapRuler.cs`, `LapTrace.cs`, `LapDetailViewModel.cs`, `LapDetailView.axaml`, the tool. Tests: `GraphScaleTests.cs`, `LapTraceTests.cs`.

**Interfaces — produces:**

```csharp
/// The numbers beside a graph, evenly spaced, and the range they stand in: half a step beyond the outer ones.
public sealed record GraphScale(IReadOnlyList<double> Marks, double Low, double High)
{
    public static GraphScale Fit(double min, double max, double leastStep, bool withZero = false);
    public static GraphScale Fixed(double first, double step, double min, double max); // three numbers; Fit with a larger step when the data doesn't fit
    public static GraphScale Categories(int count);                                    // 0, 1, 2 …
}
public sealed record TraceLap(string Label, string Color, IReadOnlyList<TelemetrySample> Samples); // "L14"; "L1 #4" from another session
public sealed record TraceMark(double Value, string Text); // Text "" where the number can't exist
public static class TraceCatalog
{
    public const double RowHeight = 84;
    public static IReadOnlyList<(string Tab, IReadOnlyList<TraceRow> Rows)> Build(IReadOnlyList<TraceLap> laps, XAxisMode mode, TraceMarks marks);
}
// TraceRow: Name, Unit, Chart, IReadOnlyList<TraceMark> Marks, string Hint, IReadOnlyList<TraceSlot> Values, void ReadAt(double? x)
// TraceValue(string Text, string Name, IBrush Swatch, string Tip = "")
```

- [ ] **Step 1: Write the failing tests.** Steps are 1, 2, 2.5 or 5 × a power of ten and at least `leastStep`; the smallest one whose range holds the data is used, with the middle number a multiple of the step and nearest to the data's centre.

| Call | Marks | Range |
|---|---|---|
| `Fit(38.2, 40.1, 0.1)` | 38, 39, 40 | 37.5–40.5 |
| `Fit(12.4, 13.1, 1)` | 12, 13, 14 | 11.5–14.5 |
| `Fit(10, 10, 1)` | 9, 10, 11 | 8.5–11.5 |
| `Fit(-0.12, 0.83, 0.1, withZero: true)` | 0, 0.5, 1 | −0.25–1.25 |
| `Fit(-0.9, -0.2, 0.1, withZero: true)` | −1, −0.5, 0 | −1.25–0.25 |
| `Fixed(80, 120, 62, 331)` | 80, 200, 320 | 20–380 |
| `Fixed(80, 120, 0, 331)` | 0, 200, 400 | −100–500 |
| `Categories(4)` | 0, 1, 2, 3 | −0.5–3.5 |

  And over 2,000 random ranges: three marks, evenly spaced, the data inside, and 0 among them with `withZero`.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement; run it. Expected: passes.
- [ ] **Step 3: Write the failing checks** in `CheckLapPage`, on every tab, with one lap and with two:
  - every row is 84 px high, and the six driving rows fit without scrolling at 1440×900;
  - for each number, the middle of its tag and its grid line's pixel (from the plot's own axes) differ by at most 0.5 px. This replaces `CheckNames`;
  - RACE POSITION in first place has no "P0"; DEPLOY MODE has four cells, OVERTAKE / AERO two;
  - the columns are 142 px, the rest, and 102 px, and a corner's band above the rows starts at the same pixel as in them;
  - the right column has a cell per lap, three as a minimum; a dot stands on each lap's line at the cursor and goes with it;
  - with one lap DELTA and BATTERY DELTA are there and say "Pick a second lap to see the gap"; with two no row has moved.
- [ ] **Step 4:** Implement. Scales: speed `Fixed(80, 120)`, throttle and brake `Fixed(0, 50)`, gear `Fixed(0, 4)` with 0 as N, steering `Fixed(-100, 100)`, deploy mode `Categories(4)`, overtake / aero `Categories(max(2, highest + 1))`, everything else `Fit` over every lap drawn with these least steps: RPM 1000, g 1, position 1, temperatures 5, wear and damage 1, pressure 0.5, fuel 0.1, MJ 0.1, kW 50, deltas 0.1 s and 0.1 MJ. Numbers below 0 are blank for quantities that can't be negative, below 1 for the position. The time and battery deltas have a line per lap after A. Rows with several lines show lap A only; their cells have short names (`FL`, `DEPL`, `HARV`, `OVT`, `AERO`, `GBOX`, `REAR` and the like) with the full name in the tooltip. A compact plot is all data now: `CompactAxisWidth` goes, and `LapRuler` with it to the plot's own edges. Remove `FillToZero`, `DeltaRuns` with its two tests, `CompactTickGenerator` and the difference beside the values. The dots are drawn by `CursorLayer`, so pointing still redraws no trace. Today's lists feed it one or two laps until Task 4.
- [ ] **Step 5:** Run `dotnet test` and the tool's session runs. Expected: all pass, `ok`. Look at the captures of all four tabs beside the design's picture. Commit.

---

## Part 2: Comparing laps

### Task 4: The lap strip

**Files:** Create `LapPicks.cs`, `LapStripLayout.cs`, `LapGaps.cs`, `PickedLaps.cs`, `LapStripViewModel.cs`, `LapStrip.axaml(.cs)`. Delete `LapStepping.cs`, `LapSteppingTests.cs`. Modify `LapDetailViewModel.cs`, `LapDetailView.axaml(.cs)`, `TrackMapControl.cs`, `LapRuler.cs`, `MainWindowViewModel.cs`, `SessionViewModel.cs`, `App.axaml.cs`, the tool. Tests: `LapPicksTests.cs`, `LapStripLayoutTests.cs`, `LapGapsTests.cs`.

**Interfaces — consumes:** `TraceCatalog.Build`, `TraceLap` (Task 3). **Produces:**

```csharp
public readonly record struct LapKey(long RecordingId, int LapNumber); // moved here
public sealed class LapPicks // immutable: each method returns the picks after it
{
    public const int Max = 4;
    public static LapPicks None { get; }
    public static LapPicks Of(params IReadOnlyList<LapKey> laps);
    public IReadOnlyList<LapKey> Laps { get; }
    public bool IsFull { get; }
    public int IndexOf(LapKey lap);                                    // 0 is A; -1: not picked
    public LapPicks Add(LapKey lap);
    public LapPicks Remove(LapKey lap);
    public LapPicks MakeReference(LapKey lap);
    public LapPicks Step(IReadOnlyList<LapKey> lapsOfItsSession, int step);
    public LapPicks Keep(Func<LapKey, bool> stillThere);
}
public static class LapStripLayout
{
    public const double Card = 208, NarrowCard = 144, Gap = 8;
    public static (int Lines, double BoxWidth, bool Scrolls) Boxes(double width, int laps);  // 84 px in one line, else two of at least 61, 4 px between
    public static bool NarrowCards(double width, int cards);                                  // the boxes would get less than 300
}
public sealed record LapGaps(uint BestMs, double ScaleMs)
{
    public static LapGaps Of(IReadOnlyList<LapRecord> laps, IReadOnlySet<int> paceLaps);
    public double? GapMs(LapRecord lap);  // null without a best lap or a time
    public double Share(LapRecord lap);   // 0 to 1
}
public sealed class PickedLaps // App service, a singleton
{
    public LapPicks Picks { get; set; }
    public event Action? Changed;
}
// LapDetailViewModel, in place of LoadAsync(recording, lap): shows the picks of PickedLaps over this session's boxes
public Task OpenAsync(RecordingInfo session);
// SessionViewModel, in place of LapOpened: a row sets the picks to its lap first, the bar over the table leaves them
public event Action<RecordingInfo>? LapsOpened;
```

- [ ] **Step 1: Write the failing tests.**
  - Picks: `Add` keeps the order, ignores a lap already picked and a fifth one; `Remove` moves the later laps up; `MakeReference(C)` of A B C D gives C A B D; `Keep` drops laps that are gone; the same lap number of another recording is another lap.
  - `Stepping_moves_the_last_lap_past_the_picked_ones`: session laps 1–5, picks [2, 3]; →: [2, 4]; from [4, 3] →: [4, 5]; from [1, 5] →: unchanged; one pick [2] ←: [1].
  - Layout: `Boxes(860, 10)` one line of 82.4 px is too narrow → two lines; `Boxes(860, 9)` one line; `Boxes(860, 25)` two lines, no scrolling; `Boxes(860, 50)` two lines of 61 px, scrolls; `NarrowCards(1304, 4)` false, `NarrowCards(964, 3)` false, `NarrowCards(964, 4)` true.
  - Gaps: laps of 90.0, 90.4 and 93.0 s, the last not a pace lap → scale 1,000 ms, shares 0, 0.4 and 1; a pace lap 2.5 s off → scale 2,500 ms; no valid lap → every gap null, every share 0.
- [ ] **Step 2:** Run the classes. Expected: does not build. Implement; run them. Expected: pass.
- [ ] **Step 3: Write the failing checks.** In `CheckLapPage`, with real clicks and keys, in place of the checks on the lists and on the comparison with the best lap:
  - lap 2 opens alone; a click on two other boxes gives A, B, C in three colours, on boxes, cards, lines, cells and trajectory alike; a click on a picked box takes it off, on the last one does nothing; with four the other boxes are disabled and say why; a click on a card makes it A and the gaps change to it; ✕ takes it off;
  - + FROM ANOTHER SESSION lists the recordings at this track and game, newest first, without this one and without hub-only sessions; picking a lap adds a card "L<n> #<id>" and no box; ← and → then move that lap in its own session;
  - cards show gap, speed, gear and three bars at the cursor, and the lap's gap and three sectors without it; the gap at the cursor equals DELTA's cell; a card's tooltip has the tyre, its age and the session; sectors and corners stay the open session's with another session's lap as A;
  - boxes made from 25 and from 50 invented laps, at both sizes, with one to four cards: nothing cut, two lines, the picked ones in view, an invalid time in red, hatched bars for pit, SC, VSC and red flag;
  - Esc, 1–5, DISTANCE / LAP TIME, the zoom kept from lap to lap, and the lap being driven work as before.
  - Review Focus 1: with a recording running, a finished lap adds a box and changes neither picks nor zoom; a picked lap taken away from the store leaves them. Review Focus 2: the compared recording is deleted → its card goes; the only one is deleted → LAPS. Review Focus 3: five clicks without waiting → the page settles on the last state, and every label belongs to its values. Review Focus 5: a session with only invalid laps opens with "—" for gaps.
- [ ] **Step 4:** Implement. `LapDetailViewModel` loads the picks that aren't in its sample cache and builds the rows only when all are there, under `_loadVersion`. It follows `PickedLaps.Changed`, the session's refreshed laps and `TelemetryRuntime.SessionsChanged`. `MainWindowViewModel` clears the picks when another session is opened. `TrackMapControl` gets `Laps` (samples and colour each) in place of `ActiveLap` and `ReferenceLap`; COLOUR BY INPUTS colours lap A. The sector band keeps its names and loses its times. Remove the lists, `CompareChoice`, `LapOption`, `RecordingOption` and `XAxisOption`, and rewrite the page's help text.
- [ ] **Step 5:** Run `dotnet test` and the tool's session runs. Expected: all pass, `ok`. Run the measuring program with two and with four laps. Expected: at least 45 frames a second with two, and with four no fewer than Task 0's figure for two. Commit with the figures.

---

## Part 3: The other tabs

### Task 5: STINTS, beside your other sessions

**Files:** Create `SessionComparison.cs`, `StintsViewModel.cs`. Rename `StrategyView` → `StintsView`. Modify `SessionAnalysisService.cs`, `SessionFacts.cs`, `SessionViewModel.cs`, `MainWindowViewModel.cs`, `MainWindow.axaml`, `SessionFactsViewModel.cs`, `StartupOptions.cs`, the tool. Tests: `SessionComparisonTests.cs`, `SessionFactsTests.cs`.

**Interfaces — produces:**

```csharp
/// A figure is null when there are too few clean laps for it (own) or none here has it (others): never a default.
public sealed record StintFigures(double? CleanPace, double? SlowerPerLap, double? WearPerLap, double? LifeLaps);
public sealed record StintComparison(StintAnalysis Stint, int CleanLaps, StintFigures Own, StintFigures? Others, int OtherSessions, bool FromOtherLengths);
public sealed record StopComparison(PitStopAnalysis Stop, double? OthersLoss, int OthersStops);
public sealed record SessionComparison(IReadOnlyList<StintComparison> Stints, IReadOnlyList<StopComparison> Stops,
    double? FuelPerLap, double? OthersFuelPerLap, FuelEffect FuelEffect, int OtherSessions)
{
    public static SessionComparison Of(RaceInput session, IReadOnlyList<RaceInput> others, StrategyOptions? options = null);
}
// SessionAnalysisService; null when the session has no laps
public Task<SessionComparison?> CompareWithOthersAsync(RecordingInfo session, HubSession? saved, CancellationToken ct = default);
// MainTab.Strategy becomes MainTab.Stints
```

- [ ] **Step 1: Write the failing tests** on simulated sessions at Monza (`HubTestBase`).
  - `A_stints_figures_are_the_hubs`: for a session with one stint on each tyre, each stint's wear, life and slower-each-lap equal `CompoundLibraryBuilder.Build([session], null, options, length)`'s model of that tyre to 1e-9.
  - `Clean_pace_is_compared_like_for_like`: the others' clean pace equals the mean over the stint's own `PaceLaps` of `model.LapSeconds(lap.TyreAge) + fuelEffect × lap.FuelKg`, both from the others' library.
  - `The_session_itself_is_not_among_the_others`, also when it is saved to the hub: `OtherSessions` is 1 with two sessions at the track, 0 with one.
  - `No_default_is_shown_as_the_others`: others without a stop, without a stop under a safety car, or without a measured slope → those figures null; a stop under a safety car is compared with `SafetyCarPitLossSeconds`, one under a VSC with the virtual one's.
  - `A_tyre_nobody_else_ran_has_no_others`: `Others` null, the stint's own figures there. A stint with one clean lap: `SlowerPerLap` null.
  - In `SessionFactsTests`: `CleanPaceMs` is the average of `analysis.PaceLaps` and `CleanLaps` their number (call 1), and for a race lap 1 isn't among them. The assertions there on `RegularLapCount` and `AverageLapMs` go.
- [ ] **Step 2:** Run both classes. Expected: does not build. Implement: a stint's figures come from `Build` on the session with only that stint in `Analysis.Stints` and `PaceLaps`, its `FuelEffect` kept; the others' from one `Build` over them, both for this session's race length from `LoadTrackSessionsAsync`. Run them. Expected: pass.
- [ ] **Step 3: Write the failing checks** in the tool:
  - the tab says STINTS, and `--tab strategy` and `--tab stints` both open it, as do the facts that opened STRATEGY;
  - "Two stops" at a track with other sessions: a row per stint with four figures, the others' and the difference under each, amber when worse and green when better, "±" and no colour when they round to the same; the pit stops' tooltips have lane and stationary time;
  - fuel per lap has the others' beside it; the tooltip of the slower-each-lap figure has the fuel effect used and says whether it was measured;
  - the only session at a track: no others' figures, and the one line about the next session; a tyre first run here says so; a dash has its reason as a tooltip;
  - THE TRACK'S PLANS opens the hub's STRATEGY for this track and game;
  - the position line is white; the fuel calculator, wheel wear, limiting tyre and lap bars are gone; nothing is cut at both sizes; a hub-only session shows it all.
- [ ] **Step 4:** Implement. The comparison is worked out when STINTS or LAPS is on screen, and again when the session's laps or the track's sessions change. Texts, exact: `The next session you drive here will be compared with this one.`, `First run on this tyre here`, `Weather and track conditions aren't corrected for.`
- [ ] **Step 5:** Run `dotnet test` and the tool's session runs. Expected: all pass, `ok`. Commit.

---

### Task 6: LAPS by stint, with COMPARE

**Files:** Create `Pinned.cs`. Modify `LapsView.axaml(.cs)`, `SessionViewModel.cs`, the tool.

**Interfaces — consumes:** `PickedLaps`, `LapPicks`, `LapGaps` (Task 4), `SessionComparison` (Task 5). **Produces:**

```csharp
/// Attached to a heading in a scrolling page: it stays at the top while its parent is scrolled through, and leaves with its end.
public static class Pinned { public static readonly AttachedProperty<bool> IsPinnedProperty; public static readonly AttachedProperty<double> OffsetProperty; } // room above it, px
```

- [ ] **Step 1: Write the failing checks** in the tool, at both sizes:
  - a heading per stint with tyre, laps, clean pace and what each lap adds, the last two equal to STINTS' own figures;
  - bars as wide as `LapGaps.Share`, in the tyre's colour; the best lap says BEST; pit, SC, VSC and red flag laps are hatched and named;
  - + picks a lap and shows the letter and colour the lap page gives it; a click on the letter takes it off; with four picked the other + are disabled; the bar over the table lists the picks and opens all of them; Esc comes back to the same picks; another session clears them;
  - a click elsewhere on a row opens that lap alone;
  - scrolled halfway through the second stint, the column names and that stint's heading are at the top, and the first stint's is gone;
  - a hub-only session has no COMPARE column and opens nothing; a session with only invalid laps has "—" and no bars (Review Focus 5); 50 laps fill the page in under 200 ms.
- [ ] **Step 2:** Run the tool with `--session-looks`. Expected: the new checks print `FAILED`.
- [ ] **Step 3:** Implement: groups in one scroll viewer, each row a button, with today's columns and keyboard access kept. `Pinned` moves its heading with a transform on scroll, so no row is laid out again.
- [ ] **Step 4:** Run `dotnet test` and the tool's session runs. Expected: all pass, `ok`. Commit.

---

### Task 7: ENERGY on the hub's map

**Files:** Modify `PlanStretches.cs`, `StretchViewModel.cs`, `DeployMap.cs`, `EnergyViewModel.cs`, `EnergyView.axaml`, `TrackMapControl.cs`, the tool. Test: `PlanStretchesTests.cs`.

**Interfaces — consumes:** `Pinned` (Task 6). **Produces:**

```csharp
public static IReadOnlyList<PlanStretch> Of(TypicalLap lap);  // PlanStretches: as driven; Zone null, Number 0
public bool IsRecharge => Zone is null && Mode == DeployModes.None; // PlanStretch; DeployMap and StretchViewModel ask this instead of Zone
```

- [ ] **Step 1: Write the failing tests.**
  - `A_driven_lap_is_cut_where_the_mode_changes`: Hotlap for 300 m, Overtake for 200 m, None for 500 m while the battery gains 5 % → three stretches with those ends, the third a recharge, each with the battery at both ends.
  - `A_short_or_poor_way_is_no_recharge`: None for 100 m, or for 500 m with a gain of 0.5 % → no stretch.
  - `A_flicker_belongs_to_the_stretch_before_it`: Hotlap 300 m, None 50 m, Hotlap 300 m → one stretch of 650 m (call 5).
  - A lap all on None that gains nothing → empty.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement; run it. Expected: passes, the plan's stretches included.
- [ ] **Step 3: Write the failing checks** in the tool: ENERGY has a `DeployMap` with the open session's typical lap; tags read like `H 45%` with no Z; pointing at one shows the battery at both ends, FROM and UNTIL; the legend stands in a strip under the map, START LINE in it; no MODE / BATTERY switch, while MJ / % still changes the summary, the table and the trace; scrolled down, LAP BY LAP's headings are at the top; nothing is cut at both sizes. Change `CheckSessionOnly`, which expects the switch and sets `MapColoring`.
- [ ] **Step 4:** Implement with the hub's legend strip from `HubEnergyPanel.axaml`. Remove `MapColoring`, the energy pens and the mode-change tags from `TrackMapControl`, and `Layer`, `Recolour` and the battery legend from `EnergyViewModel`.
- [ ] **Step 5:** Run `dotnet test`, the tool's session runs and `--hub-pages` in both languages (the hub draws the same map). Expected: all pass, `ok`. Commit.

---

### Task 8: Real recordings, README, screenshots

- [ ] **Step 1:** On a **copy** of the owner's database in the scratch folder, with a throwaway program: every session's list row, comparison, picks of its first four laps, graphs of all tabs and driven stretches are built without an exception; and for every session with one stint on a tyre, STINTS' wear, life and slower-each-lap equal the hub's library built on that session alone. If the file is locked, ask the owner to close the app; don't. Note the figures for the commit message.
- [ ] **Step 2:** Measure again as in Task 0, with two and four laps. Expected: at least 45 frames a second with two; with four no fewer than Task 0's figure for two.
- [ ] **Step 3:** README: *Navigation*, *Pages*, *Charts and map*, *Strategy analytics*, *Energy analysis*, the lap page's lines and *Screenshots*. Nothing in it names STRATEGY as a SESSION tab, the lists, or the dashed best-lap reference on the lap page. New pictures from the English 1440×900 run: `02-laps`, `03-lap-detail` (four laps), `11-strategy-two-stops` → `11-stints`, `13-energy`, `38-session-list`; delete the pictures nothing links to.
- [ ] **Step 4:** Go through the design section by section, *What goes* included, with the tool's pictures: each line is there, or is one that goes.
- [ ] **Step 5:** Run `dotnet test`, and all of the tool's parts in both languages. Expected: all pass, `ok`, and no text in `loc-missing.txt` that wasn't in Task 0's. Squash into one commit per part, each with its tests, README lines and Ukrainian texts; show the owner the result and ask before anything is pushed, merged or tagged.
