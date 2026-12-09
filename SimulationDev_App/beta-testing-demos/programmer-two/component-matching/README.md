# Role-aware assembly feasibility

Run `dotnet run --file prototypes/R5-component-matching/Match.cs` with the .NET 11 SDK. This standalone prototype uses the standard library. The two original deterministic fixtures use one arrival per simulation second, FIFO queues per product and role, and one housing plus a configurable number of inserts per kit. Output gives the completion second, product and original member IDs.

## What to observe

In the eight-component fixture, pause conceptually at second 3. Product A already has two housings and one insert. A size-three batch grouped by product would have enough A components at second 2 to release the wrong assortment. A kit waits until second 4 for its second matching insert. At second 7 a B housing and insert remain; another B insert is needed. The existing simulator's BatchRule supports total Size, one GroupOf key, and an optional maximum wait. These cannot enforce two independent role quantities within the same group. The installed v3 build's ordinary batching and maximum-wait behavior are recorded in build-evidence/app-v3/. No native Match block was used.

The independent student fixture changes B to one housing plus one insert. It expects five kits at seconds 3, 4, 8, 10 and 13 and three leftovers. Both fixtures verify exact member identity, FIFO and conservation.

## Follow the blocked-output case

1. Use one housing and two inserts for A, and one housing and one insert for B. Read the arrivals in `simultaneous` in the order listed within each second. Components of each product and role are used in FIFO order.
2. At second 2, B's insert completes its kit first. A's second and fourth inserts then complete two A kits. At second 6, B's second housing completes another B kit.
3. The stop at second 7 leaves all four kits queued in the order below, with zero departures. The only loose components are `A-H3` and `A-I5`.
4. In the full run, the output gate opens at second 8 and accepts every queued kit in FIFO order on that tick. Compare the expected and observed lines from the program.

| Kit members | Formed, expected / observed (s) | Departed, expected / observed (s) |
| --- | --- | --- |
| B-H1, B-I1 | 2 / 2 | 8 / 8 |
| A-H1, A-I1, A-I2 | 2 / 2 | 8 / 8 |
| A-H2, A-I3, A-I4 | 2 / 2 | 8 / 8 |
| B-H2, B-I2 | 6 / 6 | 8 / 8 |

After the stop at second 7, the program starts a fresh run in the same process with no arrivals. The expected and observed departure trace, ready queue and loose inventory are all empty. The following run replays the same component IDs and matches every expected kit and departure. Both full runs end with `A-H3` and `A-I5`, accounting for all 12 inputs as 10 components in kits and two loose.

The prototype models blocking with an unlimited-admission gate when open. Native engine event ordering, downstream capacity limits, and worker replication reset remain unverified. The next native feasibility check can reuse the student case with a receiver that admits one kit per second from second 8. Expected departures are then at seconds 8, 9, 10 and 11 in the table order. The earlier estimate for a native feasibility slice was 2 to 4 programmer days, assuming reuse of existing event and membership APIs and including worker tests.
