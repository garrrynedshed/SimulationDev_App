# Find the production bottleneck

A five-step production line uses finite buffers and suffers breakdowns and changeovers. Decide which station to improve first. The baseline should identify S3 and deliver about **57 good parts/h**. Watch for queues before S3 and starvation after it. Compare the combined losses from repairs and changeovers as well as cycle time.

Run settings: 2000 h, 200 h warm-up, 30 repeats, seed 1.

Open **File → Samples → Five-station production line**. Use **Run → Run simulation** and check the bottleneck and throughput in Simulation. Separately choose **Run → Run & watch repeat 1**. Compare buffer counts on either side of S3 with station states. Instant transfer arrows show flow direction. The bounded recording may end before a later breakdown or changeover.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Parts in | Create | Parts arrive: Always available | Supplies the first downstream block. | S1 |
| S1 | Station | Cycle time: 45 s<br>Cycle time varies: Fixed<br>Breakdown interval: 60 min<br>repair: 180 s<br>Parts per changeover: 50<br>Changeover time: 100 s<br>Changeover time varies: Fixed | Works on one entity at a time. | Buffer 1 |
| Buffer 1 | Buffer | Holds: 200 | Holds entities until downstream capacity is available. | S2 |
| S2 | Station | Cycle time: 52 s<br>Cycle time varies: Fixed<br>Breakdown interval: 120 min<br>repair: 144 s<br>Parts per changeover: 100<br>Changeover time: 100 s<br>Changeover time varies: Fixed | Works on one entity at a time. | Buffer 2 |
| Buffer 2 | Buffer | Holds: 200 | Holds entities until downstream capacity is available. | S3 |
| S3 | Station | Cycle time: 48 s<br>Cycle time varies: Fixed<br>Breakdown interval: 40 min<br>repair: 360 s<br>Parts per changeover: 40<br>Changeover time: 320 s<br>Changeover time varies: Fixed | Works on one entity at a time. | Buffer 3 |
| Buffer 3 | Buffer | Holds: 200 | Holds entities until downstream capacity is available. | S4 |
| S4 | Station | Cycle time: 50 s<br>Cycle time varies: Fixed<br>Breakdown interval: 90 min<br>repair: 270 s<br>Parts per changeover: 100<br>Changeover time: 100 s<br>Changeover time varies: Fixed | Works on one entity at a time. | Buffer 4 |
| Buffer 4 | Buffer | Holds: 200 | Holds entities until downstream capacity is available. | S5 |
| S5 | Station | Cycle time: 46 s<br>Cycle time varies: Fixed<br>Breakdown interval: 60 min<br>repair: 180 s<br>Parts per changeover: 50<br>Changeover time: 100 s<br>Changeover time varies: Fixed | Works on one entity at a time. | Finished |
| Finished | Dispose | Count as: output | Counts good output completed within the run. | — |
