# Series Look Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild the hub and the eight overlays in the shared look of Race Telemetry and the GSL site, with a timing tower whose length the driver sets.

**Architecture:** The overlays drop their own fonts and corners and use the app's one set of tokens. The hub becomes a left column (tracks, setups card) beside the open track's header, key facts and pages; its facts are read from the view models of the pages they come from. What can be tested without a window (tower length, track counts, guide score, test progress) lives in Core.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, DuckDB.NET, xunit.v3.

**Spec:** [2026-12-26-series-look-design.md](../specs/2026-12-26-series-look-design.md), with the approved pictures beside it.

## Global Constraints

- Sizes, shades and wording are the spec's. Red `#E10600` only for bars, plates and fills; the words beside it are white. On a red plate text is `#FFFFFF`.
- The hub works at 1440×900 and 1100×700, in English and Ukrainian, with nothing cut off.
- What the plans, the tuner and the overlays calculate does not change, except the tower's length.
- No new packages. Saved settings and overlay positions keep working.
- Race Telemetry and GSL_Website are read only.
- Every new text gets its Ukrainian in `Core/Localization/uk*.json`. Capitals are applied after translation (`Caps`).
- Tests go in `tests/F1Telemetry.Tests`, which references Core and Storage but not App. What needs a window is a `Check(…)` in `tools/F1Telemetry.Screenshots`.
- Run the suite's independent parts, and the tool's language runs, at the same time.
- Task commits on branch `series-look` (cut from `setup-tuner`) are checkpoints, squashed at the end. Never push, merge or tag without the owner's OK.

## Review Focus

1. **Clicking quickly through tracks:** a slow figure of the last track must never appear under the new track's name. (Task 7)
2. **A recording ends or is deleted while the hub is open:** counts, facts and pages are read again; nothing old stays. (Task 6)
3. **A field shorter than the asked tower, or no player in it:** every car once, or an empty tower; no gaps or crash. (Task 2)
4. **A long tower placed at the bottom or enlarged:** it stays on the screen, and its preset uses its real height. (Task 3)
5. **Long names in the 272 px column:** Ukrainian labels and long track names are trimmed, never drawn over the outline. (Task 6)

## File Structure

| File | Responsibility |
|---|---|
| Modify `App/Theme/Tokens.axaml`, `App/ViewModels/Palette.cs` | The new shades |
| Delete `App/Theme/HudTokens.axaml`; modify `App/Theme/Hud.axaml` | Overlay frame and plate on the app's tokens |
| Modify `Core/Engine/TimingTower.cs`, `App/ViewModels/TimingOverlayViewModels.cs` | Tower length, rows |
| Modify `App/Views/Overlays/*.axaml`, `App/Controls/{RadarControl,InputTraceControl,CarDamageControl,SectorBar}.cs` | The overlays |
| Modify `App/Services/{SettingsService,OverlayManager}.cs`, `App/ViewModels/SettingsViewModel.cs`, `App/Views/OverlaysView.axaml` | Length settings, overlay sizes |
| Modify `Core/Hub/{TrackHub,TrackHubService}.cs`, `Core/Setups/SetupComparer.cs` | Track counts, guide score, test progress |
| Create `App/Controls/TrackThumb.cs` | A track's outline as one line |
| Create `App/Views/HubTracksPanel.axaml`, `HubSetupsCard.axaml`, `HubTrackHeader.axaml`, `HubSessionsPanel.axaml`, `HubEnergyPanel.axaml` (each with `.axaml.cs`) | The hub's parts, so that `HubView.axaml` is only the frame |
| Create `App/ViewModels/HubTrackRowViewModel.cs`, `HubFactsViewModel.cs` | A row of the list; the key facts |
| Modify `App/ViewModels/{HubViewModel,TuneViewModel}.cs`, `App/Views/{HubView,TuneView,SetupsView}.axaml` | The frame, loading, setups pages |
| Modify `tools/F1Telemetry.Screenshots/Program.cs`, `README.md`, `docs/screenshots/*`, `Core/Localization/uk*.json` | Checks, docs, texts |

---

### Task 0: Baseline

- [ ] **Step 1:** Run `dotnet test`. Expected: 348 tests pass. If not, stop and report which fail.
- [ ] **Step 2:** Run `dotnet run --project tools/F1Telemetry.Screenshots -- <scratch>/before`, again with `--lang uk`, and with `--hub-empty`. Expected: `saved …` lines, no `FAILED`. Keep the pictures for comparison.

