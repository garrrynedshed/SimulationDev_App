# ED animation object design

Open `preview.html` to inspect four animation objects on the floor plan embedded in the Year 5 ED model. The preview runs offline. Select an object on the plan or in the inspector, then choose a state. The patient slider follows the stored walk-in or ambulance entrance route.

The intended users are process engineers inspecting a model and stakeholders watching a replay. The preview shows independent examples. Its manual controls illustrate how the artwork changes. Production playback should switch states from recorded events.

| Object | Model binding | Display rule |
|---|---|---|
| Bed | ED beds resource e4, boarding anchor e81 | Display pooled occupied and available capacity. Bed silhouettes represent units. A particular patient-to-bed placement would require an additional assignment record. |
| Patient | Walk-in e12, ambulance e17, travel e18 and e25 | Preserve arrival-mode badge on the patient token. Use the recorded travel path and elapsed fraction for movement. Acuity is independent of arrival mode. |
| X-ray machine | Single scanner and scan process e51 | Activate only from scan start through scan end. Escort travel and scanner queueing precede the scan. Show idle at observed release. |
| Blood draw | Shared nurse blood draw e40 | Show the active specimen badge during the recorded draw. Briefly show collection complete at draw end. Lab turnaround and the result have separate timestamps. Hide the badge when the activity is inactive. |

### Playback states

Before playback, show the plan and object labels. Show an object state only when the trace establishes it. During playback update from the recorded start/end times and resource events. When playback finishes, retain the final recorded frame. Missing timestamps or invalid bindings should show an unavailable state with the affected element name in the inspector.

The design pairs state labels with silhouette changes. All inspection controls work from the keyboard. The preview has no automatic motion. The patient position slider also works one position at a time. During native playback, reduced motion should step tokens between recorded locations while preserving timing. Keep the moving token separate from a pooled resource counter.
