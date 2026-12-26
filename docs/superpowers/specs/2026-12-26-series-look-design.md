# One series: the hub and the overlays in the look of Race Telemetry and the GSL site

Status: look approved in mockups 2026-12-26, this document waiting for approval. Nothing is built yet.

## Why

F1 Telemetry and Race Telemetry are made by one person for the same kind of driver, and should feel like two titles of
one series. The app's pages already borrow the series' type and shapes (0.9), but two parts don't:

- **The hub** is one row of controls over a stack of pages. Nothing on it is the track you picked: the track is a small
  dropdown, and setups sit in a corner nobody looks at.
- **The overlays** still use the older template: other fonts, thick frames, rounded corners. The timing tower is wide,
  its numbers are heavy, and it always shows six cars.

## Goals

1. Side by side with Race Telemetry and the GSL site, the hub and the overlays look like the same series. The skeleton,
   type and greys are shared, the accent differs: red here, cyan there.
2. The hub opens on a track, not on a list of controls: its name, shape and key figures are readable at a glance.
3. The setups catch the eye without looking like one more page of the track.
4. The timing tower is narrower, its gaps read faster, and the driver decides how many cars it shows.

**It has failed if** a gap takes longer to read at speed than today, a figure on the hub disagrees with the page it comes
from, or anything the hub or an overlay tells you today is lost without being listed below.

## Not in this change

- The session pages, the lap page, settings and the overlays page keep their layout. They change only in shade.
- What the plans, the tuner and the overlays work out. Only the tower's length is new.
- Race Telemetry and the GSL site: read for reference, never changed.
- A light theme.

## Constraints

- Works at 1440×900 and at the smallest window, 1100×700, in English and Ukrainian, with nothing cut off.
- Overlays are read at a glance over any background: words and numbers keep at least 5:1 contrast on their panel.
- Red text on a dark panel reaches only about 4:1. Red is for bars, plates and fills; the words beside it are white.
- Opening the hub or driving must not get slower. The overlays update up to 20 times a second.
- No new packages. The user's saved settings and overlay positions keep working.

## Approaches

**The hub**

| | What it is | Trade-off |
|---|---|---|
| **A. Tracks on the left (picked)** | A list of tracks with their outlines, the setups card under it, the track's pages on the right | Takes 272 px of width from the pages |
| B. A strip of tracks on top | Track cards across the top, pages under them | Full width, but the strip pushes every page down and setups have no place of their own |
| C. Restyle today's page | New colours and headings only | Cheapest, and setups stay in the corner |

**The timing tower**

| | What it is | Trade-off |
|---|---|---|
| **A. Even rows (picked)** | Every row the same height and type | Calm to scan, easy to make longer or shorter |
| B. The player's row larger | Your row and its neighbours bigger | Finds you faster, but rows jump as places change |
| C. Gap as a filled block | Colour behind the numbers | Loud; the owner asked for coloured text instead |

**How the overlays get the look:** the overlays' own fonts and corners go away and they use the app's one set of
colours and styles. Restyling the separate set was the other way; it would let the two drift apart again.

## What it looks like

