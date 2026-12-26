# Hub tabs: fuel inside strategy, a readable energy map, less text

Status: approved 2026-12-26. Nothing is built yet.

## Why

The hub's frame was redone in 0.10, its pages were not. They explain more than a driver needs, and:

- **Fuel and Strategy can disagree.** Each has its own race length and race laps, so the strip on top can show a 16-lap
  plan beside fuel for 17 laps.
- **The energy map is hard to read.** It starts halfway down the window and is cut off, Monza stands upright in a wide
  box, and the grey "no deploy" line is nearly as light as Overtake.
- **The energy zones are numbered in a table but not on the map,** and one is in MJ while the other is in %.
- **The Data Guide lists every missing run twice,** as a line and again as a card.

## Goals

1. Pick a race plan and see the fuel it needs, in the unit the game asks for: laps.
2. Every figure on the hub belongs to the same race distance and the same plan.
3. At 1440×900 the whole energy page is visible without scrolling, and one look shows where to deploy.
4. A page shows figures and warnings. Explanations are behind an ⓘ or a tooltip.

**It has failed if** the plan and the fuel can disagree again, a warning that changes what the driver does is hidden, or
the energy map needs its legend to be understood.

## Not in this change

- How plans are ranked, how the ERS plan is worked out, and what the Data Guide measures.
- The hub's frame: track list, setups card, track header, Sessions, Tune and Library.
- The layout of the session's Energy tab and of the lap page. Only the deploy mode colours change there.
- A fuel overlay or live fuel advice.

## Constraints

- Works at 1440×900 and at the smallest window, 1100×700, in English and Ukrainian, with nothing cut off.
- No new packages. The user's saved settings keep working.
- Opening a track must not get slower.

## Approaches

**Fuel and strategy**

| | What it is | Trade-off |
|---|---|---|
| **A. Merge (picked)** | One page, one set of controls, fuel follows the picked plan | The page holds more, so the details close away |
| B. Two tabs with shared settings | Fuel keeps its page | Fixes the disagreement, but keeps a page for one number |
| C. Only cut the text | Smallest change | The figures can still disagree |

**Zone details on the energy page**

| | What it is | Trade-off |
|---|---|---|
| **A. A popup on the map (picked)** | Point at a stretch to see its details | One zone at a time |
| B. A table under the map | All zones at once | Below the visible page, and the eye jumps between the two |

**Mode colours**

| | What it is | Trade-off |
|---|---|---|
| **A. Blues, further apart (picked)** | Lighter still means more power, "no deploy" darker and thinner | Overtake is near white |
| B. Overtake in pink | Overtake jumps out | Breaks the "lighter is more" order |

## What it looks like

The approved pictures: [strategy](2026-12-26-hub-tabs/strategy.png), [energy](2026-12-26-hub-tabs/energy.png) and
[data guide](2026-12-26-hub-tabs/data-guide.png). Where a picture and this text differ, the text wins. The zones, the
second and third plans, the model accuracy and some Data Guide rows in the pictures are sample figures.

The tabs become SESSIONS, STRATEGY, ENERGY, DATA GUIDE.

### Strategy

From top to bottom:

1. **Settings, one row:** race laps, race length, new sets of each tyre, start on. They drive the plans and the fuel.
   The row wraps in a small window.
2. **Plans, with the start fuel beside them.**
   - A plan is one row: rank, stints, race time, gap. The picked one opens to show its pit laps with their windows and
     the safety car laps. The best plan is picked until the driver picks another.
   - **Start fuel** for the picked plan: "13.0 laps" large, "22.7 kg" beside it.
   - One − / + control, **over the race distance**, from −3 to +5 laps in half laps, starting at +1. It replaces the
     margin and the "start lighter" list. Above zero: "Reaches the flag with 1.7 kg spare." Below zero, in amber:
     "Save 0.15 kg every lap (8 %) to reach the flag."
3. **Tyres:** pace, degradation, wear, life and cliff per compound. An estimated compound keeps its ESTIMATED badge.
4. **Predicted lap times:** the chart as today, the picked plan bright and the others dimmed.
5. **Where the fuel numbers come from,** closed until clicked: the burn cards for race pace, practice race runs, safety
   car laps and pit laps, and the list of races and practice race runs. In the session's Race Plans page this part and
   the fuel card are left out.

**Qualifying fuel is removed entirely:** the calculator, its cards and its runs. The game doesn't let a driver start with
as little fuel as a qualifying run needs. Qualifying runs are still recognised, so they stay out of the race fuel.

### The fuel of a plan

