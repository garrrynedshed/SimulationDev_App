# IISE 2026 emergency department simulation

Use the original `simulated_arrivals.xlsx` supplied with the competition statement. The workbook stays in the source folder. `arrivals-audit.json` records its SHA-256 and the independent input counts.

## Reproduce the analysis

Run these commands from this directory. The scripts use Python with `openpyxl`.

```powershell
python audit_arrivals.py "C:\path\to\simulated_arrivals.xlsx"
python run_app_screens.py "C:\path\to\simulated_arrivals.xlsx"
python ed_sizing.py "C:\path\to\simulated_arrivals.xlsx" ed-sizing-results.json
```

`run_app_screens.py` builds the native LineSimulator models and runs them with the published desktop worker under `app`. You can also supply the worker's absolute path as the second argument. Re-running regenerates the `.model` files and `app-screen-results.json`. To inspect a model in the desktop app, open a generated `.model` file. Its arrival replay and service-time inputs are embedded.

The native app screens cover walk-in triage and bed capacity in isolation. `ed_sizing.py` is the supplemental integrated discrete-event model for priority queues, doctor interruption and repeated care, and resources held together. Use each result within its model boundary. The competition statement names Arena and AnyLogic for official model submission.

## Read the results

- `app-screen-results.json` lists the model filenames and metrics. The bed wait tail in the report uses arrivals whose bed episode completed in the measurement window. The worker also reports mean waits measured at service start.
- `ed-sizing-results.json` lists the integrated scenarios by demand year and resource configuration. The proposed rollout uses two triage positions and a two-doctor P1 team. The Year 0 configuration is a baseline proxy for illustration because the case packet lacks the current facility roster, capacity and observed ED departures.
- `arrivals-audit.json` records demand, routing flags, the workbook checksum and growth projections independently of both simulations.
