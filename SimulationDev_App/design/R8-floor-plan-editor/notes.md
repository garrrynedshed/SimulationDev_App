# Floor Plan editor design handoff

## Recommendation

Give modelers a Floor Plan editing mode inside the Animation workspace. Keep the drawing tools at left, the plan in the center, and selection, calibration or playback controls at right. The modeler can start with a blank grid or trace a PNG or JPEG. The format serves a production line and the ED case without changing the Simulation workspace.

- A **drawing** is a wall, opening, named area or background picture. These describe the physical layout.
- A **linked element** is a visual anchor for a stable simulation element ID. Show its name, type, and placement status. A resource pool gets a single shared anchor in the first slice. Draw its rooms independently. A pool-level trace cannot identify which room served a patient.
- A **visual route** is editable geometry for an existing travel element. Show its model endpoints and travel identity before the user starts placing waypoints. Openings guide drawing and do not change route connectivity or transport rules.

The ED walkthrough uses the supplied image and sample anchor names from the triage model. Waiting, X-ray, urgent care, and the ambulance bay can also be traced as visual areas even where a linked simulation block does not exist. Use the production example for a pre-populated plan with an opening and a route.

## Workflow and screen states

| State | What the modeler sees and does |
| --- | --- |
| Blank | Open Animation and choose Edit plan. Start blank or import a PNG or JPEG. The drawing grid remains available without an image or model elements. Show “Scale not set” until calibration. |
| Calibration | Type a known length in meters and place two reference points. Show the set scale with units. If the modeler lacks a known length, leave the plan uncalibrated and allow tracing, linking and playback. Opacity lets them see the grid and the reference together. |
| Geometry | Draw an area by clicking two opposite corners, a wall from endpoint to endpoint, or an opening on a wall. Name the area in the inspector. An opening uses its host wall and a fractional position, so deleting the wall also removes its openings. Undo restores the group. |
| Placement | Pick an existing model element, then click its position. A second placement moves its anchor. Use “Not placed” and “Placed” text with the blue anchor. Drawing a room alone does not place its model block. |
| Route edit | In the app, pick an existing Travel element whose source and destination have anchors. Place intermediate points and finish at its destination. Preview the visual path. The mockup lets the modeler choose two placed pins and animates a sample path between them without claiming it is a simulation connection. |
| Playback ready | Show trace identity, replication and elapsed simulated time. Play, pause, step and scrub recorded events. Keep the workspace docked or detached as in R8. With geometry but no trace, label path preview “Sample” or ask the user to run a simulation for recorded playback. |
| Running | Keep layout and playback in the same project. Grey out drawing tools while playing. Mark events from older model revisions as out of date. Positions may interpolate only between recorded travel start and end. Maintain visible waits when the trace says the entity is waiting. |
| Finished | Keep the plan at the last event. Replay and step remain available. Publish a new trace only after a completed run or label partial playback by the last available event time. |
| Error | Explain which imported image, calibration measurement, anchor, or route failed and how to fix it. Missing anchors disable route playback. Drawing with no scale is allowed. Show missing bindings explicitly and offer rebind or remove. Keep the rest of the plan available. |

Use Tab to navigate controls. On the canvas, arrow keys move the point cursor, Enter commits a point, and Escape cancels the current tool in the draft. In native WPF also support Ctrl+Z and Ctrl+Y, a selection list for keyboard and screen-reader access, and stable focus after operations. Disabled controls need a nearby reason when the next action depends on them.

## Data and behavior for implementation

- Keep existing `workspace2d` version 1 layouts readable. Preserve normalized positions, embedded images, element IDs and the existing one-path-per-`TravelId` mapping. Add optional geometry, opacity and scale fields or migrate explicitly if the reader cannot preserve them. Store drawing coordinates in normalized plan space. Derive dimensions from calibration when available. Keep image aspect ratio and world positions stable across resize and zoom.
- Use stable drawing IDs and selected model element IDs. Renaming a model element updates the displayed name while preserving the anchor. On deletion, the app identifies the unresolved anchor and path and keeps any surviving geometry. Duplicate names and missing IDs should be distinguishable. The mockup has a fixed sample element list.
- Treat one undo entry as a complete action, including placing or deleting an opening, updating calibration, placing an anchor, and adding a route. Opacity movement should coalesce once on release. The sample stores plans in browser local storage. Production stores the layout in the model file and leaves the simulation graph and parameters alone.
- Keep presentation bindings outside simulation runtime data. Drive playback clock and states from the actual trace, keyed by model and run revision and travel/entity identity. If a transition has no available geometry, omit motion or signal the discontinuity rather than drawing an inferred route. Model endpoints and trace event times determine movement and waits. Editing walls, rooms, scale and visual paths cannot change results.
- R8 retains its separate/docked layouts and its existing speed and performance acceptance checks. Start with a single 2D floor, rectangular named areas, straight walls, simple openings, optional scale and visual routes. Shape snapping and dimension readouts can be added after the draft is reviewed. CAD, multi-floor routing and per-room dispatch are outside this slice.

## Review checks

1. Choose **Blank plan**, draw two adjacent named areas, draw their shared wall, and insert an opening. Undo and redo the opening.
2. Place two model elements, choose **Visual route**, click the first blue anchor, add an optional waypoint, and click the second anchor. Preview the sample and use Play, Step or the time slider.
3. Choose **ED reference** and trace over the supplied drawing. Calibrate across two points using a known measurement, or leave the image uncalibrated. Check that a decorative area and a model anchor are visually distinct.
4. Save and reopen the demo. Verify the layout geometry, bindings and scale are restored. In native acceptance, additionally rename and remove a simulation element to check binding behavior, compare repeated model results before and after layout edits, and check trace-driven movement in both docked and detached playback.

## Decision for review

Confirm whether the first release should let a modeler assign one shared simulation resource pool to multiple rooms as an annotation, while playbacks still use one logical anchor. The current draft uses one anchor per model element and independently drawn rooms. The binding, layout-schema migration and trace revisions need programmer feasibility validation.
