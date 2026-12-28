# SESSION's pages: compare laps, read graphs, see what a session adds

Status: approved and built on 28 December 2026.

## Why

SESSION now says what happened and the hub plans ahead, but SESSION's pages still look and work as before:

- Laps are compared through three dropdown lists, one pair at a time.
- The graphs have different heights, their numbers float beside them, and zooming runs at about 20 frames a second.
- STRATEGY repeats what the hub says better once the hub has data.
- The lap table and the recordings list are rows of text that have to be read one by one.

## Goals

1. Compare up to four laps by clicking them, with the driver's inputs in sight.
2. Graphs of one height, with labels that read as a table and values at the mouse.
3. Zooming at 45 frames a second or more with two laps. (Built: 48–52 once warm; 34–38 in the first three seconds after opening, 16 before.)
4. STRATEGY becomes STINTS: this session beside your other sessions at the track.
5. Laps, sessions and tracks told apart at a glance.
6. SESSION's energy map drawn as the hub's.

**It has failed if** comparing any two laps of a session takes more than three clicks, a number in a graph's label column
doesn't sit on its own line, STINTS and the hub give different figures for the same laps, or something these pages could do
is gone without being listed under *What goes*.

## Not in this change

- The hub's own pages, OVERLAYS, TUNE and LIBRARY.
- How the hub works out its tyre, fuel and pit figures. STINTS uses that calculation as it is.
- SESSION's header, its status strip and its four key figures. Those that open STRATEGY open STINTS.

## Constraints

- Works at 1440×900 and 1100×700, in English and Ukrainian, with nothing cut off.
- No new packages. Existing recordings, hub sessions and settings keep working.
- The recordings list shows at once; results and tyres fill in afterwards, as laps do today.
- Purple means "best" and nothing else.

## Approaches

**Picking laps**

| | What it is | Trade-off |
|---|---|---|
| **Lap strip with input cards (picked by the user)** | All laps as boxes on top, the picked ones as cards with the inputs at the mouse | Takes about 100 px of height |
| A row per lap, as in Race Telemetry | Each picked lap is a full-width row of gauges | Pushes the graphs down with every lap |
| Dropdown lists, as today | Smallest | The thing that was confusing |

**Graph labels**

| | What it is | Trade-off |
|---|---|---|
| **Cells with pointers (picked by the user)** | Each number is in a grey tag that points at its line | The strongest link between number and line |
| Table cells | Thin lines between numbers, a tick to the line | Calmer, weaker link |
| Numbers beside the graph, as today | No extra drawing | The numbers look connected to nothing |

**STRATEGY**

| | What it is | Trade-off |
|---|---|---|
| **This session beside the others (shown to the user, no objection)** | The tab says more as the hub fills | Needs the track's other sessions read |
| Remove the tab | Least to maintain | A session's stints, stops and positions would have no page |
| Keep it as it is | No work | Pointless once the hub has data |

## 1. The lap page

![The lap page with four laps](2026-12-28-session-look/lap-page.jpg)

The pictures are of the mock-up. The bar at the top of each is the mock-up's own and isn't built.

**Picking**

- Laps are picked in order: A, B, C, D. The colours follow the order: white, blue `#3DA5F5`, orange `#FF8A3D`, pink
  `#FF7AC6`. **A is the reference:** gaps are measured against it.
- A click on a box adds the lap, and a click on a picked box takes it off. The last one can't be taken off. With four
  picked, the other boxes are disabled and their tooltip says to take one off first.
- A click on a card makes that lap A. ✕ on the card takes it off, and the laps after it move up.
- **+ FROM ANOTHER SESSION** lists the recordings at the same track, newest first, then the laps of the one clicked. Such
  a lap has a card ("L1 #4") but no box. Sessions kept only in the hub have no graphs and aren't listed.
- ← and → move the last picked lap to the next one of its own session that isn't picked. 1 to 5 and Esc work as today.

**Boxes**

- A box has the lap number, its time and a bar for how far it is off the session's best. The best lap is marked BEST, a
  picked one has its letter. An invalid lap's time is red; pit, safety car and red flag laps have a hatched bar.
- They stand in one line when each gets at least 84 px. Otherwise they go in two lines, at least 61 px each, and scroll
  sideways when that isn't enough. The picked laps are scrolled into view when the page opens.
- 25 laps fit without scrolling at 1440 px with two laps picked.

**Cards**

- 208 px wide: letter, lap, time and gap to A on top. Below, speed, gear and bars for throttle, brake and steering at the
  mouse. When the mouse isn't on the graphs, the gap is the lap time's and the three sector times show instead.
- When the boxes would get less than 300 px, the cards become 144 px wide and leave out the three bars and the sectors.
- The tooltip has the tyre, its age and the session.

**Graphs**

- Every graph on every tab has the same height: 84 px, so that the six driving inputs still fit at 1440×900.
- **Left, 142 px:** a cell with the graph's name over its unit, then three equal cells, each with a number in a grey tag
  that points at its grid line. The line is at the middle of the cell, never moved to fit.
- The three numbers are round and evenly spaced, and the range holds every picked lap: the middle one ± 1½ steps. Fixed:
  speed 80/200/320, throttle and brake 0/50/100, gear N/4/8, steering −100/0/100. If a lap goes outside a fixed range,
  the next larger round step is used. Zero is always one of DELTA's numbers. A number that can't exist (P0) is left out.
- Deploy mode has four cells (N, M, H, O), overtake and aero two (0, 1).
- **Right, 102 px:** a cell per lap with its colour along the edge, the lap number and the value at the mouse. Three cells
  as a minimum, so they stand level with the left ones; four with four laps.
