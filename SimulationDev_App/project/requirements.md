# Requirements

Maintained by the project manager. Scoring rules are in `.claude/agents/project-manager.md`.

**Project confidence: 45% (gate: 70%, not passed; R2 needs real line data and R8 needs a feasibility prototype)**

| ID | Requirement | Priority | Clear 25 | Testable 20 | Feasible 25 | Designed 10 | Proven 20 | Blocker | Score |
|---|---|---|---|---|---|---|---|---|---|
| R1 | Model a production line and find its bottleneck | Must | 25 | 20 | 25 | – | 20 | none | 90 |
| R2 | Offline digital twin of a real production line | Must | 25 | 20 | – | – | – | none | 45 |
| R5 | Arena-style elements in one Windows application | Must | 25 | 20 | 25 | – | – | none | 70 |
| R6 | Python code and custom elements | Must | 25 | 20 | 25 | – | – | none | 70 |
| R7 | Upload and transform data, starting with time studies | Later until customer decides (first release recommended) | – | – | – | – | – | none | 0 |
| R8 | Animation section to show how operations flow | Must | 25 | 20 | – | – | – | none | 45 |
| R9 | Record entity data to CSV files with a data collection block | Must | 25 | 20 | 25 | – | – | none | 70 |
| R3 | Live view of the plant | Later (proposed) | – | – | – | – | – | none | 0 |
| R4 | Two-way link to equipment | Later (proposed) | – | – | – | – | – | none | 0 |

R3, R4 and R7 do not count toward project confidence while they are Later.

## R1: Model a production line and find its bottleneck

- **Customer's words** (2026-12-06): "create a discrete simulation modeling software". Selected: first system "Production line"; first decision "Find the bottleneck".
- **Confirmed wording**: The user builds a model of a production line without writing code, using stations, buffers, breakdowns and changeovers. The software runs it, shows which station limits throughput, and estimates how much output improves if that station is improved.
- **Agreed acceptance test**: On a five-station test line with a known answer, the software names the correct bottleneck and its throughput is within 2% of the known value.
- **Users and platform** (customer, 2026-12-06): process engineers build the models; desktop application; no fixed deadline or budget
- **Open questions**: none
- **Evidence**: Clear and Testable: customer replied "Yes, confirmed" to the wording and test in chat, 2026-12-06
- **Design draft** (2026-12-06): `design/R1-line-workspace/mockup.html`, awaiting customer review. Not ticked.
- **Feasible reset** (2026-12-06): R5 and R6 need a general engine with Python, so the line-only approach and the 25–45 day estimate no longer apply. The earlier line results stay useful as test cases.
- **Earlier evidence, line-only engine** (2026-12-06): `prototypes/R1-line-engine` rerun by the project manager with seeds 1 and 4242, all checks passed. Two five-station lines: correct bottleneck, throughput within 2%. Programmer estimate 25–45 working days; customer has no fixed limit. Engine only: no user interface tested.
- **Evidence, Feasible** (2026-12-06): `prototypes/R5-blocking-conveyor` rerun by the project manager with seed 90210, all 36 checks passed. Both R1 lines rebuilt in the general engine: throughput within 2%, correct bottleneck. Stage 1 estimate 60–100 working days; customer has no fixed limit. No user interface tested.
- **Evidence, Proven** (2026-12-06): the project manager ran the five-station sample in the published application. It named S3, the correct bottleneck. Screen output 57.0 parts/h against a known 56.96. All 142 automated checks passed with seed 31337. Awaiting customer acceptance; dragging with a real mouse not tested by the team.

## R2: Offline digital twin of a real production line

- **Customer's words** (2026-12-06): "with the ability to create digital twins of industrial systems". Selected: "Offline model".
- **Confirmed wording**: The user loads recorded data from a real production line into its model, and the software compares the simulated results with what the line actually did. It does not connect to the plant.
- **Agreed acceptance test**: For two weeks of production that were not used to set up the model, simulated throughput is within 5% of actual.
- **Data** (customer, 2026-12-06): has time study data. It can set cycle times, but the acceptance test also needs actual output over two unseen weeks, plus stops and shifts.
- **Open questions**: Does the time study come with output and downtime records for the same line? Format, stations and period? May it be used here?
- **Evidence**: Clear and Testable: customer replied "Yes, confirmed" to the wording and test in chat, 2026-12-06

## R5: Arena-style elements in one Windows application

- **Shift routing extension, 2026-12-06.** A model author creates named daily shift sets and places a standalone automatic Shift Clock. It publishes the current shift and hour for formulas and Decide routing even when no entities arrive. It uses the model clock start and publishes before staffing or flow at tied timestamps. Resource staffing stays independently configured. The customer approved implementation of the reviewed plan. The PM reran all 59 integrated shift checks, including the 06:00 staffing and Day routing tie, overnight and no-arrival updates, replication reset and identical animation trace with an unused clock. The native STA test also verified correction of invalid overnight rows, draft reset on model load, selecting a set from Shift Clock, and both Decide modes. Awaiting customer review.

