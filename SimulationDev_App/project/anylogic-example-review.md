# AnyLogic example review

The project manager, programmer, process reviewer, designer and Concordia student reviewed programming patterns relevant to industrial models. The installed 8.9.10 example catalog contains 525 ALP files. This review used the saved definitions in selected examples. Timing figures in the student exercise below are hand calculations.

## Where Java appears

| Example and location in the model | What the example does | Recommendation for our designer |
|---|---|---|
| Job Shop – Phase 5, delayTime | The delay field samples a triangular duration and stores minutes alongside the expression. | Let a process engineer see the unit beside a formula and check the resulting duration before running it. |
| Job Shop, pallet queue onEnter | The entry action changes the incoming pallet’s appearance, reads the queue size and capacity, and releases waiting transport when the capacity condition is met. | Show the trigger and the condition together. Specify whether the current entity is already included in occupancy when the action runs. Record the release itself to count released trucks. |
| Job Shop, unloading-time and forklift charts | A chart reads the measured mean unloading time and converts it to minutes. Another reads forklift utilization. | Show the measurement and unit behind a chart. Reading a chart should consume no random draws or simulation time. |
| Statechart for Delivery Truck, GoingToClient | A state entry action initiates travel. Arrival triggers the next transition. The return state sends the truck back to the origin. | Drive pictures and state displays from recorded movement and arrival events so pause and rewind agree with the model. |

Sources in the [installed example catalog](<C:/ProgramData/AnyLogic 8.9 Personal Learning Edition/eclipse/plugins/com.anylogic.examples_8.9.10.202609231424/>): [Job Shop – Phase 5](<C:/ProgramData/AnyLogic 8.9 Personal Learning Edition/eclipse/plugins/com.anylogic.examples_8.9.10.202609231424/basicmodels/Job Shop - Phase 5/Job Shop - Phase 5.alp:1105>), [Job Shop](<C:/ProgramData/AnyLogic 8.9 Personal Learning Edition/eclipse/plugins/com.anylogic.examples_8.9.10.202609231424/models/Job Shop/Job Shop.alp:6392>), and [Statechart for Delivery Truck](<C:/ProgramData/AnyLogic 8.9 Personal Learning Edition/eclipse/plugins/com.anylogic.examples_8.9.10.202609231424/bigbookmodels/Statecharts/Statechart for Delivery Truck/Statechart for Delivery Truck.alp:153>).

## Student and team cross-check

The student found an INDU 311 coffee-shop run that stopped at Arena’s entity limit. Its 160 arrivals, 12 departures and 148 customers present balance. The early stop makes its throughput unsuitable as a benchmark. [Course run output](<F:/Concordia/FALL 2023/INDU 311/Practice/Coffee Shop/CoffeeShop.out>)

The team chose a smaller exercise for testing future programming hooks. Three customers arrive at minutes 0, 1 and 2. One FIFO server takes 3 minutes per customer. The programmer calculated waits of 0, 2 and 4 minutes and departures at 3, 6 and 9. The process reviewer would compare the event log and counts. The designer would pause at minute 4 and check that customer 1 has left, customer 2 is in service, and customer 3 is waiting.

These observations inform the existing programmable-block design. Adopting a Java runtime or importing ALP models would be separate product decisions.
