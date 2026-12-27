# Session and Hub Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** SESSION says what happened, HUB says what to do next, and one click leads from either to the other.

**Architecture:** The rules both sections share (a session's status, what a delete loses, which sessions the ERS plan uses, when the game's tyre sets count) move into Core, where they are tested, and every view reads them from there. The recordings list becomes a list of sessions, so one whose recording is gone can be listed and opened. The plan pages are taken out of SESSION last, once the hub has everything only they could do.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, DuckDB, xunit.v3.

**Spec:** [2026-12-27-session-and-hub-design.md](../specs/2026-12-27-session-and-hub-design.md)

## Global Constraints

- Works at 1440×900 and 1100×700, in English and Ukrainian, with nothing cut off.
- No new packages. Existing recordings, hub sessions and settings keep working.
- The recordings list must show at once with many recordings; slower details fill in afterwards.
- Nothing heavy is worked out for a page that isn't on screen while a recording runs.
- How plans are ranked, how the ERS plan is worked out and what the data guide measures do not change. Nor do the lap page, OVERLAYS, TUNE and LIBRARY.
- A session is saved only on request, after the preview.
- Every new text gets its Ukrainian in `Core/Localization/uk*.json`, in the words already used there; texts no longer shown are removed. Compounds and deploy modes stay in English.
- Each task also changes the README lines about what it changes.
- Tests go in `tests/F1Telemetry.Tests`, which references Core and Storage but not App. What needs a window is a `Check(…)` in the tool.
- Paths below: `Core` = `src/F1Telemetry.Core`, `App` = `src/F1Telemetry.App`, `Storage` = `src/F1Telemetry.Storage`, tool = `tools/F1Telemetry.Screenshots/Program.cs`.
- Build once, then run independent checks at the same time: test classes with `--no-build --filter`, and the tool's `--session`, `--hub-pages` and `--hub-tune` runs in both languages, each into its own folder.
- Branch `session-and-hub`, cut from `main`. Task commits are checkpoints, squashed at the end into one commit per part. Never push, merge or tag without the owner's OK.
- The owner's app may be open and locks its database. Never close it; the tests and the tool use their own data.

## Calls made here, not in the design

1. **With fewer than 3 typical laps in the ticked sessions, the overlay uses those same laps**, as the hub's page does. The design has it take the one earlier session with the most laps; that would differ from the page, and could be a session the driver unticked. (Task 10)
2. **While a track is being recorded, the hub offers that session's race length first.** SESSION's plans did this and the design's list doesn't mention it. (Task 11)
3. **Any race recorded after the qualifying ends the use of the game's tyre sets**, also a race the game sent no sets in. (Task 11)

## Review Focus

1. **The open session's recording is deleted after it was saved:** its row turns into HUB ONLY and stays open on its laps; nothing goes blank and no error shows. (Tasks 6 and 7)
2. **Every ticked session is gone** (their recordings deleted, never saved): the ERS plan uses all that is left instead of saying there is nothing to plan on. (Task 9)
3. **A recording cut off by a crash** has no end time for ever: it is NOT SAVED, not RECORDING or LIVE, and it can be saved and deleted. (Task 2)
4. **A session with no timed lap, or with no track:** no SAVE button, no hub link without a track, a delete warning that doesn't say "0 laps", and "—" in the key facts. (Tasks 3, 4 and 8)
5. **A save, a type change or a delete in the hub while a lap is open or a race is being recorded:** the list follows, the open lap stays open and the live session stays selected. (Task 2)

## File Structure

| File | Responsibility |
|---|---|
| Modify `Storage/{Schema,DuckDbTelemetryStore}.cs`, `Core/Recording/ITelemetryStore.cs`, `Core/Models/Records.cs` | The picked race length; every recording's lap count and best lap in one query |
| Create `Core/Hub/SessionStatus.cs` | A session's status, and the texts that follow from it |
| Create `Core/Hub/SessionList.cs` | The sessions of the sidebar, grouped by track |
| Create `Core/Hub/MeasuredHere.cs` | What a session added to the track's data guide |
| Create `Core/Hub/ErsSessions.cs` | Ticks, their carry-over, and which laps the ERS plan uses |
| Create `Core/Analytics/SessionFacts.cs` | The figures over a session's tabs |
| Modify `Core/Recording/SessionAnalysisService.cs`, `Core/Hub/{TrackHub,TrackHubService}.cs` | Race length rules, measured here, the ERS plan's laps, a weekend's tyre sets |
| Create `App/ViewModels/{SessionListViewModel,SessionStripViewModel,SessionFactsViewModel,CarModelViewModel}.cs` | The sidebar, the strip, the key facts, the car model |
| Create `App/Services/ErsSessionPicks.cs` | The ticks in the settings, shared by the hub and the overlay |
| Create `App/Views/{SessionHeader,SessionListPanel,CarModelPanel,ErsSessionsButton}.axaml(.cs)` | Their views |
| Modify `App/ViewModels/{MainWindow,Session,Energy,Hub,RacePlans,EnergyPlan,Stretch,HubFacts}ViewModel.cs` | Links, and the plan pages out of SESSION |
| Modify `App/Services/{TelemetryRuntime,ErsPlanService,PlanInputs,SettingsService}.cs` | One event for changed sessions; the overlay on the hub's laps |
| Modify the tool, `README.md`, `docs/screenshots/*`, `Core/Localization/uk*.json` | Checks, docs, texts |

