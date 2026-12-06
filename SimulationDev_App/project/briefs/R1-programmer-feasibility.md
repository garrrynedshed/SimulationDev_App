# R1 programmer brief: feasibility prototype

**Status**: R1 scores 45, so this is feasibility work only. No production code.

**Requirement (confirmed 2026-12-06)**: The user builds a model of a production line without writing code, using stations, buffers, breakdowns and changeovers. The software runs it, shows which station limits throughput, and estimates how much output improves if that station is improved.

**Why**: The customer wants to find the bottleneck on a production line and know what fixing it would gain.

**Acceptance test for the finished requirement**: On a five-station test line with a known answer, the software names the correct bottleneck and its throughput is within 2% of the known value.

## Build

A small console prototype in `prototypes/R1-line-engine/`, with no user interface. .NET SDK 11 is installed. The `python` command is not usable.

1. A discrete event engine for a five-station serial line with finite buffers, breakdowns and changeovers, and repeatable seeds.
2. Automated checks that print expected value, actual value and pass or fail, and return a nonzero exit code on any failure:
   - M/M/1 average queue wait against the formula
   - a deterministic five-station line against its exact throughput
   - a five-station line with breakdowns and changeovers, in a case whose throughput can be calculated independently: within 2%, correct bottleneck
   - same seed, same result; parts in equals parts out plus parts inside
3. For the last line, the throughput gain if the bottleneck's cycle time is cut by 10%, checked against its calculated value. Explain how the bottleneck is detected and when that method could be wrong.

Use replications, warm-up and confidence intervals for random cases. Keep the whole run under two minutes.

## Also answer in writing, without building

- The technology you recommend for the product, with desktop and web compared. The customer has not chosen.
- An estimate range for R1.
- For R2 (offline twin: load recorded line data, compare simulated with actual throughput, within 5% over two unseen weeks): approach, minimum data needed, main risks, estimate range. No plant data exists yet.

**Out of scope**: user interface, data import, plant connections, 3D, git commits.

**Report back**: as set out in your role, including the exact command to rerun the checks.
