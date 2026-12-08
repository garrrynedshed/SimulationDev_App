# Test evening doctor relief

Decide whether to move one doctor from 12:00–15:00 to 17:00–20:00 while keeping **136 doctor-hours/day**. Use Result details and the current replay for comparison. The same **978** evening arrivals averaged **13.57 min**, down from **14.25 min**, while other hours averaged **12.46 min**, up from **12.28 min**. Both cases recorded **4,912** completed visits. Check hour-level tradeoffs before drawing staffing conclusions.

Run settings: 1512 h, 0 h warm-up, 1 repeat, seed 2026.

Open **File → Samples → Year 5 ED — evening relief shifts**. Run the current-shifts sample and this sample separately. In **Result details**, compare the waits for hours **17, 18 and 19** with other hours. Each case has its own output filenames. Use **Run → Run & watch repeat 1** for the clinical floor plan. The lower-edge patient pictures are an arrival-mode key. The bounded recording may end before a staffing transition, so use the full hourly results for the comparison.

The ED model adapts the Concordia team’s IISE 2026 case to Line Simulator. Staff rosters, clinical routing checks and assumed travel times are described in the repository’s IISE 2026 case study at `project/case-study/iise-2026/README.md`. The three sample files share the same 139 named blocks.

See the [shared ED block inventory](year-5-ed-blocks.md) for all block inputs and downstream links. The table below lists scenario-specific values when they differ.

The evening-relief file uses distinct CSV output filenames so the comparison can be run beside the baseline.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Doctors by shift | Resource | Capacity: 0<br>Staffing schedule: 07:00-15:00 5<br>07:00-12:00 1<br>17:00-20:00 1<br>15:00-23:00 7<br>23:00-07:00 4 | Provides the hourly roster consumed by routine and urgent care. | — |
| General nurses by shift | Resource | Capacity: 2<br>Staffing schedule: 07:00-19:00 1<br>09:00-21:00 1<br>11:00-23:00 2<br>15:00-03:00 2 | Provides shared nurses for bedside care, blood draws and escorts. | — |
| Walk-in arrival clock | Station | Cycle time: formula that replays 2,200 walk-in gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules the walk-in replay gaps independently of patient care. | Walk-in patient attributes |
| Ambulance arrival clock | Station | Cycle time: formula that replays 256 ambulance gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules ambulance gaps independently of patient care. | Ambulance patient attributes |
