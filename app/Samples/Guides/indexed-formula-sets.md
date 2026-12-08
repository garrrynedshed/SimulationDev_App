# Select a service formula by index

Open **File → Samples → Indexed formula sets**. Two orders arrive at 0 and 5 seconds in each repeat. Decide whether a later express order finishes before an earlier regular order.

1. Open **Variables and Formulas**. The numeric variable `Mode` begins at 1 each repeat. Formulas `Regular` and `Express` return 10 and 2 seconds. The set `ServiceTime` lists Regular first and Express second.
2. Follow **Orders → Select service mode → Service → Record orders → Shipped**. Assign updates Mode to 2 for the second order. Service uses `ServiceTime(Mode)` when each order enters. The time of work already scheduled stays fixed.
3. Choose **Run → Run & watch repeat 1** and pause at 5 s. Two orders are in Service. Step to 7 s to see the express job leave, then step to 10 s for the regular job. The recorded departures total rises from 0 to 1 to 2.
4. For both repeats, save a practice copy and choose **Run simulation**. In `formula-set-timing.csv`, the rows in each repeat show job 2 arriving at 5 s and leaving at 7 s, followed by job 1 arriving at 0 s and leaving at 10 s. **Mode at exit** reads 2 for both because it is the current global value at exit. The **Service** column shows the distinct durations selected at entry.

Formula sets take a whole-number index from 1 through the member count. A name on each line identifies an existing formula. Members of the same set must all return numbers or all return text.
