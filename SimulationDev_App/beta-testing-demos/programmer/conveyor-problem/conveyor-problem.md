# Stop or bunch up on a conveyor

Parts ride a roller conveyor to Pack, a belt to Inspect and a slat conveyor to Dispatch. A part that cannot get off at Inspect stops the whole belt, so Packing cannot send its parts on. What does the stopping belt cost, and does letting parts bunch up fix it?

Run settings: 1 h, 0 h warm-up, 1 repeat, seed 1. Nothing is random.

1. Open **File → Samples → Conveyor problem** and choose **Run & watch**. Keep the speed at **1×** to see the belt surface move.
2. Use the time slider. The belt stops at **60 s to 72 s**, **84 s to 86 s**, **92 s to 108 s** and **122 s to 142 s**. At **66 s** part 4 stands at Inspect, and part 5 stands 1 m from Pack.
3. Open **File → Samples → Conveyor problem, parts bunch up** and choose **Run & watch**. The belt keeps running. At **66 s** part 4 still stands at Inspect, and part 5 has ridden on to 4 m.
4. Choose **Run simulation** in both models and compare the first hour.

| First hour | The whole belt stops | Parts behind it bunch up |
| --- | --- | --- |
| Parts dispatched | 314 | 356 |
| Average time in system | 261.9 s (4.37 min) | 53.9 s (0.90 min) |
| Parts inside at the end | 47 | 5 |

The two models differ in one setting: select **Belt conveyor** and look at **When a part stands on it**.

**Compare output, time in system and parts inside.** The results name no limiting station for either model, because the loss comes from the belt and not from one station.

**The gain depends on the arrival rate.** Change **Parts in** to one part every **12 s** and both models dispatch 296 parts. The extra output disappears.

**The roller conveyor shows 107% use when the whole belt stops.** A part getting on stands just behind the start of the conveyor. Its cell counts as used, but it is not one of the conveyor's 5 cells. With the roller full and one more part getting on, 6 cells count against 5.

Playback covers about the first 50 minutes and then reads **preview limit reached**. **Run simulation** covers the full hour.

| Block | Type | Inputs as shipped | Next block |
| --- | --- | --- | --- |
| Parts in | Create | One part every 10 s, first at 0 s | Infeed |
| Infeed | Location | | Get on roller |
| Get on roller | Access | Roller conveyor, 1 cell | Ride roller |
| Ride roller | Convey | To Pack | Pack |
| Pack | Location | | Wait for packer |
| Wait for packer | Seize | 1 Packer. The part waits on the roller | Get off roller |
| Get off roller | Exit | Roller conveyor | Packing |
| Packing | Process | Delay 8 s | Get on belt |
| Get on belt | Access | Belt conveyor, 1 cell. The part keeps the packer while it waits | Free packer |
| Free packer | Release | 1 Packer | Ride belt |
| Ride belt | Convey | To Inspect | Inspect |
| Inspect | Location | | Get off belt |
| Get off belt | Exit | Belt conveyor. The part waits on the belt until Inspection is free | Inspection |
| Inspection | Station | 4 s, and 22 s for every third part | Get on slat |
| Get on slat | Access | Slat conveyor, 1 cell | Ride slat |
| Ride slat | Convey | To Dispatch | Dispatch |
| Dispatch | Location | | Get off slat |
| Get off slat | Exit | Slat conveyor | Dispatched |
| Dispatched | Dispose | Count as: output | — |

All three conveyors run at 0.5 m/s with 1 m cells. The roller is 5 m and bunches up, the belt is 6 m, and the slat conveyor is 4 m and stops as a whole.
