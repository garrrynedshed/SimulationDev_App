# First runs in Line Simulator for Windows

Open the repository's [app folder](../app/) in File Explorer and double-click **LineSimulator.exe**. Keep the executable, companion files and **Samples** folder together. Both examples use existing models and need no programming.

## Find the bottleneck in a five-station line

1. In Line Simulator, choose **File → Open…** or press **Ctrl+O**. Open [five-station-line.model](../src/LineSimulator.Model/Samples/five-station-line.model) from `src\LineSimulator.Model\Samples` in the repository.
2. In **Model**, trace the connections from arrivals through S1 to S5 and on to the output. Keep the saved settings of 2,000 hours per repeat, 200 hours warm-up, 30 repeats and seed 1.
3. Click **Run simulation** or press **F5**. After the run, read **What limits output?** and **Output**. Expect **S3** and **57.0 good parts/h**. The verified worker gave 57.0139 good parts/h, within 0.10% of the 56.96 reference.
4. Open **Result details** and find the station table. Look for S3 marked as limiting output and use **Gain if 10% faster** to see how the model tests a station improvement.

[R1 native verification](requirements.md#r1-model-a-production-line-and-find-its-bottleneck) · [Reference run results](case-study/line-a-results.json)

## Compare two emergency department rosters

1. Choose **File → Open example: Year 5 ED — current shifts**. The model opens the bundled current roster.
2. Click **Run simulation** or press **F5**. Once the run ends, select **Result details** and click **Compare evening relief shifts**.
3. Under **Scenario comparison**, check **Output (completed units/h)**. Both rosters complete **4,912 visits** and report approximately **3.25 completed units/h**.
4. Under **Comparison wait measurement**, select **First doctor contact recorded**. In the **18:00–19:00** row, the mean wait goes from **15.37 to 14.67 minutes** for **328** patients in each run. At **00:00–01:00**, it rises from **12.39 to 12.72 minutes** for **106** per run. **Change (min)** is the comparison minus the current mean. These rows measure the wait by patient arrival hour.
5. Select **Patient outcomes** to compare cumulative wait for completed visits. For **18:00–19:00**, the mean goes from **27.15 to 25.65 minutes**. Open **Hourly staffing comparison** to inspect the assigned resources by hour.

[Bundled current roster](../app/Samples/ed-shifts-year-5.model) · [Bundled relief roster](../app/Samples/ed-shifts-year-5-evening-relief.model) · [Earlier native comparison and build record](case-study/iise-2026/evening-shift-comparison/student-comparison-check.json)

## Verification

On December 6, 2026, the published Windows worker and the newer standalone Release worker both ran the five-station model and both packaged ED models. All six worker runs exited successfully with a result and no CSV errors. The ED runs each returned two complete 24-hour wait series. The check used temporary CSV directories. The earlier native records and current source provide the control labels. The latest replay verified the runtime results headlessly, and the current Windows interface was not replayed during this documentation check. The current packaged ED model hashes differ from the earlier native comparison record.

| File or component | SHA-256 |
|---|---|
| `app/LineSimulator.exe` | `d4e1ae0ea5ec3f8a07ca9ad6afccf3f8020cb6d9c13204d238174d52e353c021` |
| `app/LineSimulator.dll` and matching app Release DLL | `1b7e50d8f915a9f4c57279789d35b0e7dc64c2095e0f6a1005efdb811d8ea5c4` |
| `LineSimulator.Worker.exe`, both locations | `f48405a1bfca0a3d7a6641859851cf5c1dde7ddead327f157d3cd4df2fae844e` |
| `app/LineSimulator.Worker.dll` | `fbc4e3f6e9744e172243e2eefe3f487d669ea5bb4ffbaf7ef9e8b3d06cd1d76e` |
| `src/LineSimulator.Worker/bin/Release/net11.0/LineSimulator.Worker.dll` | `06c2b77d96fde6b3b012be2209d614f3e05b0ae53ce9368e07142c8bbe59a613` |
| Five-station model | `d99eb04b5b20fa522e3350500dc45ad3e41b8afe0f93762cdea2ef195b5b3170` |
| Current ED model | `03e4d4b35e3780a65bd29918a6d83ad6524096ca33214ae16436e1933cac24e0` |
| Evening relief ED model | `aff0a23b6a5a5ca9594518d000a83d30065562cddb254096b399997f3433a7b4` |
