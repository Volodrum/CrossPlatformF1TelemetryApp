# Setup Tuner and Hub Split Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A TUNE page that turns four plain sliders into setup values and judges the change on the driver's own laps, in a hub that shows setups apart from track data.

**Architecture:** Rules, limits, lap picking and the verdict are pure classes in `F1Telemetry.Core/Setups`. A tested setup is an ordinary library setup plus a row in a new `setup_tests` table, so the existing matching of laps to setups does the tracking. The hub's top row becomes two groups; TUNE and LIBRARY are hub pages.

**Tech Stack:** .NET 10, Avalonia, CommunityToolkit.Mvvm, DuckDB.NET, xunit.v3.

**Spec:** [2026-12-26-setup-tuner-design.md](../specs/2026-12-26-setup-tuner-design.md)

## Global Constraints

- Slider steps, limits and verdict thresholds are exactly the spec's tables. Limits live in one table.
- The tuner changes only: both wings, both differentials, rear suspension, both anti-roll bars, brake bias.
- Never use `PaceModel.CleanLaps` or `SessionAnalysis.PaceLaps` for the verdict: they drop the mistakes it is about.
- LIBRARY and the five track pages are unchanged below the hub's top row. No new packages.
- Works at 1440×900 without scrolling on TUNE, and at 1100×700 with nothing cut off, in English and Ukrainian.
- Tests go in `tests/F1Telemetry.Tests`, which references Core and Storage but not App. Names follow `Words_with_underscores`.
- Task commits on branch `setup-tuner` are checkpoints, squashed into one commit at the end (code, tests, README and translations together). Never push, merge or tag without the owner's OK.

## Review Focus

1. **Laps on the two setups that can't be compared** (softs against hards, dry against wet): the page says so instead of "8 more laps". (Task 4)
2. **The game is on another track than the test:** the values can all match and still no lap will count, so the page says which track it needs. (Task 6)
3. **A recording id used again after a delete:** kept hub runs must not pick up another recording's laps. (Task 4)
4. **A setup with several changes on one lap:** a run that ends before it starts has no laps and doesn't throw. (Task 4)
5. **No recordings at all, only an imported library:** both setups pages still open. (Task 1)

## File Structure

| File | Responsibility |
|---|---|
| Create `src/F1Telemetry.Core/Setups/SetupTuner.cs` | Sliders, their rules, limits, applying them to a setup |
| Create `src/F1Telemetry.Core/Setups/SetupComparer.cs` | Two sets of laps → figures and verdict |
| Create `src/F1Telemetry.Core/Setups/SetupLapReader.cs` | A setup's laps out of its runs and the track's sessions |
| Create `src/F1Telemetry.App/ViewModels/TuneViewModel.cs`, `Views/TuneView.axaml(.cs)` | The TUNE page |
| Modify `Core/Setups/SetupLibrary.cs`, `Core/Recording/ITelemetryStore.cs` | `SetupSource.Tuned`, `SetupTest`, store methods |
| Modify `Storage/Schema.cs`, `Storage/DuckDbTelemetryStore.cs`, `…Store.Setups.cs` | Migration v10, starting and reading tests |
| Modify `App/ViewModels/HubViewModel.cs`, `App/Views/HubView.axaml`, `App/App.axaml.cs` | Two groups, new pages |
| Modify `App/ViewModels/SetupsViewModel.cs` | Label for a tuned setup not driven yet |
| Modify `Core/Localization/uk.hub.json`, `README.md`, `tools/F1Telemetry.Screenshots/Program.cs` | Texts, docs, pictures |

---

### Task 0: Baseline

- [ ] **Step 1:** Run `dotnet --version` in the repo. Expected: a 10.0 SDK.
- [ ] **Step 2:** `git switch -c setup-tuner`, then commit the spec and this plan.
- [ ] **Step 3:** Run `dotnet test`. Expected: all pass. If not, stop and report which fail.
- [ ] **Step 4:** Run `dotnet run --project tools/F1Telemetry.Screenshots -- <scratch>/before`. Expected: `saved …` lines, no `FAILED`.

