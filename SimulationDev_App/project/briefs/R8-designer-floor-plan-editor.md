# R8 floor plan editor design brief

The customer asked the designer to create an interface for drawing floor plans in the simulation software. The emergency department study supplies a practical example with an existing drawing, triage positions, waiting rooms, an X-ray room and an ambulance entrance.

## Existing requirement

R8 puts a 2D layout and playback workspace alongside the model. An engineer can import a background, place model elements, draw routes and use trace-driven playback. The two workspaces share the model file and can be shown separately or together. Layout edits do not change simulation logic or results.

## Design assignment

Design a Floor Plan editing mode within Animation. Show how a modeler starts from an empty plan or imports a reference image, calibrates scale, draws walls and openings, names areas, places existing model blocks and connects their visual routes, then switches to playback. Use the supplied ED plan as the walkthrough, and show how the same tools work for a production line. Make the difference between visual shapes and model-linked objects legible. Cover keyboard use, disabled controls, empty and error states, and persistence and undo behavior.

Provide a self-contained clickable mockup and developer handoff in `design/R8-floor-plan-editor/`. Demonstrate the main flow from creating a plan through placing a model element and previewing a route. Reuse the existing visual language. Note design assumptions and recommend a focused first release. Use the ED reference image at `C:/Users/gnach/AppData/Local/Temp/codex-clipboard-3b87ca45-b602-43f7-8379-fabeabeaf342.png` where useful.

## Proposed acceptance walkthrough

From a blank animation layout, draw and label two adjacent departments, place a door and connect existing model elements with a visual route. Then repeat with an imported reference and a calibrated distance. Save and reopen to confirm geometry, bindings and scale. Run the same model before and after editing and compare its outputs. Open playback in a separate window or docked pane and verify the route follows recorded simulation events.

The assignment is a design draft. Product implementation, CAD import and multi-floor editing are outside this assignment.
