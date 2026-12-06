# Distribution fitting review for the Windows app

**The numerical rankings agree with an independent calculation. The material risk is applying the wrong measurement to the model.** On the supplied samples, the best supported fits were exponential for arrival gaps and triangular for inspection service. Selecting total time in line as service would more than double the mean service input and push the sample's one-server model above capacity.

## Independent scores

I pooled complete gaps after differencing successive admissions within each repeat, in recording order. The arrival CSV has 469, 487 and 473 events, giving 468 + 486 + 472 = 1,426 gaps. The service CSV has 467, 486 and 473 completed inspections. All values below are in seconds except KS, which is dimensionless. Smaller KS means closer agreement with the empirical CDF on the fitting sample.

| Fitted sample | Mean (s) | Exponential KS | Uniform KS | Triangular KS |
|---|---:|---:|---:|---:|
| Admission gaps | 60.441373 | **0.0157707** | 0.6486199 | 0.4750325 |
| Inspection service | 40.429290 | 0.3863161 | 0.1406453 | **0.0334612** |
| Time in line, for comparison | 85.809758 | **0.2271306** | 0.4595321 | 0.2511835 |

The winning arrival parameter is the **mean** 60.441373 s. The fitted triangular service parameters (minimum, mode, maximum) are **15.610936, 36.107209, 69.569724 s**. The generating model specifies exponential mean 60 s and triangular (15, 35, 70) s. Those generating parameters yield KS 0.0183484 and 0.0272824 respectively. The sample-extrema and moment estimator does not minimize KS, so the smaller distance at the original triangular parameters is consistent. Treat fitted extrema as sample estimates of support. KS here is descriptive; it supplies no calibrated goodness-of-fit p-value. [Source model](../samples/distribution-fit.model)

## Material issues for the PM

1. **Total elapsed time can be applied as Process service.** On every service row, time in line equals inspection service plus queue wait to within 6 × 10⁻¹⁴ s. Mean wait is 45.380469 s. Using mean service divided by mean interarrival gives offered load 0.669 for one server. Substituting elapsed time gives 1.420, and the simulated queue then adds waiting again. The Apply panel identifies the target and offers undo, but its eligibility check does not distinguish elapsed time or queue wait from service. Show the source metric, its meaning and the target parameter together before applying. When recorder metadata identifies elapsed or wait time, flag that mismatch. [Fit panel](../src/LineSimulator.App/AnalysisFitPanel.cs) · [Editor application](../src/LineSimulator.Model/TimeFit.cs)
2. **An external CSV can expose a timestamp alias as a duration.** In the arrivals sample, every `Admission time (s)` equals the reserved `Time (s)` in the same row. Column-values mode on the alias has mean **14,792.751109 s**. Timestamp-gaps mode gives **60.441373 s**. Model-associated recordings now guard both the reserved clock and known LineEntry/TimeNow columns. A separately loaded CSV without that metadata still allows the alias in column-values mode. Explicitly identify the selected transformation when applying to Create. [Analysis window](../src/LineSimulator.App/AnalysisWindow.cs) · [Within-repeat gap logic](../src/LineSimulator.App/AnalysisRecording.cs)

## Scales, units and verification

The histogram uses observed counts. The fitted curve uses expected counts in a moving interval of one bin width, `n × [F(right) − F(left)]` for a continuous family. Both share a vertical axis. With 30 equal-width arrival bins, the first interval [0.034821, 17.720368) s contains **363 observations** versus **361.546 expected** under the fitted exponential. For service, [40.791704, 42.590330) s contains **91** versus **79.203 expected**. The plot spans the observed range; the exponential assigns about 1.04 observations' worth of probability outside that range. The histogram TV score includes this tail mass. [Histogram and overlay](../src/LineSimulator.App/AnalysisPlot.cs) · [CDF and scores](../src/LineSimulator.App/AnalysisFit.cs)

The panel retains the recording unit while scoring and converts parameters to seconds on Apply (minutes × 60, hours × 3,600, milliseconds × 0.001). A unit regression check is to divide the service samples by 60 and label them minutes: KS should stay 0.0334612 and Apply should restore the three second-valued service parameters above. Both supplied recordings are already in seconds. I ran the C# fitter in an isolated .NET harness and independently calculated all nine distances with SciPy 1.17.0. They agree to seven decimal places. A constant [4, 4, 4] returned Fixed with KS = TV = 0. The harness used the production fitter and the production bin-count rule. Plotting and model application were reviewed in source; packaged GUI interaction was outside this verification.

## Reproduce the comparison

Run from the repository root with Python and SciPy. The SHA-256 hashes of [fit-arrivals.csv](../app/Samples/fit-arrivals.csv) and [fit-service.csv](../app/Samples/fit-service.csv) are respectively `71e7cbc487861a3b344ca63cb69abaf61f9815369f68d2154fd8116b84b9d34d` and `c4762a9816119ab36061df4ddad8715139be2e804feb701714b9c2ed6fd0e459`. The C# fitter reviewed had SHA-256 `006C879EC98665A9022B210E467F83D10D689D6D84E5696231C77A7AA1F2BA3A`.

```python
import csv
from collections import defaultdict
from pathlib import Path
from statistics import mean
from scipy import stats

def rows(stem):
    with Path(f"app/Samples/fit-{stem}.csv").open(newline="", encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))

times = defaultdict(list)
for r in rows("arrivals"):
    times[r["Repeat"]].append(float(r["Admission time (s)"]))
gaps = [b-a for group in times.values() for a, b in zip(group, group[1:])]
assert min(gaps) >= 0
service = rows("service")
for data in [gaps, *[[float(r[k]) for r in service]
                     for k in ("Inspection service (s)", "Time in line (s)")]]:
    lo, hi, mu = min(data), max(data), mean(data)
    mode = min(hi, max(lo, 3*mu-lo-hi))
    families = [stats.expon(scale=mu), stats.uniform(loc=lo, scale=hi-lo),
                stats.triang((mode-lo)/(hi-lo), loc=lo, scale=hi-lo)]
    print(len(data), mu, [round(stats.ks_1samp(data, f.cdf).statistic, 7) for f in families])
```
