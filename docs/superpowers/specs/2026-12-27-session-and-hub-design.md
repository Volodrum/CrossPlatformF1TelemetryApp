# Session and hub: one looks back, the other plans ahead

Status: approved 2026-12-27. Nothing is built yet.

## Why

The hub got its own race plans, ERS plan and data guide, and SESSION kept the ones it had before. The two sections now
overlap without being connected:

- The same track has two sets of race plans, two ERS plans and three data guides, and they can disagree.
- There is no way from a session in the hub to its laps, or from a session to its track in the hub.
- SESSION never says whether a recording is saved to the hub, not even when it is about to be deleted.
- A session whose recording was deleted can't be looked at, although the hub kept its laps, tyres and fuel.

## Goals

1. **SESSION answers "what happened?", HUB answers "what do I do next?".** Every plan is in one place, the hub (decided by
   the user, 27 December).
2. One click from a session to its track in the hub, and one click back.
3. Wherever a session is listed, it says whether the hub has it.
4. The ERS overlay plans on the same laps as the hub's ENERGY page.

**It has failed if** a plan can be seen in two places with different figures, a recording can be deleted without knowing
what is lost, or something the session's plan pages could do is gone without being listed below.

## Not in this change

- How plans are ranked, how the ERS plan is worked out, what the data guide measures.
- The lap page, OVERLAYS, TUNE and LIBRARY.
- Saving by itself: a session is still saved only on request, after the preview.

## Constraints

- Works at 1440×900 and 1100×700, in English and Ukrainian, with nothing cut off.
- No new packages. Existing recordings, hub sessions and settings keep working.
- The recordings list must show at once with many recordings; slower details fill in afterwards.
- Nothing heavy is worked out for a page that isn't on screen while a recording runs.

## Approaches

**Where the plans live**

| | What it is | Trade-off |
|---|---|---|
| **A. Hub only (picked by the user)** | SESSION reviews, HUB plans, links between them | Seeing a plan while reviewing takes a click |
| B. Both, kept in step | The two copies share their settings | Two places to maintain, and still two to read |
| C. SESSION inside the hub | Track → session → laps, one section | The largest change, and the session being driven ends up three levels deep |

**The preview before a save**

| | What it is | Trade-off |
|---|---|---|
| **A. Open the hub's preview (my pick)** | SAVE in SESSION goes to the hub with that session ticked and its preview open | Leaves the page |
| B. A second preview in SESSION | Stays on the page | The same screen built twice |

## 1. Fixes

1. **A race length picked for an unsaved session is kept.** It is stored with the recording and used by the plans at once,
   as TYPE already is. Today it is forgotten when the list is read again.
2. **ANY LENGTH can be picked for practice and qualifying.** Today such a session goes back to its weekend's race length,
   saved or not, because "any" is stored the same way as "not known".
3. **SESSION follows changes made in the hub:** a corrected type, a save or a removal shows in the list and on the open
   session without selecting it again.
4. **The word "saved" is only used for the hub.** After a recording: "Recording #3 finished · 12 laps · not saved to the
   hub". One that was saved while it was being recorded says "has laps the hub doesn't".
5. **A session has one number of laps everywhere: its timed laps.** The lap list still shows an unfinished lap.

## 2. Links, status and deleting

**On an open session,** a strip under its title:

```
[NOT SAVED]  MEASURED HERE  Soft long run · Fuel effect      MONZA IN THE HUB   SAVE TO THE HUB…
```

- The chip is the hub's own: RECORDING, NOT SAVED, CHANGED, SAVED or HUB ONLY, with the same tooltips.
- **MEASURED HERE** lists the data guide's runs that this session completed or moved forward: the track's guide with the
  session against the guide without it. At most two are named, then "+3", with all of them in the tooltip. It is worked
  out in the background once the recording has finished, and left out when there are none.
- **SAVE TO THE HUB…** opens the hub's SESSIONS page at that track with only this session ticked and its preview open. It
  reads UPDATE IN THE HUB… for a changed session and is not shown for a saved one or while recording.
- **MONZA IN THE HUB** opens the hub at that track, on the track page last open.

**In the hub,** each row of SESSIONS has an OPEN button that shows the session in SESSION, on its laps.

**Deleting from the recordings list** says what is lost:

| The session is | The warning |
|---|---|
| Saved as it is | Telemetry and raw captures go. The hub keeps its laps, setups and what the plans use. |
| Changed since it was saved | The hub keeps the 8 laps it was saved with. The 4 laps since then go. |
| Not saved | Not in the hub: the plans lose its 12 laps, and its runs leave the setup library. A SAVE FIRST… button does what SAVE TO THE HUB… does. |

## 3. A better SESSION

**The list is grouped by track,** in the hub's style:

```
MONZA · F1 26                          3
  RACE                         NOT SAVED
  26 Dec 20:29 · 12 laps · 1:23.999
  QUALIFYING                       SAVED
  26 Dec 19:50 · 6 laps · 1:21.402
SPA · F1 26                            1
```

- The track driven last comes first, and its newest session first. A click on a track folds it. To begin with only the
  open session's track is unfolded, or the newest track.