---

### Task 0: Baseline

- [ ] **Step 1:** Branch `session-and-hub` from `main`; commit the spec and this plan. Run `dotnet test`. Expected: 395 tests pass. If not, stop and report which fail.
- [ ] **Step 2:** Run the tool at the same time into `<scratch>/before-session --session`, `<scratch>/before-hub --hub-pages`, and both again with `--lang uk`. Expected: `saved …` lines, no `FAILED`. Keep all four, with the Ukrainian runs' `loc-missing.txt`.

---

## Part 1: Fixes

### Task 1: A picked race length is kept, ANY LENGTH included

**Files:** Modify `Schema.cs` (v11), `DuckDbTelemetryStore.cs`, `ITelemetryStore.cs`, `Records.cs`, `Protocol/Lookups/SessionTypes.cs`, `TrackHub.cs`, `TrackHubService.cs`, `SessionAnalysisService.cs`, `HubViewModel.cs`. Test: `TrackHubTests.cs`.

**Interfaces — produces:**

```csharp
// RaceLengths: only ever stored (a picked "any length"); IsKnown(Any) is false
public const int Any = -1;
// RecordingInfo, from the new column recordings.picked_race_length
public int PickedRaceLength { get; init; }     // 0: not picked
public int CountsForLength { get; }            // the picked length, 0 for Any, else SessionLength
// ITelemetryStore
Task SetPickedRaceLengthAsync(long recordingId, int raceLength, CancellationToken cancellationToken = default);
// TrackHubService, in place of the HubSession overload; 0 means "any length" and is stored as Any
public Task SetRaceLengthAsync(TrackSession session, int raceLength);
```

`TrackSession.RaceLength` stays 0 or a known length: `Any` never leaves `HubSession.RaceLength` and `PickedRaceLength`, and `HubSession.AsRecording()` turns it into 0.

- [ ] **Step 1: Write the failing tests.** Two sessions at Monza: a Medium race, and a practice (`SetSessionTypeAsync(…, 1)`), which counts for Medium until a length is picked.
  - `A_picked_race_length_is_kept_with_a_recording_not_saved`: after `SetRaceLengthAsync(practice, Long)` and opening the store again, its `RaceLength` is Long, also in `LoadTrackAsync(Format, Monza)`.
  - `Any_length_can_be_picked_for_practice`: after `SetRaceLengthAsync(practice, 0)` it is 0 (not Medium) after opening the store again, after `SaveAsync`, and after its recording is deleted.
  - `A_length_nobody_picked_still_follows_the_weekend`: a practice saved before the race was recorded counts for Medium afterwards.
  - `A_race_corrected_to_another_length_gives_it_to_its_weekend`: `SetRaceLengthAsync(race, Long)` makes the practice count for Long.
- [ ] **Step 2:** Run `dotnet test --filter TrackHubTests`. Expected: does not build.
- [ ] **Step 3:** Implement. Order in `LoadTrackSessionsAsync`'s `Length`: the hub copy's `Any` or known length; the recording's pick; a race's own length; the weekend's race. `RaceLengthOf` reads a race's `CountsForLength`. `SaveAsync` stores the pick when there is one, else `session.RaceLength`. `SetRaceLengthAsync` writes the recording and the hub copy, whichever exist, forgets the recording in both caches and raises `Changed`, as `SetSessionTypeAsync` does. `A_saved_session_keeps_the_plans_after_its_recording_is_deleted` calls the old overload: give it the `TrackSession`.
- [ ] **Step 4:** `HubViewModel.OnRowLengthChanged` calls it for every row, saved or not, and logs a failure.
- [ ] **Step 5:** Run `dotnet test`. Expected: all pass. In the tool's `CheckHub`, pick LONG for an unsaved session and load the hub again. Expected: the row still says LONG, and so does `Plans.RaceLengthOptions`. Commit.

---

### Task 2: SESSION follows the hub, "saved" means the hub, one number of laps

**Files:** Create `Core/Hub/SessionStatus.cs`. Modify `ITelemetryStore.cs`, `DuckDbTelemetryStore.cs`, `TelemetryRuntime.cs`, `HubViewModel.cs`, `MainWindowViewModel.cs`, `SessionViewModel.cs`, the tool. Tests: `SessionStatusTests.cs`, `RecordingWriteTests.cs`.

**Interfaces — produces:**

