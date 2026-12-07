# Recording analysis acceptance

From the repository root on Windows, run:

```powershell
dotnet run -c Release --project tests/Analysis.Tests
```

For a manual check, open `app/Samples/arrival-analysis.model` in the published application and run it. Choose **Analysis > Recording analysis** and select **Admitted arrivals** from the current-model output list. Choose **Time (s)** or **Admission time (s)**, **Timestamp gaps**, and **Empirical CDF**. The three repeats yield 79 observed gaps. Select **Completed inspections**, **Queue wait (s)** or **Time in line (s)**, **Column values**, and **Time series** to inspect one repeat at a time.

| Published sample model | Files written beside the model | Cutoff check |
| --- | --- | --- |
| `app/Samples/arrival-analysis.model` | `admitted-arrivals.csv`, `completed-inspections.csv` | Three 1,800 s repeats with seed 1 produce 82 admissions, 74 completions, and 8 parts still inside overall. |
| `app/Samples/data-collection.model` | `s1-departures.csv`, `finished-parts.csv` | Recording covers the first repeat. At 432 s, 10 parts have left S1 and 8 have finished the line. |

The editable demo source is `samples/arrival-analysis.model`. The application project copies it to `Samples/arrival-analysis.model` on build and publish. It models exponential source demand averaging 60 s, a sampled first arrival, an unlimited FIFO queue and one inspector with 45 s service. The collector after Create records admitted arrivals. Blocking between Create and a collector can delay or omit admissions by the cutoff. The queue in this sample accepts every admitted part. The engine records events strictly after the warm-up boundary.

The automated test runs copies of both models in a temporary directory. It opens the WPF window via the production menu, exercises the graph controls, renders them, and checks the resulting CSVs and the hand-worked distribution. The input limits are 8 MiB, 128 columns, and 300,000 data cells per file. The analysis uses all accepted observations.

## Distribution fitting

From **Analysis > Recording analysis**, open an output from `samples/distribution-fit.model`. Choose **Distribution fit** and select a time-valued column. For admissions, choose **Timestamp gaps**. For inspections, choose **Column values** and **Inspection service (s)**. The initial fits are ranked by maximum CDF distance (KS), then by histogram total variation (TV) including the two tails. The curves show expected counts in a moving interval the width of one histogram bin. All accepted events in the chosen repeat selection carry equal weight.

Choose a family and edit its parameters in recording units, separated by semicolons. Selecting the target displays both the source measurement and the model parameter. **Apply** performs one undoable edit. Queue wait and total elapsed time display a warning when targeting Process service. Recognized clock headings and recorder timestamp fields require differencing.

Run the regular suite to exercise both targets. To also save the service-fit view from the real WPF window:

```powershell
dotnet run -c Release --project tests/Analysis.Tests -- --capture-fit build-evidence/analysis/distribution-fit.png
```

The tests read `app/Samples/fit-arrivals.csv` and `app/Samples/fit-service.csv` and use temporary copies for model changes and worker output.