---

### Task 1: The series' shades

**Files:** Modify `Tokens.axaml`, `Palette.cs`, and the copies of old shades in `Controls/{CarDamageControl,CompoundBadge,GuideIllustration,Hatch,InputTraceControl,PadBindingView,RadarControl,SectorBar,TelemetryPlot,TrackMapControl}.cs` and `ViewModels/{EnergyViewModel,RacePlansViewModel,TimingOverlayViewModels,TraceRows}.cs`.

**Interfaces — produces:** `Palette.{Bg0,Panel,Raised,Selected,Divider,Line,LineStrong,TextHi,TextMid,TextLo,Danger}Hex` constants beside the brushes, for controls that need a colour in code.

- [ ] **Step 1:** In the screenshot tool add `CheckPalette()`: for each name above, the brush resource `<Name>Brush` in `Tokens.axaml` equals the `Palette` constant, and equals the spec's new value. Run it. Expected: `FAILED` for every shade.
- [ ] **Step 2:** Set the spec's values in both files, and replace the copies in the listed files with the constants. `OnColor` (dark text on a bright fill) follows the background. `DeployModeHex[0]` and `ErsNoneColor` stay `#3A404C` (an ERS colour, not a line). The near-black plot grounds (`#0B0C0F`, `#0D0F13`, `#1A1D23`) become Bg0, Bg0 and Raised.
- [ ] **Step 3:** Search `src` for the spec's twelve old values. Expected: only `DeployModeHex` and `ErsNoneColor`.
- [ ] **Step 4:** Run the tool. Expected: `ok` for every shade. Compare with `before`: same layout, neutral greys.
- [ ] **Step 5:** Commit.

---

### Task 2: A tower of any length

**Files:** Modify `Core/Engine/TimingTower.cs`. Test: `OverlayTimingTests.cs`.

**Interfaces — produces:**

```csharp
public const int MaxEachWay = 21; // a 22-car grid without the player
public static TowerBoard Build(FieldSnapshot field, TowerGapMode mode, int ahead = Ahead, int behind = Behind)
```

`Ahead` = 3 and `Behind` = 2 stay as the defaults. Values below 0 count as 0; there is no upper limit here.

- [ ] **Step 1: Write the failing test.** `Field(int cars, int player)` builds that many cars with the file's `Car(…)`.

```csharp
[Theory]
[InlineData(22, 7, 5, 4, 2, 11)]    // five ahead, four behind
[InlineData(22, 1, 5, 4, 1, 10)]    // leading: the length is kept
[InlineData(22, 22, 5, 4, 13, 22)]  // last
[InlineData(22, 7, 0, 0, 7, 7)]     // only you
[InlineData(22, 7, 22, 22, 1, 22)]  // the whole field
[InlineData(4, 2, 5, 4, 1, 4)]      // fewer cars than asked for
[InlineData(22, 7, -3, 2, 7, 9)]    // nonsense in a settings file
public void Tower_shows_as_many_cars_as_asked(int cars, int player, int ahead, int behind, int first, int last)
{
    var rows = TimingTower.Build(Field(cars, player), TowerGapMode.GapToMe, ahead, behind).Rows;
    Assert.Equal(Enumerable.Range(first, last - first + 1), rows.Select(r => r.Position));
}

[Fact]
public void Tower_without_the_player_is_empty() =>
    Assert.Empty(TimingTower.Build(Field(10, player: 0), TowerGapMode.GapToMe, 22, 22).Rows);
```

- [ ] **Step 2:** Run the class. Expected: FAIL, `Build` takes no such arguments.
- [ ] **Step 3:** Implement `Build`. Remove `TowerFastestLap` and `TowerBoard.FastestLap` (the footer goes); `TowerRow.HasFastestLap` stays, also for a holder found through the field's `FastestLap`. In `Tower_shows_the_fastest_lap_in_races_only` keep the assertions about rows and drop those about `board.FastestLap`.
- [ ] **Step 4:** Run the whole suite. Expected: all pass.
- [ ] **Step 5:** Commit.

---

### Task 3: The overlay frame and the timing tower

**Files:** Delete `HudTokens.axaml`; modify `Hud.axaml`, `TimingTowerOverlayView.axaml`, `TimingOverlayViewModels.cs`, `SettingsService.cs`, `OverlayManager.cs`, `SettingsViewModel.cs`, `OverlaysView.axaml`, `uk.json`, the screenshot tool.

