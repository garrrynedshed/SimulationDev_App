# R5 and R6 modeling canvas: design notes

**Status**: draft, not yet approved by the customer (2026-12-06). Open `mockup.html` in a browser at least 1280 px wide and follow the black strip at the top.

**Replaced since**: the "Watch" button, by the Animation workspace in `design/R8-animation/`.

Builds on `R1-line-workspace`. Kept: the answer at the top, "Limits output", ranges, "out of date", and one Run button. Changed: the fixed line is now a free canvas with a toolbox, and the input table is gone.

## User and task

Process engineers (confirmed). Python is optional for them.

1. **Build**: drag elements in, connect them, enter values in the right panel.
2. **Check**: unfinished elements are marked "! To finish", with a "Go to" button.
3. **Run**: one button. "Watch" is separate and optional.
4. **Result**: what limits output, output with its range, best tested gain with its range.
5. **Program** (optional): add code to an element, or make a new element.

## Three kinds of element

| Kind | Elements | How they are used |
|---|---|---|
| In the flow | Create, Process, Decide, Batch, Separate, Assign, Record, Dispose, Queue, Station, Buffer, Conveyor, Route, custom elements | Connected |
| Added to a station | Breakdown, Changeover | Dropped onto the station, or ticked in its panel |
| Shared | Resource, Forklift | Not connected. A Process names its Resource, a Route names its Forklift |

Elements that look similar need clear rules. Proposed:

| Element | Rule |
|---|---|
| Station | One machine, one part at a time. Has no waiting space of its own, and stops when the next element is full |
| Process | Work by a shared resource, with a queue of unlimited size in front |
| Buffer | Physical space with a limit, first in first out |
| Queue | Waiting place with no limit and a choice of who goes first |
| Decide, Assign, Record | Take no time and hold no parts. A part waits in the element before them until the next one has space |

## States

| State | What the user sees |
|---|---|
| Empty | "Build your model to find out", and where to drop the first element |
| Unfinished | Number of items to finish, first two with "Go to". Not red, because every new model starts unfinished |
| Wrong value | Red field with what to enter |
| Ready, running, stopped | As in R1. The model is locked while running |
| Watching | One repeat, played slowly. Gives no results. The product needs a speed control and the simulated clock |
| Finished | The answer, the limiting element marked, station time bars, details in their own tab |
| Out of date | Any changed value, connection or code. Moving or renaming an element does not count |
| Code mistake | Element and line in the answer area, the element marked red, the line marked in the code. The model and earlier results are kept |
| Code off | Opened from another PC without allowing code. Can be read and edited, not run or watched |
| No station limits output | Not in the mockup. If arrivals are the limit, say "Arrivals limit output". If two elements tie, name both |

## Python

- Nothing about Python appears on the main path. It is under "Python (optional)" at the bottom of the right panel, and in My elements. The code tab appears only when code is opened.
- The code shown is a proposal for how it should read, not a final set of commands. The programmer decides.
- `Number(...)` in a custom element adds a field with a label and unit to the right panel, so colleagues can use the element without seeing code.
- Code written on a station must use the values in the right panel, as the sample does with `station.cycle_time * 1.2`. Fixed numbers in code would make the improvement tests wrong.
- Mistakes that stop the code being read at all should be reported before the run, in the same style.
- If code never ends, "Stop run" must still work.
- Not in the mockup: typing and saving code, suggestions while typing, undo in code.

## Warning for someone else's code

- Appears when opening a model, or adding a custom element, whose code was not written or allowed on this PC.
- "Open with code off" is the default button. Nothing in the file may run before the choice, including custom elements loading.
- Lists every place that has code. Shows no author name, because a file can claim any name.
- "Allow code" is remembered for that exact code. If the code changes outside this PC, ask again.
- A model carries a copy of its custom elements, so that it opens on another PC.

## Behavior for the programmer

- Drag from the dot on an element's right side to another element. A new connection from the same dot replaces the old one. Several elements may lead to one.
- Without a mouse: Enter on a toolbox item adds it, "Goes to" connects it, arrow keys move it, Delete removes it, Ctrl+Z undoes. In the product, F5 runs.
- New elements start with blank numbers.
- In the product, dropping an element onto a connection should insert it there. Zoom, multiple selection, copy and paste are also needed but not in the mockup.
- Dispose has "Count these parts as" output, scrap or neither. Output is the number the answer uses.
- Conveyors need both "Parts close up" and "The belt stops".
- "Best gain tested" follows the R1 rule. If ranges overlap, name all the changes that tie, as step 3 does.

## Sample data

Invented inputs, not from a real plant. The mockup neither simulates nor runs Python. It holds stored results for two models and shows none for anything else.

| Element | Values |
|---|---|
| Parts in | Always available |
| Weld | 50 s; breaks down every 120 min, repair 12 min; changeover 15 min every 100 parts |
| Conveyor 1 | 6 m, 0.2 m/s, holds 12, parts close up |
| Weld OK? | 96% Yes |
| Pack | 54 s; breaks down every 400 min, repair 10 min |
| Run | 20 repeats of 80 h after 8 h warm-up |

The model with Python adds 20% to Weld's cycle time for the first 10 parts after each changeover, and replaces "Weld OK?" with an inspection station (30 s, 4% fail).

Results came from a throwaway script with the same rules as in the R1 notes. Conveyor movement is simplified: 30 s to cross, and a waiting part closes up at once.

| Check | Expected | Script |
|---|---|---|
| No breakdowns, changeovers or rejects (3600 / 54) | 66.67 parts/h | 66.68 |
| Without Python, 20 runs of 4000 h | Just below Weld's limit, 54.00 | 53.50 (53.44 to 53.57) |
| With Python, 20 runs of 4000 h | Just below Weld's limit, 53.09 | 52.64 (52.58 to 52.70) |

Replace these figures with the product engine's when it exists.

## Assumptions not confirmed by the customer

- The rules for similar elements above.
- A model with its code off cannot run, because leaving the code out would give wrong answers.
- "Watch" and "Run simulation" are separate.
- The main question stays "What limits output?" for every model, not only lines.
- "Line simulator" and the ".model" file ending are placeholders.