- A track in both game formats has a group for each.
- The recording's number moves to the tooltip. A live session keeps its LIVE plate.
- **Sessions kept only in the hub are listed too,** as HUB ONLY. Their laps, stints, pit stops and positions (one point per
  lap) open as usual. A lap can't be opened, and ENERGY says that the recording was deleted. They can't be deleted here:
  the hub's REMOVE does that.

**The title and four key facts stand above the tabs,** as in the hub. A click opens the tab a figure is from.

| | Race | Any other session |
|---|---|---|
| 1 | BEST LAP: 1:23.999, "L1 · M" | the same |
| 2 | CLEAN PACE: average of the clean laps, "9 laps" | the same |
| 3 | FINISHED: P3, "P4 after lap 1" | LONGEST RUN: 8 laps, "M" |
| 4 | PIT STOPS: 1, "21.3 s lost" | TYRE WEAR: worst tyre, % per lap, of the longest run |

A race still being driven shows POSITION in place of FINISHED. The title, strip and facts are hidden while a lap is open,
and get lower in a low window.

## 4. The plans move to the hub

**SESSION after the move**

- **STRATEGY** is the page called THIS SESSION today: stints, tyre life, degradation, fuel, pit stops, positions.
- **ENERGY** is the page called SESSION today: battery map, summary, trace, lap table. It covers this session only.
- Neither has pages inside it any more. The MJ / % switch moves onto the ENERGY page.

**What only SESSION could do, and where it goes**

| Today in SESSION | After |
|---|---|
| Tyre sets read from the game | Hub STRATEGY, see below |
| Start on the fitted set | Hub STRATEGY, with the sets |
| Plans that follow a race being driven | The hub page on screen is read again after a lap, at most once a minute, when that track is being recorded |
| Ticking sessions for the ERS plan | Hub ENERGY, see below |
| Battle budget | Hub ENERGY, in the ⓘ |
| The mode you ran, per zone | A line in the zone's popup |
| CAR MODEL page | Hub ENERGY, a closed line under the map: WHAT THE CAR MODEL LEARNED |
| Paces in the open session's conditions | **Goes.** The hub uses the conditions of the session with the most laps |
| The battery trace of the plan | **Goes.** The hub's map shows the battery at every zone |
| Several sessions averaged in the battery map of what you ran | **Goes.** SESSION shows one session |
| The session's own data guides | **Go.** The hub's covers both |

**Tyre sets from the game.** They are offered while a weekend is under way: the newest recording at the track that has
sets is a practice or qualifying, or a race still being recorded. The row names it ("SETS FROM GAME · Qualifying 26 Dec").
Once the race has been recorded, the sets typed in are used again. In a race being driven, the start is the fitted set.
The sets are read from the recording, so deleting it brings back the ones typed in.

**Which sessions the ERS plan uses.** The hub's ENERGY row gets a button, "3 OF 4 SESSIONS", that opens the list with a tick
for each. To begin with all are ticked, and so is a new one. A tick stays through saving a session and deleting its
recording. At least one stays ticked. The car model still learns from every session. Where sessions were ticked in SESSION
before, those stay ticked and the others start unticked.

**The ERS overlay and the hub's ENERGY page take their laps by one rule:** the ticked sessions that are finished, when they
have 3 typical laps or more together; below that the session being driven, once it has 3. A session being recorded
otherwise joins the plan when it ends. With fewer laps than that everywhere, the hub still plans on what there is and
says from how many laps, and the overlay waits or uses the earlier session with the most laps, as today. The overlay goes
on planning each lap from the battery the car really has, so it differs from the hub's map when the battery does. Its
status names the hub.

Every text that names a moved page is changed with it (tooltips, ⓘ, overlay texts, both languages).

## Order of work

Each part works on its own and can be released on its own:

1. Fixes
2. Links, status and deleting
3. The list, the key facts and the hub-only sessions
4. The plans move

The plans go last, so that the links are there when SESSION loses them.

## My calls, to check

1. **All sessions are ticked for the ERS plan by default.** Today the overlay takes saved sessions or the newest one. A wet
   or badly driven session now counts until it is unticked, but the overlay and the hub agree.
2. **Tyre sets from the game stop being used once the weekend's race is recorded,** so an old weekend's leftovers never plan
   the next one.
3. **Paces are no longer in the open session's conditions.** If a wet or hot weekend should count more, that is a choice to
   add to the hub later.
4. **The recording number is only in the tooltip.** The command-line tool needs it, a driver doesn't.

## Left to the builder

Spacing, how the views and view models are split, how the picked race length and the ticks are stored, how the list
reads its lap counts quickly, and the Ukrainian wording (following the words the app already uses).

## Checks

- Tests: a picked race length survives a reload and reaches the plans, ANY LENGTH included; a tick survives saving and
  deleting, and old ticks are carried over; the measured-here comparison; when the game's sets are offered; which sessions
  the overlay plans on; the lap count of a session with an unfinished lap.
- Screenshot checks at both window sizes and in both languages: the grouped list, each status, the three delete warnings,
  a hub-only session, the round trip between a session and the hub.
- With real recordings: from the battery the hub's plan starts with, the overlay plans the same zones and modes.
- README: navigation, strategy, energy, track hub, overlays and screenshots.