**Interfaces:**
- Consumes: `TimingTower.Build(field, mode, ahead, behind)`, `TimingTower.MaxEachWay`.
- Produces:
  - Styles for Task 4: `Border.hud` (Panel, 1 px Line, square), `Border.hudhead` (32 px, 1 px divider below), `Border.hudplate` (red, slanted right edge, 32 px) with `TextBlock` inside in Oswald 17 px white, `TextBlock.hudnum` (JetBrains Mono Medium 19 px).
  - `AppSettings.TowerAhead` (3), `TowerBehind` (2), `TowerWholeField` (false).
  - `TimingTowerOverlayViewModel.CarsAhead`, `CarsBehind`, `WholeField`.
  - `OverlayManager`: `SizeOf(OverlayKind)`; for the tower the height is 34 + 30 × rows on show, for the others the fixed table.

- [ ] **Step 1:** In the screenshot tool add `CheckTower()`: with the preview loaded and 5 ahead, 4 behind, the view is 300 wide and 334 high (±2) with ten rows; with whole field on, 22 rows; every gap's text block has weight Medium and no filled background; the gaps are `−0.644` in `Palette.Faster` and `+0.812` in `Palette.Slower`; `OVERLAYS` shows CARS AHEAD, CARS BEHIND and WHOLE FIELD only on the tower's line. Run. Expected: FAILED.
- [ ] **Step 2:** Move the overlays to the app's fonts and corners: delete `HudTokens.axaml` and its includes, rewrite `Hud.axaml` to the styles above. Remove the Chakra Petch files and mentions (`App.axaml.cs`, `CarDamageControl`, `OFL.txt` entry). `wordmark.svg` names Oswald instead.
- [ ] **Step 3:** Rebuild the tower view to the spec. Columns: 30 place, 4 stripe, 8 gap, 46 code, `*` gap to car (right), 8, 20 tyre ring, 24 age, 8 battery (18 high, fill from the bottom, width 8), 8, 44 penalty. `TowerRowViewModel`: `ErsFill` becomes the fill's height (0–16), `Ers` text goes, `CodeBrush` is `Palette.SessionBest` for the fastest-lap holder. `GapBrush` alone carries the tone, PIT in `Palette.Info`. Remove the legend, footer and column names with their properties. The header's plate is "LAP" in races and "Q1", "SQ2" and so on in qualifying; other sessions show their short name.
- [ ] **Step 4:** Give `LoadPreview` 22 cars with the player seventh, keeping today's six around them, so the length can be judged.
- [ ] **Step 5:** Add the settings. The two numbers are the `NumericUpDown` of the DAMAGE POP-UP row (0–21, step 1), clamped when read; WHOLE FIELD is a toggle that disables them and keeps their values. A change saves and redraws the preview at once (`ApplySettings`).
- [ ] **Step 6:** `PresetPosition` uses `SizeOf`. In `CheckTower` add: with 22 rows at 100 %, BottomRight puts the tower's bottom edge above the screen's bottom edge.
- [ ] **Step 7:** Change the tower's description to "The cars around you: gap, tyre and age, battery charge, penalties and warnings." Add the Ukrainian for it and for CARS AHEAD, CARS BEHIND, WHOLE FIELD.
- [ ] **Step 8:** Run the suite and the tool in both languages. Expected: all pass, no `FAILED`. Compare `08-hud-overlays` with the spec's picture.
- [ ] **Step 9:** Commit.

---

### Task 4: The other seven overlays

**Files:** Modify the other `Views/Overlays/*.axaml`, `Controls/{RadarControl,InputTraceControl,CarDamageControl,SectorBar}.cs`, their view models where a filled block becomes coloured text, `OverlayManager.Sizes`, `uk.json`.

**Interfaces — consumes:** Task 3's styles and `SizeOf`.

- [ ] **Step 1:** In the screenshot tool add `CheckOverlays()`: each view's measured width is the spec's (500, 280, 552, 240, 330, 330, 400, 280); measured size equals `SizeOf` within 4 px; no text block is cut off (its desired width fits its bounds). Run in both languages. Expected: FAILED on widths.
- [ ] **Step 2:** Rebuild each to the spec's table and picture:
  - Lap timing: 5 columns, sector times in the status colour, best lap in the header.
  - Delta: number 56 px, sector line under it.
  - Input trace: 3 px red top edge, radii 0.
  - Radar: disc on Panel, square cars, same colours and logic.
  - Conditions: header with track and air temperature, VSC line with its 4 px edge, weather and state, three forecast cells, two laps-left cells.
  - Damage page: DRS and ERS state in the header, the VSC line as today, car with square tyres in Oswald and JetBrains Mono, floor, diffuser and gearbox cells.
  - Sector box: place on the plate, slanted bars, time and gap 34 px.
  - ERS plan: plate, mode letters stay filled.
