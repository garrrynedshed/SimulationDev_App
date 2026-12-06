# R8 · Animation object picker study

Draft for customer review. Open `mockup.html` locally. The three prototypes share one file, each with independent session state. Reload to start again.

## Decision

Recommend the **grouped toolbox** for a process engineer who already builds models with process blocks. Its labeled rows show both Scene artwork and Entity pictures before the engineer chooses an item. This matters because the choice changes which model objects can be targets.

| Picker | Best fit | Cost in a split workspace |
|---|---|---|
| Grouped toolbox | Learning the library and switching frequently between scene and entity pictures | The rows take vertical space beneath a narrow floor plan. |
| Picture shelf | Comparing artwork by silhouette | Larger previews occupy space and only the selected group is visible. |
| Quick insert | Repeated insertion when the engineer remembers a name | Opening or searching adds a step. In a narrow pane, search results expand above the plan. |

## Review task

1. Enable **Mockup · Narrow split** and choose Carton from Entity pictures.
2. Choose Incoming parts as the source. Click the floor to place the starting picture. With a keyboard, activate **Position on floor**, use arrows, then press Enter.
3. As a drag alternative, drop Carton directly from the library. Choose the source and activate **Place here** to use the drop location.
4. Choose Press and Inspect as the start and end. Optionally select **Add bend** and position it on the floor. Activate **Bind path** and check the direction in the receipt.
5. Repeat with Storage rack under Scene artwork. Its target is a named station. Changing prototypes preserves each trial until reload.

## States and implementation

- **Empty** shows the existing station anchors and the instruction to pick a picture. A production model with no eligible target should name the missing station or part source and direct the engineer to add it in Simulation.
- **Editing** keeps a drop location pending until a compatible target is chosen. Esc cancels pending placement or bend positioning. Keep pointer, keyboard and drop input on the same placement command.
- **Finished** shows the chosen picture, target name, path geometry and ordered station names. The gallery holds one placed picture and one path per trial. A subsequent placement replaces the trial.
- **Error** identifies a missing target or a path returning to its starting station. The current input stays available for correction.
- **Running** belongs to playback in the existing R8 design. Production should render each entity using its source picture and recorded travel interval. A fixed scene picture stays at its layout coordinates. Pause and rewind must restore each part by identity, including overlapping trips. Playback is outside this picker trial.
- Persist artwork identity, target ID, layout coordinates, directed station IDs and ordered path points in animation layout data. Resolve names for display. Convert pointer coordinates through the current zoom and pan transform. Retain the target and keyboard focus when the palette moves below the plan.

## Assumptions and feedback

The sample has two part sources and three station anchors. The study uses one optional bend and a starting picture for the source. The narrow-split control demonstrates a layout preset. Production divider behavior belongs to the wider R8 workspace design.

Ask the customer which picker makes it easiest to find a picture and identify what it will attach to while the Animation pane is narrow.

## Verification

Opened the local file in Chrome with network access disabled. Completed the Carton task with click, keyboard and browser drag/drop for every picker, including a bend and correction of identical endpoints. Checked rack-to-station placement, Escape, empty search results and horizontal overflow at viewport widths of 390, 800 and 1280 px. Inspected screenshots of the three finished narrow layouts. This review covers the HTML prototypes. Published Windows playback, save/reopen and rewind remain production acceptance work.