---

### Task 1: The hub in two groups

**Files:** Modify `HubViewModel.cs`, `HubView.axaml`, `uk.hub.json`, `tools/F1Telemetry.Screenshots/Program.cs`.

**Interfaces:**
- Produces: `HubPage { Sessions, Strategy, Fuel, Energy, Guide, Tune, Library }` (replaces `Setups`); `HubViewModel.IsTunePage`, `IsLibraryPage`, `IsSetupsGroup`, `IsTrackGroup`. `IsSetupsPage` and `ShowsTrack` go. The TUNE button is added in Task 6; until then the group holds LIBRARY.

- [ ] **Step 1:** Replace the enum value and properties, raising all of them in `OnPageChanged`.
- [ ] **Step 2:** In `ShowPageAsync`, load the setups pages before the "no track selected" return. In `LoadTrackAsync`, call `ShowPageAsync` on the no-track path too, so an imported library shows without recordings.
- [ ] **Step 3:** Rebuild the top row of `HubView.axaml` as one grid:
  - Left group: caption `TRACK DATA`, then the track picker (`MinWidth` 180, `IsEnabled="{Binding IsTrackGroup}"`), 10 px, then the five page buttons in today's `segmented` border.
  - A 1 px vertical `divider` with 16 px on each side.
  - Right group, at the right edge: caption `SETUPS`, then its own `segmented` border.
  - Captions are `label strong` 6 px above their group: `TextHiBrush` for the open page's group, `TextLoBrush` for the other.
  - The old `TRACK` label is removed; the picker gets the tooltip "The track these pages show" and `AutomationProperties.Name="Track"`.
- [ ] **Step 4:** Add the Ukrainian texts: `TRACK DATA` → `ДАНІ ТРАСИ`, `LIBRARY` → `БІБЛІОТЕКА`, `The track these pages show` → `Траса, яку показують ці сторінки`.
- [ ] **Step 5:** In the screenshot tool use `HubPage.Library`, and add a capture `31-hub-no-recordings`: a window on an empty database with one imported setup, on the library page.
- [ ] **Step 6:** Run `dotnet test`, then the tool in both languages (`--lang uk`). Check:
  - the picker is beside the pages it controls, and disabled but still there on LIBRARY;
  - exactly one page is selected across both groups;
  - at 1100×700 in Ukrainian the row fits on one line. If it doesn't, let the picker shrink to 140 before anything else;
  - `31` lists the imported setup;
  - pages below the top row match the `before` pictures.
- [ ] **Step 7:** Commit.

---

### Task 2: Sliders to settings

**Files:** Create `src/F1Telemetry.Core/Setups/SetupTuner.cs`. Test: `tests/F1Telemetry.Tests/SetupTunerTests.cs`.

**Interfaces — produces:**

```csharp
public enum TuneSlider { RearOnThrottle, TurningIn, FastCorners, StraightSpeed }

/// <summary>−3 to +3 each; 0 is the starting setup.</summary>
public readonly record struct TunePositions(int RearOnThrottle, int TurningIn, int FastCorners, int StraightSpeed)
{
    public int this[TuneSlider slider] { get; }
    public TunePositions With(TuneSlider slider, int position);
    public int Moved { get; }          // how many sliders are off centre
}

public sealed class SetupLimits
{
    public static SetupLimits Published { get; }                       // the spec's table, by SetupSetting.Key
    public SetupLimits WidenedBy(IEnumerable<CarSetup> driven);
    public (int Min, int Max) this[string key] { get; }
}

/// <param name="Changed">Settings that differ from the start, in menu order.</param>
/// <param name="Stopped">Settings that a limit kept from moving as far as the sliders asked.</param>
public sealed record TuneResult(CarSetup Setup, IReadOnlyList<SetupSetting> Changed, IReadOnlyList<SetupSetting> Stopped);

public static class SetupTuner
{
    public static TuneResult Apply(CarSetup start, TunePositions positions, SetupLimits limits);
    /// <summary>The furthest position each way that still changes something, with the other sliders centred.</summary>
    public static (int Min, int Max) Reach(CarSetup start, TuneSlider slider, SetupLimits limits);
}
```

