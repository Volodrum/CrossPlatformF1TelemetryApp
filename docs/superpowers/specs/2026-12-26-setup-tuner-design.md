# Setup tuner: sliders for how the car feels

Status: approved 2026-12-26, with the hub split added at the owner's request. Nothing is built yet.

## Why

Setups are hard to understand. The game shows about 20 technical settings and doesn't say what the car will feel like.
Each driver also has their own style and skill: a setup can be faster on paper, while its driver can't use that speed
and ends up spinning the wheels.

The app's Setups page doesn't help with this. It stores setups, and the game already does that more comfortably.

The tuner should answer two questions:

1. **"I want the car to behave more like this. What do I change?"**
2. **"Did it help *me*?"**

## Goals

1. Move a slider with a plain name and see exactly which values to enter in the game.
2. Every change shows what it costs.
3. After a few laps, the app says whether the change helped, judged on the driver's typical lap, not the best one.
4. When the laps can't tell, it says so.
5. In the hub, setups are visibly separate from the data for one track.

**It has failed if** it gives confident advice that is only noise, or if it feels like the game's setup menu again.

## Not in this change

- **Finding the fastest setup.** It helps a driver adjust a setup they already drive.
- **Entering values into the game.** The driver types them in. The autopilot in the README's next steps would fit here
  later.
- **Tyre slip data** (understeer and wheelspin measured per corner). It needs the MotionEx packet, which isn't recorded.
- **Corner-by-corner comparison of two setups.**
- **Rules that adapt by themselves.** Tests are stored with their slider positions, so this can be added later.
- **A tyre life slider.** An earlier sketch had one. It would mostly move the same settings as *Rear on throttle*, so
  tyre wear is measured and shown in the result instead.

## What it looks like

### The hub: track data and setups apart

Today SETUPS is the sixth tab beside five pages that show one track. It works differently: it covers every track, and the
track picker in the top right corner disappears when it opens. The hub's top row becomes two groups:

```
TRACK DATA                                                                    |  SETUPS
[ MONZA · F1 26 v ]  [ SESSIONS | STRATEGY | FUEL | ENERGY | DATA GUIDE ]     |  [ TUNE | LIBRARY ]
```

- Each group has its own caption and frame, with a line and a gap between them. SETUPS sits at the right edge.
- The track picker moves from the corner into the TRACK DATA group, in front of the pages it controls.
- The open page's group has a bright caption, the other a dim one. Only one page is selected across both.
- On a setups page the track picker stays in place but is disabled, so nothing jumps and it is clear it doesn't apply.
- TUNE and LIBRARY are pages of the hub, so there is no second row of tabs.
- Setups open even when no track has a recording. Today an imported library stays empty until something is recorded.

### The TUNE page

