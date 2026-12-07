# Student verification work for R2, R5 and R8

## R2 offline twin validation

The agreed test compares simulated throughput against actual throughput across two weeks held out from model setup. The project records mention customer time studies. The student has neither the underlying observations nor the matching production, shift and downtime records. The calculation below uses synthetic counts. [R2 requirement](requirements.md#r2-offline-digital-twin-of-a-real-production-line)

| Input | Fields to request or verify |
|---|---|
| Line and product definitions | Line and station IDs, route and product family, resource and buffer capacities, reporting unit |
| Time study | Station, product, observed duration and unit, observation timestamp, sample count, flags distinguishing cycle time from waiting or downtime |
| Production counts | Timestamp with time zone, line, product, unique completion or interval ID, quantity of good units, scrap and rework, measurement point |
| Shift calendar | Planned start and end timestamps, planned breaks and closures, staffing or active equipment |
| Stops and changeovers | Asset, start and end timestamps, cause, planned flag, and from/to product for changeovers |
| Demand and starting state | Releases by product and time, starting work in process by station or buffer, equipment state at the window boundary |

1. Select two consecutive holdout weeks with complete logs before fitting. Fix the production boundary, clock, output point and what constitutes a good unit. Use half-open windows so a completion at the boundary is counted once.
2. Reconcile records by line, product and time. Check duplicates, timestamp offsets, overlaps, missing shifts and units. Flag gaps before scoring. Fit cycle times, downtime and changeover assumptions using earlier observations only. Record the model version, input snapshot, random seeds and replication count before opening holdout output.
3. Initialize with the independently recorded boundary state or simulate a lead-in using earlier data. Any holdout schedule, product mix or other known inputs used as scenario conditions must be listed. Feeding actual holdout stops into the simulation makes it a conditional replay, so preserve that distinction when interpreting the result. Keep holdout completions out of model inputs and fitting.
4. Count good units passing the same line-exit point in each run and in the actual log. Use the same scheduled production hours for both rates, including downtime during scheduled production. Confirm the treatment of planned breaks and closures before scoring. Calculate pooled two-week throughput as total good units divided by total scheduled hours. Keep weekly rates for diagnosis and report the simulation mean and replication uncertainty.
5. Calculate absolute relative error as `100 × |simulated rate − actual rate| / actual rate`. The pooled result meets the threshold at 5% or less. Zero actual output or zero exposure makes this relative test undefined. If the result prompts recalibration, reserve a fresh holdout for the next independent validation.

Synthetic check. Week 1 has 40 scheduled hours, 1,000 actual good units and a simulated mean of 980. Week 2 has 30 hours, 600 actual units and a simulated mean of 572. Pooled actual throughput is `1600 / 70 = 22.8571` units/hour. Simulated throughput is `1552 / 70 = 22.1714` units/hour. The absolute error is 3.00%, so this example passes. With 1,519 simulated units over the same 70 hours, the error is 5.0625% and fails. Score with full precision.

## R5 no-code reference case

Use a temporary batch and separate-originals case to extend the coverage documented for resource sets and material handling. This is an independently calculated reference fixture. No Arena or Windows run has been performed for this fixture. In the inspected source, the native toolbox registry has neither block. The existing `Batch and Separate.doe` test exercises import preview. A native model run is blocked until temporary Batch and Separate Originals are available. [R5 requirement](requirements.md#r5-arena-style-elements-in-one-windows-application) · [Toolbox registry](../src/LineSimulator.Model/ElementTypes.cs) · [DOE preview test](../tests/DoePreview.Tests/Program.cs)

- Create six parts at 0, 1, 2, 3, 4 and 5 minutes, with no further arrivals. Temporarily batch by count, three parts per group. Hold each assembled batch for two minutes in a Process configured for delay only. Separate the original members and send them to Dispose. Run for ten minutes with no warm-up.
- The third arrival completes the first batch at minute 2. It separates at minute 4. The sixth arrival completes the second batch at minute 5. It separates at minute 7. The expected disposal times are `4, 4, 4, 7, 7, 7`, with six original parts and two batch-service completions. The mean time in the system is `(4 + 3 + 2 + 4 + 3 + 2) / 6 = 3` minutes. If the model editor cannot express temporary batches and separation of original members, record the missing setting and retain the hand result as the reference.
- For coursework context, the INDU 311 Practice conveyor example's output report shows 52 arrivals, 50 departures and one replication ending at 55.404637 hours. That report provides an example of comparing entity counts at a cutoff. It gives no evidence about the batch fixture. [INDU 311 Practice report](<F:/Concordia/FALL 2023/INDU 311/Practice/conveyor_exampleV2.out>)

## R8 planned animation evidence

Use a fresh copy of the five-station line with a floor plan and a fixed seed. Time the no-code setup from opening the model to the first usable playback. Use the agreed 30-minute limit. For each pause, record the actual simulation time and trace sequence, capture the animation, and compare queue membership and lengths, entity positions on their assigned paths, and station states against the trace at that time. If a state is absent in the sample, use a documented fixture variant that forces it. [R8 requirement](requirements.md#r8-animation-section-to-show-how-operations-flow)

| Pause | Trace anchor |
|---|---|
| 1 | Initial state before the first arrival |
| 2 | First part starts processing |
| 3 | First part is halfway through a timed transfer |
| 4 | First queue entry while its station is busy |
| 5 | Buffer first reaches capacity |
| 6 | Upstream station first blocks with a completed part |
| 7 | Station first enters downtime |
| 8 | First repair completes and the station resumes or waits |
| 9 | Product changeover begins |
| 10 | Part exits and the downstream queue or station state reflects that event |

Record the playback convention for tied events and the displayed-to-plan position tolerance before the run. Compare identical seeded runs with animation on and off, then close Animation during another run and verify the final output against the baseline. For performance, use a separate fixture with 500 parts concurrently visible and moving for the measurement interval. On the customer's PC record build, hardware, display size, playback speed and visible moving count. After a 10-second warm-up, measure rendered frames and elapsed wall time over 60 seconds. Compare sustained FPS with the agreed 30 FPS threshold and report slow frames to reveal stutter. Repeat on the same setup so the result can be reproduced. All R8 checks in this section are planned.