- [ ] **Step 1: Write the failing tests.** `Start` is wings 24/18, differentials 100/25, rear suspension 10, anti-roll bars 5/15, bias 56; other settings as `BaseSetup` in `SessionSimulator`.

| Test | Assertions |
|---|---|
| `Centred_sliders_change_nothing` | `Apply(Start, default, Published)`: `Setup == Start`, `Changed` and `Stopped` empty |
| `Each_position_moves_the_settings_in_the_table` (theory, every slider and position, from a start with room both ways: wings 25/25, differentials 80/40, rear suspension 10, bars 8/12, bias 54) | every cell of the spec's slider table; every other setting equal to the start |
| `Planted_rear_from_a_locked_differential` | `RearOnThrottle` +2 on `Start` → on-throttle 90, rear suspension 9; `Changed` labels are exactly `Differential on throttle`, `Rear suspension` |
| `Secure_and_speed_share_the_rear_wing` | both +1 → rear wing 18, front wing 22 |
| `A_value_stops_at_its_limit_and_says_so` | `TurningIn` +2 → off-throttle 20 (not 15), front bar 4; `Stopped` holds the off-throttle differential |
| `A_start_outside_the_limits_is_not_pulled_in` | start with off-throttle 10: centred → 10; `TurningIn` +1 → 10; −1 → 15 |
| `Limits_widen_to_what_was_driven` | `Published.WidenedBy([Start with { OffThrottle = 10 }])["offThrottle"]` is (10, 55); the others unchanged |
| `Reach_stops_where_nothing_changes` | on-throttle 100, rear suspension 20, rear bar 20 → `Reach(RearOnThrottle)` is (0, 3) |
| `Fuel_load_is_carried_over` | `Apply(Start with { FuelLoad = 42 }, …).Setup.FuelLoad == 42` |

- [ ] **Step 2:** Run `dotnet test`. Expected: build error, `SetupTuner` not found.
- [ ] **Step 3: Implement.** Keep the rules as one table: slider, setting key, seven totals. Add up the totals per setting over all sliders first, then limit once: moving up gives `min(max(limit.Max, start), start + delta)`, moving down `max(min(limit.Min, start), start + delta)`. Build the new setup with `SetupSettings.ToValues` / `FromValues`, restoring the fuel load, which `FromValues` sets to 0. Camber, toe and pressures must keep their exact floats, because laps are matched on them.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit.

---

### Task 3: The verdict

**Files:** Create `src/F1Telemetry.Core/Setups/SetupComparer.cs`. Test: `tests/F1Telemetry.Tests/SetupComparerTests.cs`.

**Interfaces — produces:**

```csharp
public enum TestKind { TimeTrial, PracticeOrQualifying, Race }

/// <summary>One regular timed lap on a setup. Weather is null when it wasn't recorded.</summary>
public sealed record SetupLap(DateTimeOffset SessionStart, int LapNumber, string Compound, WeatherBucket? Weather, TestKind Kind,
    double Seconds, double FuelKg, int TyreAge, bool IsValid, int? TrackTemperature, WheelValues Wear);

/// <param name="DegradationPerLap">s/lap by compound; a compound that isn't there gets no correction.</param>
public sealed record LapCorrection(double FuelSecondsPerKg, IReadOnlyDictionary<string, double> DegradationPerLap);

public enum SetupVerdict { NeedLaps, NothingComparable, Faster, Slower, Steadier, NoBigDifference, NeedMoreLaps, TooClose }

/// <summary>Null figures when no lap counts.</summary>
public sealed record SetupSide(int Laps, int SlowLaps, int InvalidLaps, double? TypicalSeconds, double? SpreadSeconds, WheelValues? WearPerLap);

/// <param name="Difference">After minus before, s: negative is faster. Null without enough laps.</param>
/// <param name="MoreBefore">Laps still to drive on the starting setup; <paramref name="MoreAfter"/> on the tested one.</param>
/// <param name="LearnedTheTrack">Every starting-setup lap came before every test lap.</param>
/// <param name="TemperatureGap">Difference of the mean track temperatures when over 10 °C.</param>
public sealed record SetupComparison(SetupVerdict Verdict, SetupSide Before, SetupSide After, double? Difference, double? Margin,
    int MoreBefore, int MoreAfter, bool LearnedTheTrack, double? TemperatureGap);

public static class SetupComparer
{
    public static SetupComparison Compare(IReadOnlyList<SetupLap> before, IReadOnlyList<SetupLap> after, LapCorrection correction);
}
```

