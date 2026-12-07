# Application changelog

## Verified deliveries on December 6, 2026

These entries record the team's verification. Customer review is pending in the project delivery record. The [beginner examples](basic-use-examples.md) identify the published package used for the latest replay.

| Area | Change | Verification |
|---|---|---|
| Production line | Run a five-station model and find the station limiting throughput. | The Windows app identified S3 and displayed 57.0 good parts/h against 56.96 expected. [R1 acceptance evidence](requirements.md#r1-model-a-production-line-and-find-its-bottleneck) |
| Resource schedules and results | Inspect resource staffing, including overnight shifts. Review hourly staffing, utilization and waiting, and completed-visit measures. | Native checks covered schedule edits, undo and the edit lock during runs. The bundled Year 5 ED models each completed 4,912 visits in the latest worker replay. [Project delivery record](log.md#deliveries) · [Utilization check](case-study/iise-2026/evening-shift-comparison/student-utilization-check.json) |
| Scenario comparison | Compare two models side by side in **Result details**, including the bundled Year 5 ED rosters. | The native comparison opened the provided pair, and students checked the 24 paired hours against patient recordings. The latest worker replay confirmed each sample's two 24-hour wait series. [Native comparison record](case-study/iise-2026/evening-shift-comparison/student-comparison-check.json) · [Latest replay](basic-use-examples.md#verification) |
| Reports | Export an editable Word report with model flow, session activity and results graphs. | The team exported a six-page report and verified it in Word. [Project delivery record](log.md#deliveries) · [Example report](case-study/iise-2026/evening-shift-comparison/Year-5-ED-student-report.docx) |
| Animation playback | Display timed paths, separate ambulance and walk-in routes, bed occupancy, X-ray scans and blood collection. | The published Year 5 animation was checked against recorded events, including 13 draws and 17 scans within the verified playback window. [Project delivery record](log.md#deliveries) · [ED verification](case-study/iise-2026/native-ed-verification.json) |
| Animation layout | Import or draw a floor plan, bind layout objects, edit geometry, save and compare alternatives, and zoom into ten regions in the packaged ED models. | Native checks verified reopening saved alternatives, editing geometry, snap precedence and retained playback time when changing views. [Project delivery record](log.md#deliveries) · [Layout comparison evidence](case-study/iise-2026/layout-optimization/ed-layout-alternatives-native-evidence.json) |
| Data collection and Arena preview | Assign values, record entity data at collection blocks, and preview resource-set definitions from Arena DOE examples. | The worker produced 10 upstream rows and 8 downstream rows in the reference sample. Four DOE examples exposed ordered resource-set definitions. [Project delivery record](log.md#deliveries) · [R9 requirements and reference checks](requirements.md#r9-record-entity-data-to-csv-files-with-a-data-collection-block) |

## In development and awaiting verification

- Reusable named distribution fits from Data Analysis, including independent saved entries on each refit. Check persistence, seeded equivalence and the native Create/Process workflow before documenting availability. [R7 project record](requirements.md#r7-upload-and-transform-data-starting-with-time-studies)
- Shift-aware routing with a standalone Shift Clock, named daily shift sets and formulas that receive the time before staffing or flow when events are tied. Native acceptance is pending. [R5 project record](requirements.md#r5-arena-style-elements-in-one-windows-application)
- Offline production-line twin validation still needs matching real records for two held-out weeks. Full five-station animation acceptance still needs trace and performance measurements. [Student verification plan](student-r2-validation.md)

## Maintenance

After each verified delivery, the student records the date, changed workflow, build identity, measured outcome and evidence link. Keep work awaiting verification in the development section. Review changes with the PM and use the project log for customer acceptance status. Refresh affected beginner steps and expected results, then replay the example in the current Windows package and record what was observed in the interface or worker.
