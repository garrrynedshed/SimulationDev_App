# R8 native floor plan editor

The customer requested implementation and an in-app test using the IISE emergency department layout. Implement the design slice in `design/R8-floor-plan-editor/notes.md` and its clickable mockup. Work in the existing WPF Animation workspace. Other sessions have working-tree changes, including ArenaComparison tests. Keep those changes intact and coordinate before editing files another agent owns.

## Scope

Enable blank plans and the existing PNG/JPEG background workflow. Add native drawing and editing of named rectangular areas, straight walls and openings attached to walls. Support scale calibration from two points, reference opacity, undo/redo and persistence. Integrate with existing model element placement, Travel path authoring and trace playback. Preserve the established docked and detached workspace behavior. Layout editing must remain presentation-only and must keep older saved layouts readable. Use existing primitives where possible. CAD, 3D, multiple floors and changes to simulation logic are outside this slice.

## Verification

Build a native application and verify the floor plan workflow with the supplied ED reference. The exact PNG is embedded in `project/case-study/iise-2026/ed-process-animation.html` and may be recovered from there if the original attachment is unavailable. Use `project/case-study/iise-2026/triage-year-5-2.model` as the unchanged simulation input. Test background, scale, an area, wall and opening, layout undo and redo, placed bindings and a save/reopen round trip. Compare simulation outputs before and after layout edits. Use actual existing Travel fixtures to check recorded movement where the ED model has no Travel block. Report any remaining limitations and the exact build and test commands. Own source and targeted test files. The PM will verify the native walkthrough and keep the case artifacts and project records.