```csharp
public enum HubStatus { Recording, NotSaved, Changed, Saved, HubOnly }
public static class SessionStatus
{
    public static HubStatus Of(bool hasRecording, int? savedLaps, int lapsNow, bool isLive);
    public static string Finished(long recordingId, HubStatus status, int laps);
}
// ITelemetryStore: every recording's timed laps, and its fastest valid one (0: none)
public sealed record LapSummary(int TimedLaps, uint BestLapMs);
Task<IReadOnlyDictionary<long, LapSummary>> GetLapSummariesAsync(CancellationToken cancellationToken = default);
// TelemetryRuntime: a session was saved, removed, relabelled or deleted at this track
public event Action<GameFormat, int>? SessionsChanged;
```

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory]
[InlineData(false, 12, 12, false, HubStatus.HubOnly)]
[InlineData(true, 12, 12, false, HubStatus.Saved)]
[InlineData(true, 8, 12, true, HubStatus.Changed)]
[InlineData(true, null, 12, true, HubStatus.Recording)]
[InlineData(true, null, 12, false, HubStatus.NotSaved)]
public void A_sessions_status(bool hasRecording, int? savedLaps, int lapsNow, bool isLive, HubStatus expected)
[Fact] public void The_message_after_a_recording()
{
    Assert.Equal("Recording #3 finished · 12 laps · not saved to the hub", SessionStatus.Finished(3, HubStatus.NotSaved, 12));
    Assert.Equal("Recording #3 finished · 12 laps · has laps the hub doesn't", SessionStatus.Finished(3, HubStatus.Changed, 12));
    Assert.Equal("Recording #3 finished · 12 laps · saved to the hub", SessionStatus.Finished(3, HubStatus.Saved, 12));
    Assert.Equal("Recording #3 finished · 1 lap · not saved to the hub", SessionStatus.Finished(3, HubStatus.NotSaved, 1));
}
[Fact] public async Task Lap_summaries_count_the_laps_the_lap_list_times()
// a simulated session stopped in the middle of lap 6, and one that ran to its end: for both, TimedLaps equals the number
// of GetClassifiedLapsAsync laps with a time (5 for the first) and BestLapMs the fastest valid one's
```

- [ ] **Step 2:** Run both classes. Expected: do not build.
- [ ] **Step 3:** Implement. The summaries are one grouped query over `laps` with a time, joined to the distinct recording and lap numbers of `telemetry`. `HubSessionRowViewModel` takes its chip, tip and `Changed` from `SessionStatus.Of`.
- [ ] **Step 4:** "Live" is `Recorder.ActiveRecordingId` everywhere, never a missing end time: change `RecordingItemViewModel.IsLive`.
- [ ] **Step 5:** `SessionsChanged` is raised for `Hub.Changed` and at the end of `DeleteRecordingAsync`; `HubViewModel.RecordingsDeleted` goes. `MainWindowViewModel` reads the list again on it (on the UI thread, one read at a time, with one more if asked meanwhile), keeps the selection by recording, and loads the open session again when its `RecordingInfo` changed. It never changes the tab or closes a lap.
- [ ] **Step 6:** `HeaderDetail` counts timed laps ("1 lap", "5 laps"). The status bar uses `SessionStatus.Finished`.
- [ ] **Step 7:** Tool checks: with a session open, `SetSessionTypeAsync` changes its row and its title plate; with a lap open, a save in the hub leaves that lap open; the seeded race stopped on lap 6 says 5 laps in the title and in the hub, and its lap list has 6 rows; a recording without an end time that isn't being recorded is not LIVE. Run `dotnet test` and the tool. Expected: all pass, `ok`. Commit.

---

## Part 2: Links, status and deleting

### Task 3: The sessions of the list, and what a delete loses

**Files:** Create `Core/Hub/SessionList.cs`. Modify `SessionStatus.cs`, `MainWindowViewModel.cs`, `MainWindow.axaml`, the tool. Tests: `SessionStatusTests.cs`, `SessionListTests.cs`.

**Interfaces — consumes:** Task 2. **Produces:**

```csharp
// a recording, a recording with its hub copy, or a hub copy alone
public sealed record SessionEntry(RecordingInfo? Recording, HubSession? Saved, int TimedLaps, uint BestLapMs, bool IsLive)
{
    public HubStatus Status { get; }
    public RecordingInfo Info { get; }                 // Recording, else Saved.AsRecording()
    public (long RecordingId, string SessionUid) Key { get; }   // the same before and after its recording is deleted
}
public static class SessionList
{
    public static IReadOnlyList<SessionEntry> Of(IReadOnlyList<RecordingInfo> recordings, IReadOnlyList<HubSession> saved,
        IReadOnlyDictionary<long, LapSummary> laps, long? live);
}
// SessionStatus
public static string DeleteWarning(HubStatus status, int lapsNow, int savedLaps);
```

- [ ] **Step 1: Write the failing tests.**

```csharp
Assert.Equal("Telemetry and raw captures go. The hub keeps its laps, setups and what the plans use.", DeleteWarning(Saved, 12, 12));
Assert.Equal("The hub keeps the 8 laps it was saved with. The 4 laps since then go.", DeleteWarning(Changed, 12, 8));
Assert.Equal("The hub keeps the 8 laps it was saved with. The 1 lap since then goes.", DeleteWarning(Changed, 9, 8));
Assert.Equal("The hub keeps the 8 laps it was saved with.", DeleteWarning(Changed, 7, 8));     // a flashback after the save
Assert.Equal("Not in the hub: the plans lose its 12 laps, and its runs leave the setup library.", DeleteWarning(NotSaved, 12, 0));
Assert.Equal("Not in the hub, and it has no timed lap: the plans lose nothing.", DeleteWarning(NotSaved, 0, 0));
```
  - `A_session_and_its_hub_copy_are_one_entry`, with the recording's laps and `Info`.
  - `A_hub_session_without_a_recording_is_an_entry_of_its_own`: `HubOnly`, laps and best lap from the copy, a negative `Info.Id`, and the same `Key` as before the delete.
  - `Another_session_with_a_reused_recording_id_is_not_its_copy`: same recording id, other `SessionUid`: two entries.
- [ ] **Step 2:** Run both classes. Expected: do not build.
- [ ] **Step 3:** Implement. In the sidebar's delete box the fixed sentence becomes the warning, and SAVE FIRST… is there for a not saved session with a timed lap (Task 4 gives it its command). "This can't be undone." stays under each of them. Until Task 7 hub-only entries are left out of the list.
- [ ] **Step 4:** Tool checks: the box for a saved, a changed and an unsaved session says the texts above, in both languages, with nothing cut at 1100×700; capture `36-delete-<status>`. Run the tests and the tool. Expected: all pass, `ok`. Commit.

---

### Task 4: From a session to the hub and back

**Files:** Create `App/ViewModels/SessionStripViewModel.cs`, `App/Views/SessionHeader.axaml(.cs)`. Modify `HubViewModel.cs`, `HubSessionsPanel.axaml`, `MainWindowViewModel.cs`, `MainWindow.axaml`, `LapsView`, `StrategyView`, `EnergyView` (their titles), the tool.

**Interfaces — consumes:** Task 3. **Produces:**

```csharp
// HubViewModel
public Task ShowTrackAsync(GameFormat format, int trackId);          // on the track page last open
public Task PreviewSaveAsync(RecordingInfo recording);               // its track's SESSIONS, only it ticked, the preview open
public event Action<TrackSession>? SessionOpened;                    // OPEN on a row
// SessionStripViewModel: Status (Chip), StatusTip, HubText ("MONZA IN THE HUB"), HasHub, SaveText, CanSave, Measured (Task 5)
public void Show(SessionEntry? entry);
// MainWindowViewModel
[RelayCommand] Task OpenInHubAsync();   [RelayCommand] Task SaveToHubAsync(RecordingItemViewModel? item);
```

- [ ] **Step 1: Write the failing checks** in the tool:
  - open "Two stops" and click MONZA IN THE HUB: the hub shows Monza on the track page last open, also when another track was open there; no other track's figures are shown on the way;
  - click SAVE TO THE HUB…: page Sessions, `IsPreviewing`, only that row ticked although others were ticked before, `PreviewTitle` starts `SAVE 1 TO THE HUB`; nothing is saved until the confirm, after which the strip's chip says SAVED and the button is gone;
  - `SaveText` is `SAVE TO THE HUB…` when not saved and `UPDATE IN THE HUB…` when changed; no button when saved, live or without a timed lap; no hub link without a track (`TrackId < 0`);
  - OPEN on a hub row shows that session in SESSION on its LAPS tab;
  - the strip is on screen on LAPS, STRATEGY and ENERGY, not cut off at 1100×700 in either language, and gone while a lap is open.
- [ ] **Step 2:** Run the tool with `--session` and `--hub-pages`. Expected: does not build.
- [ ] **Step 3:** Build `SessionHeader`: the title with its plate and laps, and the strip, once above the tabs instead of in each tab's page header; the tabs keep their own switches and ⓘ. The hub's preview is cancelled by `ShowTrackAsync`, as by picking a track.
- [ ] **Step 4:** Opening SETUPS already loads the hub: make both calls set the track to open before the tab changes, so that the hub is read once.
- [ ] **Step 5:** SAVE FIRST… closes the delete box and runs `SaveToHubCommand` for its session. The OPEN button is hidden for a hub-only row until Task 7.
- [ ] **Step 6:** Run the tool in both languages. Expected: `ok`. Capture `37-session-strip` and look at it. Commit.

---

### Task 5: MEASURED HERE

**Files:** Create `Core/Hub/MeasuredHere.cs`. Modify `TrackHubService.cs`, `SessionStripViewModel.cs`, `SessionHeader.axaml`, the tool. Test: `MeasuredHereTests.cs`.

**Interfaces — produces:**

```csharp
public static class MeasuredHere
{
    // items by Title whose state is better, or whose Progress is at least 0.01 higher, with the session; those now Done first
    public static IReadOnlyList<GuideItem> Of(TrackGuides with, TrackGuides without);
}
public Task<IReadOnlyList<GuideItem>> MeasuredByAsync(TrackSession session);     // TrackHubService
```

- [ ] **Step 1: Write the failing tests.**
  - `A_run_finished_or_moved_forward_was_measured_here`: Missing → Done and Partial 0.3 → Partial 0.6 are in, in that order; Done → Done and an unchanged Partial are out.
  - `A_run_only_the_session_brought_up_counts`: an item that is not in the guide without the session is in when it is Partial or Done, out when Missing.
  - `The_only_session_at_a_track_measured_all_there_is`: with one simulated race, `MeasuredByAsync` gives every item of `GuidesAsync` that isn't Missing, and doesn't throw on the empty guide.
  - `Both_guides_are_for_the_same_race_length`: without the session the most common length would be another; the length is the one with it, for both.
- [ ] **Step 2:** Run the class. Expected: does not build.
- [ ] **Step 3:** Implement on `GuidesAsync`'s parts, over the sessions with and without this one.
- [ ] **Step 4:** The strip works it out in the background, for the session open and never while it is being recorded; again after `SessionsChanged` at its track; a result for a session no longer open is dropped. It names two titles, each its own `TextBlock` (so that each finds its translation), then `+3`; the tooltip lists all. With none, nothing is shown, not even the label.
- [ ] **Step 5:** Run `dotnet test` and the tool: "One stop" names something, a session of one untimed lap shows no MEASURED HERE. Expected: all pass, `ok`. Commit.

---

## Part 3: A better SESSION

### Task 6: The list, grouped by track

**Files:** Create `App/ViewModels/SessionListViewModel.cs`, `App/Views/SessionListPanel.axaml(.cs)`. Modify `SessionList.cs`, `MainWindowViewModel.cs`, `MainWindow.axaml`, `StartupOptions.cs`, the tool. Test: `SessionListTests.cs`.

**Interfaces — produces:**

```csharp
public sealed record SessionGroup(GameFormat Format, int TrackId, string TrackName, IReadOnlyList<SessionEntry> Entries);
public static IReadOnlyList<SessionGroup> GroupByTrack(IReadOnlyList<SessionEntry> entries);     // SessionList
// SessionListViewModel, which takes over MainWindowViewModel.Recordings and the reading of the list
public ObservableCollection<SessionGroupViewModel> Groups { get; }   // Title "MONZA · F1 26", Count, IsOpen, Rows, ToggleCommand
public IEnumerable<RecordingItemViewModel> Rows { get; }             // all, as listed
public RecordingItemViewModel? Selected { get; set; }                // MainWindowViewModel.SelectedRecording passes through
public Task RefreshAsync((long RecordingId, string SessionUid)? select = null);
```

- [ ] **Step 1: Write the failing tests.** `Tracks_come_by_their_newest_session_and_sessions_newest_first`; `A_track_in_two_game_formats_has_two_groups`; `Sessions_without_a_track_are_one_group`, called `Unknown`.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement `GroupByTrack`; run it again. Expected: passes.
- [ ] **Step 3: Write the failing checks** in the tool: at the start only the newest track's group is open; selecting a session opens its group; a click on a title folds and unfolds, and what is folded stays so when the list is read again; a row is `RACE` with its chip, then `26 Dec 20:29 · 12 laps · 1:23.999` (no lap time without a valid lap); the tooltip has `#3`; the live row has its LIVE plate; Up and Down move through the rows of open groups.
- [ ] **Step 4:** Add the check for Review Focus 1: save a session, open it on LAPS, delete its recording from the list: until Task 7 the row goes and SESSION shows "Select a recording" without an error. Task 7 changes the check to what is wanted.
- [ ] **Step 5:** Build it. The list shows after `GetRecordingsAsync`; lap counts, chips and hub sessions fill in from `GetLapSummariesAsync` and `GetHubSessionsAsync`, in place, without the rows moving or the selection being lost. The current game's sessions only, as today.
- [ ] **Step 6:** With 300 seeded recordings the rows are there within 300 ms, and the details within 2 s (print both). Run the tool in both languages. Expected: `ok`. Capture `38-session-list` and look at it at both sizes. Commit.

