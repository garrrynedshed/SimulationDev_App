# Test fitted ambulance arrivals

Decide whether the current roster’s results change when ambulance timing changes. Use **File → Samples → Year 5 ED — fitted ambulance arrivals**. Inspect the fitted exponential gaps with mean **9,403.47 s** (about **156.7 min**) and compare completed visits and time to first doctor with the fixed replay. The bundled seed produced **4,912 completed visits**.

Run settings: 1512 h, 0 h warm-up, 1 repeat, seed 2026.

Run the fitted and current-shifts models separately and review **Result details** after each run. Save practice copies in separate writable folders since some CSV names are shared. Use repeat 1 playback and **Zoom to area → Ambulance dock** to follow an ambulance arrival if one occurs within the recording. The lower-edge patient pictures are an arrival-mode key. The seed is stored in the model and has no Run settings control in this build. This walkthrough compares the results for seed **2026**.

The ED model adapts the Concordia team’s IISE 2026 case to Line Simulator. Staff rosters, clinical routing checks and assumed travel times are described in the repository’s IISE 2026 case study at `project/case-study/iise-2026/README.md`. The three sample files share the same 139 named blocks.

See the [shared ED block inventory](year-5-ed-blocks.md) for all block inputs and downstream links. The table below lists scenario-specific values when they differ.

The Walk-in stream still replays the fixed rows. The Ambulance arrival clock preserves the first-arrival and replay-boundary gaps, then draws other gaps from EXPONENTIAL(9403.466666666665) seconds. Patient attributes continue to come from the replay rows. Check the fit in **Saved Distributions**.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Doctors by shift | Resource | Capacity: 0<br>Staffing schedule: 07:00-15:00 6<br>15:00-23:00 7<br>23:00-07:00 4 | Provides the hourly roster consumed by routine and urgent care. | — |
| General nurses by shift | Resource | Capacity: 2<br>Staffing schedule: 07:00-19:00 1<br>09:00-21:00 1<br>11:00-23:00 2<br>15:00-03:00 2 | Provides shared nurses for bedside care, blood draws and escorts. | — |
| Walk-in arrival clock | Station | Cycle time: formula that replays 2,200 walk-in gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules the walk-in replay gaps independently of patient care. | Walk-in patient attributes |
| Ambulance arrival clock | Station | Cycle time: IF(ReplaySerial>512,2419200,IF(ReplaySerial=1,17340,IF(ReplayIndex=1,21316,EXPONENTIAL(9403.466666666665)))) s<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules ambulance gaps independently of patient care. | Ambulance patient attributes |
