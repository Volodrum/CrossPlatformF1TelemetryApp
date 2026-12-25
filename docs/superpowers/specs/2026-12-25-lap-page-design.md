# Lap page: one stack of traces

Status: approved 2026-12-25. Nothing is built yet.

## Why

The lap page should answer one question fast: **where do I lose time against another lap, and why?**

Today it takes scrolling and memory to answer it:

- At 1440×900 the first chart starts about halfway down the window. One and a half of the seven charts on the first tab fit.
- Each chart is 250 px high, but only 154 px of that is data. The rest is its title, legend and own x axis.
- The dashed comparison lap is drawn only for the first line of a chart, so throttle can be compared and braking can't.
- The "Gear / RPM" chart has no gear line, although gear is recorded.
- Nothing on the charts says which corner or sector you are looking at.
- The time-delta line is amber ("slower") even where you are ahead.

That the page is mainly for finding time between two laps is an assumption from the project, not something stated by the owner.

## Goals

1. At 1440×900, time delta, speed, throttle, brake, gear and steering are all visible without scrolling.
2. Every single-line row shows both laps, and both values at the cursor.
3. Corners and sectors are marked on the traces.
4. Going to the next or previous lap takes one key press and keeps the zoom.

## Not in this change

- Strategy, laps table, race plans, energy page, hub and overlays. Charts there must look and behave as they do now.
- New tyre colours. Front right stays amber for now. That needs one decision for the whole app.
- Comparing tyres, damage and the other multi-line rows. Eight lines in one row would be harder to read, so they show lap A only, as now.
- Official turn numbers. The app has no such data (see *Corners*).
- A track map beside the traces. It stays on its own tab.
- Changes to recordings or the database. Old recordings must work.

## What it looks like

```
[←] ‹ [A  L2 1:24.333 ▾] ›  1:24.333  ▲+0.334  (M)     [B  THIS SESSION #3 ▾] [L1 1:23.999 BEST ▾]
[DRIVING][TYRES][ENERGY][HEALTH][TRAJECTORY]   MONZA · RACE · #3  ⓘ            X AXIS [DISTANCE ▾]
             | S1 26.333 ▲+0.067   | S2 30.066 ▲+0.133     | S3 27.934 ▲+0.134 |
             |   C1-2    C3        |  C4-5     C6  C7      |   C8-10     C11   |
 Delta   s   | ~~~~ amber above 0, green below 0 ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~ | +0.142
 Speed  km/h | ━━━ lap A     ╍╍╍ lap B                                           | 214  B 221  −7
 Throttle %  |                                                                   | 0    B 35   −35
 Brake    %  |                                                                   | 92   B 40   +52
 Gear        |                                                                   | 4    B 5    −1
 Steering %  |                                                                   | −31  B −28  −3
             0        1000        2000        3000        4000        5000     m
```

The values in the sketch are examples.

### Header: two rows instead of four

- **Row 1:** back, previous lap, lap A picker, next lap, lap time, delta chip, compound badge, then the two lap B pickers. It replaces today's title row and compare bar.
- **Row 2:** chart tabs, the opened recording's track, session and number, the ⓘ help, and the x axis picker. The sample count moves into the ⓘ text.
- When the page is too narrow for row 1, the large lap time goes first (the picker shows it too), then the compound badge. It must fit at the 1100 px minimum window width.
- Controls on this page are 36 px high. Everywhere else stays at 44 px.

The recordings list is hidden while a lap is open, which gives the page 300 px more width. Going back to the lap list, or to STRATEGY or ENERGY, shows it again.

### The stack

| Part | Height | Scrolls |
|---|---|---|
| Sector band | 24 px | no |
| Corner labels | 18 px | no |
| Rows | see below | yes, when they don't fit |
| X axis | 28 px | no |

Each row has its name and unit on the left (92 px), the plot in the middle, and a value column on the right (about 132 px). There are no titles, legends or x axes inside rows. Rows sit 4 px apart.

All plots start and end at the same x on screen, and share one range: lap A's own start and end. Today each chart uses its own data's range, so the delta chart can be slightly out of line with the others.