**The calculation, in order:**

1. Drop invalid laps, counting them.
2. Group by (compound, weather, kind). Correct each lap to its group's pooled median fuel and tyre age over both setups, so times stay close to real ones.
3. Per setup and group, laps over 1.05 × that setup's fastest are slow laps: counted, then dropped.
4. A group is used when both setups have 3 or more laps left. None used while both setups have 3 or more laps in all: `NothingComparable`. The 8-lap minimum counts laps in used groups.
5. Per group: median, spread = max(0.05, 1.4826 × MAD), standard error = 1.253 × spread ÷ √laps. Combine the groups' differences weighted by 1 ÷ (standard error of the difference)². Margin = 2 × the combined standard error.
6. The verdict is the first row of the spec's table that fits. Steadiness, typical lap and spread come from the used group with the most laps.
7. More laps needed: with `n` the smaller lap count, target `t` = |difference| when that is 0.4 or more, else max(|difference|, 0.4 − |difference|). Then `ceil(n × (margin ÷ t)²) − n`, at least 1, on both sides. Over 20 is `TooClose`.

- [ ] **Step 1: Write the failing tests.** `Laps(centre, scale)` returns ten laps at `centre + scale × {−.3, −.2, −.2, −.1, 0, 0, .1, .2, .2, .3}` on Medium, dry, time trial, equal fuel and age. At scale 1 the spread is 0.297 and the margin between two such sets 0.332.

| Test | Assertions |
|---|---|
| `Seven_laps_are_not_enough` | 7 against 10 → `NeedLaps`, `MoreBefore` 1, `MoreAfter` 0 |
| `Faster_by_more_than_the_margin` | 85.0 → 84.5: `Faster`, difference −0.5, margin 0.332 (±0.001) |
| `Slower_by_more_than_the_margin` | 85.0 → 85.5: `Slower` |
| `Same_pace_is_no_big_difference` | 85.0 → 85.0: `NoBigDifference` |
| `A_small_gap_asks_for_more_laps` | 85.0 → 84.7: `NeedMoreLaps`, 3 on each |
| `A_gap_that_needs_too_many_laps_is_too_close` | 85.0 → 84.8 at scale 3 → `TooClose` |
| `Half_the_spread_over_15_laps_is_steadier` | 20 laps each, same centre, scale 1 → 0.4: `Steadier`; with 10 each: not `Steadier` |
| `Spins_and_cool_down_laps_count_as_slow` | two extra laps at 95: `SlowLaps` 2, typical lap and verdict unchanged |
| `Invalid_laps_stay_out` | an invalid lap at 80: `InvalidLaps` 1, typical lap unchanged |
| `Fuel_doesnt_make_a_winner` | the second set carries 20 kg more and is 0.6 s slower at 0.03 s/kg → `NoBigDifference`; the same for 10 laps more tyre age at 0.05 s/lap and 0.5 s |
| `Softs_against_hards_cant_be_compared` | 10 Soft against 10 Hard → `NothingComparable`; the same for dry against wet, and time trial against race |
| `Groups_are_weighted_by_certainty` | Medium 85.0 → 84.5 at scale 0.5 and Hard 86.0 → 86.0 at scale 2: difference between −0.5 and −0.4 |
| `Learning_the_track_is_noted` | all of one before the other → true; interleaved sessions → false |
| `A_hot_track_is_noted` | 25 °C against 40 °C → 15; 25 against 33 → null |
| `Identical_setups_rarely_get_a_winner` | `new Random(1)`, 2,000 pairs of normal laps, spread 0.3, at 10 and at 15 laps: `Faster`, `Slower` or `Steadier` in at most 15 % |
| `No_laps_at_all` | two empty lists → `NeedLaps`, 8 and 8, null figures |

