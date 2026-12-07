# Using Resource Sets — published app and Arena

Headless study through the published DoeImport.TryRead entry point and LineSimulator.Worker.exe. Every reported app observation came from a separate worker process and matched a direct baseline run in the same published production engine. The DOE retained SHA-256 `B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB`.

The run began empty with zero warm-up. Every replication ended at eight hours. The app used imported seed 1 for the single run and seeds 2 through 101 for the 100 independent replications. Each fresh worker used replication index zero and separate arrival and service streams. The Arena ensemble includes its published first run. There is no paired random-number assumption between engines. Selections count service starts, including unfinished service at cutoff.

## Single eight-hour replication

| Measure | App | Published Arena | App − Arena |
|---|---:|---:|---:|
| Arrivals | 470 | 470 | 0 |
| Departures | 469 | 469 | 0 |
| Throughput (orders/h) | 58.625 | 58.625 | 0 |
| Jane selections | 95 | 94 | +1 |
| Sam selections | 95 | 95 | 0 |
| Pete selections | 93 | 94 | -1 |
| Mary selections | 94 | 94 | 0 |
| Joe selections | 93 | 93 | 0 |

## Independent replication means

Each engine contributes 100 eight-hour observations. Brackets give marginal 95% Student t confidence intervals. The difference uses an independent-sample Welch interval. Departures and throughput describe the same output in different units.

| Measure | App mean [95% CI] | Arena mean [95% CI] | App − Arena [95% CI] | Difference from Arena mean |
|---|---:|---:|---:|---:|
| Arrivals | 481.540 [476.669, 486.411] | 481.520 [477.135, 485.905] | 0.020 [-6.494, 6.534] | 0.00% |
| Departures | 480.560 [475.678, 485.442] | 480.620 [476.253, 484.987] | -0.060 [-6.571, 6.451] | -0.01% |
| Throughput (orders/h) | 60.070 [59.460, 60.680] | 60.078 [59.532, 60.623] | -0.008 [-0.821, 0.806] | -0.01% |
| Jane selections | 96.770 [95.794, 97.746] | 96.640 [95.748, 97.532] | 0.130 [-1.184, 1.444] | 0.13% |
| Sam selections | 96.550 [95.587, 97.513] | 96.500 [95.616, 97.384] | 0.050 [-1.249, 1.349] | 0.05% |
| Pete selections | 96.290 [95.306, 97.274] | 96.300 [95.438, 97.162] | -0.010 [-1.310, 1.290] | -0.01% |
| Mary selections | 96.020 [95.026, 97.014] | 96.150 [95.270, 97.030] | -0.130 [-1.449, 1.189] | -0.14% |
| Joe selections | 95.910 [94.932, 96.888] | 95.930 [95.037, 96.823] | -0.020 [-1.336, 1.296] | -0.02% |

8 of 8 measures met the R5 ±5% margin at the individual-metric level. For each measure, the lower 95% confidence bound for app − 0.95 × Arena must exceed zero and the upper bound for app − 1.05 × Arena must fall below zero. These intervals carry no simultaneous-coverage adjustment.

## Source sensitivity

Changing the sole interarrival expression in the verified SIMAN model from `EXPO(1)` to `EXPO(2)` minutes produced a native interarrival mean of 120 seconds. With the same seed, replication index and eight-hour experiment, arrivals went from 470 to 226, departures from 469 to 225, and throughput from 58.625 to 28.125 orders/h. The published importer translated the edited .mod with a byte-identical .exp sibling. The published worker also reproduced the changed counts. Only the temporary model copy was edited.

## Evidence and reproduction

The harness reads each replication's counts directly from both hash-verified SIMAN reports and checks all seven original counts and ensemble means against the student's summary. It checks mass balance in every app run and bounds service starts between departures and arrivals in both engines. This comparison covers one eight-hour model and aggregate counts. Event-by-event identity and other DOE models remain untested. [Published Arena reference](../../project/arena-set-tests.md) · [Student replication summary and raw evidence](../../project/using-resource-sets-arena.md)

Published application DLL SHA-256 `3D22A2E58AABA6A522FC305882D44600E156A0B1B161BF2374CBE30AD2EFD2EA`. Production engine DLL SHA-256 `B08910FDACA5C06895FECB68BE8C365F93B942E75DF90B739827665A1028F31D`.

From the repository root in an interactive Windows session with the reference DOE and the original and ensemble SIMAN evidence directories available:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet publish src/LineSimulator.App -c Release -o tests/ArenaComparison/bin/published
dotnet run -c Release --project tests/ArenaComparison
```
