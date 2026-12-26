# The app in the GSL look, in its own colours

Status: approved 2026-12-25 (menu stays on the left).

## Why

Race Telemetry took on the GSL website's look. This app should read as the same family, while staying black, white and red.

## What changes

- **Fonts:** Oswald capitals for titles and main buttons, JetBrains Mono capitals for labels, tabs and the menu, JetBrains
  Mono for numbers, Manrope for sentences and the names of settings. The same in text drawn in code: charts, rulers, badges.
- **Page headers:** a big leaning title over faint diagonal lines, a hairline below. A leaning red plate over the title
  says what it is about: the session's type, or the hub's track.
- **Panels:** square, 1 px lines.
- **Buttons:** the main one red with its bottom-right corner cut, white under the pointer. The others a plain outline.
- **Selected things:** white text and a red bar (menu, tabs, switches between pages, picked cards).
- **Fluent's blue** (switches, check boxes) becomes the app's red.

## What stays

- Every colour token: surfaces, status, tyres, ERS modes. Red text is never small: `#E10600` on the panel is about 4:1, so
  red is for bars and fills and the words are white.
- Page layouts, 44 px targets (36 px on the lap page), all six lap traces visible at 1440×900.
- **The overlays over the game, pixel for pixel.** They are tuned for reading while driving.
- Translation keys: capitals are applied to the shown text, after translation.

## Approaches

1. **Fonts and colours of controls only.** Small, but the headers, plates and cut corners are what make it GSL.
2. **GSL's building blocks, left menu (chosen).** The lap page keeps its height.
3. **Option 2 with a top menu.** Closest match, but it needs a second bar of about 48 px on every page.

## Added later: charts, race plans, guide animations

- Charts have their title in Oswald capitals with the legend beside it, hairline axes and 2 px traces. The lap page's rows
  only get the thinner lines.
- Stints lean like the titles and are tinted in their compound's colour, in the ranked plans and under the charts.
- The guide's animations use leaning tiles, bars and plates with sharp corners. What they show and their timing are the same.

## Changed later: the overlays and the hub

The overlays were left as they were here. Since 2026-12-26 they share the pages' look, and the hub has a new layout: see
[2026-12-26-series-look-design.md](2026-12-26-series-look-design.md).
