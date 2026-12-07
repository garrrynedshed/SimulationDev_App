# Floor plan shape editing and snapping

## Interaction design

Keep drawing and editing in the same Floor Plan editor. Choose a shape from **Plan objects** and highlight it on the drawing. Show the shape name, its editable coordinates, and the operation that will apply them. Allow selection from the canvas where hit testing can distinguish a wall, opening and overlapping area. Keep the object list as the disambiguation and keyboard path.

| Shape | Edit after placement | What stays attached |
| --- | --- | --- |
| Area | **Move** preserves width and height. Editing its two corners can resize it. Show the proposed outline until committed. | Keep the same area ID and name. Only the selected area moves. |
| Wall | Edit either endpoint or both. Keep endpoint order visible in the inspector. | An existing opening keeps its fractional offset along that same wall ID. Reversing the endpoints intentionally changes which physical end the offset is measured from. |
| Opening | Edit the position along its host wall or move it along the wall. A new opening can be placed on a nearby wall. | Keep the host wall on an ordinary edit. Reattachment is a separate operation if supported. Do not project an opening past the strict interior of a wall. |

Use X/Y percentages along the plan axes for precise entry, with the origin at the top-left of the drawing. Percentage coordinates are valid without calibration. Show physical dimensions only when the layout has a known scale. Restore the committed values when an edit is canceled or rejected. Commit the complete action as a single undo entry. Reject zero-sized, out-of-bounds, and invalid wall/opening geometry without moving other shapes.

## Automatic snapping

Use a clearly labeled toggle with a visible grid when enabled. The proposed default interval is 2% of each plan axis. Report the applied coordinates and use a visible marker at the resolved point. In a calibrated plan, the grid still uses plan coordinates, so the vertical and horizontal steps may represent different lengths in meters.

Apply nearby vertex snapping first, then round to the grid when there is no nearby eligible vertex. Measure “nearby” in display pixels. Exclude the edited geometry's own handles from the candidate set so a small move can succeed. For drawing a wall or area, preview the resolved point before placement. For moving an area, snap its reference corner and use the same translation for the other corner. For numeric endpoint editing, apply the same rules and show resolved values on commit. An opening projects onto its host wall independently of the grid and should show that host and its offset. Distance calibration should use explicitly picked points or show that snap is active before accepting the reference.

With snap off, the entered numeric coordinates should be applied exactly within the persisted precision. Pointer placement should use the pointer's projection to plan space, except for geometry constraints such as an opening's wall. An optional temporary bypass can follow later if the toggle covers the immediate workflow. Persist the chosen snap setting with the layout so reopening does not silently change how editing behaves.

## Relationship to study alternatives

The drawing and the layout study have separate purposes. A drawing edit may create a better candidate footprint. The user explicitly brings the edited area into a study and marks which department may use it. The protected baseline and its original footprints remain reference data. If adding a footprint changes the study revision, show which suggestions were produced under a prior search domain. Recalculate comparable scores from the same flow matrix and distance transform.

Moving a wall or area does not move the underlying simulation element, change a Travel duration, or clear a recorded trace. An edit to the shared image, aspect or calibration can invalidate the study overlay or score. Give the modeler a clear way to refresh the comparison without rewriting original assignments.

## Native review checklist

1. Draw a clean area in an isolated part of the plan. With 2% snap enabled and no nearby unrelated vertex, enter X = 11.4% and Y = 29.1% for one corner and expect the resolved point at X = 12%, Y = 30%. The selected area remains highlighted and the inspector reports the applied values. Repeat with snap off and expect the entered values.
2. Move the area and confirm width and height do not change. Edit its second corner to resize it without creating a duplicate. Undo and redo each action as one change.
3. Place an opening 25% along a wall. Move a wall endpoint. Check the opening is still 25% along the same wall, and confirm unrelated shapes and placed model anchors did not move. Save and reopen, then verify geometry and snap state.
4. Compare the ED baseline with an approved manual option, a solver suggestion and a pinned or edited-footprint option. Check that scores use the same flows and distance basis. Save and reopen the study and inspect the named options.
5. Run the same model before and after drawing and comparison. Confirm the model parameters and repeat results are independent of the layout-only changes.

This is the design and review checklist. The native build review should identify which of these interactions it demonstrates and which remain follow-on refinements.

## Native controls reviewed in source

- **Grid snap (2%)** and **Geometry snap** are independent and saved with the animation layout. Grid mode draws the full plan-axis grid. Geometry mode resolves another shape's vertex first and then a wall projection. The grid applies if geometry does not provide a target. Calibration clicks bypass both modes.
- Choose the shape under **Plan objects**. The canvas shows selection handles, and the inspector shows percentage coordinates. **Apply coordinates** updates one or both endpoints. **Move shape** keeps an area's or wall's dimensions and uses the first endpoint as the reference. These handles indicate the geometry being edited. The first slice uses the command and inspector for changes.
- Openings keep their existing host when using **Apply coordinates** or **Move shape**, with the point projected onto that wall. **Redraw** explicitly chooses a new wall. Moving or resizing a host wall preserves its openings' fractional positions.