---

### Task 7: Sessions kept only in the hub

**Files:** Modify `SessionViewModel.cs`, `EnergyViewModel.cs`, `SessionListViewModel.cs`, `MainWindowViewModel.cs`, `LapsView.axaml`, `HubSessionsPanel.axaml`, the tool. Test: `TrackHubTests.cs`.

**Interfaces — consumes:** `SessionEntry`, `SessionAnalysisService.Restore(HubSession)`. **Produces:** `SessionViewModel.LoadAsync(SessionEntry? entry)`, `SessionViewModel.IsHubOnly`, `RecordingItemViewModel.Entry`.

- [ ] **Step 1: Write the failing test.** `A_hub_session_shows_the_laps_and_stops_its_recording_had`: laps with their times, compounds and positions, stints and pit stops of `Restore(saved)` equal those of `LoadRaceAsync(recording)` before the delete. Expected: passes already; if not, fix `Restore`.
- [ ] **Step 2: Write the failing checks** in the tool: delete a saved session's recording; its row says HUB ONLY; opening it lists the same laps, stints and pit stops; the position chart has one point per lap with a position; a click on a lap opens nothing, and the row's tooltip says `The recording was deleted: only its lap times are kept.`; ENERGY says `The recording was deleted: the battery's trace went with it. The hub keeps what the ERS plan uses.`; the delete button is off, with the tooltip `Kept only in the hub. Remove it there, on SESSIONS.`; OPEN on its hub row shows it.
- [ ] **Step 3:** Change Task 6's check: with the session open when its recording is deleted, its row stays selected (by `Key`) and its laps stay on screen.
- [ ] **Step 4:** Implement. Nothing asks the store for a negative recording id. Run `dotnet test` and the tool. Expected: all pass, `ok`. Capture `39-session-hub-only`. Commit.

