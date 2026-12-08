---
name: arena-variables
description: Interpret Arena simulation variables, entity attributes, and built-in runtime metrics when explaining an Arena expression or comparing its behavior with Line Simulator.
---

# Arena variables and runtime state

Use Rockwell Automation's *Arena Variables Guide*, publication ARENAV-RM001I-EN-P, Arena 13.00, as the reference for these semantics. Page numbers below are printed page numbers. Availability can vary across Arena products.

Classify a value by its owner, when it changes, and whether model logic can assign it.

| Kind | Arena example | What to check |
| --- | --- | --- |
| Entity attribute | A user-defined `ArrivalStamp` captured by Assign | Each entity carries its own value. Arena exposes predefined attributes and user-defined numeric and string attributes. A lookup can default to the active entity or use an explicit entity number (pp. 1–4). |
| Model variable | `ReworkCount`, incremented by Assign | A general-purpose variable is shared by entities within the model run. Use its name for the current value. Indexed access must match its definition. `VAR` takes a construct number. `NSYM` can resolve a name to that number (pp. 29–30). |
| Clock and replication | `TNOW`, `NREP`, `MREP` | `TNOW` is simulation time in base time units. `NREP` reads the current replication. `MREP` controls the maximum and is assignable (pp. 16–18). |
| Queue and resource state | `NQ(InspectionQueue)`, `NR(Inspector)`, `MR(Inspector)` | These read the current queue count, busy units, and defined capacity, respectively. Resource schedules can change capacity (pp. 13–15). |
| Statistics | `TAVG(TransitTime)`, `DAVG(QueueLength)` | A tally averages observations. A time-persistent statistic averages values weighted by how long they hold. Check the reporting window and warm-up before comparing results (pp. 20–23). |

For a time-in-system example, assign `ArrivalStamp` from `TNOW` at creation and record `TNOW - ArrivalStamp` when the entity leaves. For queue-based routing, a Decide condition such as `NQ(InspectionQueue) > 3` reads the live queue when that entity reaches the decision.

For utilization, distinguish current `RESUTIL(Resource)`, its time-weighted average, and busy-time divided by available capacity-time. Arena's instantaneous value is zero when no units are busy and capped at one when busy units meet or exceed capacity. Time-averaging that ratio can produce a different answer from dividing aggregate busy-time by aggregate capacity-time when staffing changes (p. 14).

When mapping a variable to Line Simulator, locate its definition, the runtime read or write, and any output aggregation. Compare scope, initialization, units, sample timing, and replication behavior. Record missing equivalents as gaps. Use the companion [Arena expressions and functions skill](../arena-functions/SKILL.md) for function calls and expression evaluation.
