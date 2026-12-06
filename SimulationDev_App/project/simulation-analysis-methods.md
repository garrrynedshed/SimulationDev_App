# Analysis window: what does one observation represent?

Show the observation unit beside each result: **passages**, **completed gaps**, **minutes of observed state**, or **independent replications**. Include the selected event or location, time units, measurement window and denominator. These are process-engineering recommendations for the programmer. The numerical cases below are my own calculations.

## Elapsed time between events

Group by run, replication and the selected event stream before subtracting successive simulation times. For a complete stream with (n) events, there are at most (n-1) complete gaps. Keep ties as zero gaps. A singleton contributes one passage and zero gaps. Measure the initial delay from run start separately if that quantity is wanted. For a windowed view, count a complete gap only when both endpoints are inside the selected window and disclose that boundary convention. A run ending midway through a gap supplies no complete duration for that gap.

Use **interarrival time at system entry** when the event definition establishes an arrival. A downstream collector may see rework, branching, or several visits by one entity. Label that result **time between passages at [collector]**. Elapsed time for one entity between two stations is a different measure and requires an entity identifier and paired endpoints.

For a shuffled file of complete timestamps, stable-sort within each group by simulation time and use a trustworthy sequence key to order ties when state changes matter. If the recorder promises chronological sequence and its clock goes backward, flag the group for review. A missing timestamp can leave a valid recorded value for an event tally. If sequence is known, break the gap chain at the missing row: (1, ?, 5, 8) gives just one known adjacent gap, 3. If its position is unknown, the complete adjacency of that group is uncertain. Suppress its complete-gap result or explicitly label a separate result as gaps between *timestamped* records. Report exclusions and preserve the original row order in the source.

## Hand check for gaps, histogram and ECDF

At one collector, replication A records passages at **1, 1, 3, 7 min** and B at **10, 11 min**. A contributes gaps 0, 2, 4 and B contributes 1. The four gaps total 7 min, giving a pooled mean of **1.75 min**. The two replication means are 2 and 1 min, giving **1.5 min** when each replication has equal weight. The interval from 7 to 10 never enters either calculation.

| Display | Expected from sorted gaps 0, 1, 2, 4 min |
|---|---|
| Histogram | Bins [0,2) and [2,4] contain 2 each. Relative frequencies are 0.5 each. Density heights are 0.25 per minute each because bin width is 2 min. |
| Empirical cumulative distribution (ECDF) | At 0, 1, 2 and 4 min the fractions at or below the threshold are 0.25, 0.50, 0.75 and 1. The curve is a right-continuous step function. |
| Pooled empirical percentiles | With inverse-ECDF ranks, P50 = 1 min and P90 = 4 min. The pooled distribution weights each gap equally. Averaging per-replication P50s gives a different statistic, 1.5 min. |

Label histogram height as count, fraction or density. Use identical edges across groups being compared and include the maximum once. For percentile (0<p≤1), inverse-ECDF rank is `ceil(p × n)` in the one-based sorted sample. State the method because interpolated percentiles can differ. An empty sample has no percentile. For a constant sample, show one occupied bin and one ECDF jump from 0 to 1. [NIST histogram guidance](https://www.itl.nist.gov/div898/handbook/eda/section3/eda33e.htm) · [R ECDF definition](https://stat.ethz.ch/R-manual/R-devel/library/stats/html/ecdf.html) · [R quantile conventions, type 1](https://stat.ethz.ch/R-manual/R-devel/library/stats/html/quantile.html)

## Sampling events versus sampling time

Each completed customer's waiting time contributes one observation to a wait-time distribution. Queue length is a state that persists between changes. For state values (q_i) held for durations (d_i), compute the mean as `sum(qᵢ × dᵢ) / sum(dᵢ)`. Weight histogram bins and ECDF steps by those same durations. Carry the known state into the start of the window, clip intervals to its boundaries, and extend the final known state to the observed end. A same-time intermediate state has zero duration. With periodic passage snapshots alone, the state between samples can be unknown. Report coverage if an initial state or observation horizon is missing. [Rossetti, analysis of simulation output](https://rossetti.github.io/KSLBook/study-guides/05-Ch05-OutputAnalysis.html)

**Hand check.** Over [0,10] min the queue is 0 for the first 2 min and 4 for the next 8 min. Its time mean is **3.2 customers**, and its time-weighted ECDF at 0 is **0.20**. An arithmetic mean of the two state records gives 2 customers, answering a question about recorded changes. The Concordia **INDU 311** first lab assignment's Arena text output illustrates the distinction: queue waiting time is a tally with an observation count, while number busy is a discrete-change variable with a final value. This is a student-run report, used here only for the reporting convention.

## Uncertainty across replications

For a finite-horizon mean KPI, take one comparable value per independent replication under the same conditions. Let (R) be their count, (s) the sample standard deviation with divisor (R-1), and `SE = s / √R`. A two-sided approximate 95% mean interval is `mean ± t(0.975, R−1) × SE`. Events in a single run can be serially dependent. Show descriptive statistics with one replication and mark across-run uncertainty unavailable. Zero completions is a valid throughput count. A mean wait with zero completed waits is undefined; disclose how many replications contributed. This interval estimates a mean and gives no interval for a pooled event percentile. [Rossetti, finite-horizon analysis](https://rossetti.github.io/JSLBook/simoa-finhorizon.html) · [NIST mean confidence limits](https://www.itl.nist.gov/div898/software/dataplot/refman1/auxillar/conflimi.htm)

**Hand check.** Three independent completion counts 8, 10, 12 give mean **10**, sample SD **2**, and SE **1.155**. With 2 degrees of freedom, the 95% t interval is **5.03 to 14.97**. As a larger comparison case, 100 verified Arena runs gave mean throughput **480.62 orders per eight hours**, SD **22.01** and a 95% mean interval of **476.25 to 484.99**. [Arena evidence and per-replication counts](using-resource-sets-arena.md)