> fuel to the flag = race laps × race burn − stops × what one stop saves
>
> what one stop saves = 2 × race burn − (burn of a race's lap into the pits + burn of its lap out)

- Pit laps are taken from races only, without the first lap of the race and without safety car laps.
- Fuel in laps is the kilos divided by the race burn.
- A stop never adds fuel: if the pit laps measured burnt more than race laps, it counts as saving nothing.
- With race laps recorded but no plan possible, the card shows the fuel for the race distance without stops.
- **Until a race with a stop is recorded at the track, a stop saves nothing** and every plan shows the same fuel. The ⓘ
  says so.
- The difference between plans is expected to be small. It has not been measured on real recordings yet.

Without any race lap at the track the card shows "—" and what to drive: 5 laps or more at race pace in practice.

### Energy

- **One slim row:** RACE / QUALIFYING, predicted lap, gain, battery at the line, and the model's accuracy. LOW CONFIDENCE
  stays in amber on the page, with its reason in the tooltip.
- **The map takes the rest of the page.** It is turned so its long side lies flat, as in the track's header, and has a red
  start line and a legend under it.
- **Each zone has a tag:** mode letter, zone number, battery when it starts ("O · Z1 45%").
- **Pointing at a stretch** dims the others and opens a popup:
  - a deploy zone: mode, battery from and to, time gained, where to switch it on, and where to switch it off
  - a long stretch between zones: how much the battery recharges
  - The popup stays inside the map and off its own zone. A click keeps it open until the next click elsewhere.
- **Battery is in % everywhere on this page.** The zone table is gone.
- Zooming with the wheel, dragging and double-click to reset work as today.
- With no plan the page says why. With no racing line and no track map, the row stays and the map says what to record.

**Deploy mode colours,** the same everywhere the app shows a mode, so also on the ERS plan overlay and the session's
Energy tab:

| Mode | Today | New | Line on this map |
|---|---|---|---|
| None | `#3A404C`, line `#9A9AA3` | `#3A3A42`, line `#5C5C66` | 3 px |
| Medium | `#1F6FB2` | `#1F5FD0` | 7 px |
| Hotlap | `#4DB5FF` | `#3DA5F5` | 9 px |
| Overtake | `#B5E2FF` | `#EAF7FF` | 11 px |

The three blues passed a colour-blindness check against each other. The letter is always shown, so colour is never the
only sign.

### Data Guide

- **Next run** on top with its moving picture and one sentence.
- **A picture card per run still to drive,** by the session to drive it in; its picture moves under the pointer and the
  words are in its tooltip. (Built first as a list of lines, as the picture shows. Changed on 26 December: a list has to be
  read, and a new driver could not see at a glance what the page wants.)
- **What is measured** is closed at the bottom. With everything measured, the title says so.
- The session's own data guides keep their cards.
- The separate race strategy and energy card lists are gone. The score counts what it counts today.

### The strip on top

- "Best race plan" becomes **RACE PLAN #1** and follows the picked plan: time and stints.
- **Race fuel** shows laps first, kilos beside it, for the same plan, and opens Strategy.

### Where the text goes

| Text today | After |
|---|---|
| Paragraphs under figures, "Built on…", "Car model from…" | The page's ⓘ |
| Harvest and deploy per lap | The page's ⓘ |
| How plans, burns and runs are worked out | The page's ⓘ, or the tooltip of the figure |
| Estimated, low confidence, figures from other race lengths, nothing recorded | Stay on the page, one line or a badge |

## My calls, to check

1. **The planner ranks up to eight plans, the mockup showed three.** The page shows the three best and a
   "SHOW MORE" line with how many are left. The chart draws the three best and the picked one.
2. **A picked plan is not remembered.** Changing a setting or the track goes back to the best plan, because the old one may
   no longer exist. The fuel control keeps its value while the app is open.
3. **The session's Race Plans page uses the same plans panel.** It gets the new rows and order too, without the fuel card.
4. **The undercut and the reason for each window** stay in the pit lap's tooltip, as today.

## Left to the builder

Spacing, how the views and view models are split, how a tag avoids another tag on a crowded track, and the Ukrainian
wording (following the words the app already uses).

## Checks

- Tests for the fuel of a plan: with and without measured pit laps, one and two stops, over and under the distance.
- The hub's screenshot checks also cover: plan and fuel agree after every change of setting and plan, each popup stays
  inside the map, nothing is cut off at both window sizes in both languages.
- Look at a long, a round and a crowded track (Monza, Spa, Monaco), since only Monza was drawn.
- The screenshot tool's scrolled hub pictures currently come out unscrolled: it scrolls the track list instead of the
  page. Fix it with this change.
- README: the hub, strategy, energy, design system and screenshots sections.