---

### Task 8: Four key facts above the tabs

**Files:** Create `Core/Analytics/SessionFacts.cs`, `App/ViewModels/SessionFactsViewModel.cs`. Modify `HubFactsViewModel.cs`, `SessionHeader.axaml`, `HubTrackHeader.axaml`, the tool. Test: `SessionFactsTests.cs`.

**Interfaces — produces:**

```csharp
public sealed record SessionFacts(LapRecord? Best, double CleanPaceMs, int CleanLaps, int? Position, int? FirstLapPosition,
    int Stops, double StopLossSeconds, StintAnalysis? LongestRun, int LongestRunLaps, double WorstWearPerLap, int WorstWheel)
{
    public static SessionFacts Of(IReadOnlyList<LapRecord> laps, SessionAnalysis? analysis);
}
// HubFactsViewModel.cs: HubFact's label, value, note, tip and Show… move to a base class
public abstract partial class KeyFact : ObservableObject;
public sealed class HubFact : KeyFact { public HubPage Page { get; } }
public sealed class SessionFact : KeyFact { public MainTab Tab { get; } }
```

- [ ] **Step 1: Write the failing tests.** `Best` is the fastest valid timed lap; `CleanPaceMs` is the stints' average weighted by `RegularLapCount`, `CleanLaps` their sum; `Position` is the last lap's that has one, `FirstLapPosition` lap 1's; the longest run is the stint with the most timed laps, the earlier of two as long; `WorstWearPerLap` is the largest of its four wheels; with no timed lap everything is null or 0 and nothing throws.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement; run it again. Expected: passes.
- [ ] **Step 3: Write the failing checks** in the tool, for a race and for the same session relabelled as practice:

