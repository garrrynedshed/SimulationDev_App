# Emergency department object artwork

Eight original vector drawings are available as [individual SVGs](../R8-ed-objects/assets/) and a [symbol sheet](../R8-ed-objects/symbols.svg). Each uses a transparent 48 × 48 artboard and a center anchor of (24, 24). Preserve the aspect ratio. Place equipment at its assigned plan position and use the patient center for route interpolation. Retain adjacent text labels in dense views.

| Object | Visual cue | Model meaning |
|---|---|---|
| ED bed | Open mattress or dark head and blanket | An available or occupied unit of the 16-bed pool. Use pooled counts in the room until the model assigns specific beds. |
| Patient | Person medallion with entrance arrow or medical cross | Arrival via the walk-in or ambulance source. The badge remains associated with the patient throughout care. |
| X-ray machine | Overhead tube with a clear gap or three rays toward the table | Show rays between ScanStart and ScanEnd. The preceding nurse escort ends at the scanner. |
| Blood collection | Vial and drop, then vial and check | Show the drop between BloodStart and BloodEnd. The check marks the end of specimen collection. LabReady is a later event. |

Use instantaneous state changes for pause, step and reduced-motion playback. Both color and silhouette encode state. No blinking or continuous effects are required. Treat demonstration data as sample playback. All paths were drawn for this application using original geometry.