- [ ] **Step 3:** Everything shown today that is not in the spec's "What goes away" must still be there. Go through each old view's bindings and tick them off; write any that has no place into the ledger.
- [ ] **Step 4:** Update `Sizes`. Run the tool in both languages. Expected: no `FAILED`. Compare `07`, `08`, `16`, `19` and `22` with the spec's picture.
- [ ] **Step 5:** Commit.

---

### Task 5: What the hub needs from Core

**Files:** Modify `TrackHub.cs`, `TrackHubService.cs`, `SetupComparer.cs`. Test: `TrackHubTests.cs`, `SetupComparerTests.cs`.

**Interfaces — produces:**

```csharp
public sealed record HubTrack(GameFormat Format, int TrackId, string Name, int Sessions, DateTimeOffset LastDriven);
public async Task<IReadOnlyList<HubTrack>> TracksAsync()              // TrackHubService, replaces the tuple list

public sealed record TrackGuides(DataGuide Strategy, DataGuide Energy)  // Done, Total, Left over both
public async Task<TrackGuides> GuidesAsync(GameFormat format, int trackId)

public static int MostCommonLength(IEnumerable<TrackSession> sessions) // TrackHub; replaces the copies in HubViewModel and RacePlansViewModel

public sealed record SetupTestProgress(bool OnTested, int Done, int Needed);
public SetupTestProgress? Progress { get; }                            // SetupComparison; null once there is a verdict
```

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact]
public async Task A_track_counts_each_session_once()
// Two recorded sessions, one saved to the hub, then the saved one's recording deleted.
// After each of the three steps: Assert.Equal(2, track.Sessions). LastDriven is the later session's start throughout.

[Fact]
public async Task The_guides_score_is_the_same_with_and_without_the_recording()
// Score one unsaved session, save it, delete its recording, score again.
// Assert.Equal((a.Done, a.Total), (b.Done, b.Total)); Assert.Equal(a.Total - a.Done, a.Left); Assert.True(a.Left > 0);