| | Race | Any other session | Opens |
|---|---|---|---|
| 1 | BEST LAP `1:23.999`, `L1 · M` | the same | LAPS |
| 2 | CLEAN PACE, `9 laps` | the same | STRATEGY |
| 3 | FINISHED `P3`, `P4 after lap 1`; POSITION while it is driven | LONGEST RUN `8 laps`, `M` | STRATEGY |
| 4 | PIT STOPS `1`, `21.3 s lost` (no note without a stop) | TYRE WEAR `2.1 % per lap`, `front left` | STRATEGY |

  A figure there isn't is "—", with the reason as its tooltip. The facts are hidden while a lap is open. At 1100×700 title, strip and facts together are at most 150 px high, and LAPS shows at least 6 laps.
- [ ] **Step 4:** Build it in `SessionHeader`, with `Narrow.LowUnder` for the low window, as `HubTrackHeader` has it. Run `dotnet test` and the tool in both languages. Expected: all pass, `ok`. Look at `02-laps` and `04-strategy` at both sizes. Commit.

---

## Part 4: The plans move to the hub

### Task 9: Which sessions the ERS plan uses

**Files:** Create `Core/Hub/ErsSessions.cs`, `App/Services/ErsSessionPicks.cs`. Modify `TrackHubService.cs`, `SettingsService.cs`. Test: `ErsSessionsTests.cs`.

**Interfaces — produces:**

```csharp
public enum ErsLapsFrom { Ticked, Driven, FewTicked, FewDriven, None }
public sealed record ErsPlanLaps(HubPlanLaps? Laps, ErsLapsFrom From, int Sessions, int DrivenLaps, string Unavailable);
public static class ErsSessions
{
    public const int MinLaps = 3;
    public static string Key(TrackSession session);      // "{recording id}/{session uid}": the same saved, unsaved or hub only
    // finished sessions not unticked; all finished ones when that leaves none
    public static IReadOnlyList<TrackSession> Ticked(IReadOnlyList<TrackSession> sessions, IReadOnlyCollection<string> unticked, long? live);
    // the old pick: finished sessions that were not in it start unticked; nothing does when none of the pick is left
    public static IReadOnlyList<string> CarryOver(IReadOnlyList<long> pool, IReadOnlyList<TrackSession> sessions, long? live);
}
// TrackHubService
public Task<ErsPlanLaps> ErsPlanLapsAsync(ErsCarModel model, IReadOnlyList<TrackSession> sessions, IReadOnlyCollection<string> unticked, long? live);
// AppSettings; EnergyPools stays only to be carried over
public Dictionary<string, List<string>> ErsUnticked { get; set; }
// ErsSessionPicks (singleton)
public IReadOnlyCollection<string> Unticked(GameFormat format, int trackId, IReadOnlyList<TrackSession> sessions);  // carries over once
public void Toggle(TrackSession session, IReadOnlyList<TrackSession> sessions);   // nothing for the last ticked one
public event Action<GameFormat, int>? Changed;
```

