# Transfer totes to inspection

A loading station feeds a slower inspection station through a timed aisle. Decide where to stage totes when inspection cannot keep up. Check that the first two dispatches are at **24 s and 33 s**. Watch for simultaneous movement and the second tote waiting for Inspect to accept it.

Run settings: 0.01 h, 0 h warm-up, 2 repeats, seed 1.

Open **File → Samples → Entity path and blocking**, then choose **Run → Run & watch repeat 1**. Pause and use the time slider to check **9 s** (three totes on the aisle), **20 s** (the second tote is held at Inspect), **24 s** (the first departs and the second enters Inspect), and **33 s** (the second departs). Read the departure count in the playback footer. The tote picture is already saved with this model. The aisle is bound to Transfer aisle and uses its **12 s** duration.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| Tote source | Create | Parts arrive: Always available | Supplies the first downstream block. | Load |
| Load | Station | Cycle time: 3 s<br>Cycle time varies: Fixed<br>Changeover time varies: Fixed | Works on one entity at a time. | Transfer aisle |
| Transfer aisle | Route | Time: 12 s | Moves an entity to the next block after the configured travel time. | Inspect |
| Inspect | Station | Cycle time: 9 s<br>Cycle time varies: Fixed<br>Changeover time varies: Fixed | Works on one entity at a time. | Dispatch |
| Dispatch | Dispose | Count as: output | Counts the entity as completed when configured as output. | — |
