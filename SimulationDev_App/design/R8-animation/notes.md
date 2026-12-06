# R8 animation workspace: design notes

**Status**: draft, not yet approved by the customer (2026-12-06). Open `mockup.html` in a browser, as large as possible (at least 1280 x 720), and follow the black strip at the top.

Replaces the "Watch" button in `R5-modeling-canvas`. The Simulation half is shortened here. Building, values, results and Python stay as in that draft.

## User and task

The process engineer who built the model, and the colleagues they show it to.

1. **Lay out**: choose a floor plan, place each element, draw the conveyor, choose pictures, add labels, counters and charts.
2. **Play**: play, pause, step, speed, or drag the time slider.
3. **Check** in Split: select a station in one half and find it in the other.
4. **Present** without editing tools.

## Two workspaces

| | Simulation (light frame) | Animation (dark frame) |
|---|---|---|
| Holds | Toolbox, model, values, run, results | Floor plan, pictures, paths, playback |
| Main button | Run simulation | Play |
| Numbers | Averages over all repeats, with ranges | One repeat, at one moment |
| Undo | Model only | Picture only |

- Every tool sits inside the frame of its workspace. Only the menu and the view switch are shared.
- Split starts with the animation at the bottom, because lines are usually wide. The divider moves from 25% to 75%, also with arrow keys. The product should remember the side, and the divider position for side by side and for one above the other.
- In Split, toolbox and values are hidden until asked for.
- When the animation is narrow but tall, as on the right at 1280 px, Lay out shows the picture at full width with the list and settings under it.
- While both are visible, the model shows the same moment as the animation. In Simulation alone it shows the averages.
- Choosing a view brings a separate animation window back. Closing that window pauses playback and shows Simulation. A run for results continues.

## Moving the animation

Added after the customer asked (2026-12-06): "can the animation window be dragable to the right side of the screen".

| The user drags the Animation title bar | What happens |
|---|---|
| To the right, left, top or bottom of the main window | A blue preview shows the place and size. Letting go puts it there, in Split |
| To the middle, or less than 40 px | It stays where it is |
| More than 24 px outside the main window | It opens in its own window at that spot |
| From its own window to an edge of the main window (within 30 px) | The same preview. Letting go puts it back inside |

- A side counts up to 24 px outside the window, so a fast drag to the edge of the screen does not open a separate window by mistake.
- Docked, a side counts within 30% of that edge, and the nearest edge wins.
- A label at the pointer always says what letting go will do. Esc cancels.
- Dragging from the full Animation view also works and switches to Split.
- Without dragging: the Left, Right, Top and Bottom buttons in Split, and "Open in own window".
- Moving never pauses playback or a run.
- In the mockup, "outside the main window" is the black strip at the top, or outside the browser page.

## Rules that keep the animation honest

- Parts, queues and states come only from the simulation. Nothing in the Animation workspace can change the model.
- **Conveyors and routes take time.** The part moves along the drawn path in the model's time, however long the path is drawn.
- **Other connections take no time in the model.** The part is at its new place at once, with a trail that fades in 0.6 s. When paused, every part is where the simulation has it. If moving takes time in the plant, add a Conveyor or Route.
- Decide, Assign and Record take no space, so placing them is optional.
- If an element that can hold parts is not placed, playback still works and says what is not shown.
- "Picture" adds something that stands still. Moving people and forklifts come from Resource and Forklift elements. The sample model has none, so the mockup does not show them moving.

## States

| State | What the user sees |
|---|---|
| No animation | "Choose floor plan" or "Start without one" |
| Not placed yet | A list in Lay out, and the number beside the view switch |
| Drawing a path | Instruction, Done, Cancel. Lines snap to straight |
| Playing, paused | Clock, what the selected element is doing and why, and the last event |
| Step | Goes to the next event and says what happened |
| End of repeat | Pauses. Play starts again from the beginning |
| Model changed or unfinished | "Cannot play yet", with what to finish. The picture is kept |
| Element deleted from the model | Not in the mockup. Its picture goes too, and returns if the deletion is undone |
| Results out of date | Not in the mockup. Presentation must not show an old answer as current |
| Model locked up | See below |

Each machine shows its state as a word, a symbol and a pattern: Working, Waiting, Blocked, Down, Changeover.

## Locked-up model (deadlock)

Shown in the answer area of Simulation. Both halves number the waiting elements.

1. Title: "X and Y are waiting for each other". With more than three, "5 elements are waiting for each other".
2. One line per element: what it holds and what it waits for.
3. One fix, with a button that adds the element and leaves its size for the user to enter.
4. Time and repeat. No results are kept.

| Cause | Suggested fix |
|---|---|
| Rework goes straight back to a busy station | Add a Buffer for failed parts |
| Rework goes into a full buffer | Let it hold more parts, or give rework its own Buffer |
| The only forklift is loaded and cannot unload, because the place it goes to needs that forklift | Add a Buffer where it picks up, or add a forklift |
| Anything else | Name the elements only. Do not guess |

A buffer makes a lock-up less likely, not impossible, so the text says to run again and enlarge it if needed.

The engine gives the time and which element waits for which. "12 of 12 parts" comes from the model. **Also needed from the engine**: which Decide, and which exit, sent the waiting part.

## For the programmer

- Proposed: Play simulates one repeat and records its events, with the same random numbers as repeat 1 of the results run. Going back uses the recording. Results and animation never share a running simulation, so closing one cannot affect the other.
- Moving between sides and windows must keep the same animation view, with its clock, selection and unfinished path. Test with two screens at different display scaling.
- The time slider needs each station's state history and quick access to any moment.
- The recording of a failed run must be kept up to the moment it stopped.
- The picture is saved in the model file, apart from the model, and refers to elements by an internal number, not by name. The floor plan image is copied into the file.
- Text on the picture stays at least 12 px when it is made smaller. Text inside the floor plan image does not.
- Keyboard: Tab to an element, arrows move it, Delete removes its picture, Ctrl+Z undoes, Space plays. "Draw it for me" draws a conveyor without a mouse; the product should run it from the element before to the element after.
- Not in the mockup: zoom, loading a real image, floor plan scale, aligning, curved belts, undo for typed label text, redo.

## Sample data

Invented, not from a real plant. Results are those stored in the canvas draft. The movement is one example hour, from 10 h 20 min, with stops and rejects at chosen times so that all five states appear. It uses the sample model's cycle times, conveyor and changeover rule.

| Time in the hour | What happens |
|---|---|
| 4:00 to 16:30 | Pack is down. Conveyor 1 fills |
| 11:10 to 16:50 | Weld is blocked |
| 26:58 to 41:58 | Weld changeover after part 600. Conveyor 1 empties, then Pack waits |
| 47:30 to 59:00 | Weld is down |

Checked at every second: no more than 12 parts on the conveyor, never closer than 0.5 m, and whenever the conveyor holds parts, those that left it equal finished plus rejected plus the part in Pack.

The lock-up is a drawn moment of a different model, where failed parts go back to Weld. It was not simulated, and its time is invented.

## Assumptions not confirmed by the customer

- Moves that take no time are shown as a short trail.
- Playback shows repeat 1, and can be started without running for results first.
- The Simulation model shows the same moment as the animation in Split.
- The presentation view shows the answer at the top.
