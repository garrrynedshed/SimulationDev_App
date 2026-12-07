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
- Arena modules and expressions, in development on branch `claude/intelligent-archimedes-8y3o8z`. [R5 project record](requirements.md#r5-arena-style-elements-in-one-windows-application)
  - **Expressions:** Arena's expression language in formulas. This covers distributions such as EXPO and TRIA, math functions, and system variables such as TNOW and NREP. It also covers NQ, NR, MR, NC, TAVG, DAVG, and STATE with FAILED_RES and the other resource states. Every time field takes a formula, worked out each time: travel, changeover, breakdown and repair times, as well as work, cycle and arrival times.
  - **Arena's names:** the properties panel shows Arena's name for each field when the pointer rests on it, such as Max Arrivals or Number of Replications. Elements that Arena does not have, such as Station and Buffer, say how Arena models them. The [Arena glossary](arena-glossary.md) maps Arena's modules, Run Setup and expressions to the application, and lists what is not in it yet.
  - **Basic Process:** N-way Decide by chance or by condition, Record, Batch, and Separate. The Create options are parts per arrival, a maximum number of arrivals, entity types, and arrivals by formula or schedule. Process actions come with queue order and resource set rules.
  - **Run setup and reports:** a stop condition, and repeats that end when nothing is left to happen. Arena's category overview covers parts by entity type, queues and units busy, value-added, non-value-added and transfer time, and half widths. Results also export to an Excel workbook.
  - **Advanced Process:** Hold (for a signal, a condition or a Remove), Signal, Search, Remove, Match, Pickup, Dropoff, Statistic, Failure, ReadWrite, Store, Unstore and Adjust Variable, and the Expression and StateSet data modules.
    - Statistic gives an average over time, a value at the end of each repeat, or Arena's frequency: the share of the time at each value, with the number of stays and the average stay. A frequency of STATE(Machine) names each share Idle, Busy, Inactive or Failed.
    - Failure takes an up time, which can count only while busy, or a number of uses. It follows Arena's Ignore, Wait and Preempt rules, and the report gives each resource's share of time down and its failures.
    - ReadWrite reads the next line of a CSV file into attributes, variables or Entity.Type as each part passes. At the end of the file, parts leave by a second exit, the file starts again, parts read nothing, or the run stops. A file named without a folder is found in the model's folder.
    - Store and Unstore keep parts in storages, which NSTO counts. Without a storage named, Unstore takes the part out of the last one it entered.
    - Adjust Variable moves a variable, or one value of an array, to a value at a rate, written at each update interval, while the part waits.
    - A StateSet lists states such as Setup, and can rename idle, busy, inactive and failed. A Resource names its set, and a Seize or Process names the state the resource is in while the part holds it. STATE gives the state's place in the set, and a frequency of STATE names each share as the set does, in its order.
    - Run errors from the engine name the element, such as "Machine:", instead of an internal key such as "resource 1:".
    - Variables and attributes can be arrays with one or two indexes, such as `variable Demand(3) number = 10, 20, 30`, read and assigned as `Demand(2)`. An expression, declared as `expression Work = TRIA(5, 8, 12)`, is worked out each time a formula names it, with the random numbers of the element that uses it.
  - **Advanced Transfer:** Location (Arena's Station), Route, PickStation and Sequence, transporters with Request, Transport and Free, and conveyors with Access, Convey and Exit.
    - A Route sends each part to a location, to the next location in its sequence, or to the location a text formula names. It takes a route time, which counts as transfer time. At the end, a part waits until the element after its location has room.
    - PickStation sends each part to the location with the smallest or the largest value of a formula, such as NE, the number of parts on their way there.
    - A Sequence lists the locations a part visits, with values to set at each step. Formulas read Entity.Sequence, Entity.Jobstep and Entity.Station.
    - Transporters, such as forklifts: a Request waits for a unit, chosen by Arena's selection rules, and then for the unit to come to the part. A Transport carries the part to a location, over the transporter's distances at its speed. A Free gives the unit back where it is. The results give each transporter's units busy and the wait at each Request.
    - Conveyors: an Access waits until the cells a part needs are free behind its location on the belt. A Convey carries the part along the belt to a location, and an Exit gives its cells back. A belt that does not accumulate stops while a part stands on it, such as for an unload time; on an accumulating belt, the parts behind bunch up. A belt can run in a loop. The results give each conveyor's parts and use, and the wait at each Access. The checks compare 24 random cases, to the microsecond, with a second-by-second stepper from the blocking-conveyor prototype.
  - **Status:**
    - The engine and model checks pass on Linux: 853 checks in the main suite, plus the 56 time-fit and 40 layout checks.
    - The Windows window, the new canvas elements and their property panels compile but have not been run. Native acceptance is pending.
    - Results are not marked out of date when a file that a ReadWrite reads changes. Run the model again after editing the file.
    - In animation, a routed, transported or conveyed part stays at its Route's, Transport's or Convey's place until it arrives. It does not yet move along a path to its location, and transporter units and conveyors are not drawn.
  - **Decision for the customer:** whether the interface should say entities and replications, as Arena does, instead of parts and repeats. Also whether to rename the Station element, so that Arena's Station, a place that parts are routed to, can have the name. It is called Location for now. R1's agreed wording uses stations, and the R1 evidence quotes the screen's "parts/h", so neither has been changed. Arena's names show in the meantime, as above.
  - **Still to come for R5:**
    - Data modules with a spreadsheet view.
    - Advanced Transfer: Enter and Leave, and Start and Stop for conveyors.
    - Input and output analysis in Arena's style.
    - A wider DOE importer, with a regression suite of imported models.

## Maintenance

After each verified delivery, the student records the date, changed workflow, build identity, measured outcome and evidence link. Keep work awaiting verification in the development section. Review changes with the PM and use the project log for customer acceptance status. Refresh affected beginner steps and expected results, then replay the example in the current Windows package and record what was observed in the interface or worker.