**DRIVING** (today's DYNAMICS):

| Row | Height | Value axis | Lap B |
|---|---|---|---|
| Delta, s | 84 | fits data, always includes 0 | is the zero line |
| Speed, km/h | 170 | fits both laps | yes |
| Throttle, % | 56 | 0-100 | yes |
| Brake, % | 56 | 0-100 | yes |
| Gear | 56 | R, N, 1-8, stepped | yes |
| Steering, % | 64 | −100 to 100, minus is left | yes |
| RPM | 84 | fits both laps | yes |
| Lateral g | 84 | fits both laps | yes |
| Longitudinal g | 84 | fits both laps | yes |
| Race position | 56 | whole numbers, P1 at the top | no |

The first six add up to 506 px with gaps. About 529 px is free at 1440×900, so they fit. RPM and below are reached by scrolling.

**TYRES, ENERGY and HEALTH** keep the charts and order they have now, as 110 px rows in the same stack. Their value column lists each line's colour, name and value.

**TRAJECTORY** keeps its map and legend unchanged, under the new header.

### Reading values

- Lap A is solid in the row's colour; lap B is dashed grey. Lines are 2 px instead of 3, because the rows are lower.
- With the pointer on any row, a cursor line crosses all rows and the axis shows the distance or time there.
- The value column then shows lap A, lap B and the difference. Differences are neutral white: more speed or brake is neither good nor bad by itself. Only time delta uses green and amber.
- With no pointer on the charts, the value column shows what the lines are ("A L2", "B L1", or the coloured names).
- Lap B's value is read at the same place on the track, in both x axis modes.

### Time delta

Above 0 means behind, as now. Above 0 the line is amber with a light amber fill; below 0 it is green with a light green fill. The words "behind" and "ahead" sit inside the row at top and bottom, so colour is never the only cue. With no comparison lap, the row is left out.

### Sectors

- The band's three blocks sit above the stretch of track they describe, and hold the sector time and delta chip that have their own panel today.
- Boundaries come from lap A's sector times, so old recordings work. On the distance axis, each boundary sits where lap A was at that time. A thin line runs down through all rows at each boundary.
- When zoomed in, blocks shrink with the traces. A block too narrow for its text drops the delta, then the time.
- If a lap has no sector times (one still being driven), the band shows what exists and draws no line for the rest.

### Corners

The game doesn't send corner positions, so the app finds them:

- A corner is a stretch where the car keeps turning one way, judged by lateral g. A change of direction starts a new corner, so a chicane counts as two.
- Starting values to tune on real laps: at least 1.0 g after 0.3 s smoothing, at least 20 m long, and same-direction stretches less than 30 m apart joined.
- They are found once per recording, on its fastest valid lap, or on lap A if there is none. Stepping through laps therefore never renumbers them.
- They are stored as distances. On the lap time axis, each sits at the time lap A reached that distance.
- They are labelled C1, C2, C3… and not T1, T2, T3…, because the count can differ from the official one. The ⓘ says so.
- Each corner is a faint grey band behind all rows. Labels that would touch are joined ("C1-2").
- If none are found, the label row is left out and everything else works.

### Moving between laps

- **← and →** open the previous and next lap in the list, as do the ‹ and › buttons. At the first and last lap, nothing happens.
- **1 to 5** pick the chart tab, because the arrows no longer move along the tab strip.
- **Esc** still goes back.
- Keys work while focus is on the lap page, which takes focus when a lap opens. They do nothing while a drop-down is open.
- Lap B stays put while stepping. When lap A *is* lap B, the page shows no comparison for that lap and brings it back on the next one.
- If a session's best lap is opened first, there is nothing to compare it with. Stepping away then compares with that best lap, unless "no comparison" was picked by hand.

### Zoom

Ctrl + wheel, dragging and scrolling work as now. Two things change:

- **Changing lap A or lap B keeps the zoom**, so you can hold one corner and step through laps. Today it resets. On the distance axis that is exactly the same stretch of track; on the lap time axis it is the same seconds, so the stretch shifts slightly between laps.
- **Double-click shows the whole lap.** Opening a lap from the list or changing the x axis also does.

### X axis

Distance becomes the default instead of lap time, because a corner then stays in the same place for every lap. Lap time remains in the picker.

## Approaches

**1. Compact rows from the existing chart control (chosen).** Each row is the current chart in a new compact style, inside the shared layout. The shared zoom and cursor already exist and stay in use. Cost: the sector band, corner labels and x axis are small new controls that must line up with the plots.

**2. One large chart with stacked panels.** Alignment comes for free. But zoom, wheel handling, cursor and value readout would be rewritten, and scrolling a tall chart inside the page is awkward.

**3. A custom-drawn control.** Full freedom over looks and speed. But axes, ticks, zoom and pan would all be new code to write and maintain.

The first is chosen because it reuses working behaviour and leaves the race plan and energy charts alone.

## Build notes

- The compact style is opt-in. Race plans use the same chart control and shared zoom, and must not change.
- Rows get their x range from outside, not from their own data.
- Moving the cursor must not rebuild charts. Values update as text beside the plots.
- Corner finding and splitting the delta at zero are plain calculations and belong in `F1Telemetry.Core`: the test project doesn't reference the app project.
- Main places touched: `LapDetailView`, `LapDetailViewModel`, `ChartModel.cs` (the chart list), `TelemetryPlot`, `ChartSync`, and `MainWindow` (recordings list, keys).
- `CompareBar` is used only on this page. Restyle or remove it.
- Every new text needs a Ukrainian translation in `uk.session.json`.
- README: update *Design system* (charts, control height on this page) and the lap chart notes under *Changed*, which describe today's x axis default and zoom reset.
- **Before building:** the project pins the .NET 10 SDK, and this PC has only SDK 11.0.101. Install .NET 10 first.

## Done when

1. A 1440×900 screenshot shows the six main rows, sector band, corner labels and x axis with no scrolling.
2. At 1100×700 nothing overlaps or is cut off, in English and Ukrainian, and the band and axis stay visible while rows scroll.
3. The cursor line is at the same x in every row, in both x axis modes, zoomed and not.
4. On the distance axis, stepping through laps with → while zoomed keeps the same stretch of track in view.
5. Automated tests cover:
   - corner finding: a straight, one corner, a chicane, a short bump that is not a corner, and a lap with no g data;
   - splitting the delta at zero;
   - which lap is compared while stepping, including onto lap B and off a best lap.
6. On a real Monza lap, the corners found match both chicanes, Curva Grande, both Lesmos, Ascari and Parabolica.
7. Laps with no comparison, no sector times, or still being recorded open without errors.
8. Race plan and energy charts look the same as before in the screenshots.

Point 6 needs a real recording: the simulator's laps can't show that the thresholds suit real driving.

## Decided here, open to change

- Distance as the default x axis.
- Keeping the zoom between laps.
- Keys 1 to 5 for chart tabs.
- The tab name DRIVING instead of DYNAMICS.
- Steering and race position drawn in white instead of purple, since purple means session best.
- RPM and g-forces below the first screen.