- A dot marks each lap on its line at the mouse. The place on the lap shows on the axis below.
- DELTA has a line per lap, in the lap's colour; above zero is slower than A. With one lap it says "Pick a second lap to
  see the gap", and nothing moves when one is picked.
- Graphs with several lines of their own (four tyres, damage, power) show lap A only, as today. Their right cells name
  the lines, in short where needed, with the full name in the tooltip.
- Sectors and corners stay above the graphs and stay the open session's, whichever lap is A. The sector times move to the
  cards. DISTANCE and LAP TIME become two buttons.
- TRAJECTORY draws every picked lap in its colour. COLOUR BY INPUTS colours lap A.

**Speed.** Zooming redraws every point of every line, about 2,200 a lap, however little of it can be seen. Measured on a
real Jeddah lap in a 1440×900 window: 19–22 frames a second zooming, 102–112 with no lines drawn, 49 with the points
that don't change the picture left out (0.3 px).

- Each line is drawn from only the points in view that move it by more than 0.3 px. The values at the mouse still come
  from the full data. Steps stay steps.
- Graphs scrolled out of view aren't redrawn until they come back.
- Measured before and after in the same way: at least 45 with two laps, and four laps no slower than two are today.

## 2. LAPS

![LAPS](2026-12-28-session-look/laps.jpg)

- Laps are grouped by stint. The heading has the tyre, the laps, the clean pace and what each lap adds.
- **OFF THE BEST** is a bar in the tyre's colour with the gap beside it, scaled to the slowest clean lap and to at least
  one second. The best lap says BEST; pit, safety car and red flag laps have a hatched bar and their name.
- **COMPARE**, the last column, has a + for each lap. A picked lap shows the letter and colour it has in the graphs. A bar
  over the table lists the picked laps and opens them. The picks are the lap page's own, so they are still there after Esc,
  and they are cleared when another session is opened.
- A click elsewhere on a row opens that lap alone. Its best lap is one click away in the boxes.
- Headings stay while the table scrolls. A session kept only in the hub has no COMPARE column and opens no lap, as today.

## 3. STINTS

![STINTS](2026-12-28-session-look/stints.jpg)

- A row per stint: clean pace, slower each lap, wear of the most worn tyre, tyre life. Under each figure: the others' and
  the difference, amber for worse and green for better.
- Below: each pit stop with the time lost (the time in the pit lane and standing still in its tooltip), fuel per lap, and
  the race position.
- **"Others"** are the sessions the hub plans with at this track and game, saved or not, without this one. They are
  calculated by the hub's own code, for this session's race length.
- **Clean pace** is compared like for like: what the others' figures give for the same laps, with the same fuel and tyre
  age. The tooltip says that the weather and the track aren't corrected for.
- **A stint's own figures come from the hub's code too,** run on that stint alone. Today SESSION and the hub work out two
  of them differently, so they can disagree on the same laps:
  - Tyre life: SESSION divides the wear limit by the average of the four tyres, the hub by the most worn one. STINTS will
    show fewer laps than SESSION does now.
  - Slower each lap: each has its own fit, and the hub's never goes below zero. The tooltip keeps the fuel effect used and
    whether it was measured.
- A stop under a safety car is compared with stops under one. The hub's default figures are never shown as "others".
- With no other session: the figures alone, and one line saying that the next session here will be compared with this one.
  With no other run on a tyre: "first run on this tyre here". With too few clean laps: a dash, and why in the tooltip.
- **THE TRACK'S PLANS** opens the hub's STRATEGY page for the track. The position line is white.

## 4. ENERGY

- The map is the hub's: flat circuit, lines wider for more power, a tag where each deploy stretch starts, details when
  pointed at, and the legend in a strip below. It shows the typical lap as driven, not a plan.
- A tag has the mode's letter and the battery there ("H 45%"). It has no zone number, because the stretches driven aren't
  the plan's zones. The details have the battery at both ends, where it starts and where it ends.
- Stretches of None that charge are drawn as recharging, by the hub's rule (120 m, 1 % of the battery).
- The headings of LAP BY LAP stay at the top while its rows scroll by.

## 5. The recordings list

- A track's heading has its shape before the name. A track without a map has none.
- A race and a qualifying have their position beside the type ("RACE P3"): the one FINISHED shows, from the
  last lap that has one. Practice has none.
- Under the type, a thin strip of the tyres used, as long as the laps run on each, in the tyres' colours. The tooltip names
  them, because colour alone isn't enough.
- Both are read together with the lap counts, and from the hub's copy when the recording was deleted.

## What goes

- The dropdown lists for laps, sessions and the graph's axis.
- The comparison with the best lap that every opened lap starts with. It takes a click now.
- The difference between two laps beside every value. DELTA and the cards keep the time gap.
- The green and amber fill of DELTA: a line's colour is the lap's now.
- STRATEGY's fuel calculator (the hub's start fuel does it), the wear of each single tyre, the laps left on the limiting
  tyre and the bars of lap times (LAPS has them).
- ENERGY's BATTERY colouring of the map. The tags, the details and the graph under the map have the battery.

## Left to the builder

- Which classes hold the picks and the labels, and how the headings are kept in place.
- The short names of the lines on TYRES, ENERGY and HEALTH.
- `--tab strategy` keeps working and opens STINTS.

## Done when

- The picking rules, the round numbers of the labels, the thinning of lines, the comparison with the others and the list's
  results and tyres have unit tests.
- The screenshot tool checks both window sizes in both languages: nothing cut off, every number on its line, 25 and 50 laps
  in the boxes, one to four laps picked.
- The frame rates are measured before and after.
- For a session with one stint on a tyre, STINTS' wear, tyre life and slower each lap equal the hub's when the hub uses
  only that session. Checked in a unit test and on a copy of the real database.
- README, its screenshots and the Ukrainian texts are up to date.