[Fact]
public void Progress_counts_the_setup_that_lacks_laps()
{
    Assert.Equal(new SetupTestProgress(true, 5, 8), Compare(Laps(85), [.. Laps(84.5).Take(5)]).Progress);
    Assert.Equal(new SetupTestProgress(false, 3, 8), Compare([.. Laps(85).Take(3)], Laps(84.5)).Progress);
    Assert.Equal(new SetupTestProgress(true, 0, 8), Compare([], []).Progress);
    Assert.Equal(new SetupTestProgress(true, 10, 13), Compare(Laps(85), Laps(84.7)).Progress);
    Assert.Null(Compare(Laps(85), Laps(84.5)).Progress);
}
```

- [ ] **Step 2:** Run both classes. Expected: FAIL, the names don't exist.
- [ ] **Step 3:** Implement. A recording and its hub copy are one session (`HubSession.IsOf`), as in `LoadTrackSessionsAsync`. `GuidesAsync` does what `HubViewModel.LoadGuidesAsync` does today: strategy guide at the most common race length, energy guide from the car model and plan laps. `Progress` looks at the tested setup first: `MoreAfter > 0`, else `MoreBefore > 0`, else null.
- [ ] **Step 4:** Run the whole suite. Expected: all pass.
- [ ] **Step 5:** Commit.

---

### Task 6: The hub's frame, track list and sessions page

**Files:** Create `TrackThumb.cs`, `HubTrackRowViewModel.cs`, `HubTracksPanel.axaml`, `HubTrackHeader.axaml`, `HubSessionsPanel.axaml`, `HubEnergyPanel.axaml`. Modify `HubView.axaml`, `HubViewModel.cs`, `Controls.axaml`, `TuneView.axaml`, `SetupsView.axaml`, `uk.hub.json`, the screenshot tool.

**Interfaces:**
- Consumes: `HubTrack`, `GuidesAsync`.
- Produces:
  - `HubTrackRowViewModel(HubTrackOption Track, HubTrack Info, TrackOutline? Outline)` with observable `IsOpen`, `Detail` ("4 sessions · 2/7") and `SetScore(TrackGuides)`.
  - `HubViewModel.Tracks : ObservableCollection<HubTrackRowViewModel>`, `OpenTrackCommand(HubTrackRowViewModel)`, `LastDriven`, `EnsureAsync(HubPage page) : Task` (loads a page's data once per track).
  - `TrackThumb` with `Outline`, `Stroke`, `Flat` (turns the shape so its long side lies flat).
  - Style `Button.tab` for underlined tabs, used by the track pages, TUNE and LIBRARY.

- [ ] **Step 1:** Replace `CheckHubHeader` in the screenshot tool with `CheckHub(Window)`. At 1440×900 and 1100×700, for every page:
  - each track has a row; exactly one has `IsOpen` on a track page and none on TUNE or LIBRARY;
  - exactly one tab is selected; the track pages show the five track tabs, the setups pages the two others;
  - no row's text overlaps its outline and nothing leaves the window (`Left`/`Right` as today);
  - `OpenTrackCommand` on LIBRARY returns to the track page last open;
  - a row's session count equals `Sessions.Count` after opening it, also after `RecordingsDeleted`.

  Run. Expected: FAILED or a build error on the new names.
- [ ] **Step 2:** `TrackThumb`, after Race Telemetry's control of the same name: the centre line, 1.6 px, 2 px padding, nothing without an outline. Outlines come from `_runtime.Tracks.ForTrackId`, read off the UI thread.
- [ ] **Step 3:** `HubViewModel`. `LoadAsync` fills the rows and opens the kept or newest track. `EnsureAsync` keeps one task per page; `LoadTrackAsync` drops them all and runs again when the hub's data changes, a recording ends or is deleted, or the hub is opened. `ShowPageAsync` awaits `EnsureAsync(Page)`.
- [ ] **Step 4:** Fill the other rows' scores with `GuidesAsync`, one track at a time, after the open track is loaded. Stop when the hub is left, while a recording runs, or when the list is read again.
- [ ] **Step 5:** Build the frame: a 272 px column, 16 px gap, then header, tabs and page. The header is the spec's, 104 px high. The five track pages lose their `PageHeader`; each page's help text goes to an ⓘ at the end of the tab row. TUNE and LIBRARY keep theirs with the plate "SETUPS" and get the two tabs.
- [ ] **Step 6:** Sessions page: move the toolbar to a bar at the bottom (TICK UNSAVED, TICK SAVED RECORDINGS at the left; delete, remove, save at the right). Captions stay the bound ones, with their click-again states. At 1100 px the two TICK buttons go above the table's head instead.
- [ ] **Step 7:** Rows show the game's name before the count when tracks of both formats are listed. Add the Ukrainian texts.
- [ ] **Step 8:** Run the suite and the tool in both languages, and `--hub-empty`. Expected: no `FAILED`; without recordings the list says how to get a track, and TUNE and LIBRARY still open. Compare with the spec's picture.
- [ ] **Step 9:** Commit.

---

### Task 7: Key facts

**Files:** Create `HubFactsViewModel.cs`. Modify `HubTrackHeader.axaml`, `HubViewModel.cs`, `uk.hub.json`, the screenshot tool.

**Interfaces:**
- Consumes: `EnsureAsync`, `Plans`, `Fuel`, `EnergyPlan`, `Todo`, the guides.
- Produces: `HubFactsViewModel.{Plan,Fuel,Ers,Measured}`, each a `HubFact` with `Label`, `Value`, `Note`, `Tip`, `Page`. A click runs `SetPageCommand` with its `Page`.

| Fact | Value | Note | "—" when, with the reason as its tip |
|---|---|---|---|
| BEST RACE PLAN | `Plans.Plans[0].Time` | its compounds and laps, "M6 · H6" | no plans: `Plans.Problem` |
| RACE FUEL | `Fuel.RaceStart` | "12 laps" | no race plan: `Fuel.RaceEmpty` |
| ERS PLAN | `EnergyPlan.Gain` | "a race lap" or "a qualifying lap", by its `Kind` | no result: `EnergyPlan.Note` |
| MEASURED | "2 / 7" | "5 runs to drive", or "everything measured" | nothing to count |

- [ ] **Step 1:** In the tool add `CheckFacts()`: after opening Monza each value equals the text on its page; after changing the race length on STRATEGY and the race laps on FUEL they still do; opening Monza and at once another track leaves no Monza figure, checked when both loads have finished; at 1100×700 in Ukrainian no fact is cut off. Run. Expected: FAILED.
- [ ] **Step 2:** Implement. The facts listen to their view models and hold no copy of a rule. They are filled in the order plan, fuel, measured, ERS (the slowest last), after the open page. A load checks `_version` before each part and before writing. While one is loading its value is "…"; a part that throws is logged, shows "—", and the others go on.
- [ ] **Step 3:** Measure with the tool's Monza sessions: time from opening the hub to the sessions table, before and after this task. Expected: within 50 ms of each other. The facts may come later.
- [ ] **Step 4:** Run the suite and the tool in both languages. Expected: no `FAILED`.
- [ ] **Step 5:** Commit.

---

### Task 8: The setups card

**Files:** Create `HubSetupsCard.axaml`. Modify `TuneViewModel.cs`, `TuneView.axaml`, `HubViewModel.cs`, `HubView.axaml`, `Controls.axaml`, `uk.hub.json`, the screenshot tool.

**Interfaces:**
- Consumes: `SetupComparison.Progress`, `TuneViewModel.Sliders`, `SelectedTest`, `Verdict`.
- Produces: `TuneViewModel.CardTitle`, `CardCount`, `CardSegments` (0–8 filled), `HasCardProgress`, `SetupCount`.

| State | Title | Right of it | Segments |
|---|---|---|---|
| Test still needs laps | "Testing Monza · v4", or "Drive Monza · v3 again" when the starting setup lacks them | "5 / 8 laps" | `Done × 8 / Needed`, rounded down |
| Test decided | "Monza · v4" | the verdict, "KEEP IT" | none |
| No test | "Change how the car feels, then test it on your own laps." | | none |
| No setups | "Setups arrive with your first recording." | | none |

- [ ] **Step 1:** In the tool add `CheckSetupsCard()`: the four states above; the card's slider positions equal the tuner's; the library number equals the library's rows; TUNE and LIBRARY open their pages; at 1100×700 the sliders are hidden and at least three track rows are visible. Run. Expected: FAILED.
- [ ] **Step 2:** Implement. The hub's `LoadAsync` also loads the tuner, so the card is right before TUNE was ever opened, and a finished recording refreshes it on any page. The slider picture hides below 760 px of window height.
- [ ] **Step 3:** The white button is a new `ActionButton` theme beside `PrimaryButton` (TextHi fill, dark text, cut corner).
- [ ] **Step 4:** The tuner's sliders are filled red from the middle to the thumb.
- [ ] **Step 5:** Run the suite and the tool in both languages, and `--hub-empty`. Expected: no `FAILED`. Compare with `hub-tune.png`.
- [ ] **Step 6:** Commit.

---

### Task 9: Docs, pictures and the whole check

**Files:** Modify `README.md`, `docs/screenshots/*`, `docs/superpowers/specs/2026-12-25-gsl-look-design.md`.

- [ ] **Step 1:** README: the design section (one set of tokens and fonts, new shades and contrast figures, how status shows on the overlays), Navigation and Pages, Track hub, the setups section, and Overlays (tower length, new sizes). Remove Chakra Petch. In the older look's spec note that this one replaces its part about the hub and overlays.
- [ ] **Step 2:** Make the README's pictures again with the tool. Look at every one, in both languages.
- [ ] **Step 3:** Run the whole suite and every tool run. Expected: all pass, no `FAILED`.
- [ ] **Step 4:** Start the built app with `F1TELEMETRY_DATA_DIR` set to an empty scratch folder and `--source demo`, open the hub, and preview the overlays with a tower of 6, 10 and the whole field. The owner's running app and its database are left alone.
- [ ] **Step 5:** Squash the checkpoints into one commit on `series-look`, with the figures measured on the way.

---

### Task 10: The F1 Telemetry design system

**Files:** The design system artifact. Nothing in the repo.

- [ ] **Step 1:** Read its `SKILL.md`, its file list and its current version.
- [ ] **Step 2:** Update shades, type, corners, buttons and tabs from `Tokens.axaml` and `Controls.axaml` as built. Replace the overlay template with the built overlays. Add the hub's parts: track row, track header, key facts, setups card. Add one page on the series: what F1 Telemetry, Race Telemetry and GSL share, and that the accent is what differs.
- [ ] **Step 3:** Open it and check every page against the app's pictures. It stays private.