- **Report analyzer.** Export an editable Microsoft Word report that explains how the model was used and how entities flow through the simulation, with graphs from the simulation results.

- **Result details extension, 2026-12-06.** Show hourly staffing and patient waits with general-purpose headers and built-in plain-language interpretations. Use the chart to compare the current Year 5 ED roster with an alternative that reduces evening waits.
- **Scenario comparison, 2026-12-06.** Compare two models side by side in Result details, describe when waits improve or worsen, and ship the student Year 5 ED model as the suggested example with its evening relief companion.

- **Customer's words** (2026-12-06): "I would like a fully integrated windows app that gives the option for different type of elements like Arena Simulation software". Selected: "Add material handling".
- **Confirmed wording**: In one Windows application, the user builds a model by dragging elements onto a canvas and connecting them, then runs it, watches it and reads the results. First release elements: Create, Process, Decide, Batch, Separate, Assign, Record, Dispose, resources, queues, stations, buffers, breakdowns, changeovers, conveyors, forklifts and routes. One installer, with nothing else to set up.
- **Agreed acceptance test**: Ten reference models that together use every element are built without code. Results are within 2% of the known answer, or within 5% of Arena where no known answer exists.
- **Design draft** (2026-12-06, also covers R1 and R6): `design/R5-modeling-canvas/mockup.html`, awaiting customer review. Not ticked.
- **Evidence**: Clear and Testable: customer replied "yes" in chat when asked to confirm R5 and R6, the technology and the download, 2026-12-06
- **Evidence, Feasible** (2026-12-06): `prototypes/R5-blocking-conveyor` rerun by the project manager with seed 90210, all 36 checks passed. Blocking, two conveyor kinds and basic forklifts match hand-calculated or exact answers. Stages 1 and 3 estimate 100–175 working days. The canvas, Batch, Separate and simple routes rest on precedent (Arena and WPF diagram editors), not on a prototype. Merging conveyors and forklift traffic blocking are unproven and not in the confirmed wording.

## R6: Python code and custom elements

- **Customer's words** (2026-12-06): "how Anylogic is programmable in java"; then "but i would like the programming language to be python" (replaces the earlier C# selection). Selected: "Also custom elements".
- **Confirmed wording**: The user can write Python that runs when something happens in an element, and can create new elements in Python that appear in the toolbox and work in any model. Python is included in the application. Code is optional: R1 and R5 work without it.
- **Agreed acceptance test**: An engineer creates a custom inspection station in Python and uses it in two models, with results within 2% of the known answer. A mistake in the code shows the element and line number without closing the application. A model that runs Python one million times finishes within 60 seconds on the customer's PC.
- **Safety note**: a model containing Python can run any code on the PC, so the application must warn before running code from a model someone else made.
- **Evidence**: Clear and Testable: customer replied "yes" in chat when asked to confirm R5 and R6, the technology and the download, 2026-12-06
- **Evidence, Feasible** (2026-12-06): `prototypes/R6-python-engine` rerun by the project manager with seed 777, all checks passed. One million Python calls in 3.53 s against a limit of 60; custom station correct in two models; code mistakes name the element and line. Programmer estimate 20–35 working days for this stage; customer has no fixed limit. No user interface or installer tested.

## R7: Upload and transform data, starting with time studies

- **Saved fit extension, 2026-12-06.** A model author saves a fitted distribution from Data Analysis as a named entry in the model and selects it in Create or Process. Every refit saves a separate entry. The customer approved implementation of the reviewed plan. The PM reran all 55 Release fit checks, including saved fit persistence, seeded equivalence and the separate worker's three eight-hour repetitions. The worker recorded 8,640 arrivals and 8,637 completed services with the expected ten-second gaps and three-second service durations. The native STA test also verified minute and millisecond conversion, block selection, stable references through rename, and referenced deletion feedback. Awaiting customer review.

- **Customer's words** (2026-12-06): "i have time study data that should be able to be uploaded to the software and have fully query options for transforming the data"; then "the data files can have their own names and the user can describe the reference from the entries in formulas and variables"
- **Draft wording, awaiting confirmation**: The user uploads Excel or CSV files and transforms them inside the application: filter, sort, clean, split, calculate, convert units, join, group and pivot, through visual steps or SQL. The steps are saved and can be rerun on a new file, and the original file is never changed. The result can set a station's times directly, as raw values or a fitted distribution. No fixed file layout is required: the user names each data set, says what its columns and entries mean (such as station, time and unit), and uses those names in formulas, variables and Python, for example `WeldStudy.CycleTime` or `Average(WeldStudy.CycleTime)`.
- **Added by the project manager, not requested**: distribution fitting, saved steps, use of results in stations
- **Draft acceptance test, awaiting agreement**: The customer's time study is uploaded, cleaned, joined to a second table and summarized by station. The totals match the same work done in Excel, the result sets the cycle times in a model, and rerunning the steps on a new file works without redoing them. Each step on 100,000 rows takes under 5 seconds. Two files with different layouts are named and described by the user, and a formula and a variable that refer to them give the same values as Excel. Renaming a data set updates every formula that uses it, and a missing reference is reported by name.
- **Evidence**: none

