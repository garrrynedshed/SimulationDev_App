# Project log

Maintained by the project manager. Newest entries first in each section.

## Open questions for the customer

1. R7: does the draft match what you want, and does it belong in the first release? Can you share a sample time study file you are allowed to use?
2. R2: are there output and downtime records for the same line as the time study?
3. R5 and R6 draft (`design/R5-modeling-canvas/mockup.html`): could you build one of your lines this way, and what is missing? Are Station and Process clear as separate elements? Is the Python the kind you want to write?
4. R1: does "improving a station" include fewer breakdowns and shorter repairs and changeovers, as the programmer recommends?
5. R6: should user code be able to use numpy, pandas or scipy?
6. R5: which conveyors are needed (stop together, parts close up, or both), and do they merge? Must forklifts block each other?
7. Legacy compatibility: Arena .doe is the first model format. Additional legacy model formats are open.
8. Will the engineers' PCs be much slower than this one?
9. Stage 1 rules. Proposed defaults unless the customer says otherwise: a failed part waits before rework instead of going straight back onto the machine; a worker stays with a finished part that cannot move on; a part whose exit is full waits and does not switch exits.
10. R8 draft (`design/R8-animation/mockup.html`): could you lay out one of your lines this way, and what is missing? When showing others, should the answer and numbers be on screen? Does moving parts between your stations take time that the animation should show?
11. Application, first try: where do you get stuck, and what is missing for your own line? Do your cycle and work times vary, for example with a minimum, usual and maximum?
12. R8: should the animation start on the right instead of at the bottom?

## Decisions

- **2026-12-06, application documentation.** Meitner owns the app changelog and basic-use examples. After each verified delivery, record what changed, the affected workflow and the verification evidence. Run the documented example models on the latest app build and record the build, expected and observed results, and any steps still needing a desktop check. Update affected examples and flag regressions for the PM. Meeting notes and status reports remain available when the documentation is current.

- **2026-12-06, student fallback work.** When the student has no active project assignment, they can prepare notes from available project meeting material. Capture decisions, action owners, dates stated in the meeting and open questions. When no meeting material is available, prepare a status report from the requirements, log and dashboard with verified progress, current work, blockers and next actions. The PM reviews the draft and routes any follow-ups.

- **2026-12-06, student assignments.** The PM assigned the student an ordered queue: prepare the R2 two-week throughput validation with a worked example, find an uncovered no-code R5 Arena reference case with an independent expected result, then prepare R8 playback and performance checks. Real-line validation still needs plant records. The PM will review the work and route evidence to the programmer or designer.

- **2026-12-06, R5/R7.** The customer approved implementation of reusable saved fits and shift-aware routing. They confirmed separate entries for refits, an automatic visible clock path that runs without arrivals, and shift sets for routing and formulas with independently configured resource staffing. The PM assigned backend work to two programmers and the native workflow to the designer. Approval to implement and existing precedents were recorded separately from verification of the new feature.

