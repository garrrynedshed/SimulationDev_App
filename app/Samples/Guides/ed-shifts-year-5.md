# Establish the Year 5 ED baseline

Establish where patients wait under the current staffing assumptions before testing an alternative roster. Use **File → Samples → Year 5 ED — current shifts**. The fixed replay benchmark is **4,912 completed visits** and an evening mean of **14.25 min** to first doctor for **978** arrivals from 17:00 to 20:00. Follow ambulance and walk-in entries, then compare chair occupancy and standing wait.

Run settings: 1512 h, 0 h warm-up, 1 repeat, seed 2026.

Use **Run → Run simulation** and **Result details** for completed visits and hourly first-doctor waits. Separately choose **Run → Run & watch repeat 1** and use **Zoom to area** to inspect **Ambulance dock**, **Triage** or **Internal waiting**. The patient pictures near the lower edge are a key for the two arrival modes. Use the animated bed count on the plan for occupancy. The bounded scene illustrates patient flow. Use full-run results for the waiting-time and visit totals.

The ED model adapts the Concordia team’s IISE 2026 case to Line Simulator. Staff rosters, clinical routing checks and assumed travel times are described in the repository’s IISE 2026 case study at `project/case-study/iise-2026/README.md`. The three sample files share the same 139 named blocks.

See the [shared ED block inventory](year-5-ed-blocks.md) for all block inputs and downstream links. The table below lists scenario-specific values when they differ.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Doctors by shift | Resource | Capacity: 0<br>Staffing schedule: 07:00-15:00 6<br>15:00-23:00 7<br>23:00-07:00 4 | Provides the hourly roster consumed by routine and urgent care. | — |
| General nurses by shift | Resource | Capacity: 2<br>Staffing schedule: 07:00-19:00 1<br>09:00-21:00 1<br>11:00-23:00 2<br>15:00-03:00 2 | Provides shared nurses for bedside care, blood draws and escorts. | — |
| Walk-in arrival clock | Station | Cycle time: formula that replays 2,200 walk-in gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules the walk-in replay gaps independently of patient care. | Walk-in patient attributes |
| Ambulance arrival clock | Station | Cycle time: formula that replays 256 ambulance gaps per 28-day period, in seconds<br>Cycle time varies: formula<br>Changeover time varies: Fixed | Schedules ambulance gaps independently of patient care. | Ambulance patient attributes |
