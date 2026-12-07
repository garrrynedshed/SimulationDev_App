# IISE 2026 emergency department simulation

## Inspect a floor area during playback

Open either Year 5 shift model and select **Animation**. In **Zoom to area**, choose a named region to center it in the viewport. **Full floor plan** restores the department view at the same simulation time. Both rosters use the same ten regions. P1 and its resuscitation room are separate selections so stakeholders can inspect either the larger treatment zone or the room itself.

The student acceptance run checked that each region fitted inside the viewport and stayed centered at 12,858 simulation seconds. Both models retained the playback time and edit history across all selections and the return to the full plan.

Use the original `simulated_arrivals.xlsx` supplied with the competition statement. The workbook stays in the source folder. `arrivals-audit.json` records its SHA-256 and the independent input counts.

## Reproduce the analysis

Run these commands from this directory. The scripts use Python with `openpyxl`.

```powershell
python audit_arrivals.py "C:\path\to\simulated_arrivals.xlsx"
python run_app_screens.py "C:\path\to\simulated_arrivals.xlsx"
python ed_sizing.py "C:\path\to\simulated_arrivals.xlsx" ed-sizing-results.json
```

`run_app_screens.py` builds the native LineSimulator models and runs them with the published desktop worker under `app`. You can also supply the worker's absolute path as the second argument. Re-running regenerates the `.model` files and `app-screen-results.json`. To inspect a model in the desktop app, open a generated `.model` file. Its arrival replay and service-time inputs are embedded.

The original native app screens cover walk-in triage and bed capacity in isolation. `ed_sizing.py` supplies the earlier integrated sizing analysis. The models under **Native ED patient paths** below implement integrated routing in LineSimulator. The competition statement names Arena and AnyLogic for official model submission.

## Read the results

- `app-screen-results.json` lists the model filenames and metrics. The bed wait tail in the report uses arrivals whose bed episode completed in the measurement window. The worker also reports mean waits measured at service start.
- `ed-sizing-results.json` lists the integrated scenarios by demand year and resource configuration. The proposed rollout uses two triage positions and a two-doctor P1 team. The Year 0 configuration is a baseline proxy for illustration because the case packet lacks the current facility roster, capacity and observed ED departures.
- `arrivals-audit.json` records demand, routing flags, the workbook checksum and growth projections independently of both simulations.

## Native ED floor plan

Open `ed-floor-plan-walkthrough.model` in the staged LineSimulator release at `build-evidence/R8-floor-plan-release/LineSimulator.exe`, then choose **View → Animation workspace**. The model embeds the supplied PNG and contains the traced waiting area, its wall and opening, and a linked Walk-in triage object. No measured scale was supplied, so calibration was tested with a sample distance and removed before saving the walkthrough.

The original and edited model produced identical simulation results, including 132,060 entries, 132,000 exits and 60 remaining in the model. The triage case has no Travel block. Recorded movement along a Travel path was tested separately with the existing regression fixture.

## Native ED patient paths

Open `ed-native-playback.model` in `build-evidence/R8-ed-patient-paths-final/LineSimulator.exe`. Choose **View → Animation workspace**, then **Play**. A blue **W** tracks a walk-in patient and an orange **A** tracks an ambulance arrival. The walk-in starts at the public entrance and the ambulance starts toward the dock 25 simulated seconds later. **10×** makes both entrance movements easy to follow. To see X-ray transport, use **600×** to reach about **58 minutes** of simulated time, then switch to **10×**. At **58:54** the first escorted patient starts a 70-second trip and reaches the only scanner. Hover the shared nurses pin near the nursing desk to see how many nurses are busy. The animation draws the patient marker during the escort. The model reserves a unit of the shared nurse pool for the trip.

The playback model reuses the acuity, testing and stay attributes of six workbook records on a deliberately staggered arrival schedule. It shows P1 interrupting P2 care, both forms of entry, diagnostic testing and boarding. The complete playback lasts 12 simulated hours. The study models replay the full 28-day period, and their animation retains the opening portion because the player bounds the recorded trace.

| Model | Arrival input | Doctors / nurses / exam rooms / beds / triage positions | P1 doctor team |
|---|---|---|---|
| `ed-native-current-all-doctor-p1.model` | 2,019 original arrivals | 5 / 4 / 5 / 18 / 1 | All 5 |
| `ed-native-year-5.model` | 2,456 arrivals, including seeded within-hour additions for compounded 4% growth | 6 / 3 / 5 / 16 / 2 | 2 |
| `ed-native-playback.model` | Six rescheduled workbook visits | 2 / 2 / 2 / 5 / 1 | All 2 |

