# Audit a two-station line

One rack position separates a 30 s upstream station from a 50 s downstream station. Decide whether to test more rack capacity or faster S2 service. Confirm **10 S1 departure rows and 8 finished rows** in repeat 1. Join the recordings on Serial, and compare time blocked after S1 completes with rack wait before S2.

Run settings: 0.12 h, 0 h warm-up, 2 repeats, seed 1.

Open **File → Samples → Data Collection**, run the full simulation, then choose **Analysis → Recording analysis…**. Select **S1 departures** (`s1-departures.csv`) and **Finished parts** (`finished-parts.csv`) from **Recording file or current-model output**. To join the CSVs on **Serial**, save a practice copy to a writable folder before running and open both files in a spreadsheet. In the separate repeat 1 animation, follow S1 → S1 departures → Rack → S2, then watch Finished parts and Out. Watch for S1 blocking when the one-position Rack is full. Assign and Data collection blocks record values without adding travel time.

To record more values, save a practice copy and select a Data collection block. Each entry is one CSV column. Under **Add an entry**, set **Show** to **My names** for your variables, attributes and formulas, or to **Built-in names** for values the simulation calculates, then search and choose **Add entry**. To record a formula that draws random numbers, save its value in an attribute with Assign and record the attribute.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| In | Create | Parts arrive: Always available | Supplies the first downstream block. | Number part |
| Number part | Assign | Assignments: Count = Count + 1<br>Serial = Count<br>EnterTime = TimeNow | Updates the named run variables or entity attributes. | S1 |
| S1 | Station | Cycle time: 30 s<br>Cycle time varies: Fixed<br>Changeover time varies: Fixed | Works on one entity at a time. | Stamp departure |
| Stamp departure | Assign | Assignments: LeftS1 = TimeNow | Updates the named run variables or entity attributes. | S1 departures |
| S1 departures | Data collection | Output file (.csv): s1-departures.csv<br>Columns: Serial<br>LeftS1 &#124; Left S1 &#124; s<br>Repeats to record: first<br>CSV style: standard | Records each passing part with its repeat, time and ID. | Rack |
| Rack | Buffer | Holds: 1 | Shows when the one-part rack is full and S1 is blocked. | Stamp start |
| Stamp start | Assign | Assignments: StartS2 = TimeNow | Updates the named run variables or entity attributes. | S2 |
| S2 | Station | Cycle time: 50 s<br>Cycle time varies: Fixed<br>Changeover time varies: Fixed | Works on one entity at a time. | Calculate times |
| Calculate times | Assign | Assignments: Blocked = LeftS1 - EnterTime - 30<br>BufferWait = StartS2 - LeftS1<br>TimeInLine = TimeNow - EnterTime | Updates the named run variables or entity attributes. | Finished parts |
| Finished parts | Data collection | Output file (.csv): finished-parts.csv<br>Columns: Serial<br>Count<br>EnterTime<br>Blocked<br>BufferWait<br>TimeInLine &#124; Time in line &#124; s<br>Repeats to record: first<br>CSV style: standard | Records each passing part with its repeat, time and ID. | Out |
| Out | Dispose | Count as: output | Counts completed individual parts. | — |