- [ ] **Step 2:** Run `dotnet test`. Expected: build error, `SetupComparer` not found.
- [ ] **Step 3:** Implement the calculation above. `PaceModel.Median` is `internal` in the same assembly: use it.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit.

---

### Task 4: A setup's laps

**Files:** Create `src/F1Telemetry.Core/Setups/SetupLapReader.cs`. Test: `tests/F1Telemetry.Tests/SetupLapReaderTests.cs`.

**Interfaces:**
- Consumes: `SetupLap`, `LapCorrection` (Task 3); `SetupRun`, `TrackSession`, `RaceInput`, `CompoundLibrary`.
- Produces:

```csharp
public static class SetupLapReader
{
    public static IReadOnlyList<SetupLap> Laps(long setupId, IReadOnlyList<SetupRun> runs, IReadOnlyList<(TrackSession Session, RaceInput Race)> sessions);
    public static LapCorrection Correction(CompoundLibrary library);   // measured degradations only
}
```

and on `SessionAnalysisService`: `Task<SetupComparison> CompareSetupsAsync(GameFormat format, int trackId, long beforeId, long afterId, CancellationToken ct = default)`, which reads the runs, `LoadTrackSessionsAsync`, `LoadRaceAsync(session)` and `BuildTrackKnowledgeAsync(format, trackId, null)`.

Rules:
- A run belongs to the session with the same recording id (`Recording?.Id ?? Saved.RecordingId`) **and** the same start time.
- Laps are those from `FromLap` to `ToLap` with `LapType.Regular` and a time, without a race's lap 1. Fuel is the middle of the lap's aggregate, wear is max − min per wheel, and tyre age is the lap number minus its stint's `StartLap` in `Analysis.Stints`. A lap with no aggregate or no stint is left out.
- Kind: `SessionTypes.TimeTrial`; `IsRace`; everything else is practice or qualifying.

- [ ] **Step 1: Write the failing tests**
  - `Laps_come_from_the_setups_runs`: laps 1–2 on A and 3–5 on B in a race → A gives lap 2 only, B gives 3–5, with their fuel, age, compound and temperature.
  - `Pit_and_safety_car_laps_stay_out`.
  - `A_run_that_ends_before_it_starts_has_no_laps`: `FromLap` 4, `ToLap` 3 → empty.
  - `A_reused_recording_id_is_not_mixed_up`: same id, another start time → empty.
  - `Unmeasured_degradation_is_not_corrected`: only compounds with `DegradationMeasured` are in the correction.
  - `Laps_kept_in_the_hub_still_count` (on a real store, set up as in `TrackHubTests`): the comparison is equal before saving, after saving, and after deleting the recording.
- [ ] **Step 2:** Run `dotnet test`. Expected: build error.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 5:** Commit.

---

### Task 5: Storing a test

**Files:** Modify `SetupLibrary.cs`, `ITelemetryStore.cs`, `Schema.cs`, `DuckDbTelemetryStore.cs`, `DuckDbTelemetryStore.Setups.cs`, `SetupsViewModel.cs`. Test: `SetupLibraryTests.cs`.

**Interfaces — produces:**

```csharp
// SetupSource gains: Tuned — made on the TUNE page.
public sealed record SetupTest(long Id, long StartSetupId, long TestSetupId, TunePositions Positions, DateTimeOffset CreatedAt);

// ITelemetryStore
Task<SetupTest> StartSetupTestAsync(long startSetupId, CarSetup setup, TunePositions positions, CancellationToken cancellationToken = default);
Task<IReadOnlyList<SetupTest>> GetSetupTestsAsync(CancellationToken cancellationToken = default);   // newest first
```

