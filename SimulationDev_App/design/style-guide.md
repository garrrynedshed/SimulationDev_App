# Style guide

Draft. Holds only what real screens use. First used in `R1-line-workspace`.

## Color

| Use | Value |
|---|---|
| Text, secondary text | `#1b252c`, `#4f5d66` |
| Window, panel, field | `#e9edef`, `#f7f9f9`, `#ffffff` |
| Dividers, control borders | `#b9c3c9`, `#75838c` |
| Main action, selection, focus | `#0b5a86`, hover `#08435f`, light `#e2eff6` |
| Limiting station, out of date | `#f5b83d`, border `#8a5a00`, light `#fff5dc` |
| Error | `#a3261c`, light `#fdeeec` |
| Simulated results | `#4b3f8f`, light `#f3f1fb` |

Color never carries meaning alone. Errors have "!" and text, the limiting station says "Limits the line", and old results say "Out of date".

## Simulated data

Headline results sit on the simulated background. Result figures and result tables carry a "Simulated" tag. Do not use this purple for live or historical data.

## Station time

| State | Fill |
|---|---|
| Working | Solid green `#2b7567` |
| Broken down | Red `#a3261c`, vertical stripes |
| Changeover | Blue `#356db0`, horizontal stripes |
| Waiting for parts | White |
| Blocked, next buffer full | Gray `#59666e`, diagonal stripes |

Always in this order, with the figures available in a table.

## Type

- Headings and key figures: Bahnschrift, semibold. 23 to 25 px for the answer, 16 px for sections and station names.
- Everything else: Segoe UI, 14 px. 12 px for secondary labels, never smaller.
- Numbers in tables are right aligned with equal-width digits.

## Components

- One filled main button per screen state. Other buttons are outlined.
- Every number has its unit, beside it or in the column heading.
- Every simulated average has its range, written "54.3 to 55.1".
- Error messages name the item, then say what to enter.
- Keyboard focus is a 3 px outline.
- Stations have solid borders. Buffers have dashed borders.

## Modeling canvas

First used in `R5-modeling-canvas`.

- Every element shows its type, name and main value in words. Symbols are our own 20 px line drawings, used only in the toolbox, next to the name.
- Create and Dispose have round corners. Conveyors have rollers at both ends. Shared elements (Resource, Forklift) have double borders and no connection point.
- Unfinished elements say "! To finish" on dark `#1b252c`. Red is only for wrong values, code mistakes and failed runs.
- The limiting element says "Limits output".
- Python code: Cascadia Mono or Consolas, 14 px, with line numbers.
- In mockups, controls that will not be in the product have a thick dashed black border and say "Mockup".

## Workspaces and animation

First used in `R8-animation`.

- Simulation has a light frame and header (`#8d9aa2`, `#cfd8dd`). Animation has a dark one (`#26343c`, white text). Tools stay inside their frame, and each workspace has its own main button.
- A machine in the animation shows its state as a pattern (see Station time), a symbol and a word:

| State | Symbol |
|---|---|
| Working | Filled circle |
| Waiting | Empty circle |
| Blocked | Filled square with a white bar |
| Down | Cross |
| Changeover | Two opposite arrows |

- Machine and part pictures are gray or natural colors, so that state colors stand out.
- Numbers in the animation are tagged "Simulated, repeat 1 only". Averages are tagged with the number of repeats.
- A selected element has a thick blue outline in both workspaces. A selected conveyor has a dashed blue line along the belt.
- Text in the animation is at least 12 px at any zoom.