## R8: Animation section to show how operations flow

- **Year 5 ED playback objects.** Show bed occupancy, walk-in and ambulance patients, X-ray scanning and active blood collection using the student-reviewed designs. Verify state changes against the model’s recorded times.

- **Customer's words** (2026-12-06): "can there be an animation section for the simulation designer to make visually demonstrated processes to understand the flow of the operations"; then "i would like to have the simulation window and animation windows separately so that the user can have clean separation of work"; then "the user should be able to have split screen internally to see both views at the same time. yes the first release should have the animation"
- **Confirmed wording**: The application has an Animation section where the person building the model lays out a 2D picture of the operation: place a floor plan image, position the model's elements on it, choose pictures for parts, machines, people and forklifts, draw paths, and add labels, counters and charts. Running it shows parts moving, queues growing and machines working, waiting, blocked, down or changing over, with play, pause, step and speed controls. The animation always follows the simulation; it is not drawn separately. Runs for results work without it. The Simulation window (build, run, results) and the Animation window (layout, playback) are separate workspaces. Inside the application the user can show either one alone, or both at once in a split screen with an adjustable divider. The user can drag the animation to the right side of the main window, or to another side, and the application remembers where it was (customer request, 2026-12-06). The animation can also be opened in its own window, for example on a second screen. Both belong to the same model and file. Opening, closing or editing the animation never changes the model or its results, and an element added to the model appears in the Animation window as "not placed yet".
- **Added by the project manager, not requested**: presentation view without editing tools, video export
- **Agreed acceptance test**: An engineer animates the five-station line on a floor plan in under 30 minutes without code. At ten paused moments, the queues, part positions and machine states shown match the simulation's own records. Results are identical with the animation on and off. Closing the Animation window during a run does not stop the run. It stays smooth (30 frames per second) with 500 moving parts on the customer's PC.
- **Not included**: 3D
- **Design draft** (2026-12-06): `design/R8-animation/mockup.html`, awaiting customer review. Not ticked.
- **Floor plan authoring extension** (2026-12-06, design draft): The customer requested an interface to create floor plans inside the simulation software. The designer's clickable draft at `design/R8-floor-plan-editor/mockup.html` covers blank and imported plans, scale, drawing, linked model objects and sample route playback. The team verified the draft in Edge. Awaiting customer review and native implementation feasibility.
- **Native floor plan evidence** (2026-12-06): The staged Windows build imported and reopened the supplied ED plan with hand-drawn geometry and a linked triage block. Calibration, opacity, layout history, blank plan and binding persistence passed native tests. Original and edited models produced identical simulation results. This verifies the floor plan slice. The full R8 acceptance test and customer acceptance are pending.
- **Evidence**: Clear and Testable: customer answered "yes the first release should have the animation" when asked about the 2D window as drafted, and added the split screen, 2026-12-06

## R9: Record entity data to CSV files with a data collection block

- **Resource utilization.** A model author can record resource utilization with a programmable function. Simulation results reports show resource utilization summaries and hourly utilization based on staffed capacity. For the ED model, reports show cumulative patient waiting per completed visit, time to first doctor contact and arrival-to-exit time, with waiting grouped by arrival hour.

- **Customer's words** (2026-12-06): "develop assignable blocks that can be used to record csv file data of the attributes and variables of an entity in the system when they pass through a data collection block"
- **Related**: the Assign block, which sets attributes and variables, is already part of R5 (at 70) and may be built.
- **Confirmed wording**: An Assign block sets an entity's attributes and the model's variables, using numbers or formulas. When an entity passes through a Data collection block, one row is added to a CSV file with the attributes and variables the user chose, plus the simulation time, the entity's number and the repeat. The user names the file and its columns, and can place several blocks, each with its own file. Recording takes no simulation time and never changes the results. By default only repeat 1 after warm-up is recorded; the user can choose all repeats.
- **Agreed acceptance test**: In a model with Assign blocks and two Data collection blocks, the number of rows equals the number of entities that passed, and every value matches the simulation's own records. The waits recorded in the file average within 2% of the known M/M/1 answer. The file opens in Excel with each value in its own column. Results are identical with and without recording. If the file is open in Excel or the disk is full, the user gets a clear message and keeps the results.
- **Evidence**: Clear and Testable: customer replied "Yes, confirmed" to R9 as drafted, 2026-12-06
- **Feasibility rerun** (2026-12-06). The two-station example produced 10 upstream and 8 downstream rows with the expected values. All 1,281,729 individual queue waits matched the independent observer, with a mean of 1.00116 seconds against a theoretical 1 second. File errors, repeat filtering and run equivalence passed in the prototype.
