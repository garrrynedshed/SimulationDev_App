# R5 and R1 programmer brief: blocking and conveyor prototype

**Status**: R1 and R5 score 45, so this is feasibility work only. No production code.

**Why**: Blocking and conveyors are the main technical risks you and the designer named. R1 and R5 cannot pass the gate until they are shown to work in the general engine.

**Read first**: the Station, Process, Buffer and Queue rules and the conveyor options in `design/R5-modeling-canvas/notes.md`. They are a draft, not approved.

## Build

In `prototypes/R5-blocking-conveyor/`, starting from a copy of the R6 engine. Leave the R1 and R6 prototypes unchanged. No Python needed.

1. Refusing parts when the next element is full, including through Decide, Assign and Record, which hold no parts, alongside Arena-style unlimited queues.
2. Stations, buffers, breakdowns and changeovers in the general engine.
3. One conveyor of each kind: the belt stops together, and parts close up.
4. One basic forklift move: a limited number of trucks, with loaded and empty travel, and no traffic blocking.

## Check

Print expected value, actual value and pass or fail, and return a nonzero exit code on any failure:

- R1 lines A and B from `prototypes/R1-line-engine`, rebuilt from general elements: throughput within 2%, correct bottleneck
- a blocked part held before a Decide whose two exits have different free space
- each conveyor: exact travel times, capacity, and behavior when its exit blocks and clears, against times worked out by hand
- the forklift case against an independently calculated answer
- same seed, same result; parts in equals parts out plus parts inside; a deadlock is detected and reported, not left hanging
- time per million events, compared with the R6 engine

**Out of scope**: merging conveyors, forklift traffic blocking, user interface, Python, git commits. No downloads.

**Report back**: as set out in your role. Say what is still unproven for R5, whether the stage 1 and stage 3 estimates change, and the exact rerun command.