**TUNE** comes before **LIBRARY** (today's page, unchanged).

```
START FROM [ Monza · v3 ▾ ]   F1 25 · 14 laps   | ENTER IN THE GAME                  IN GAME NOW
                                                |  On-throttle diff    100 → 90 %      90 ✓
Rear on throttle  lively ○─○─○─○─○─●─○ planted  |  Rear suspension      10 → 9         10
  Calmer when you get on the power.             |
  Cost: a little less drive out of corners.     | Everything else stays as in Monza · v3.
Turning in        calm   ○─○─○─●─○─○─○ sharp    | [ START TEST ]
Fast corners      agile  ○─○─○─●─○─○─○ secure   |
Straight speed    grip   ○─○─○─●─○─○─○ speed    | RESULT  Monza · v4 against v3
                                                |  Typical lap    1:24.61 → 1:24.20   −0.41 s (±0.28)
[ RESET ]                                       |  Lap spread     ±0.30 s → ±0.24 s
                                                |  Slow laps      2 of 14 → 1 of 12
                                                |  Top speed      338 → 338 km/h
                                                |  Wear per lap   rears 2.1 → 1.9 %
                                                |  KEEP IT: faster on your typical lap
```

The values are examples.

### Sliders

Each has seven positions, −3 to +3. The middle is the starting setup. The figures are totals from the starting setup, not
per step.

| Slider | Setting | −3 | −2 | −1 | +1 | +2 | +3 | Cost of moving right | Cost of moving left |
|---|---|---|---|---|---|---|---|---|---|
| **Rear on throttle** lively → planted | On-throttle differential | +15 | +10 | +5 | −5 | −10 | −15 | Less drive out of corners | More wheelspin |
| | Rear suspension | +2 | +1 | 0 | 0 | −1 | −2 | | |
| | Rear anti-roll bar | +1 | 0 | 0 | 0 | 0 | −1 | | |
| **Turning in** calm → sharp | Off-throttle differential | +15 | +10 | +5 | −5 | −10 | −15 | Rear can step out when lifting | More understeer |
| | Front anti-roll bar | 0 | 0 | 0 | 0 | −1 | −2 | | |
| | Front brake bias | +2 | +1 | 0 | 0 | 0 | 0 | | |
| **Fast corners** agile → secure | Rear wing | −6 | −4 | −2 | +2 | +4 | +6 | Lower top speed | Rear less stable |
| **Straight speed** grip → speed | Front wing and rear wing, each | +6 | +4 | +2 | −2 | −4 | −6 | Less grip in corners | Lower top speed |

- Rear wing changes from two sliders add up. *Secure* and *speed* at +1 leave the rear wing alone and take 2 off the
  front, which is a real trade.
- **Limits:** a value stops at its limit (see below). The slider then says so: "Rear suspension can't go any lower."
  A slider ends at the last position that still changes something, and START TEST is off while nothing changes.
- **More than one slider moved:** allowed, with a note that the result can't say which one helped.
- The ⓘ says where the rules come from: general setup guides, not measurements of this game.

### Settings the sliders never touch

Camber, toe, front suspension, ride heights, brake pressure, tyre pressures, engine braking and ballast. Published setups
barely change most of these from track to track, or the guides don't agree clearly enough on what they do. They stay as
in the starting setup.

### Limits

No source I could read lists the menu's official limits. EA's own guide pages didn't load, and other guides give
only recommended values. So the tuner uses the range of values found in published setups for 24 tracks:

| Setting | Range |
|---|---|
| Front wing, rear wing | 0–50 |
| Differential on throttle, % | 55–100 |
| Differential off throttle, % | 20–55 |
| Rear suspension | 1–20 |
| Front anti-roll bar | 1–15 |
| Rear anti-roll bar | 4–20 |
| Front brake bias, % | 51–58 |

- The menu must accept these values if people race with them, so the tuner shouldn't suggest something that can't be
  entered. The real limits may be wider.
- If the driver has driven a value outside the range (it is in their library), the range widens to include it.
- A starting value outside the range is never pulled in by itself. It only moves if a slider moves it.
- One range serves both the 2025 and the 2026 car. That they share a menu is an assumption.
- All limits sit in one table in the code, so correcting them from the game's menu takes one line each.

**Engine braking:** guides list it for the 2026 car only (always 50 %) and one says F1 25 removed it. The tuner leaves it
alone in both.

### Testing a change

1. **START TEST** saves the new setup to the library as the next version, linked to the setup it came from and the slider
   positions. If that exact setup already exists, the test uses it.
2. The driver enters the values. **IN GAME NOW** shows the setup the game last sent, with a tick per matching value. If
   some other setting differs from the starting setup, it is listed too, because then the test would not match.
3. The driver records laps as usual. The library already matches laps to setups by their exact settings, so nothing needs
   to be started or stopped.
4. **RESULT** fills in as recordings finish. Opening the starting setup later shows its latest test, and earlier tests can
   be picked.

Time trial is recommended on the page as the best place to test: the conditions are the same on every lap.

### Judging the result

**Which laps count**

- Regular, timed, valid laps, without a race's lap 1.
- Compared only like with like: same compound, same weather group (dry, wet, very wet) and same kind of session (time
  trial; practice and qualifying; race). If several groups have laps on both setups, their differences are averaged,
  weighted by how certain each is.
- A lap more than 5 % slower than the setup's best in its group is a cool-down lap, traffic or a spin. The app can't tell
  which, so it counts under **slow laps** and stays out of the typical lap.
- Invalid laps are left out and their number is shown.

**The figures**

- Lap times are corrected for fuel, and for tyre age where the track's data already gives that compound's degradation.
  Both setups get the same correction.
- **Typical lap** is the median. **Lap spread** is the usual distance from it (1.4826 × median absolute deviation).
- With laps in several groups, the lap spread is one figure per setup over all of them, and a group's difference counts by
  its number of laps. *(Changed after review: a spread per group made groups of three laps look certain by luck, and two
  identical setups got a winner in up to 38 % of the runs instead of 1 in 12.)*
- When laps are missing, the page says on which setup, on which tyres and in which kind of session they count soonest.
- **±** is twice the standard error of the difference between the two medians (standard error of a median:
  1.253 × spread ÷ √laps, with the spread taken as at least 0.05 s).

**The verdict,** first match wins:

| When | Verdict |
|---|---|
| Both setups have laps, but none on the same tyres, weather and kind of session | **Nothing to compare yet**: says why |
| Fewer than 8 counted laps on either setup | **Not enough laps yet**: how many more on which setup |
| Faster by more than the ± | **Keep it**: faster on your typical lap |
| Slower by more than the ± | **Go back**: slower on your typical lap |
| 15+ counted laps each, and the spread at least halved | **Keep it**: no faster, but steadier |
| The difference plus the ± is 0.4 s or less | **No big difference**: under 0.4 s either way, pick the one you like driving |
| Otherwise | **Can't tell yet**: about how many more laps, or "too close to be worth more laps" above 20 |

These numbers were tried on simulated laps with a spread of 0.3 s:

- Two identical setups get "keep it" or "go back" about 1 time in 12 at 8 to 10 laps each. With the steadiness rule, which
  starts at 15, it is about 1 in 8.
- With 10 laps each, a real 0.5 s gain is recognised about 85 % of the time, a 0.3 s gain about half the time, and a 0.2 s
  gain about a quarter. Smaller gains need more laps than most people will drive, and the page says so.
- An earlier draft called a setup steadier at 8 laps and 30 % less spread. That was wrong about a quarter of the time.

Notes shown under the verdict when they apply:

- All starting-setup laps came before all test laps: "You may simply have learned the track. Drive 3 more laps on v3 to be
  sure."
- Track temperature differs by more than 10 °C between the two.
- More than one slider was moved.

Sessions kept in the hub count after their recordings are deleted. Deleted recordings that weren't saved don't.

### Empty states

- No setups yet: "Record a few laps and your setup appears here."
- No live game: the IN GAME NOW column is hidden.

## Approaches

**1. Fixed rules.** Quick to build, but the same for every driver, and never checked.

**2. Learned only from the driver's laps.** The most personal. But eight settings and normal lap-to-lap spread would need
hundreds of laps before it could say anything.

**3. Fixed rules, then checked on the driver's laps (chosen by the owner).** Useful from the first day, and wrong rules
show up as "go back". Cost: the check needs careful handling of fuel, tyres and noise, and the driver has to drive both
setups.

## Where the rules come from

| Rule | Support |
|---|---|
| Lower on-throttle differential, softer rear suspension or rear bar: better traction | simracingsetup.com, solox.gg, f125game.com (not every guide covers all three) |
| Lower off-throttle differential: turns in more, less stable when lifting | simracingsetup.com, solox.gg, traxion.gg |
| Softer front anti-roll bar: less understeer | simracingsetup.com, solox.gg, f125game.com |
| Brake bias forward: rear locks less | simracingsetup.com, solox.gg |
| More rear wing: more stable, slower on straights | simracingsetup.com, solox.gg, EA |

traxion.gg and EA were read only as search summaries. The step sizes are my starting values, close to the guides' advice
(5–10 points of differential, 2–3 of wing), and should be tuned on real driving.

## Build notes

- Rules, limits and the verdict are plain calculations and belong in `F1Telemetry.Core/Setups`, where the tests can reach
  them.
- Settings in the packet are whole numbers, apart from camber, toe and tyre pressures. Published values such as 87.5 % are
  probably averages, so limits are rounded inwards to whole numbers.
- A tested setup goes into `setups` with a new source, *tuned*. The library's sync then finds it when it is driven, and
  existing run matching works unchanged.
- The link (starting setup, tested setup, slider positions, date) needs a small new table: database migration v10.
- Laps and corrections come from the analysis the strategy pages use (`SessionAnalysisService`), which already covers hub
  sessions. Its clean-lap filter must **not** be used for the verdict: it drops laps 1.5 s off the trend, which are
  exactly the mistakes this feature is about.
- IN GAME NOW reads `SessionEngine.CurrentSetup`.
- Every new text needs Ukrainian in `uk.hub.json`.
- README: rewrite *Setup library*, describe the hub's two groups, update the page list and the autopilot line under *Next steps*, add a screenshot.

**To check on real game data, before relying on it:**

1. Does the setup packet change while values are edited in the garage, or only on leaving the menu? If only on leaving, the
   IN GAME NOW text says so.
2. Does changing the differential or brake bias from the steering wheel change the setup packet? If it does, those laps
   count as a different setup, and matching must allow for it.
3. The menu's step for the differential. The rules move it by 5.

## Done when

1. Moving any slider shows the exact values to enter, never outside the limits.
2. All sliders in the middle change nothing.
3. Automated tests cover:
   - every slider position, two sliders sharing the rear wing, values at and outside their limits, and limits widened by the
     driver's own setups;
   - every verdict and note, from made-up laps with a known answer;
   - two identical setups with normal lap spread: "keep it" or "go back" comes up in no more than about 1 in 8 of many
     random runs;
   - fuel and compound differences don't produce a false winner;
   - starting a test, driving it in the simulator, and seeing its laps matched, also after the recording is deleted but
     kept in the hub;
   - a version 9 database opens with its setups, names and notes intact.
4. The LIBRARY page behaves as the setups page does today, and the five track pages are unchanged below the top row.
5. At 1440×900 the sliders, the values and the verdict are visible without scrolling. At 1100×700 nothing overlaps or is cut
   off, in English and Ukrainian.
6. The owner has run one real test: normal setup against *Rear on throttle* at +2, 10 laps each.

## Decided here, open to change

- Four sliders, their names, and the step sizes.
- TUNE comes before LIBRARY. The hub itself still opens on SESSIONS.
- 8 laps minimum, 5 % for slow laps, and 0.4 s for "no big difference".
- Changes are judged on the typical lap even when the best lap got slower.
