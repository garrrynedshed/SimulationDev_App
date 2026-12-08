# Treat parts in batches

A treatment station accepts three parts together. Decide whether six parts can ship by **7 min**. The reference run has three individual departures at **240 s** and three at **420 s**. Watch the batch form, receive its two-minute treatment, and separate back into the original parts.

Run settings: 0.1666667 h, 0 h warm-up, 1 repeat, seed 1.

| Block | Type | Inputs as shipped | Read what it does | Next block(s) |
| --- | --- | --- | --- | --- |
| In | Create | Parts arrive: Formula (seconds)<br>First arrival: At time zero<br>One part every: 60 s<br>Stop after this many arrivals: 6 | Supplies the first downstream block. | Batch 3 |
| Batch 3 | Batch | Batch type: Temporary<br>Parts per batch: 3<br>Which parts go together: Any, in the order they arrive<br>The batch takes the attribute values of: The first part | Combines parts once the required group size is reached. | Hold |
| Hold | Process | Action: Work only, without a resource<br>Resource mode: single<br>Work takes: 2 min<br>Work time varies: Fixed | Treats one batch as an entity for the configured delay. | Split |
| Split | Separate | Separate by: Splitting a temporary batch<br>Member attribute values: Keep their own | Restores the original members of the temporary batch. | Log |
| Log | Data collection | Output file (.csv): out.csv<br>Columns: Entity.CreateTime &#124; Created &#124; s<br>Repeats to record: first<br>CSV style: standard | Compares original create times with observed dispatch times for the separated parts. | Out |
| Out | Dispose | Count as: output | Counts completed individual parts. | — |

## Build the baseline from a blank model

1. Choose **File → New**. Place **Create**, **Batch**, **Process**, **Separate**, **Data collection**, and **Dispose** from the Simulation toolbox. Rename them **In**, **Batch 3**, **Hold**, **Split**, **Log**, and **Out**. Connect each block's exit to the next block in that order.
2. Enter the settings in the table. In Create, select **Formula (seconds)** and enter `60` for the time between arrivals and `6` for the maximum arrivals. Leave **Maximum wait** blank in Batch 3 so it always waits for a group of three. In Run settings, use **0.1666667 h**, **0 h** warm-up, **1** repeat, and seed **1**. Save in a writable folder before running so Log can write `out.csv`.
3. Open **Animation**. In **Layout tools**, pick each linked block under **Object**, enter its X/Y percentages, and choose **Place / move**. Use **In (6, 13)**, **Batch 3 (46, 13)**, **Hold (86, 13)**, **Split (86, 76)**, **Log (46, 76)**, and **Out (6, 76)**. The upper row reads left to right and the lower row reads right to left.
4. In **Floor plan editor**, use **Draw area** to mark the top and bottom halves. Name them **Group and treat** and **Split and ship**. If you add arrows with **Draw path**, leave them unbound. The handoffs themselves take zero seconds.
5. Choose **File → Samples → Open sample guides folder** to find the artwork in `Artwork/Batch-and-Separate/`. In Animation use **Add image…** to import `merge-tray.png` near Batch 3, `grouped-parts.png` near Hold, and `split-rack.png` near Split. The application imports images as separate artwork cards. Leave space beside the linked cards so their live counts remain readable. The grouped-parts drawing explains the recipe, while the Hold count shows whether a group is currently in treatment.

## Verify in playback

Open **Run & watch** and pause to inspect the playback clock. The shipped animation embeds its artwork and can be viewed without the separate images. For a side-by-side view, choose **Split right** and drag the vertical divider to give Animation room.

| Playback time | What to look for |
| --- | --- |
| 59.5 s | Batch 3 contains one part. |
| 120 s | The third part arrives. Batch 3 clears and Hold shows one batch inside, with 120 s until release. |
| 239.75 s | Hold and Split show 0.25 s until their next exit. |
| 240 s | The batch leaves Hold. Split, Log and Out complete on the same clock. The playback footer reads **3 departed**. |
| 420 s | The playback footer reads **6 departed**. The CSV shows three individual exits at 240 s and three at 420 s. |

## Release a partial batch after a maximum wait

Use Line Simulator **v3** or later. The decision is whether sending partial batches sooner is worth running more treatments. This experiment keeps the treatment time at two minutes, even when fewer than three parts are in a batch.

1. Open **File → Samples → Batch and Separate** and save a practice copy in a folder where you can write a recording. Leave the six arrivals, temporary batch type, size of three and two-minute Hold unchanged.
2. Select **Batch 3**. In Properties, enter **90** in **Maximum wait** and select **s** in the units dropdown. The clock starts when the first part in a group waits for others. If the group reaches three first, it forms a full batch. At the time limit, a smaller group forms a partial batch. A formed batch can leave when the next block accepts it. An arrival exactly at the time limit can complete the batch first. Clear the value to wait for a full batch.
3. Run the simulation and open the CSV named in the Log block. Compare **Created (s)** and **Time (s)**. In **Result details**, **Batch 3: batches released by size per repeat** should show **0** and **Batch 3: batches released by maximum wait per repeat** should show **3**.

| Original arrival times (s) | Partial batch leaves Batch 3 (s) | Parts leave Hold and Split (s) |
| --- | ---: | ---: |
| 0, 60 | 90 | 210, 210 |
| 120, 180 | 210 | 330, 330 |
| 240, 300 | 330 | 450, 450 |

The timed model runs three treatments instead of two. Its first two parts leave 30 s earlier than the baseline’s first three. At the 420 s deadline, four parts have departed. The final two leave at 450 s, so this setting misses the six-part deadline by 30 s.

For a deadline check, rerun with **120 s**. The third part in each group arrives exactly at the time limit and completes a full batch. Result details shows **2** batches released by size and **0** by maximum wait. The output returns to three parts at 240 s and three at 420 s.
