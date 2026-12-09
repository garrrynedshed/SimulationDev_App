# Conveyor problem: expected values (student, 2026-12-08)

One part every 10 s. Packing 8 s. Inspection 4 s, every third part 22 s. All conveyors 0.5 m/s with 1 m cells: roller 5 m, belt 6 m, slat 4 m. Run 1 h, 1 repeat, seed 1, nothing random. The two models differ only in the belt setting.

| Part | On belt | Stops: at Inspect | Stops: off belt | Stops: off slat | Bunch: at Inspect | Bunch: off belt | Bunch: off slat |
|---|---|---|---|---|---|---|---|
| 1 | 18 | 30 | 30 | 42 | 30 | 30 | 42 |
| 2 | 28 | 40 | 40 | 52 | 40 | 40 | 52 |
| 3 | 38 | 50 | 50 | 80 | 50 | 50 | 80 |
| 4 | 48 | 60 | 72 | 84 | 60 | 72 | 84 |
| 5 | 58 | 82 | 82 | 94 | 74 | 76 | 88 |
| 6 | 68 | 84 | 86 | 116 | 80 | 80 | 110 |
| 7 | 78 | 92 | 108 | 120 | 90 | 102 | 114 |
| 8 | 88 | 116 | 116 | 128 | 104 | 106 | 118 |
| 9 | 98 | 120 | 120 | 150 | 110 | 110 | 140 |
| 10 | 110 stops / 108 bunch | 122 | 142 | 154 | 120 | 132 | 144 |

Part n gets on the roller at 10(n-1) s and off at 10n s (first ten parts).

Belt stopped, original setting (s): 60-72, 84-86, 92-108, 122-142, 156-176, then 20 s in every 34 s. Bunch up: never.

Metres from Pack to the front of the part (hand calculation, not checked against the Worker):

| Time (s) | Original | Bunch up |
|---|---|---|
| 66 | 4 at 6, 5 at 1 (stopped) | 4 at 6, 5 at 4 |
| 70 | 4 at 6, 5 at 1, 6 at 0 (stopped) | 4 at 6, 5 at 5, 6 at 1 |
| 80 | 5 at 5, 6 at 4, 7 at 1 (running) | 7 at 1 |
| 100 | 7 at 6, 8 at 2, 9 at 0 (stopped) | 7 at 6, 8 at 5, 9 at 1 |

First hour: 314 parts dispatched against 356 with bunching up. Average time in system 261.9 s against 53.9 s. Parts inside at the end 47 against 5. At one part every 12 s there is no gain (296 each, student's script).

Notes: in the bunch-up model, 101 recorded waits at Inspect last 0 s and must not flash "blocked". Results show the roller at 107% use in the original, because a part getting on stands behind the start of the conveyor. The app names no limiting station for either model.
