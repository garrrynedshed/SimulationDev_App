# Inspect random arrivals

A receiving desk uses one inspector for randomly arriving parts. Decide whether to test another inspector. Compare the 90th-percentile completed queue wait against an illustrative **120 s** target and estimate offered load from the model means (45 ÷ 60 = **75%**). Compare the queue wait with total time in line and watch where parts wait.

Run settings: 0.5 h, 0 h warm-up, 3 repeats, seed 1.

Open **File → Samples → Arrival recording and analysis** and run the full simulation. In **Analysis → Recording analysis…**, select **Completed inspections** (`completed-inspections.csv`), **Queue wait**, and **Empirical CDF**. Record whether your 90th percentile uses one repeat or **All (pooled)**. For admission gaps, select **Admitted arrivals** (`admitted-arrivals.csv`), **Admission time**, and **Timestamp gaps**. In repeat 1 playback, watch the Inspect part queue and Inspector occupancy.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Demand | Create | Parts arrive: At random times<br>First arrival: After the first interval<br>One part every: 60 s | Starts inspection arrivals; the exponential input represents gaps rather than service. | Admitted arrivals |
| Admitted arrivals | Data collection | Output file (.csv): admitted-arrivals.csv<br>Columns: LineEntry &#124; Admission time &#124; s<br>Repeats to record: all<br>CSV style: standard | Use the recorded admission timestamps to calculate within-repeat gaps. | Inspect part |
| Inspect part | Process | Resource mode: single<br>Resource: Inspector<br>Work takes: 45 s<br>Work time varies: Fixed | Applies work or a delay and manages resources per the action. | Completed inspections |
| Completed inspections | Data collection | Output file (.csv): completed-inspections.csv<br>Columns: WaitingTime &#124; Queue wait &#124; s<br>ElapsedInLine &#124; Time in line &#124; s<br>Repeats to record: all<br>CSV style: standard | Use the recorded service, queue or elapsed time for the question being studied. | Finished |
| Finished | Dispose | Count as: output | Counts good output completed within the run. | — |
| Inspector | Resource | Capacity: 1 | Provides shared capacity or scheduled staffing to requesting blocks. | — |
