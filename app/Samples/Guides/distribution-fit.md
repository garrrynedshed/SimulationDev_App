# Fit inspection durations

An inspection job has variable service. Choose a family that represents its service durations for another model. Fit **Inspection service (s)** from fit-service.csv and compare candidate overlays against the observed distribution. The model generates durations in **15–70 s**, with a triangular mode of **35 s**. Use the separate arrivals file to study interarrival gaps by repeat.

Run settings: 8 h, 0 h warm-up, 3 repeats, seed 1.

Open **File → Samples → Distribution fitting** and run the full simulation. In **Analysis → Recording analysis…**, select **Completed inspections** (`fit-service.csv`), **Inspection service**, **Column values** and **Distribution fit**. Compare the candidate curves and fit scores. To study the arrival gaps separately, select **Admitted arrivals** (`fit-arrivals.csv`) and **Timestamp gaps**. The animation replays repeat 1. The fit uses the CSV observations selected in Recording analysis.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Demand | Create | Parts arrive: At random times<br>First arrival: After the first interval<br>One part every: 60 s | Starts inspection arrivals; the exponential input represents gaps rather than service. | Admitted arrivals |
| Admitted arrivals | Data collection | Output file (.csv): fit-arrivals.csv<br>Columns: LineEntry &#124; Admission time &#124; s<br>Repeats to record: all<br>CSV style: standard | Use the recorded admission timestamps to calculate within-repeat gaps. | Inspect part |
| Inspect part | Process | Resource mode: single<br>Resource: Inspector<br>Work takes: TRIANGULAR(15,35,70) s<br>Work time varies: formula | Applies work or a delay and manages resources per the action. | Completed inspections |
| Completed inspections | Data collection | Output file (.csv): fit-service.csv<br>Columns: WorkingTime &#124; Inspection service &#124; s<br>WaitingTime &#124; Queue wait &#124; s<br>ElapsedInLine &#124; Time in line &#124; s<br>Repeats to record: all<br>CSV style: standard | Use the recorded service, queue or elapsed time for the question being studied. | Finished |
| Finished | Dispose | Count as: output | Counts good output completed within the run. | — |
| Inspector | Resource | Capacity: 1 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
