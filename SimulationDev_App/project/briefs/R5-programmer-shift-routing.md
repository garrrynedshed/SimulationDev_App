# R5 shift routing implementation

Add named model-owned daily Shift Sets with stable members and half-open, nonoverlapping, full-day intervals including overnight. Add a standalone visible Shift Clock selecting a set. It publishes numeric Clock.Hour and text Clock.Shift at start and boundaries even without arrivals. Reuse scheduleClockStart. On coincident timestamps publish both globals before staffing and staffing-triggered settling, then process ordinary callbacks. Create no entity or random draw. Decide adds current shift and hour range modes. Leave resource staffing independent.

Own engine/runtime shift files and shift tests. Initially own shared ModelDoc, ModelFile, ElementTypes, Editor, Checker, Experiment, Structure and formula files. Coordinate distribution hooks before handing those files to the distribution programmer. Designer owns native WPF files. Preserve existing changes.

Show overnight and time-zero behavior, no-arrival updates, same-timestamp staffing and routing, replication resets, persistence and old model compatibility. Report implementation files and test evidence.
