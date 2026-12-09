# Meet a 25-second packing target

A packing station must finish each order within **25 s** of arrival. Orders arrive one minute apart and alternate between two and four items. Each order takes a **5 s** setup plus time per item. Decide whether both order sizes still meet the target when packing slows from **4 s/item** to **6 s/item**.

Open **File → Samples → Variables and Formulas** and run the baseline. Save a practice copy before changing the model. In the **Variables and Formulas** tab, change only the **Initial value** of **SecondsPerItem** from **4** to **6**. Rerun and compare the two recordings. Save the baseline CSV under another name if you want to keep both.

Run settings: 0.07 h (252 s), 0 h warm-up, 2 repeats, seed 1. Use **Run → Run simulation** to write `order-timing.csv`. Save the baseline and slower scenario in separately named practice folders, or rename the saved baseline CSV before rerunning. Choose **Run → Run & watch repeat 1** to follow Orders, Pack order, Record orders and Shipped. Step through the first two completions at **13 s** and **81 s**. Use the CSV for individual order sizes, elapsed times and the target check.

| Setting | Two-item order | Four-item order | Orders meeting target per repeat |
| --- | ---: | ---: | ---: |
| 4 s/item | 13 s | 21 s | 4 of 4 |
| 6 s/item | 17 s | 29 s | 2 of 4 |

In each repeat, the four arrival times are 0, 60, 120 and 180 s. Baseline departures are **13, 81, 133 and 201 s**. At 6 s/item they are **17, 89, 137 and 209 s**. The CSV contains eight records per run, four for each of two repeats. **Job** restarts at 1 on repeat 2.

## Build it from a blank model

1. In **Run settings**, set **Simulated time, each repeat** to **0.07 h** (252 s), **Warm-up, not counted** to **0 h**, and **Repeats** to **2**. A blank model starts with seed **1**. Under **Model names (one declaration per line)**, enter these numeric attributes.

   ~~~text
   attribute JobNumber number
   attribute OrderUnits number
   attribute ArrivalStamp number
   attribute ElapsedSeconds number
   attribute MeetsTarget number
   ~~~

2. Add **Variables** and **Formulas** from the blocks menu and leave both outside the connected flow. In **Variables and Formulas**, choose **Add variable** for each row below and set **Type** to **Number**.

   | Name | Initial value | Meaning |
   | --- | ---: | --- |
   | SetupSeconds | 5 | Seconds of setup per order |
   | SecondsPerItem | 4 | Seconds of work per item |
   | TargetSeconds | 25 | Maximum elapsed seconds per order |
   | JobsStarted | 0 | Shared counter reset at the start of each repeat |

   Choose **Add formula**, enter **WorkSeconds** as the **Name**, and enter the following **Expression**. The Process evaluates it for that order when work starts.

   ~~~text
   SetupSeconds + SecondsPerItem * OrderUnits
   ~~~

3. Connect **Create → Assign → Process → Assign → Data collection → Dispose**. In Create, choose **Formula (seconds)**, set the first arrival to **At time zero**, enter `60` in **Time between arrivals, formula (s)** and stop after **4** arrivals.
4. In the first Assign, enter the lines below. The shared variable `JobsStarted` increases for each order. The assignments preserve each order’s own number, item count and arrival timestamp.

   ~~~text
   JobsStarted = JobsStarted + 1
   JobNumber = JobsStarted
   OrderUnits = IF(MOD(JobNumber, 2) == 0, 4, 2)
   ArrivalStamp = TNOW
   ~~~

5. In Process, set **Action** to **Work only, without a resource**. Set **That time is** to **Formula (seconds)** and enter `WorkSeconds` in **Work takes formula (s)**. In the second Assign, calculate elapsed time from the current simulation time and the order’s stored timestamp.

   ~~~text
   ElapsedSeconds = TNOW - ArrivalStamp
   MeetsTarget = IF(ElapsedSeconds <= TargetSeconds, 1, 0)
   ~~~

6. Choose a writable CSV destination for Data collection, set **Record after warm-up** to **All repeats** and **File style** to **Standard**. Add these five entries, then set Dispose to count the order as output. Each line below is one entry: value, heading and unit. Under **Add an entry**, set **Show** to **My names** to find the values. You can also paste all the lines into the **Columns** cell in the **Spreadsheet** tab.

   ~~~text
   JobNumber | Job
   OrderUnits | Order size | items
   ArrivalStamp | Arrival | s
   ElapsedSeconds | Elapsed | s
   MeetsTarget | Meets target
   ~~~

7. Run and inspect the CSV. A value of **1** in **Meets target** means the order met the 25 s limit. The model uses one shared starting value per variable and separate attributes on each order. The named formula is calculated when the Process reads it, using that order’s item count. In this model `TNOW` is in seconds, so the difference from `ArrivalStamp` is also in seconds.