Each input model embeds its arrival schedule and floor plan and opens without the original workbook. The capacities are constant staff and spaces available on duty during each run. The actual current roster and floor measurements are missing from the case materials. The floor plan and patient paths follow the Concordia team report (Figures 1–5) where consistent with the written case. Travel times are planning assumptions since no measured scale or walk times were supplied. The diagram uses one exam location to represent the shared room pool.

The written case governs clinical routing. All P1/P2 patients use an ED bed, including the 23 P2 rows with a false bed flag and zero hospitalization duration. Their missing durations are sampled from the observed positive P2 bed stays. Flagged P3 patients can be admitted after diagnosis. P4/P5 bed flags and P1/P2 test flags appear in the workbook and team report, and are omitted from this native routing policy. Blood draws happen before X-ray when both are needed. Blood-only patients proceed to lab and doctor review. The shared nurse is released after the draw and at the end of the escort. Lab turnaround and hourly boarding clocks use independent timers.

Urgent stabilization consumes the specified doctor team and one shared nurse together. P1 interrupts eligible lower-acuity doctor work when the ED bed and nurse are available. The restabilization check occurs after an hourly nursing round, and a round already in service can extend boarding. Short-stay boarding counts from the start of boarding after treatment. A bed remains allocated during travel to internal transfer or discharge. Walking paths do not impose hallway congestion. Open the flow blocks to inspect times and resource logic. Use the diagnostic and LOS outputs as single-run verification with administrative cutoff censoring, rather than as statistical evidence of target attainment.

```powershell
python generate_native_ed.py "C:\path\to\simulated_arrivals.xlsx"
python verify_native_ed.py "..\..\..\build-evidence\R8-ed-patient-paths-final\LineSimulator.Worker.exe"
python generate_native_ed.py "C:\path\to\simulated_arrivals.xlsx" --year 3 --doctors 5 --nurses 3 --rooms 5 --beds 15 --triage 2 --p1-team 2
```

The first command regenerates the saved models. The second reruns them and creates `native-ed-verification.json` with model hashes, first-doctor waits, outcomes and checks on the traced process. Use `--keep-csv <directory>` to keep detailed run logs. In desktop runs the Data collection blocks write CSV files beside the model. The last command generates a separate Year 3 file with the example capacities. Years 0–5 and capacity overrides are optional. The generated model also allows resource counts to be edited directly in LineSimulator.

## Waiting chairs and staffing shifts

Open a model from `annual-shifts` using `build-evidence/R8-ed-shifts-verified/LineSimulator.exe`. The two waiting rooms have independent chair pools. Patients try for a chair immediately and join the same clinical queue if all seats are occupied. The models distinguish standing episodes from people who stood at least once. A patient who stands initially remains standing for that waiting episode. This policy gives a conservative estimate of time spent standing when staff might otherwise offer a vacated seat. Hover the small seated and standing tally pins in each waiting room to see current counts during playback.

External chairs cover waiting before triage. Internal chairs cover waiting for an initial exam room, waiting for diagnostic results and a follow-up room, and admitted P3 patients waiting for an ED bed. Seats are freed on leaving the waiting area for the next available clinical space. Chair capacity does not gate treatment or delay a patient once that space is available. Occupancy starts and ends are logged for every episode. Full-window results come from those logs, so later peaks count even when playback has reached its trace limit.

Concordia report sections 4.2 and 6 give the proposed shift windows and chair starting points. This scenario uses the lower chair increments in its range of 1–2 external and 5–7 internal seats per year. Doctors' shift counts stay fixed in Years 1–2 and 3–4. The Year 5 counts start the next two-year staffing block. Two round-the-clock triage positions have two dedicated nurses. An assumed two-person general-nurse base covers 03:00–07:00, when the report's shift windows would otherwise leave general nursing uncovered. Additive scheduled nurse posts supplement that base. The staffing plan counts staff provided concurrently. It does not estimate hiring, FTEs, breaks, leave, or shift handover staffing. Staff already providing care at shift end finish their current task.

The clock starts at local midnight, aligned to the workbook arrival timestamps. Each model first repeats its 28-day demand as a burn-in, measures a second replay of the same 28 days, and allows seven subsequent days without new arrivals for the measured patients to finish. Years 1–5 are separate demand snapshots. They are not five continuous model years. Scheduled capacity follows the same daily calendar every day. Service times vary within the one seeded run. LOS means use completed visits. Target denominators include every measured arrival, and P1 readiness is evaluated both at the front door and on reaching the resuscitation area. Independent replications and shift validation are still needed before setting staffing contracts.