- [ ] **Step 1: Write the failing tests.**
  - `Every_session_is_ticked_until_it_is_unticked`, a new one too.
  - `A_tick_stays_through_saving_and_deleting`: `Key` is equal for the unsaved recording, the saved one and the hub copy alone.
  - `With_every_ticked_session_gone_all_that_is_left_counts` (Review Focus 2).
  - `Sessions_picked_before_stay_ticked_and_the_others_start_unticked`; `A_pick_with_nothing_left_of_it_unticks_nothing`; the live session is never unticked by it.
  - `ErsPlanLapsAsync`, on simulated sessions: ticked ones with 3 typical laps or more together → `Ticked`, also while another session is driven; fewer, and the driven one has 3 → `Driven`, on its laps alone; fewer everywhere → `FewTicked` on the ticked ones, or `FewDriven` when none of those has a lap; nothing → `None` with a reason.
  - `A_session_saved_while_it_is_driven_counts_with_the_laps_it_has_now`: `Driven` reads the recording, not the hub copy.
- [ ] **Step 2:** Run the class. Expected: does not build.
- [ ] **Step 3:** Implement on `PlanLapsAsync(model, sessions)`. `ErsSessionPicks` saves the settings on a toggle and when it carries a pick over, and then removes that track's `EnergyPools` entry. (Until Task 12 SESSION's ENERGY tab still reads that entry and shows only its own session: part 4 is released as a whole.)
- [ ] **Step 4:** Run `dotnet test`. Expected: all pass. Commit.

---

### Task 10: The hub's ENERGY page and the overlay on the same laps

**Files:** Create `App/ViewModels/CarModelViewModel.cs`, `App/Views/{CarModelPanel,ErsSessionsButton}.axaml(.cs)`. Modify `ErsPlanService.cs`, `HubViewModel.cs`, `HubEnergyPanel.axaml`, `EnergyPlanViewModel.cs`, `StretchViewModel.cs`, `EnergyViewModel.cs` (its model page uses the new view model until Task 12), the tool. Test: `ErsPlanTests.cs`.

**Interfaces — consumes:** Task 9. **Produces:** `CarModelViewModel.Show(ErsCarModel? model, string trackName)`; `StretchViewModel(PlanStretch stretch, double lapLength, string driven)`.

- [ ] **Step 1: Write the failing test.** `From_the_battery_the_hubs_plan_starts_with_the_overlay_plans_the_same_lap`: for the laps of a simulated session, `planner.PlanFrom(Race, plan.StartStore, plan.StartStore)` has the zones and modes of `ErsOptimizer.Plan(simulator, Race)`. Expected: passes already; if not, stop and report, since it means the two planners differ.
- [ ] **Step 2: Write the failing checks** in the tool:
  - the ENERGY row's button says `3 OF 4 SESSIONS`; its list has a line for each finished session with a tick, and one without for a session being recorded (`joins when it ends`); unticking one changes the plan's basis, the button and the overlay's status; the last tick can't be taken away; the guide's score doesn't change with the ticks;
  - `ErsPlanService.Status` is `Based on the hub's ENERGY page: 3 sessions, 24 typical laps.` with the same figures as the page's;
  - the row says from how many laps (`24 LAPS`; `5 LAPS · THIS SESSION` when on the one being driven), with the basis as its tooltip;
  - a zone's popup has the line `YOU RAN`, the mode most of the zone was driven in on those laps; a recharging stretch has none;
  - the ⓘ has the battle budget; WHAT THE CAR MODEL LEARNED is closed at first and shows fits and both charts when opened; closed, the page still doesn't scroll at 1440×900.
- [ ] **Step 3:** `ErsPlanService.FindSessionAsync` goes. It plans on `ErsPlanLapsAsync`'s laps: `Ticked`; `Driven`, learning until 10 laps; `FewTicked`, learning; it waits for `FewDriven` and `None`, with today's words. It loads again on `ErsSessionPicks.Changed`, on `SessionsChanged` and when a recording ends, keeping the plan on show until the new one is ready.
- [ ] **Step 4:** `HubViewModel` shares model and laps between its pages, but the data guide keeps reading every session's laps, ticked or not: what it measures doesn't change.
- [ ] **Step 5:** `CarModelPanel` is a closed line like `FuelSourcesPanel`. Its charts are built when it is opened.
- [ ] **Step 6:** Run `dotnet test` and the tool in both languages. Expected: all pass, `ok`. Look at `28-hub-energy`, `28b-hub-energy-zone` and `16-ers-plan-overlay`; capture `28h-hub-car-model`. Commit.

---

### Task 11: The game's tyre sets and a race being driven, in the hub

**Files:** Modify `RaceTyreSets.cs`, `SessionAnalysisService.cs`, `RacePlansViewModel.cs`, `RacePlansPanel.axaml`, `HubViewModel.cs`, `MainWindowViewModel.cs`, the tool. Test: `StrategyPlannerTests.cs`.

**Interfaces — produces:**

