# R1 line workspace: design notes

**Status**: draft, not yet approved by the customer (2026-12-06). Open `mockup.html` in a browser on a screen at least 1280 px wide.

## User

Confirmed by the customer (passed on by the project manager, 2026-12-06): process engineers build the models, in a desktop application.

Their question: which station limits my line, and what would I gain by improving it?

## Task

1. **Build**: add stations and buffers in line order, then enter their values in the right panel.
2. **Check**: problems appear as the user types. Each names the station and says what to enter. "Go to" selects the station and puts the cursor in the field.
3. **Run**: one button. Progress counts repeats.
4. **Result**: the limiting station, line output with its range, and the best tested gain with its range. The reasons are in "Result details".

## Window

| Area | Content |
|---|---|
| Toolbar | Add station, Add buffer, Remove, Undo remove, Run settings, Run simulation |
| Answer (top) | The key question and its answer, or what stops it being answered |
| Production line | Stations and buffers in order. Scrolls sideways when the line is long |
| Lower area | Inputs (all values in one table) or Result details |
| Right panel | Values of the selected station, buffer or run settings |
| Status bar | Line size, model state, run settings |

## States

| State | What the user sees |
|---|---|
| Empty | "Add the stations on your line to find out", and an "Add first station" button |
| Model error | Number of problems, up to three listed with "Go to" buttons. The station is marked "! Needs fixing", in the line and in the table |
| Ready | "Run the simulation to find out" |
| Running | Progress by repeat, inputs locked, Run becomes Stop |
| Stopped | Says nothing from this run was kept. Earlier results stay |
| Finished | The answer, "Limits the line" on the station, Result details open |
| Out of date | Any change to a value marks results out of date and removes them from the line drawing. Putting the value back makes them current again |
| Run failed | Not in the mockup. Use the error style: say that the run failed and at which repeat, keep the model and earlier results, offer "Run again" |
| No clear bottleneck | Not in the mockup. If two stations' gains overlap, say "Weld and Paint both limit the line". Do not name one |

## Behavior for the programmer

- "Add" inserts after the selected item, or at the end if nothing is selected. A new item starts blank, with no default values that could be mistaken for real ones.
- "Add buffer" needs a station on both sides and no buffer already there. Stations may be joined without a buffer.
- "Run simulation" stays enabled when there are problems, and goes to the first one.
- Numbers must be above 0, except warm-up, which may be 0. Parts, capacity and repeats are whole numbers. At least 2 repeats.
- Use the Windows regional number format. The mockup accepts a decimal point only.
- Keyboard: everything can be reached with Tab. Delete removes the selected item. In the product, F5 runs and Ctrl+Z undoes any edit. The mockup only undoes the last removal.
- "Best gain tested" is the largest of three tests at the limiting station: changeover half as long, repair half as long, cycle time 10% shorter. Leave out a test that does not apply.
- The 10% cycle time test also runs for every station. It is the evidence for which station limits the line. The busiest station is not a safe guide: here Paint works 82% of the time and Weld 76%.
- Each repeat of a test uses the same random seeds as the unchanged line, so the gain's range comes from paired differences.
- For this line the tests add 7 cases of 20 repeats to the basic run. Progress in the product must cover all of them.

## Sample data

Invented inputs, not from a real plant. The mockup does not simulate. It holds stored results for these inputs only and shows none for an edited line.

| Station | Cycle time, s | Breaks down every, min | Repair, min | Changeover |
|---|---|---|---|---|
| Cut | 45 | 240 | 8 | None |
| Drill | 48 | 300 | 10 | None |
| Weld | 50 | 120 | 12 | 15 min every 100 parts |
| Paint | 54 | 400 | 10 | None |
| Pack | 40 | 200 | 5 | None |

Four buffers of 10 parts. 20 repeats of 80 h after 8 h warm-up, starting empty.

The results came from a throwaway script run on these inputs, which is not part of the project. Rules used:

- Cycle and changeover times are fixed. Time between breakdowns and repair time vary randomly (exponential).
- Breakdown time counts only while the station is working. The interrupted part is finished after the repair.
- Changeovers start as soon as the previous part leaves.
- The first station always has parts. The last is never blocked.
- A finished part stays on its station while the next buffer is full.

Checks on the script:

| Check | Expected | Script |
|---|---|---|
| No breakdowns or changeovers, limited by Paint (3600 / 54) | 66.67 parts/h | 66.68 |
| Weld alone (3600 / (50 x 1.1 + 9)) | 56.25 parts/h | 56.17 (95% range 56.05 to 56.28) |

The full line has no independent check. Its 54.7 parts/h is below Weld's limit of 56.25, as expected with small buffers. Replace these figures with the product engine's when it exists.

The 10% shorter cycle time gains only 2.2 parts/h because the buffers are small. A 10-part buffer feeds Paint for about 9 min, and the changeover lasts 15 min.

## Assumptions not confirmed by the customer

- One product type and one straight line, with a changeover after a fixed number of parts.
- Output is shown in parts per hour of production time, with no shift calendar.
- The three tested improvements are the useful ones.
- "Line simulator" is a working title.