The Year 5 footprint scenario keeps the same demand, staffing and clinical layout as Year 5 and changes only chair counts. It takes the smaller of the chair-module count and the planning headcount less reserved companion/standing places. Its default inputs assume 180 net square feet external and 740 internal, 20 square feet per chair module including clearance, 15 net square feet per person, and reserved places for 3 and 12 people. This produces 9 and 37 chairs. The 3-external/5-internal stress model uses the same clinical flows and verifies that standing patients remain eligible for normal service. The footprint calculation sets a seat count. Overflow events show unmet seating demand. The model leaves physical overflow placement to a facilities plan. Verify actual net areas, exits, circulation, accessibility, and the applicable code before setting a room occupant limit.

```powershell
python -B generate_shift_ed.py "C:\path\to\simulated_arrivals.xlsx"
python -B run_shift_ed.py "..\..\..\build-evidence\R8-ed-shifts-verified\LineSimulator.Worker.exe"
```

The generator saves the roster and room assumptions in `annual-shifts/annual-shift-inputs.json`. The run script saves the cohort, seat-occupancy and target checks in `annual-shifts/annual-shift-results.json`. Use `--keep-csv <directory>` on the runner for the event and patient records.

## INDU 421 layout screening

In `build-evidence/R8-layout-optimization-release/LineSimulator.exe`, open `annual-shifts/ed-shifts-year-5.model`. Choose **View → Animation workspace**, expand **Layout study**, and choose **Open study** to load `layout-optimization/ed-year-5.layout-study.json`. Choose **Compare layouts**, then use **Show current** or **Show proposed**. This compares positions within the case's proposed image layout. The baseline is the current model layout. The rectangular slots are planning assumptions traced inside the outlined regions.

The study uses 17,224 directed patient trips from the native Year 5 simulation. It includes all timed Travel events of the 2,456 measured arrivals, including trips completed during the drain. Repeated moves count as separate trips. The nurse escort leg counts one patient trip and adds no independent nurse return trip. The simulation was rerun with a Data collection observer before each of the 22 Travel elements. The original and instrumented runs produced identical patient arrival, first-doctor, and exit records.

The only movable footprints are a seating module within the internal waiting room (16 × 16 plan-axis percent, minimum area 2.5% of the plan) and the pooled exam module inside the green care region (9 × 22.5 plan-axis percent, minimum area 2.0%). Each has three approved conceptual slots entirely within its traced region. The walk-in and ambulance access, triage, external waiting, X-ray, urgent care, resuscitation, boarding and two exits are fixed. Each selected footprint must fit within the drawn bounds and avoid overlap.

Across all nine feasible combinations, the best placement shifts the seating module northeast and the exam module southwest. The directed trip-weighted centroid score falls from **456,234.16 to 430,938.60 trip·plan-units** (**5.54%**). Screen units preserve the bitmap aspect ratio with plan width normalized to 100. The internal-wait-to-exam leg contributes the largest reduction, while the triage-to-internal-wait and exam-to-public-exit legs score worse under the proposed placement. This comparison uses a layout overlay separate from the ED clinical model. Measured walking routes, wait times, LOS, and circulation and access compliance require separate assessment.

```powershell
python -B build_ed_layout_study.py "..\..\..\build-evidence\R8-ed-shifts-verified\LineSimulator.Worker.exe"
```

The command rebuilds the study and `layout-optimization/ed-layout-evidence.json` from the same native ED model and checks the original and instrumented outputs. The evidence lists the per-path counts, all feasible assignments and the directed trip contributions. `layout-optimization/ed-layout-native-scorer.json` records the matching native solver results. To verify the study directly from the repository root, run:

```powershell
dotnet run --project tests/LayoutOptimization.Tests -c Release -- project/case-study/iise-2026/layout-optimization/ed-year-5.layout-study.json
```

### Named alternatives on the same ED flows

Load `layout-optimization/ed-year-5.native-verified.layout-alternatives.json` to compare the protected baseline and four saved options. All use the same 17,224 directed trips and aspect-adjusted, uncalibrated scoring units.

| Layout | Centroid score (trip·plan-units) | Reduction from baseline | Assignment |
|---|---:|---:|---|
| Baseline | 456,234.16 | — | Current model positions |
| Manual east | 446,330.56 | 2.17% | Move the seating module east |
| Exam pinned | 440,713.97 | 3.40% | Keep the exam module in its current slot and optimize seating |
| Centroid optimum | 430,938.60 | 5.54% | Seating northeast and exam southwest |
| South clearance | 431,847.66 | 5.35% | Seating northeast and a resized exam footprint pinned in place |

The South clearance option keeps an extra 0.5% of the image height free at the south edge of the exam footprint and scores 909.07 trip·plan-units higher than the centroid optimum. This represents conceptual flexibility on the drawing. A 9 × 22 rectangle passes both minimum linear dimensions and misses the 2.0% area requirement. Widening it to 9.1 gives 2.002% of the plan and satisfies the area requirement. The study rechecks the optimizer after approving this rectangle. The original southwest footprint wins the unrestricted search over all 12 approved combinations.

