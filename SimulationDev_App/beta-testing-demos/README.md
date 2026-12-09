# Demo log

This folder keeps the team's demos for the Line Simulator, filed by the agent (AI team member) that made them. The log explains how to try each one, how it works, and why it was made that way.

**How this log was made.** On 2026-12-08 the makers explained their demos by reading their files and the project records. Live discussion was not recorded. "Reconstructed" marks a reason worked out later. Where an entry names no other options, none were recorded. Customer quotes come from the project log. The same day, the student followed the steps of all 12 web page demos and recalculated key numbers. All the steps could be followed, and every recalculated number matched. The steps in the desktop app were not tried.

## Open a demo

1. GitHub shows HTML pages as code. On the repository's main page, choose **Code > Download ZIP**, then unzip it.
2. Open `SimulationDev_App/beta-testing-demos`, then the demo's folder.
3. Double-click the `.html` file to open it in a browser. Keep each demo's files together.

Use a window at least 1280 pixels wide. The programmers' three demos are not web pages, so see their entries.

**To get app version v4_4-P1,** use the [Windows download](https://github.com/garrrynedshed/SimulationDev_App/releases/download/v4_4-P1/LineSimulator-win-x64.zip). Unzip it and open `LineSimulator.exe`. Nothing else needs installing.

## All demos

| Demo | Files | Made by | Question it answers | Customer status |
|---|---|---|---|---|
| [Line workspace](#line-workspace) | [Folder](designer/line-workspace/) | Designer | Which station limits my line? | Awaiting review. Layout replaced by the modeling canvas |
| [Modeling canvas](#modeling-canvas) | [Folder](designer/modeling-canvas/) | Designer | Can I build a model from blocks, without code? | Building the app from it approved. Screen awaiting review |
| [Animation workspace](#animation-workspace) | [Folder](designer/animation-workspace/) | Designer | Can I lay out and play a picture of the line? | Awaiting review |
| [Animation object picker](#animation-object-picker) | [Folder](designer/animation-object-picker/) | Designer | Which picture menu works best in a narrow window? | Awaiting review. One option built in the app |
| [Floor plan editor](#floor-plan-editor) | [Folder](designer/floor-plan-editor/) | Designer | Can I draw a floor plan inside the app? | Awaiting review. App version built |
| [Layout alternatives](#layout-alternatives) | [Folder](designer/layout-alternatives/) | Designer | Which room arrangement shortens trips most? | Awaiting review. App version built |
| [Emergency department objects](#emergency-department-objects) | [Folder](designer/ed-animation-objects/) | Designer | Can I read beds, patients and tests without motion or color? | Awaiting review. App version built |
| [Batch and Separate scene](#batch-and-separate-scene) | [Folder](designer/batch-separate/) | Designer | Can six parts ship by 7 min in groups of three? | Awaiting review |
| [Conveyor walkthrough](#conveyor-walkthrough) | [Folder](designer/conveyor-walkthrough/) | Designer | Can I restyle and resize objects without changing results? | Styles approved. Resizing awaiting review |
| [Conveyor styles](#conveyor-styles) | [Folder](visual-designer/conveyor-styles/) | Visual designer | Can I tell three conveyors apart by shape? | Approved 2026-12-08 |
| [Shiftloom identity](#shiftloom-identity) | [Folder](visual-designer/shiftloom-identity/) | Visual designer | Could this be the product's name and look? | No decision recorded |
| [Conveyor problem](#conveyor-problem) | [Folder](programmer/conveyor-problem/) | Programmer | What does a stopping belt cost? | Trial app awaiting review |
| [Data collection entries](#data-collection-entries) | [Folder](programmer/data-collection-entries/) | Programmer | Can I pick CSV columns from a list? | Approved, shipped in v4_4-P1 |
| [Component matching](#component-matching) | [Folder](programmer-two/component-matching/) | Programmer Two | Can a line build kits without mixing products? | Awaiting decision. Team suggests parking the new block |
| [Patient journeys](#patient-journeys) | [Folder](unrecorded/ed-patient-journeys/) | Not recorded | What route does each kind of patient take? | Not recorded |

## What the team has learned

1. **The busiest station may not be the one that limits the line.** Make each station 10% faster in turn and see what output gains. ([Line workspace](#line-workspace))
2. **Keep building the model and watching it separate.** This replaced the first "Watch" button. ([Animation workspace](#animation-workspace))
3. **Draw only what the simulation recorded.** Never guess what a block holds from a countdown. ([Batch and Separate scene](#batch-and-separate-scene))
4. **Drawing must never change results.** ([Conveyor walkthrough](#conveyor-walkthrough))
5. **Show states with words and shapes, not color alone.** ([Emergency department objects](#emergency-department-objects))
6. **Plan units are not meters.** Never turn them into travel times. ([Layout alternatives](#layout-alternatives))
7. **Recording can change results.** Recording a random formula draws an extra random number, so the app now refuses it. ([Data collection entries](#data-collection-entries))
8. **Try the existing blocks before building a new one.** They gave the same kits at the same times. ([Component matching](#component-matching))
9. **A fix may only help under some conditions.** When parts bunch up, those behind a stopped part keep moving until they touch it. That gives 42 more parts an hour at one arrival every 10 s, but no extra output at one every 12 s. ([Conveyor problem](#conveyor-problem))

## Designer

### Line workspace

**Question.** Which station limits my line, and what would improving it gain?

**Open and try.** Open `mockup.html`.
1. Press **Go to Paint** and type 54 in **Cycle time**.
2. Press **Run simulation**. The answer is "Weld limits the line", at 54.7 parts/h.
3. Change any value. The results are marked out of date.

**How it works.** Nothing is simulated. The page stores results for one invented line, worked out by a throwaway script that was not kept. The page labels them "Simulated", but no simulation runs.

**How we got here**
- **Problem:** on 2026-12-06 the customer chose "Find the bottleneck" of a production line as the first goal. The bottleneck is the station that limits output.
- **Choice:** the designer put the answer at the top and judged stations by the 10% test. Paint works 82% of the time and Weld 76%, yet Weld limits the line. Weld also loses time to breakdowns and changeovers, so it is busy or stopped 97% of the time.
- **What happened next:** the customer asked for "different type of elements like Arena Simulation software". The fixed line and input table gave way to the [modeling canvas](#modeling-canvas).

**Tested and limits.** Two simple cases matched hand calculations. The student also recalculated the line's limits, and they matched. The full line has no independent check.

**For the next person.** Keep the answer at the top, the likely ranges and the "out of date" warning. [Design notes](../design/R1-line-workspace/notes.md).

### Modeling canvas

**Question.** Can an engineer build a model from blocks, and add Python code only if wanted?

**Open and try.** Open `mockup.html`. The black strip guides you.
1. Drag **Conveyor** into the gap between Weld and "Weld OK?".
2. Drag from the dot on Weld's right side to the conveyor, then from the conveyor's dot to "Weld OK?".
3. Select the conveyor. Enter **Length** 6, **Speed** 0.2 and **Holds up to** 12.
4. Press **Run simulation**. Weld limits output, at 53.0 good parts/h.
5. In the strip, choose **4 Python** and press **Run simulation**. Do the same with **5 Code mistake**. **6 Shared model** opens a safety warning.

**How it works.** Nothing is simulated and no Python runs. The page compares your model with two stored samples and shows results only for a match. It labels these stored results "Simulated". All values are invented.

**How we got here**
- **Problem:** on 2026-12-06 the customer asked for "a fully integrated windows app" with Arena-style elements that users can program, then chose Python.
- **Choice:** a free canvas with a toolbox. Python stays off the main path, so engineers can ignore it.
- **Customer feedback, 2026-12-06:** "Yes, start building". The customer has not commented on the screen itself.
- **Replaced:** the **Watch** button. The customer wanted "the simulation window and animation windows separately so that the user can have clean separation of work". That led to the [animation workspace](#animation-workspace).

**Tested and limits.** A simple case matched a hand calculation. Nothing is saved.

**For the next person.** Do not bring back **Watch**. [Design notes](../design/R5-modeling-canvas/notes.md).

### Animation workspace

**Question.** Can an engineer lay out and play a picture of the line, kept separate from the model?

**Open and try.** Open `mockup.html`.
1. Drag **Pack** from the list onto the floor plan.
2. Press **Conveyor 1**. Click where the belt starts, turns and ends, then press **Done**.
3. Choose **Play** beside **Lay out**, then press the **Play** button at the bottom. Try the time slider and **Step**, which jumps to the next event, not by 1 s.
4. Choose **3 Split** in the black strip. Drag the dark Animation bar to the right side.
5. Try **5 Present**, and press Esc to leave it. Then choose **6 Lock-up** (parts waiting for each other forever) and press **Add a buffer there**.

**How it works.** A small script works out one example hour from the sample line's times, with breakdowns at chosen moments. It is not the app's simulation engine. The lock-up is a drawn moment.

**How we got here**
- **Problem:** the customer asked for "an animation section" to "understand the flow of the operations", then for separate windows.
- **Customer feedback, 2026-12-06:** a split screen to see both at once, then "can the animation window be dragable to the right side of the screen". Both were added.
- **Designer's choices:** the animation starts at the bottom, because lines are usually wide. Parts cross a conveyor in the model's time, however long it is drawn.

**Tested and limits.** Part counts and conveyor limits were checked at every second of the hour. The page cannot zoom or load your own image.

**For the next person.** Keep the state words, symbols and patterns. Still open: should the animation start on the right? [Design notes](../design/R8-animation/notes.md).

### Animation object picker

**Question.** Which picture menu is easiest to use when the Animation window is narrow?

**Open and try.** Open `mockup.html`.
1. Tick **Mockup · Narrow split**.
2. Choose **Carton**. Set **Part source** to Incoming parts, then click the floor.
3. Set **From station** to Press and **To station** to Inspect. Press **Bind path** to link the drawn path to the two stations.
4. Repeat with **Picture shelf** and **Quick insert** at the top. In **Quick insert**, press **Find picture…** first, then choose Carton.

The page calls part pictures "Entity pictures".

**How it works.** One page holds three menus, each with its own trial until you reload. Nothing moves or is saved.

**How we got here**
- **Problem:** the customer asked for alternatives to the animation object menu, using the process-block menu as a reference.
- **Options the designer (Gauss) compared:**

| Option | For | Against |
|---|---|---|
| Grouped toolbox (recommended) | Scene artwork and part pictures are both visible | Always takes space |
| Picture shelf | Larger pictures | Shows one group at a time |
| Quick insert | Leaves most room for the floor | You must know the name or open the list |

- **Result:** a grouped toolbox was built in the app. No customer choice between the three is recorded.

**Tested and limits.** The designer tested all three in Chrome by click, keyboard and drag, at three widths.

**For the next person.** Keep scene artwork and part pictures apart. They attach to different things. [Design notes](../design/animation-object-picker/notes.md).

### Floor plan editor

**Question.** Can a modeler draw a floor plan and place model elements on it inside Animation?

**Open and try.** Open `mockup.html`.
1. Press **Blank plan**. Choose **Area**, type an **Area name** and click two opposite corners.
2. Choose **Wall** and click both ends. Choose **Opening** and click the wall.
3. Under **Model elements**, choose an element and click its place. Place a second one.
4. Choose **Visual route**. Click the first blue square, then the second.
5. Press **Preview route**, then **Play**.

**How it works.** A dot follows the last route for 10 sample seconds. Nothing is simulated. **Save demo** keeps the plan in this browser only.

**How we got here**
- **Problem:** the customer asked to draw floor plans in the app.
- **Choice:** the designer (Gauss) separated drawings (walls, areas) from linked elements (markers tied to the model). Drawings never change results.
- **What happened next:** the customer asked for the app version. The programmer (Bernoulli) built it, and results were identical before and after drawing.

**Tested and limits.** The main steps were tested in Edge, including scale and image import. Two faults remain, Reconstructed from the code: **Finish route** only shows a message, so click the destination instead. Opacity changes cannot be undone.

**For the next person.** Keep drawn shapes and linked elements visibly different. [Design notes](../design/R8-floor-plan-editor/notes.md).

### Layout alternatives

**Question.** Which approved room arrangement shortens patient trips most, compared with the starting layout?

**Open and try.** Open `mockup.html`.
1. Press **Duplicate baseline**, type a name and press **Save name**.
2. Set **Internal seating module** to Waiting module east. The change reads -2.17%. A minus sign means less patient travel, which is better.
3. Select **Baseline**, press **Find suggestion**, then **Save name**. It reads -5.54%.
4. Tick **Show baseline outlines** to see what moved.
5. Optional: press **Trace footprint** and click two opposite corners. Do not drag. If the area is too small or overlaps another, the option shows "Needs attention" and no score.

**Archive** hides an option. **Restore** is under **Archived options**.

**How it works.** The scores are really calculated: number of trips times the across-plus-down distance between room centers. **Find suggestion** tries every approved combination, nine at first. The 17,224 trips come from the team's Year 5 emergency department model. The baseline is that model's starting layout, inside the case's proposed floor plan. It is not an existing hospital's plan. Plan units are distances on the drawing, whose full width is 100.

**How we got here**
- **Problem:** the customer asked for coursework methods on layout optimization, then for a way to create different alternatives. The student found the flow-distance method.
- **Choice:** the designer (Gauss) protected the baseline, so every option is compared with the same plan (Reconstructed).
- **What happened next:** the customer asked for the app version. It uses a compact panel, to fit a narrow Animation window.

**Tested and limits.** The main steps and scores were tested in Edge. The student recalculated all nine combinations, and the scores matched. An earlier student calculation also matched the app version. Walls and corridors are ignored, a traced rectangle counts as approved at once, and there is no undo.

**For the next person.** A shorter score does not mean shorter waits. [Design notes](../design/R8-layout-alternatives/notes.md).

### Emergency department objects

**Question.** Can people read beds, patients, X-ray scans and blood draws on a plan without motion or color?

**Open and try.** Open `preview.html`.
1. Under **Object**, choose Patient. Switch between **Walk-in** and **Ambulance arrival**, then move **Position along arrival route**.
2. Choose X-ray machine and switch between **Idle** and **Scanning**.
3. Choose Blood draw and try its three states. **Inactive** hides the blood draw on purpose.

**How it works.** You switch each state by hand. The slider moves the patient along a stored route. Nothing is simulated. Who drew the artwork is not recorded.

**How we got here**
- **Problem:** the customer asked for an emergency department case with patient paths, one X-ray machine and nurses who draw blood.
- **Choice:** each state changes shape as well as color, as the brief asked. Beds show a shared count, because the model does not record which patient has which bed.
- **Customer feedback:** one brief calls the designs "approved", but no customer approval was found.

**Tested and limits.** The app version switches states from recorded events. Students checked it against patient records.

**For the next person.** Show a scan or draw only between its recorded start and end. [Design notes](../design/R8-ed-objects/notes.md).

### Batch and Separate scene

**Question.** Can six parts ship by 7 min when they are treated in groups of three?

**Open and try.** Open `mockup.html`. Press **Next checkpoint** four times. Each time, read the shipped count under "Split and ship" and the time line below it. At 120 s three parts become one batch. At 240 s three ship together. At 420 s all six have shipped. Each batch is treated for 120 s: from 120 to 240 s, then from 300 to 420 s.

**How it works.** Five fixed moments are written in the page, based on the app's Batch and Separate sample. Nothing is simulated.

**How we got here**
- **Problem:** on 2026-12-08 the project manager asked the team to improve the sample animations, starting with this one.
- **Choices:** the designer left the Split rack empty, because parts spend no time there in the model. The 239.75 s moment shows the next group arriving before the first finishes (Reconstructed).
- **What happened next:** the visual designer was assigned the merge tray, grouped parts and split rack artwork. The sample shipped in v4-P2 uses a tray, a three-part key and a rack.

**Tested and limits.** It cannot play continuously. Its equipment shapes are placeholders.

**For the next person.** In the app's artwork, the tray's three slots show the recipe, not what is inside. Read the live count beside it.

### Conveyor walkthrough

**Question.** Can an engineer restyle and resize a conveyor, station or part without changing the simulation?

**Open and try.** Open `walkthrough.html`.
1. Click the long roller conveyor between Press 2 and Packing, not the small "Conveyor" card. Choose **Belt**.
2. Drag a blue square on its edge, or type 64 in **Width on screen (px)** and press Enter.
3. Press **Undo layout**, then **Redo layout**.
4. Click Press 2 on the plan. (In the **Object** list, "Press 2 to Packing (path)" is the conveyor.) Clear **Keep proportions** and type 160 and 120.
5. Press **Save**, then **Close and reopen the file**.
6. Set **Mockup: conveyor state** to "Recorded (needs new work)" and press **Play**. The conveyor stops from 8 to 10 s. **Start over** resets the page.

**How it works.** The 20 s trip and the stop are invented. Saving uses this browser only. The artwork comes from [Conveyor styles](#conveyor-styles).

**How we got here**
- **Problem:** the customer asked for professional conveyor styles and control over the size of animation objects.
- **Designer's proposal, width in pixels:** at true scale, a 0.6 m belt on a 100 m plan would be about 5 pixels wide, too thin to read.
- **Customer, 2026-12-08:** "have the user decide", with pixels as the default. The project manager read this as offering meters when the floor plan has a size.
- **Designer's proposal, write only "Stopped":** a word on every conveyor hides the one that stopped.
- **Customer, 2026-12-08:** "labels should be running and stopped". The proposal was turned down.
- **Also decided that day:** a part waiting to get on is drawn separately, then rides at the conveyor's speed.

**Tested and limits.** Tested by the designer in a browser. The page still shows the older label and pixel proposals.

**For the next person.** Follow the customer's decisions, not the page. The thread continues in [Conveyor problem](#conveyor-problem).

## Visual designer

### Conveyor styles

**Question.** Can people tell belt, roller and slat/chain conveyors apart by shape alone?

**Open and try.** Open `comparison.html`.
1. Clear **Show style names** and guess A, B and C. Tick **Grayscale**.
2. Press **Play**. The conveyors stop from 4 to 6 s.
3. Try **Speed**, **Width**, **Floor** and **Reduced motion**.

**How it works.** `conveyor-art.js` draws each conveyor by repeating a small tile along a center line. All timing is sample data.

**How we got here**
- **Problem:** the app had one conveyor symbol, with one size and no running or stopped mark.
- **Choices:** all three styles share the same colors, so only shape and texture differ. Surfaces that would flicker at high speed are held still on purpose.
- **Customer feedback, 2026-12-08:** "yes those three styles, i want to see the animation running in the simulation app as a sample file with a conveyor problem". That led to the [conveyor problem](#conveyor-problem).

**Tested and limits.** The project lead checked it in a browser. A test with first-time viewers is not recorded.

**For the next person.** Keep the center line fixed when the width changes.

### Shiftloom identity

**Question.** Could Shiftloom be the product's name and look?

**Open and try.** Open `preview.html`. Press **Play**, or use **Step 1 s** and **Simulation time**. Scroll down for the symbols.

**How it works.** One time value moves one part: it waits 2 s, rides 4 s and is pressed for 2 s. The tag says "Simulated", but no simulation runs.

**How we got here**
- **Problem:** on 2026-12-06 the customer asked for a visual-design agent, a logo, animation artwork and product names.
- **Options:** the project manager proposed Shiftloom, for how a shift's people, parts and machines fit together. CycleTrace and QueueWorks Studio are the alternatives.
- **Result:** the app's Animation uses the six symbols. Since v4-P2 the app shows the name Line Simulator and a three-station logo. No customer decision on the Shiftloom name was found.

**Tested and limits.** Testing is not recorded. The logo is not shown at Windows icon sizes, which the brief asked for.

**For the next person.** Before using any of the names, check that it is available. [Design notes](../design/visual-identity/README.md).

## Programmer

### Conveyor problem

**Question.** What does a stopping belt cost, and does letting parts bunch up fix it?

![Trial app at 66 s: the belt is stopped with two parts on it, while the roller and slat conveyors run](programmer/conveyor-problem/trial-app-66-s.png)

**Open and try.** The trial app is on the project PC, in `build-evidence/conveyor-sample/app/`. It is not on GitHub. Its title bar says v4-P2.
1. Open **File > Samples > Conveyor problem** and choose **Run & watch**.
2. Move the time slider to 66 s. The belt is stopped.
3. Repeat with **Conveyor problem, parts bunch up**. The belt keeps running.
4. Choose **Run simulation** in both and compare.

Without the trial app, open the two `.model` files in [v4_4-P1](#open-a-demo) with **File > Open**. The results are the same, but the conveyors are not drawn. Do not save the files there, because that drops the scene's conveyor links.

| First hour | Whole belt stops | Parts bunch up |
|---|---|---|
| Parts dispatched | 314 | 356 |
| Average time in system | 261.9 s | 53.9 s |
| Parts inside at the end | 47 | 5 |

The stopping belt can pass only about 318 parts an hour (3 parts every 34 s). At one part every 10 s, 360 arrive, so it falls behind. At one every 12 s, only 300 arrive, so both belts keep up. Bunching up then adds no output, but still saves about 4 s per part (from the student's script).

**How it works.** This is a real simulation of an invented line, with nothing random. "Bunch up" means parts behind a stopped part keep moving until they touch it. A part arrives every 10 s. Every third inspection takes 22 s, the others 4 s. The models differ in one setting: **Belt conveyor > When a part stands on it**. The [guide](programmer/conveyor-problem/conveyor-problem.md) lists every block.

**How we got here**
- **Problem:** the customer approved the [conveyor styles](#conveyor-styles) and asked to see them running in the app.
- **Who did what:** the project manager chose the stopping-belt problem. The student worked out the [expected answer](programmer/conveyor-problem/expected.md) by hand. The programmer made the app record and draw the conveyors.
- **Why a separate trial app:** the team adds a feature to the main app once its confidence score reaches 70 out of 100. Animation was at 45.

**Tested and limits.** 1,227 automatic checks passed, and playback matched the student's times up to 150 s. The student recalculated the belt stops and first-hour results, and they matched. The app steps above were not tried for this log. Widths are in pixels only, parts jump 25 pixels when they get on, and playback ends near 50 min.

**For the next person.** Keep drawing from the recording. The code must be merged by hand into v4_4-P1. A finished version is estimated at 3 to 6 days.

### Data collection entries

**Question.** Can a model author choose several CSV (spreadsheet text file) columns in one block, without typing codes?

**Open and try.** See the [picture](programmer/data-collection-entries/prototype.png), or try it in [v4_4-P1](#open-a-demo).
1. Open **File > Samples > Data Collection** and save a copy in your own folder.
2. Select the **Finished parts** block.
3. Set **Show** to **My names**, search `LeftS1` and choose **Add entry**.
4. Set **Show** to **Built-in names**, search `WaitingTime` and choose **Add entry**.
5. Try **Up**, **Down**, **Remove** and **Undo**.
6. Choose **Run simulation**, then open `finished-parts.csv` in your folder. It has 8 rows and your new columns.

**How it works.** The list edits the block's saved column text, which is the only copy. "My names" are names the user created. "Built-in names" come from the simulation.

**How we got here**
- **Problem:** columns were typed as codes, and one list mixed all names. The customer asked to "enter multiple data collection entries into a single block", choose user variables and "filter for built in system variables".
- **Who did what:** the designer wrote the layout, the student checked the name groups and worked out a test case, and the programmer built it.
- **Choice:** the saved text format stayed, so older models still work.
- **Left out:** dragging to reorder. Reason not recorded.
- **What went wrong:** the student found that recording a random formula changed the results. The app now refuses such entries.
- **Customer feedback, 2026-12-08:** "Yes, confirmed", then "Yes, publish v4_4-P1".

**Tested and limits.** The CSV matched the hand-worked case, and 1,225 automatic checks passed. Adding and reordering with a real mouse was not checked, and the app steps above were not tried for this log.

**For the next person.** To record a random value, save it with an Assign block first and record that.

## Programmer Two

### Component matching

**Question.** Can a line build kits of one housing plus the right number of inserts, without mixing products? (Reconstructed)

**Open and try.** This demo is text only and needs the .NET 11 SDK (Microsoft's programming tools). In its folder, run `dotnet run --file Match.cs`. Each "observed" line should equal the "expected" line above it.

**How it works.** The program uses the oldest parts first, by product and role. Role means housing or insert. In IDs like A-H1, A is the product and H a housing. I is an insert. Arrivals are made up. It does not use the simulator. Its README predates attempts 2 and 3 below.

**How we got here**
- **Problem:** the customer asked Programmer Two to work on innovations with the student. A Batch block only counts parts, so three A parts could be two housings and one insert.
- **Attempt 1:** this standalone program.
- **Attempt 2:** a new Match Components block. It passed 1,237 checks and the student's case, but is not in any release.
- **Attempt 3:** existing blocks. Batch groups the inserts, Match pairs each set with a housing, and Batch makes the kit. It gave the same kits and times.
- **Recommendation, 2026-12-08:** ship a sample with existing blocks (0.5 to 1 day) and park the new block (2 to 3 days to finish). The customer has not decided.

**Tested and limits.** All six cases passed again on 2026-12-08. The student recalculated the kits, and they matched. With existing blocks, kits come apart in two steps (Reconstructed).

**For the next person.** Keep the student's case as the test. Reconsider the new block if kits with more than 4 inserts must come apart in one step. The files for attempts 2 and 3 are on the project PC, in `build-evidence/next-release/`.

## Maker not recorded

### Patient journeys

**Question.** What route does each kind of emergency patient take through the proposed layout?

**Open and try.** Open `ed-process-animation.html`. Choose one of the four journeys, then use **Play**, **Previous**, **Next** or the slider.

**How it works.** Each journey is a hand-placed list of stops. A dot spends 2.4 s between stops, whatever the distance. It uses no simulation data.

**How we got here.** The maker, reasons, options and customer feedback are not recorded. The floor plan picture in this page was later reused for the [floor plan editor](#floor-plan-editor) in the app.

**Tested and limits.** Earlier testing is not recorded. Do not read waits or walking times from it.

**For the next person.** For simulated movement, use the emergency department samples in the app (Reconstructed).

## Other things tried

| What | Made by | Question | Result and lesson |
|---|---|---|---|
| [Line engine](../prototypes/R1-line-engine/) | Programmer | Can an engine name the bottleneck? | Yes, with output within 2% on two lines. Replaced by a general engine |
| [Blocking and conveyors](../prototypes/R5-blocking-conveyor/) | Programmer | Can one engine handle full buffers, two conveyor kinds and forklifts? | All 36 checks passed. Rework loops and shared forklifts can lock up, so the engine must detect it |
| [Python engine](../prototypes/R6-python-engine/) | Programmer | Is Python inside the app fast enough? | One million calls took 3.53 s, against a 60 s limit. Run simulations in a separate process, so endless user code cannot close the app |
| [Data collection](../prototypes/R9-data-collection/) | Programmer | Can a block record parts without changing results? | Yes. All 1,281,729 waits matched. Recording every repeat can exceed Excel's row limit |
| Playback speed (`prototypes/R8-playback-speed`, project PC only) | Programmer | Does v4-P2 play 500 moving parts at 30 frames per second? | No, about 22. The timer is the limit, not drawing. A shorter timer averaged 35, but unevenly. Not shipped. The customer has yet to say whether 30 means the average or every frame |
| Drag-selection review | Programmer Two | Does selecting objects by dragging work at every zoom? | 40 checks passed and 2 failed. Letting go outside the canvas can select hidden objects. Moving a compact anchor (small marker) and a card together changes their spacing at other zooms. Neither is fixed in v4_4-P1 |
| Agent Studio | Designer, with badges by the visual designer and student reviews | Can the customer design agent badges and read agents' skills in plain words? | For the AgentHub Viewer, not this app. In a blind test, a cap first read as "teacher" and a clipboard as "tester", so role labels were kept. Awaiting customer review. Moved to another workspace on 2026-12-07. The mockup is still on GitHub, in `SimulationDev_App/design/hub-agent-studio/` |

## Adding a demo

1. Put a copy in `<maker>/<demo>/`, with only the files it needs to run. Leave the original where it was made.
2. Add a row to the table and an entry with the same headings. Write "Not recorded" rather than guess.
3. Have the student try each new entry before it is finished.
4. When a demo changes, replace the copy and add a dated line to its entry. Keep failed and parked ideas.