Migration v10: `setup_tests (id BIGINT PRIMARY KEY, start_setup_id BIGINT, test_setup_id BIGINT, rear_on_throttle INTEGER, turning_in INTEGER, fast_corners INTEGER, straight_speed INTEGER, created_at TIMESTAMP)`.

- [ ] **Step 1: Write the failing tests**
  - `Starting_a_test_adds_the_setup_as_the_next_version`: source `Tuned`, same track and format as the start, the test reads back with its positions.
  - `A_test_of_a_setup_already_there_uses_it`: no new library entry; a removed one comes back.
  - `Starting_the_same_test_again_keeps_one`: same pair twice → one test, with the newer date.
  - `A_setup_cant_be_tested_against_itself`: `ArgumentException`.
  - `Tests_of_removed_setups_are_not_listed`.
  - `Driving_the_tested_setup_gives_it_runs`: import the simulator's start setup, start a test of it with front wing +1, run the 5-lap simulator race that fits that wing at its stop. The library still has 2 entries, and the tested one has a run of laps 3–5.
  - `Version_9_database_keeps_its_setups_and_gains_tests`: pattern of `Version_2_database_gains_…` (`DROP TABLE setup_tests`, `DELETE FROM schema_info WHERE version >= 10`), with name, notes and star intact.
- [ ] **Step 2:** Run `dotnet test`. Expected: build error.
- [ ] **Step 3:** Implement through the single writer queue like `ImportSetupsAsync`, including its failure case in the writer's `catch`. Reuse the import's "find the same setup" query instead of copying it.
- [ ] **Step 4:** In `SetupRowViewModel.Subtitle`, a tuned setup without runs reads `to test` (Ukrainian: `для перевірки`).
- [ ] **Step 5:** Run `dotnet test`. Expected: PASS.
- [ ] **Step 6:** Commit.

---

### Task 6: The TUNE page

**Files:** Create `TuneViewModel.cs`, `TuneView.axaml(.cs)`. Modify `HubViewModel.cs`, `HubView.axaml`, `App.axaml.cs`, `uk.hub.json`, `tools/F1Telemetry.Screenshots/Program.cs`.

**Interfaces:**
- Consumes: everything Tasks 1–5 produce; `SessionEngine.CurrentSetup`, `SetupChanged` and `Session`.
- Produces: `TuneViewModel.LoadAsync()`, called by `HubViewModel.ShowPageAsync` for `HubPage.Tune`.

**Texts per slider** (name; ends; what right does; cost right; what left does; cost left):

| Slider | Ends | Right | Cost | Left | Cost |
|---|---|---|---|---|---|
| Rear on throttle | lively / planted | Calmer when you get on the power. | A little less drive out of corners. | More drive out of corners. | More wheelspin. |
| Turning in | calm / sharp | The nose turns in more willingly. | The rear can step out when you lift. | Calmer when you lift and brake. | More understeer. |
| Fast corners | agile / secure | The rear holds on in fast corners. | Lower top speed. | Turns more freely in fast corners. | The rear is less stable. |
| Straight speed | grip / speed | Faster on the straights. | Less grip in corners. | More grip in corners. | Lower top speed. |

- [ ] **Step 1: View model.**
  - Start options: every library setup, labelled like the library, newest driven first. The default is the setup in the game now if the library has it, else the newest driven. The choice is kept over reloads.
  - Four slider rows: position (whole numbers, clamped to `Reach`), texts, and "{setting} can't go any lower." or "… higher." for each of its settings in `Stopped`.
  - Values to enter: `Changed` as "100 → 90 %" beside the game's own value, with ✓ where `SetupSetting.Differs` says they match.
  - Other settings where the game differs from the starting setup are listed as "Set these back to match: …".
  - When the game is at another track: "The game is at {0}. Laps count only at {1}."
  - Limits: `SetupLimits.Published.WidenedBy` every driven setup of the same game format.