The native checker creates alternatives from the original version 1 study, scores them, exercises pins and rename/archive/restore, saves the file, and reopens it. Step-by-step checks and exact scores are recorded in `layout-optimization/ed-layout-alternatives-native-evidence.json`. The file cross-checks against an independent scorer and records hashes of the original study and underlying ED simulation model.

```powershell
dotnet run --file project/case-study/iise-2026/layout-optimization/verify_ed_layout_alternatives.cs -- project/case-study/iise-2026/layout-optimization
```

### Evening doctor coverage in Year 5

The current model schedules six doctors from 07:00 to 15:00, seven from 15:00 to 23:00 and four overnight. The evening relief alternative moves three doctor-hours from 12:00–15:00 to 17:00–20:00. It assumes a split shift of 07:00–12:00 and 17:00–20:00 can be rostered in place of one 07:00–15:00 shift. Both rosters provide 136 doctor-hours per day and use the same nursing schedules.

The student comparison uses the **Result details** hourly chart and the **First doctor contact recorded** wait measurement. Each patient contributes once according to their arrival hour. The single 63-day run at seed 2026 replays the same 28-day arrivals twice and allows seven days to finish care. Both scenarios have identical arrival times and recorded case attributes. The evening cohort was defined as 17:00 inclusive to 20:00 exclusive before comparing schedules.

| Arrival cohort | Recorded first contacts | Current mean wait (min) | Evening relief mean wait (min) |
|---|---:|---:|---:|
| Evening | 978 | 14.25 | 13.57 |
| Other hours | 3,934 | 12.28 | 12.46 |
| All hours | 4,912 | 12.67 | 12.68 |

To repeat the comparison in the packaged app, choose **File → Open example: Year 5 ED — current shifts**, then **Run simulation → Result details → Compare evening relief shifts**. The **Scenario comparison** table shows the current and relief mean, signed change and number of observed first contacts for each arrival hour. Expand **Hourly staffing comparison** to compare doctors or general nurses. The largest improvement was 0.91 minutes for 17:00–18:00 arrivals. The largest increase was 0.82 minutes for 14:00–15:00 arrivals.

The native student check drives these menu and button actions. It checks the two case files bundled with the app, the interpreted time intervals and the hourly figures against the patient-record evidence. Its output is `evening-shift-comparison/student-comparison-check.json`.

```powershell
dotnet run --project tests/ResourceWorkspace.Tests -c Release -- --student-comparison project/case-study/iise-2026
```

In this replay the alternative improves evening waits by about 41 seconds per patient. The longest mean time from arrival to first doctor contact still occurs for 18:00–19:00 arrivals. Their mean falls from 15.37 to 14.67 minutes. Other hours average 11 seconds longer. Applying the alternative in practice depends on split-shift availability.

The models are `annual-shifts/ed-shifts-year-5.model` and `evening-shift-comparison/ed-shifts-year-5-evening-relief.model`. The test checks the hourly data displayed for doctors and general nurses against the worker output and individual patient observations. Run it from the repository root to reproduce the comparison.

```powershell
dotnet run --project tests/ResourceWorkspace.Tests -c Release -- --hourly-compare project/case-study/iise-2026/annual-shifts/ed-shifts-year-5.model project/case-study/iise-2026/evening-shift-comparison/ed-shifts-year-5-evening-relief.model project/case-study/iise-2026/evening-shift-comparison/hourly-results.json
```

## Recording resource utilization in a model

Open the **Patient outcomes** data collection block in either Year 5 shift model. Its **Columns** list includes examples for doctors and general nurses. Enter one expression per line. The fields after the expression specify the CSV heading, unit and decimal places.

```text
ResourceUtilization("Doctors by shift") | Doctors utilization to date | % | 6
ResourceUtilization("General nurses by shift", 18) | General nurses 18h utilization to date | % | 6
```

The first expression divides measured busy unit-hours by staffed unit-hours from the end of warm-up to this patient�s collection time, within the current repeat. The second uses only the 18:00�19:00 model-clock interval across the measured days so far. An empty cell means the resource has had zero staffed exposure in the selected period. The report uses the same ratio over the full measured horizon, pooling busy and staffed time across repeats.

The patient outcomes CSV also records queue waiting after ED arrival and cumulative waiting including the remaining delay for diagnostic results. Time to first doctor and total length of stay are separate measures. To repeat the student comparison from the repository root, run the following command.

```powershell
dotnet run --project tests/ResourceWorkspace.Tests -c Release -- --student-utilization project/case-study/iise-2026
```