```csharp
public sealed record WeekendSets(RecordingInfo Recording, TyreSetsChange Sets);     // RaceTyreSets.cs
public Task<WeekendSets?> LoadWeekendSetsAsync(GameFormat format, int trackId, long? live, CancellationToken ct = default); // SessionAnalysisService
public Task FollowLapAsync();                                                       // HubViewModel
internal TimeSpan LiveReread { get; set; }                                          // HubViewModel, 1 minute
```

- [ ] **Step 1: Write the failing tests** of `LoadWeekendSetsAsync`: the newest qualifying's sets as they were at its end; a newer practice without sets is looked past; a finished race newer than it → null, also when that race has no sets; the race being recorded → its sets as it started; time trial and sessions of unknown type are looked past; the recording deleted → null.
- [ ] **Step 2:** Run the class. Expected: does not build. Implement; run it again. Expected: passes.
- [ ] **Step 3: Write the failing checks** in the tool:
  - with a qualifying as the newest session, the hub's STRATEGY row says `SETS FROM GAME · Qualifying 26 Dec`, its switch goes to the counts and back, and the start choices have the fitted and used sets; after a race is recorded, the counts typed in are back, unchanged;
  - with a race being recorded, the start is the fitted set, and the race length offered is that race's until another is picked;
  - `FollowLapAsync` reads the page on screen again and no other page; nothing within `LiveReread`, at another track, with the hub not shown or with a preview open; a picked plan, race length and set counts stay as set.
- [ ] **Step 4:** Implement. `BuildAsync` takes the sets from `LoadWeekendSetsAsync` instead of the open recording. `MainWindowViewModel` calls `FollowLapAsync` after each completed lap, whichever session is open.
- [ ] **Step 5:** Run `dotnet test` and the tool in both languages. Expected: all pass, `ok`. Capture `27c-hub-strategy-game-sets`. Commit.

---

### Task 12: SESSION without plans

**Files:** Modify `SessionViewModel.cs`, `StrategyView.axaml`, `EnergyViewModel.cs`, `EnergyView.axaml`, `RacePlansViewModel.cs`, `RacePlansPanel.axaml`, `EnergyPlanViewModel.cs`, `PlanInputs.cs`, `HubFactsViewModel.cs`, the tool, `uk*.json`. Delete `App/Views/DataGuidePanel.axaml(.cs)`, `App/ViewModels/DataGuideViewModel.cs`.

- [ ] **Step 1: Write the failing checks** in the tool: STRATEGY and ENERGY have no inner pages; no `RacePlansPanel`, `DataGuidePanel` or `CarModelPanel` is in SESSION; the MJ / % switch is on ENERGY and changes its map, summary and table; ENERGY's map and summary are the open session's alone, also where sessions were ticked before.
- [ ] **Step 2:** Remove `StrategyPage`, `EnergyPage`, `SessionViewModel.Plans`, `RacePlansViewModel.LoadAsync(recording, …)` with its guide members, `EnergyViewModel`'s plan, sessions bar, model and guide, the zone table (`ZoneRowViewModel`), and `PlanInputs.LoadAsync` with `PlanSession`. Take out of Core only what no caller (the CLI included) is left for.
- [ ] **Step 3:** Change every text that names a moved page. Search `src` and `uk*.json` for `energy tab`, `strategy tab`, `ERS PLAN page`, `RACE PLANS`, `CAR MODEL`, `DATA GUIDE`, `THIS SESSION`; each hit left is about the hub or about another thing. `--tab strategy` and `--tab energy` still open the SESSION tabs.
- [ ] **Step 4:** In the tool, captures 13, 15, 18, 18b, 18c, 20, 20b and 30-energy-guide: 13 stays, the others and their checks go.
- [ ] **Step 5:** Run `dotnet test` and all of the tool's parts in both languages. Expected: all pass, `ok`, and no text in `loc-missing.txt` that wasn't in Task 0's. Commit.

---

### Task 13: Real recordings, README, screenshots

- [ ] **Step 1:** Give the tool `--plans <database>`: for each track it prints the hub's ERS plan (zones, modes, start battery) and the overlay's first plan from that battery, and fails where they differ. Run it on a **copy** of the owner's database in the scratch folder. If the file is locked, ask the owner to close the app; don't. Expected: the same zones and modes at every track with a plan. Note the figures for the commit message.
- [ ] **Step 2:** On the same copy, read every session through the list and open each hub-only one. Expected: no exception, and the lap counts equal those in the hub.
- [ ] **Step 3:** README: *Navigation*, *Strategy analytics*, *Energy analysis*, *Track hub*, *Overlays*, *Screenshots*. Nothing in it names a page that is gone. New pictures in `docs/screenshots` for the pages that changed, from the English 1440×900 run; delete the pictures nothing links to.
- [ ] **Step 4:** Go through the design's table "What only SESSION could do, and where it goes" with the tool's pictures: each line is there, or is one that goes.
- [ ] **Step 5:** Run `dotnet test`, and all of the tool's parts in both languages. Expected: all pass, `ok`. Squash into one commit per part, each with its tests, README lines and Ukrainian texts (`--plans` and the new pictures go with part 4); show the owner the result and ask before anything is pushed, merged or tagged.