The approved pictures: [a track open](2026-12-26-series-look/hub-track.png),
[the tuner open](2026-12-26-series-look/hub-tune.png), [every overlay](2026-12-26-series-look/overlays.png) and
[the tower's length](2026-12-26-series-look/tower-length.png). Where a picture and this text differ, the text wins.

### Shades

The app's bluish greys become the series' neutral ones, everywhere at once:

| Role | Today | New | | Role | Today | New |
|---|---|---|---|---|---|---|
| Background | `#07080A` | `#07090C` | | Line | `#2C313B` | `#32323A` |
| Panel | `#101216` | `#131316` | | Strong line | `#3A404C` | `#4A4A53` |
| Card | `#121418` | `#131316` | | Text | `#F4F6F9` | `#F2F5F7` |
| Raised | `#181B21` | `#1A1A1E` | | Secondary text | `#C3CAD5` | `#C9C9CF` |
| Selected | `#1E2129` | `#222228` | | Label | `#8D97A6` | `#9A9AA3` |
| Divider | `#22262E` | `#26262B` | | Warning red | `#FF5A4F` | `#FF5A6A` |

The red `#E10600`, the bars' `#0C0D10`, tyre colours, ERS blues, race A/B and the other status colours stay. The lowest
contrast of any text shade on any of these panels is 5.2:1 (warning red on Selected).

### The hub

**Left column, 272 px, on every hub page.**

- **Tracks.** One 66 px row per track: name in Oswald capitals, "4 sessions · 2/7" under it, and the track's outline at
  the right. The open track has a 3 px red edge, the selected shade and a bright outline. The list scrolls and replaces
  the dropdown.
- **Setups card**, under the list: 1 px red border, a solid red striped header with "For every track" over a leaning
  "SETUPS". Then a small picture of the tuner's four sliders where they stand now, the test that is running with its
  laps ("Testing Monza · v4", "5 / 8 laps", eight slanted segments), a white **TUNE** button with a cut corner and an
  outlined **LIBRARY** button with the number of setups.
  - No test yet: "Change how the car feels, then test it on your own laps."
  - Test decided: its verdict instead of the lap count ("KEEP IT").
  - No setups at all: the text says setups arrive with the first recording, and both buttons still open.
  - In a low window the slider picture goes first, so at least three tracks stay visible.

**Right side, a track open.**

- **Header:** a red leaning plate with the game (F1 26), "Last driven 26 Dec · 15:28", the track's name leaning at 56 px
  over faint stripes, and the outline large at the right, turned so that its long side lies flat.
- **Key facts**, one strip of four on every track page. Each opens the page it comes from:

  | Best race plan | Race fuel | ERS plan | Measured |
  |---|---|---|---|
  | 17:11.5, M6 · H6 | 21.0 kg, 12 laps | −0.31 s, a race lap | 2 / 7, 5 runs to drive |

  Each figure is read from its page, so changing the race length there changes it here too. One that is still being
  worked out shows "…", and one that can't be shows "—" with the reason in its tooltip.
- **Tabs** SESSIONS, STRATEGY, FUEL, ENERGY, DATA GUIDE: underlined, 3 px red under the open one.
- **SESSIONS:** the table as today, its actions in a bar at the bottom: delete recordings, remove, and a red
  "SAVE 3 TO THE HUB". The two TICK buttons go in the same bar, at the left.
- The other four pages keep their content and lose their own headers, since the track's header says the same. Their ⓘ
  moves to the end of the tab row.

**Right side, setups.** Plate "SETUPS", title "TUNE A SETUP" or "SETUP LIBRARY", tabs TUNE and LIBRARY, no key facts. No
track is selected in the list. Clicking one returns to the track page you were on. In the tuner, a slider's change is
filled red from the middle.

### The timing tower

- **300 px wide instead of 420, rows of 30 px instead of 35.** Six cars take about 215 px of height instead of 290.
- **Header:** red plate "LAP" (or "Q1"), then the lap "14 / 30" or the time left, then what the numbers are: GAP TO ME,
  INTERVAL or CUT-OFF P15.
- **Row:** place, team stripe, driver code, gap, tyre and its age, battery as a small upright gauge, one penalty chip.
- **Gaps** always to a thousandth, 19 px, medium weight instead of bold. Only the text is coloured, by today's rules:
  green = the car ahead within 1 s, amber = the car behind within 1 s (0.1 s in qualifying), blue = in the pits,
  grey = lapped, out or no time, white = everything else.
- Your row has the selected shade and a white place number.
- In qualifying a red line marks the cut-off.

**Its length.** On the OVERLAYS page: **CARS AHEAD** and **CARS BEHIND**, 0 to 21 each (3 and 2 until changed), and a
**WHOLE FIELD** switch that keeps the two numbers for when it is turned off. The preview follows at once. Near the front
or back of the field the list shifts so its length stays the same.

### The other overlays

All get the red plate header (32 px), square corners, 1 px lines, medium-weight numbers and coloured text.

| Overlay | Width | What changes |
|---|---|---|
| Lap timing | 500 | Sector times as coloured text, without filled blocks |
| Delta | 280 | Plate, one large number, the sector under it |
| Input trace | 552 | A 3 px red top edge instead of a header, square bars |
| Radar | 240 | Darker disc, square cars. The dark screen edge is unchanged |
| Conditions | 330 | Plate, VSC line, forecast, laps left on tyres and fuel |
| Damage page | 330 | Plate, DRS and ERS at its right, the same car drawn square |
| Sector box | 400 | The place on the plate, slanted sector bars |
| ERS plan | 280 | Plate. The mode letters stay filled, since their fill is the information |

### What goes away

- The tower's column names and legend, its battery percentage, and the fastest lap's **time**. The holder's code is
  purple while they are on the tower.
- The filled and outlined blocks behind sector times on the lap timing overlay. Colour alone now tells a best sector from a
  slower one there; lap times and gaps keep their sign or the word BEST.
- The TRACK DATA and SETUPS captions of the hub's top row, and its dropdown.
- The fonts Chakra Petch and the separate overlay styles. IBM Plex Sans stays only for signs the other fonts lack (▲).

## My calls, to check

1. **The list shows tracks of both F1 25 and F1 26,** as the dropdown does today. When both are there, each row names its
   game. The mockup's heading "TRACKS · F1 26" becomes "TRACKS".
2. **"Measured" counts what the DATA GUIDE page counts,** race strategy and energy together, so the total will be higher
   than the mockup's 7.
3. **Track rows get their "2/7" one after another in the background,** after the open track is finished, and not while a
   recording runs. Until then a row shows only its sessions.
4. **Up to 21 cars each way,** not the 19 of the mockup: F1 26 has a 22-car grid.
5. **A track without a map** (one the app has no outline for) shows its name and nothing where the picture goes.
6. **An overlay's place:** a tower that gets longer grows downwards and is pushed up only when it would leave the screen.
   Overlays placed by hand keep their top left corner, so the narrower ones may need a nudge.

## Left to the builder

Spacing inside a row, how the background work is queued, how views are split into files, and the Ukrainian wording
(following the words the app already uses).

## Afterwards

The F1 Telemetry design system describes the older look. Once this is built it is updated from the finished app: shades,
type, corners, the overlays, the hub's parts and the two accents of the series.