- [ ] **Step 2: Live setup.** `SetupChanged` is raised on the ingest thread: post to the UI thread, as `HubViewModel` does. Hide the column while `CurrentSetup` is null.
- [ ] **Step 3: Test and result.**
  - START TEST calls `StartSetupTestAsync`, then reloads. It is disabled when nothing changes.
  - Picking a start with tests shows the newest one: its slider positions and its result from `CompareSetupsAsync`. A picker lists earlier tests when there are several. Moving a slider goes back to "not tested yet".
  - A load finishing late must not replace a newer one: use a version counter as in `HubViewModel.LoadTrackAsync`.
- [ ] **Step 4: Verdict texts**

| Verdict | Title | Detail |
|---|---|---|
| `NeedLaps` | NOT ENOUGH LAPS YET | Drive {0} more on {1} and {2} more on {3}. (Leave out a side that needs none.) |
| `NothingComparable` | NOTHING TO COMPARE YET | Your laps on the two setups were on different tyres, in different weather or in different kinds of session. |
| `Faster` | KEEP IT | Faster on your typical lap. |
| `Slower` | GO BACK | Slower on your typical lap. |
| `Steadier` | KEEP IT | No faster, but steadier. |
| `NoBigDifference` | NO BIG DIFFERENCE | Under 0.4 s either way. Pick the one you like driving. |
| `NeedMoreLaps` | CAN'T TELL YET | About {0} more laps on each would show it. |
| `TooClose` | CAN'T TELL | Too close to be worth more laps. |

  Notes below, when they apply: "You may simply have learned the track. Drive 3 more laps on {0} to be sure." · "The track was {0} °C hotter for one of them." · "You moved more than one slider, so this can't say which one helped."
- [ ] **Step 5: View**, laid out as in the spec's sketch: sliders left, values and result right, with a `PageHeader` titled "Tune a setup". Its ⓘ says: the rules come from general setup guides, not measurements of this game; limits are values from published setups; time trial is the best place to test. Sliders tick at whole positions and work with the arrow keys. Verdict colours come with their words: green keep, amber go back, white otherwise. Empty state: "Record a few laps and your setup appears here."
- [ ] **Step 6:** Add the TUNE button before LIBRARY, register the view model, and add every new text to `uk.hub.json`.
- [ ] **Step 7:** Screenshot tool: capture `32-tune` (Monza v1, *Rear on throttle* +2, not tested) and `33-tune-result` (a finished test), and both at 1100×700.
- [ ] **Step 8:** Run `dotnet test` and the tool in both languages. Check: `loc-missing.txt` has no new entries; at 1440×900 the sliders, values and verdict need no scrolling; at 1100×700 nothing is cut off.
- [ ] **Step 9:** Run the app with `--source demo --record`. Check that IN GAME NOW fills, a started test appears in LIBRARY as the next version, and removing it there removes the test.
- [ ] **Step 10:** Commit.

---

### Task 7: Docs and finish

- [ ] **Step 1: README.** Rewrite *Setup library* as *Setups* (TUNE, how the verdict is reached and what it can't see, LIBRARY). Describe the two groups under *Navigation*, and name the pages TUNE and LIBRARY where SETUPS is mentioned. Under *Next steps*, the autopilot types a tuned setup, and add tyre slip data per corner. Refresh the hub and setups screenshots and add `32-tune`.
- [ ] **Step 2:** Run `dotnet test`. Expected: all pass. Go through the spec's *Done when* list and note the evidence for each point.
- [ ] **Step 3:** Compare the final pictures with `<scratch>/before`: only the hub's pages and setups pages differ.
- [ ] **Step 4:** Ask the owner to squash and merge. Don't push or tag.
- [ ] **Step 5: With the owner, in the game** (they need to drive):
  1. Change a setting in the garage: does IN GAME NOW follow at once, or only on leaving the menu? Adjust its text to match.
  2. Change the differential and brake bias from the wheel on track. If LIBRARY gains a setup, stop and agree how those laps should be matched.
  3. Check the menu's limits and its differential step against the table, and correct them.
  4. One real test: normal setup against *Rear on throttle* +2, 10 laps each.
