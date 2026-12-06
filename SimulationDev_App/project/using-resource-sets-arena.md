# Using Resource Sets — Arena comparison ensemble

On 2026-12-06, Rockwell SIMAN 16.20.00 completed 100 eight-hour replications from the verified Arena Smarts export. **Mean throughput was 480.62 completed orders per run (60.08 per hour)**. The original single run completed 469 orders. Its throughput, arrivals and five seizure counts matched ensemble replication 1 exactly. It contributes one observation to the ensemble.

## Eight-hour comparison values

Throughput is `System.NumberOut`, arrivals are `Entity 1.NumberIn`, and each member count is its `NumberSeized`. A seizure counts when service starts. A completion counts when the order exits.

| Count per run | Original run | Mean (100 runs) | Sample SD | Observed min–max | 95% CI for mean |
|---|---:|---:|---:|---:|---:|
| Completed orders | 469 | 480.62 | 22.01 | 428–537 | 476.25–484.99 |
| Arrivals | 470 | 481.52 | 22.10 | 428–538 | 477.14–485.90 |
| Jane seizures | 94 | 96.64 | 4.50 | 86–110 | 95.75–97.53 |
| Sam seizures | 95 | 96.50 | 4.46 | 86–107 | 95.62–97.38 |
| Pete seizures | 94 | 96.30 | 4.34 | 85–107 | 95.44–97.16 |
| Mary seizures | 94 | 96.15 | 4.43 | 85–107 | 95.27–97.03 |
| Joe seizures | 93 | 95.93 | 4.50 | 85–108 | 95.04–96.82 |

SD measures run-to-run variability. I calculated each marginal confidence interval from the 100 per-replication counts using the sample SD and Student's t with 99 degrees of freedom (`mean ± 1.984217 × SD / 10`). The intervals estimate individual Arena means. For an independently seeded app ensemble, estimate the mean difference and include sampling uncertainty from both engines. The member counts within one run share the same arrival stream.

## Conditions to match in the app

Use one arrival at time zero, exponential interarrival times averaging one minute, a FIFO queue, and triangular service times with minimum 0.5, mode 1 and maximum 1.5 minutes. Each order seizes one operator from the ordered set Jane, Sam, Pete, Mary, Joe using cyclical selection and releases that operator after service. Each operator has capacity one. End at eight hours and count completions at the cutoff. Across all 100 runs, completions never exceeded seizures and seizures never exceeded arrivals. The mean gap between arrivals and completions was 0.90 orders per run.

## Run and evidence

Source model: installed Smarts example `Resources\Using Resource Sets.doe`. The source export, DOE hash and original run are documented in [the four-model Arena report](arena-set-tests.md). The ensemble ran in a new directory using Rockwell's installed Training/Evaluation batch executables. The model file matched the verified export byte for byte. The only experiment-file edit was changing the first argument of `REPLICATE` from 1 to 100. The eight-hour horizon and the system and statistics initialization flags stayed in effect. SIMAN managed the replications in one invocation with its existing random-stream settings. No app runs or seed-by-seed alignment were used.

Both evidence directories are under `C:\Users\gnach\.codex\visualizations\2026\12\06\01a24cb5-26a7-73f1-b7dd-caf8eb9861e3\arena-sets\live-25caaed79d6b4ad8b599ce6f33982470`.

| Evidence | Directory and files |
|---|---|
| Original single replication | `Using Resource Sets SIMAN` — `test.mod`, `test.exp`, `test.out` |
| 100-replication ensemble | `Using Resource Sets ensemble 100` — same three filenames, plus [per-replication CSV](<C:/Users/gnach/.codex/visualizations/2026/12/06/01a24cb5-26a7-73f1-b7dd-caf8eb9861e3/arena-sets/live-25caaed79d6b4ad8b599ce6f33982470/Using Resource Sets ensemble 100/replications.csv>) and [raw Arena report](<C:/Users/gnach/.codex/visualizations/2026/12/06/01a24cb5-26a7-73f1-b7dd-caf8eb9861e3/arena-sets/live-25caaed79d6b4ad8b599ce6f33982470/Using Resource Sets ensemble 100/test.out>) |

From the ensemble directory, the command sequence was `model.exe test`, `expmt.exe test`, `linker.exe test test test`, then `siman.exe test`, accepting default output names. The compiler and linker logs reported zero errors and warnings. The runtime reported completion. The CSV contains the seven count fields for each of the 100 consecutively numbered eight-hour replications in the raw report.

| File | SHA-256 |
|---|---|
| Shared model input | `70B0463578534A9070C84F84A76B09BB2B8FFABD27CDE63A12408FCD932B73E2` |
| Original experiment | `1837C5E2AB12D00D180109E80FC3499451FDD651D06E493D1EADE7999F6A81F6` |
| Ensemble experiment | `70A62DE77E1E97C9315D2E6121E853595058FF81C1DCED7D97451E93456BF02D` |
| Original report | `0AE0A831147DB0D718F8FB5943766A92FEBA478211FD67B3E2E4D4D4428B90FD` |
| Ensemble report | `997905BB206EBF3D4548B257EC27A7A77063B4C89824385AD006697E6684C2D0` |