| Date | Decision | Decided by |
|---|---|---|
| 2026-12-06 | Add a managerial view with percentage KPI donuts, agent task-completion bars and recorded AI token usage. | Customer |
| 2026-12-06 | Make the Concordia student available across project roles. The PM routes requests and evidence to the role doing the work. | Customer |
| 2026-12-06 | Review how Java is used in installed AnyLogic examples. The team reviewed timed expressions, event actions, entity pictures and chart bindings in [the example review](anylogic-example-review.md). | Customer requested the review |
| 2026-12-06 | Start with Using Resource Sets and transfer the legacy model's logic and functions into the app. Compare native runs against Arena. | Customer |
| 2026-12-06 | Add a visual-design agent for the logo and animation artwork and propose product names. | Customer |
| 2026-12-06 | Add an Analysis window for recorded simulation data, including arrival distributions and graphs of other variables. | Customer |
| 2026-12-06 | Use Arena Smarts examples as reference tests for sets. The application is for personal process research and should retain its own features and support multiple legacy file formats. | Customer |
| 2026-12-06 | R9 wording and acceptance test confirmed, for the first release. The student stands in for the process engineer (offered to the customer, no objection) | Customer ("Yes, confirmed") |
| 2026-12-06 | R8 (2D animation) is in the first release, as a separate workspace with an internal split screen to see simulation and animation together | Customer |
| 2026-12-06 | Keep a Git version history on this PC only. The project manager commits work after checking it. Nothing is uploaded | Customer ("Yes, keep history") |
| 2026-12-06 | Start building stage 1 of the real application (R1 and R5 flow and production elements), based on the draft screen. R1, R5 and R6 were at 70. The customer has not commented on the screen itself, so Designed is not ticked | Customer ("Yes, start building") |
| 2026-12-06 | R5 and R6 wording and acceptance tests confirmed. Application in C# with Python built in for user code, with WPF as the programmer recommended, subject to the speed test. Python.NET may be downloaded | Customer ("yes") |
| 2026-12-06 | First release includes Arena-style core, production and material handling elements, plus custom elements. Users program in Python (replaces a C# answer given minutes earlier) | Customer |
| 2026-12-06 | Added a student agent that uses the course files in F:\Concordia. Company project folders stay off limits until the customer clears them | Customer asked for the agent; limit set by default |
| 2026-12-06 | No fixed deadline or budget limit; desktop application; process engineers build the models | Customer |
| 2026-12-06 | R1 and R2 wording and acceptance tests confirmed | Customer |
| 2026-12-06 | First release: production line, find the bottleneck, offline digital twin | Customer |
| 2026-12-06 | The programmer and designer are Claude agents that the project manager briefs directly | Customer |
| 2026-12-06 | The project manager must have at least 70% confidence of meeting the requirements | Customer |

## Risks and blockers

- R5: parts must wait correctly when space further on is full, alongside Arena-style unlimited queues. Designer names this the main engine risk.
- R5 and R6 make the first release much larger. Mitigation: deliver in usable stages.
- R8: needs a prototype for going back in time, 500 moving parts at 30 frames per second, and a separate window that stays in step.
- R1 and R5: the application does not yet warn about a warm-up that is too short or a Process that is overloaded, and offers only fixed and exponential times. Planned for slice 2.
- R8: WPF has no built-in docking, so dragging the animation to a side is custom work.
- R9: recording every repeat can make huge files. The sample line would write about 3.4 million rows (57 parts/h, 2,000 h, 30 repeats), more than Excel can open.
- R5: rework loops and shared forklifts can deadlock. The engine detects this; the screen must explain how to fix it (next designer brief, with a "Pickup places" field for Route).
- R6: custom Python elements do not yet handle blocking (stage 2).
- R6: speed test passed (2026-12-06). Models running Python on every part are 2 to 4 times slower than plain Python; models without code are about 17 times faster.
- Simulations should run in a separate process, so a fault or endless loop in user code cannot close the application. Sending animation and results between processes is not prototyped.
- Estimate for R1, R5 and R6 together: 120–210 working days for one developer (stage 1: 60–100, stage 2: 20–35, stage 3: 40–75). Excludes R2, R7, the R8 animation section, and 3D.
- R2 cannot be proven without recorded data from a real line. Availability not yet known (2026-12-06).
- R2: random breakdowns alone may move two-week output by about ±3.4–3.7% on one 40-hour shift a week, using most of the 5% allowance (programmer calculation, 2026-12-06).

## Feedback

- The customer requested the native layout alternatives workflow, editable placed shapes, configurable automatic snapping and a student comparison of several saved ED alternatives. The programmer, designer and student are collaborating from `project/briefs/R8-programmer-native-layout-alternatives.md`.

- The customer requested native implementation of the INDU 421 layout optimization approach and an ED comparison. The programmer owns the Animation study tool and the students own the flow inputs, fixture and independent comparison. The scope is directed flow-weighted rectilinear distance over explicitly permitted room assignments. See `project/briefs/R8-programmer-layout-optimization.md`.
- The customer requested a designer workflow for creating different alternatives. The design assignment covers baseline duplication, manual and solver-derived candidates, fixed areas, validation, persistence and comparison. See `project/briefs/R8-designer-layout-alternatives.md`.

- The customer requested the Concordia report's ED chair capacities and staff shift windows in the native model, student testing for Years 1–5, and an area-based capacity feasibility check. The team will test clearly labeled on-duty headcounts and fill the unspecified 03:00–07:00 general nursing coverage without attributing those choices to the report.
- The customer asked for Concordia coursework on layout optimization. The student found the INDU 421 Lab 5 flow-distance model. The resulting Animation proposal and safeguards are in `project/briefs/floor-plan-optimization-methods.md`.

- The customer requested a runnable ED case with native animated walk-in and ambulance paths, a single X-ray machine, and nurses who draw blood and escort patients to tests. The programmer and modeler are extending the ED case while preserving the original triage screen. See `project/briefs/R8-programmer-ed-patient-paths.md`.
- The customer supplied the Concordia team's competition report as a reference for entity portrayal. The students reviewed the entrance, internal care and exit diagrams and applied them to the native ED animation. The model routes patients with a blood test and no X-ray through laboratory waiting and review.

- The customer requested the native R8 Floor Plan editor build and an in-app test using the ED layout. The programmer owns the implementation and regression checks. The PM owns the ED walkthrough and case artifact. See `project/briefs/R8-programmer-floor-plan-editor.md`.

- The customer asked to work with the designer on an in-app interface for drawing floor plans. The designer completed a clickable R8 draft using the IISE emergency department drawing. Edge review confirmed blank and imported plans, drawing, calibration, model placement, route preview, and save and reopen. Native implementation feasibility and customer acceptance are pending. See `design/R8-floor-plan-editor/notes.md`.

- The customer wants entity pictures to follow paths between stations and asked the designer for alternatives to the animation object menu using the process-block picker as a reference. The first implementation uses the originating Create to choose the picture and an explicit travel duration to determine when an entity reaches the destination.

- The customer requested fitted arrival and service distributions with visual goodness-of-fit comparisons and a way to apply a selected distribution to Create or Process. The customer also requested wrapped or user-sized block text and reported that animation authoring was inaccessible from new files. Previously published builds included the recording viewer and a separate HTML animation design. Production acceptance now includes the Windows menu, blank-model authoring and model-file round trips.

| Date | Customer's words | Type | Requirement | Action and owner |
|---|---|---|---|---|
| 2026-12-06 | "the next set of instructions will be for the process engineer and the programmer to develop assignable blocks that can be used to record csv file data of the attributes and variables of an entity in the system when they pass through a data collection block" | New request, and priority for Assign | R9, R5 | Student, standing in for the process engineer: say what is needed. Programmer: build Assign, and show that R9 is feasible |
| 2026-12-06 | "can the animation window be dragable to the right side of the screen" | Design change | R8 | Designer: add dragging the animation to a side of the main window, to the draft |
| 2026-12-06 | "i would like to have the simulation window and animation windows separately so that the user can have clean separation of work" | Design direction | R8, R5 | Programmer told to keep the structure ready for a second window. Designer to separate the windows in the next brief; this replaces the "Watch" button in the canvas draft |
| 2026-12-06 | "can there be an animation section for the simulation designer to make visually demonstrated processes to understand the flow of the operations" | New request | R8 | Project manager: confirm R8, its release, and 2D or 3D |
| 2026-12-06 | "the data files can have their own names and the user can describe the reference from the entries in formulas and variables" | Clarification | R7 | Project manager: added to the R7 draft; needs confirmation |
| 2026-12-06 | "i have time study data that should be able to be uploaded to the software and have fully query options for transforming the data" | New request, and data for R2 | R7, R2 | Project manager: confirm R7 and its release, and get a sample file |
| 2026-12-06 | "I would like a fully integrated windows app that gives the option for different type of elements like Arena Simulation software and how Anylogic is programmable in java" | Change to R1 and new requests | R1, R5, R6 | Project manager: agree scope and language with the customer, then brief the team |

## Deliveries

| Date | Requirement | Acceptance test result | Accepted on first review? |
|---|---|---|---|
| 2026-12-06 | Saved fits and shift-aware routing | The PM reran 55 fit checks, 59 integrated shift checks and the native WPF Analysis harness. The worker verified all fitted arrival and service times. The shift suite verified the 06:00 staffing and routing tie, and native controls verified fit management, overnight row correction and Decide choices. | Awaiting customer review |
| 2026-12-06 | Word report and area zoom | The students exported a six-page report and verified it in Microsoft Word. Both packaged models support ten zoom regions and retained the playback clock when switching views. | Awaiting customer review |
| 2026-12-06 | R8 clinical objects in native Animation | Students verified the published Year 5 app against patient recordings, including both patient routes, pooled beds, 13 draws and 17 scans in the recorded window. | Awaiting customer review |
| 2026-12-06 | R5 side-by-side scenario comparison | Published the canonical app with student models verified by hash. Desktop opened the bundled current model and displayed relief results. Students checked all 24 paired hours against the patient data. | Awaiting customer review |
| 2026-12-06 | R5 hourly staffing and waits | Native charts verified on ED and production models. Students verified both ED charts against patient records. Moving three doctor-hours to the evening reduced mean wait by 41 seconds for 978 evening arrivals. | Awaiting customer review |
| 2026-12-06 | R5 Resources tab | Native Year 5 ED test verified tab order, resource inventory, staffing including overnight shifts, edits and undo, and the edit lock during a run. | Awaiting customer review |
| 2026-12-06 | R8 native layout alternatives and shape editing | Students saved and reopened four ED options. Native acceptance verified layout comparison, editable geometry, snap precedence, and saved settings. | Awaiting customer review |
| 2026-12-06 | R8 layout optimization and alternatives design | Native ED study compared 456,234.16 and 430,938.60 trip-plan-units, matching independent enumeration. The desktop toggled both overlays. Designer mockup tested manual and solver alternatives in Edge. | Awaiting customer review |
| 2026-12-06 | Native ED chairs and shift staffing | Seven final worker scenarios passed. Desktop Year 5 Properties showed the report shift windows and Animation reopened the corrected plan and stepped recorded events. The 3/5-chair stress scenario produced overflow without changing care timing. | Awaiting customer review |
| 2026-12-06 | Native ED patient paths | Final app displayed separate recorded walk-in and ambulance motion. Three native models ran with 21 bound routes. The compact playback verified four nurse escorts to one scanner, and the final regression suite passed 210 checks. | Awaiting customer review |
| 2026-12-06 | R8 native floor plan editor | Final staged app reopened the ED drawing and stepped recorded triage playback. Layout and motion regressions passed. Original and edited triage worker results matched. | Awaiting customer review |
| 2026-12-06 | Agent View Hub managerial charts | Hosted Management tab rendered all four KPI rings, task counts for nine agents and recorded usage. Browser checks matched the source records and observed the charts refresh. | Awaiting customer review |
| 2026-12-06 | R8 entity pictures and timed paths | Published Windows app showed three concurrent totes at 9 s. The second held at the destination until it could enter Inspect at 24 s. New-file picture and path settings survived reopening. | Awaiting customer review |
| 2026-12-06 | Assign and Data collection blocks, plus legacy DOE resource-set preview | Release worker produced 10 upstream and 8 downstream rows in the sample. All 1,281,729 queue waits matched an independent observer. Four DOE examples yielded ordered resource-set definitions. | Awaiting customer review |
| 2026-12-06 | R1 and part of R5: stage 1, slice 1 (`app/LineSimulator.exe`) | R1 test passed: S3 named, 57.0 against 56.96 parts/h. R5 test not due yet | Awaiting customer review |
| 2026-12-06 | Resource utilization and completed patient waiting | Verified utilization formulas, all 24 hourly intervals and completed-visit measurements for the current and evening-relief Year 5 ED rosters. Both reports cover 4,912 completed visits. | Awaiting customer review |
