# Layout alternatives design handoff

## Recommendation

Add a named alternatives list beside the existing Floor Plan and Layout study. Keep a protected baseline and a common study definition. A modeler duplicates the baseline to test an assignment or saves the solver result as a new candidate. The baseline outline and the comparison table make it possible to inspect what moved, why the score changed, and which checks passed.

The mockup embeds the ED floor plan and the Year 5 fixture from `project/case-study/iise-2026/layout-optimization/ed-year-5.layout-study.json`. The initial study has 17,224 directed patient trips over 20 pairs. The public entrance, triage suite, X-ray, resuscitation, ambulance approach and other protected areas stay fixed. The internal seating and pooled examination modules each have three pre-approved positions. The baseline is 456,234.16 trips × plan units. An east seating alternative with the baseline exam position scores 446,330.56, down 2.17%. The best of nine original assignments scores 430,938.60, down 5.54%, with seating northeast and examination southwest. Neither the fixture nor the drawing establishes meters or a corridor network.

## Modeler workflow

| State | Design behavior |
| --- | --- |
| Empty study | Start a study, attach a reference if useful, or load the ED example. Show which departments and directed flows are missing. Disable evaluation while there is nothing to compare. Adding departments and flow inputs is shown in the native input editor. |
| Baseline | Open the study with its original assignments intact. The baseline is read-only in the alternatives list. Choose **Duplicate baseline** and give the new option a unique name. |
| Manual alternative | Assign each movable department an approved footprint. Pin locations for this option and its solver suggestions. Protected locations are read-only everywhere. Turn on baseline outlines for a direct spatial comparison. |
| New footprint | Import a same-basis reference or trace a rectangle for the selected movable department. The draft treats this rectangle as an approved choice for the demo. Native follow-on should make approval explicit, show the enlarged candidate domain, and preserve the original fixture as an identifiable revision. |
| Invalid alternative | Flag overlap, insufficient dimensions or area, unapproved placement, or an out-of-bounds rectangle. Exclude invalid alternatives from scores and contributions. Allow editing or reverting the assignment without altering the baseline. |
| Search | Start from the chosen option and respect its pins. Show current search status, tested domain or node limit, and whether optimality was proved inside that domain. Cancel should leave the active and baseline assignments intact. The small demo search runs synchronously. |
| Suggested alternative | Name and save the suggestion separately. Compare it against baseline and manual choices with the same flows, objective, and scale. Use directed pair details to inspect what drove the change. |
| Uncalibrated | Use the plan's aspect ratio and 100 plan units across its width. Label the score as trips × plan units. Apply measured calibration once to the study and recalculate all rows together. |
| Saved and reopened | Restore the baseline, alternative IDs and names, assignments, pins, archive state and shared inputs. Archive instead of deleting for the ordinary workflow. Saved browser storage is only a mockup stand-in for a study file. |

## Native implementation and follow-on

The current first-slice source places **Layout study** inside Animation. It provides **Open study**, **New from areas**, **Edit inputs**, **Compare layouts**, **Cancel search**, and **Show current / Show proposed / Hide overlay**. The input editor can save an external version 1 `.layout-study.json`. It represents slots with plan-axis percentages, departments with `currentSlot`, `fixed`, `allowedSlots` and minimum sizes, and flow rows with `from`, `to` and `trips`. Units use supplied dimensions or plan aspect. The first slice evaluates a current assignment and a proposal without saving named alternatives in the same file.

The alternatives list, direct assignment controls, in-place tracing, named proposal persistence, and archive workflow are follow-on designs. Keep a shared immutable study snapshot or revision that identifies geometry, permission rules, plan transform, calibration and source flows. Store each option with a stable ID, name, predecessor, assignment, pins, source and archive flag. Keep scored results keyed by study revision and assignment. If the shared inputs change, refresh comparable rows together and distinguish a prior suggestion from a newly optimized one. Never overwrite the sibling study file or model file silently.

The browser draft accepts a reference image with the same plan basis. Native image replacement needs an aspect and alignment check. Treat a new transform, calibration or footprint permission as a study revision. A rough sketch may propose candidate rectangles. It does not certify allowable areas, access routes, protected envelopes or clinical clearances.

Plan edits and solver suggestions affect layout screening only. Any future action to apply changed simulation Travel times needs its own action and review, with a list of affected Travel blocks, original and proposed durations, units, conversion assumptions, and an undoable commit. Do not convert an uncalibrated centroid distance directly into a Travel time.

## Review walkthrough

1. Open `mockup.html`, choose **Duplicate baseline**, and name it “Manual east”. Assign **Waiting module east** to the internal seating module. Pin it, then unpin it.
2. Start **Trace footprint** for seating and draw a small rectangle over triage. The comparison row omits its score and the inspector names the minimum-size and overlap failures. Select **Waiting module east** to recover.
3. Select **Baseline**, choose **Find suggestion**, and name the candidate. Compare its objective with the baseline and manual option. Turn on baseline outlines and expand the directed pair table.
4. Rename, archive and restore a candidate. Save the demo, change to a new study, and reopen. Check calibration or return to the uncalibrated display.

The main workflow was exercised in Edge, including expected fixture scores, validation errors, name and archive actions, local save and reopen, scale, empty state, and narrow-screen layout. The production workflow still needs native checks for named-option persistence, geometry approval and keyboard focus behavior.

## Native alternatives implementation review

The native implementation uses a Layout alternatives expander with an option picker, an editable name, a single department and slot inspector, and a score list. The comparison uses the existing canvas and directional flow readout. The browser draft's sidebar and table remain a reference for a larger workspace. This native arrangement supports a narrower docked Animation panel and keeps controls in two compact groups.

- **Duplicate baseline** creates a manual option. **Compare layouts** searches the approved assignments from the active option, and **Save suggestion** keeps the result as a named option. A suggested overlay remains temporary until saved as an option.
- **Approve selected area** uses the selected Floor Plan rectangle as a new footprint for the selected movable department. It creates a study snapshot of that geometry. Later edits to the drawing do not silently rewrite the approved footprint.
- **Save alternatives** writes an external `.layout-alternatives.json` with the shared study and named overrides, pins and archive status. Archived alternatives remain inspectable in the native picker. Select one and use **Restore** to edit it.
- Baseline protection must apply to imported assignment overrides as well as disabled UI controls. A pinned department should be unpinned before it can move. When the approved footprint set changes, any proof from the earlier search domain becomes stale and should no longer be displayed as proved.

See [Geometry editing and snapping](../R8-floor-plan-editor/geometry-editing.md) for the drawing interaction design and native review checklist. This section describes the implemented control arrangement from source review. Native execution evidence is tracked separately by the project manager.
