# Arena glossary

The application follows Arena's modules and expression language, but labels its fields in plain English. This page maps Arena's names to the application's, for people who know Arena.

In the application:

- Rest the pointer on a field in the properties panel to see what Arena calls it.
- For an element that Arena does not have, the properties panel says how Arena models it, under the element's description. The toolbox tooltip says the same.
- The **Spreadsheet** tab is Arena's spreadsheet view. Choose a type to see every element of it in a table, and rest the pointer on a column heading to see what Arena calls the field.

## What works differently from Arena

- **Formula times are in seconds.** In Arena, an expression is in the units chosen beside it. Here, a formula in a time field always gives seconds, so a five-minute mean is `EXPO(300)`. A Failure is the exception: it has its own unit choice.
- **The warm-up comes before the simulated time.** Arena's Replication Length includes the Warm-up Period. Here, "Simulated time, each repeat" is counted after the warm-up. An Arena run of 10 days with a 2-day warm-up is a 2-day warm-up and 8 days of simulated time here. TFIN, the end time, is the same in both.
- **Room can run out.** A Station holds one part, and a Buffer a limited number. A part moves on only when the next element has room. Until then it waits where it is, and a Process keeps its resource. In Arena, parts wait only in queues, which have no limit. In a model without Stations or Buffers, nothing runs out of room, as in Arena.
- **Each element has its own random numbers.** In Arena, every distribution without a stream argument draws from stream 10, which the whole model shares. Here, each element draws from its own stream, so changing one element leaves the others' draws as they were. Arena's stream argument, as in `EXPO(5, 2)`, chooses a stream that the whole model shares, as in Arena.
- **Data modules are on the canvas.** In Arena, data modules such as Resource and Set are not in the flowchart, and are edited only in the spreadsheet view. Here, each is an element on the canvas that is not connected. The **Spreadsheet** tab shows the elements of any type, data or not, in a table.
- **Every day is 24 hours.** There is no Hours Per Day setting. Schedules repeat every day.
- **Locations and sequences have names, not numbers.** Entity.Station and Entity.Sequence hold names, such as "Paint", where Arena holds numbers. Formulas compare them as text, as in `Entity.Station == "Paint"`.

## Basic Process

| Arena | In the application | Notes |
|---|---|---|
| Create | Create | Time Between Arrivals: Random (Expo) is "At random times", Constant is "Specified distribution" with a number, Expression is "Formula (seconds)" and Schedule is "By schedule". "Always available" is the application's own: a new part as soon as the last one moves on. |
| Process | Process | The actions are Seize Delay Release, Seize Delay, Delay Release and Delay. For a set of resources, the selection rules are Cyclical, Random, Preferred Order, Specific Member, Largest Remaining Capacity and Smallest Number Busy. Each chooses among the members with a unit free. For the last two, ties go to the first in the list. Set Index is "Member's place in the list", a formula worked out when the part arrives. Save Attribute is "Save the member's place in attribute", which needs a declared numeric attribute. Members may have several units, and a part takes one. Allocation is "Time counts as". |
| Decide | Decide | 2-way and N-way, by chance or by condition. A Decide can also branch by the current shift or the clock hour, which Arena does with a condition. |
| Batch | Batch | Temporary or permanent, any entity or by attribute, and the save criteria First, Last, Sum and Product. |
| Separate | Separate | Duplicate Original, and Split Existing Batch with Retain Original Entity Values or Take All Representative Values. |
| Assign | Assign | Variables, attributes, Entity.Type, Entity.Sequence and Entity.Jobstep. Variable Array (1D) and (2D) are one value of an array, such as `Demand(2) = 5` or `Rates(Row, 3) = 0`. |
| Record | Record | Count, Time Interval, Time Between and Expression. |
| Dispose | Dispose | Arena counts every part that leaves. Here, "Count these parts as" chooses output, scrap or neither. |

| Arena data module | In the application | Notes |
|---|---|---|
| Entity | Entity.Type | An entity type is text, set by a Create, an Assign or a Batch. |
| Queue | "Queue order" on each Process and Seize | First in first out, last in first out, or by a priority formula. Parts waiting for one resource at several elements share its queue, in priority order. |
| Resource | Resource | Capacity is "How many". Based on Schedule is "Daily staffing shifts". A resource's failures are Failure elements. StateSet Name is "State set". |
| Schedule | On the element that uses it | Arrival rates by time of day on a Create, and staffing shifts on a Resource. |
| Set | A set of resources on a Process, or a Set | Type Resource is a set of resources on a Process: its members are listed in order on the Process, and each has one unit. Type Entity Type is a Set of names, such as the entity types an Assign gives with MEMBER. Types Counter, Tally and Entity Picture are not offered. |
| Attribute, Variable | "Model names" in Run settings | One per line, such as `attribute Weight number` or `variable Count number = 0`. Text values are declared with `text`. Rows, or rows and columns, after the name make an array: `variable Demand(3) number = 10, 20, 30`, or `variable Rates(2, 3) number = 1, 2, 3; 4, 5, 6` with a semicolon after each row. One starting value can stand for all of them. Formulas read `Demand(2)` and `Rates(1, 3)`, counting from 1; a fraction is cut off. Each repeat starts again from the starting values, as Arena's Clear Option System does. |

## Advanced Process

| Arena | In the application | Notes |
|---|---|---|
| Hold | Hold | Wait for Signal, Scan for Condition and Infinite Hold. |
| Signal | Signal | |
| Search | Search | A Hold's queue, a batch, or an expression. The place found is in J. |
| Remove | Remove | From a Hold's queue. |
| Match | Match | Two to five queues, Any Entities or Based on Attribute. A formula gives each part's queue, where Arena has an entry point for each. |
| Pickup, Dropoff | Pickup, Dropoff | |
| Seize, Release | Seize, Release | Try Seize is the application's own: it takes the resource if it is free, and otherwise sends the part on by Unavailable at once. Resource State, on a Seize or on a Process that takes a resource, is the state of the resource's set that it is in while the part holds it; blank is busy. |
| Delay | Process, with "Work only, without a resource" | |
| ReadWrite | ReadWrite | Reads CSV and text files. The File data module's settings, such as the End of File Action, are on the ReadWrite. To write files, use a Data collection. |
| Failure | Failure | Time and Count failures, Uptime in this State only: Busy, and the Ignore, Wait and Preempt rules. |
| Statistic | Statistic | Time-Persistent, Output and Frequency. Record makes Arena's Counter and Tally statistics. |
| Store, Unstore | Store, Unstore | Type Storage. An Unstore with no storage is Arena's Default: the last storage the part entered. NSTO counts the parts in a storage. A part is in a storage once at most, and it may not leave the model while it is in one. |
| Adjust Variable | Adjust Variable | The variable is written as in a formula, such as `Level` or `Level(2)`, for Variable Type and its Row and Column. It goes in a straight line, from its value when the part came, to the To Value at the Rate, per second, minute or hour. It is written at each Update Interval and at the end. The part waits until then, and Allocation is "Time counts as". |

| Arena data module | In the application | Notes |
|---|---|---|
| Storage | The storage named on a Store | A storage exists when a Store names it. |
| StateSet | StateSet | Its states, one per line. AutoState is written after the name, such as `Waiting = Idle`, to name one of the states every resource has: Idle, Busy, Inactive or Failed. A Resource names the set it uses. STATE gives a state of its own, which a Seize or Process puts the resource in, as its place in the set, counting from 1; idle, busy, inactive and failed keep -1 to -4, under the set's names. A frequency of STATE lists the set's states in its order, then those it does not name. The resource stays in the state while any part holds it, until the last part to take it names another; it is idle again when all its units are free. |
| Advanced Set | Set | Set Type Other is a Set whose members are "Names": any names, one per line. A Set whose members are "Locations" lists Locations or Enters, and a Route, a Transport, a Convey or a Leave can send each part to one of them by formula, such as `MEMBER(Cells, Which)` for an attribute Which. Arena makes such a set with a Station or an Enter of Station Type Set. Set Types Queue and Storage are not offered. |
| Expression | `expression` in "Model names", in Run settings | Such as `expression Work = TRIA(5, 8, 12)`, or an array such as `expression TypeTime(3) = 10, EXPO(4), 5`, which formulas read as `TypeTime(2)`. An expression is worked out each time it is used, with the random numbers of the element that uses it: naming it gives the same run as writing its formula in place. An expression can use others, but not itself. It is a number or text, as its formula is. |

## Advanced Transfer

| Arena | In the application | Notes |
|---|---|---|
| Station | Location | The application's Station is a machine, so Arena's Station is called Location. A Location takes no time. A part that arrives, by a route or by a connection, goes on to the element connected after it. |
| Route | Route | Destination Type Station is "A location", By Sequence is "The next location in its sequence" and Expression is "The location a formula names", a text formula such as Entity.Type. A Route is not connected onward: its location leads on. At the end of the route, a part waits until the element after the location has room. |
| PickStation | PickStation | Picks the location with the smallest or the largest value of a formula, such as `NE(Drill)`, or `NQ(Drilling)` for the queue of the Process after it, then routes the part there. A tie goes to the location listed first. Each location has one formula, where Arena can test several criteria together. Arena's Transport and Connect options are not offered. |
| Sequence | Sequence | One step per line: a location, then its assignments, separated by semicolons, as in `Lathe \| Work = 5; Kind = "A"`. A step's assignments are made as the part sets off for it, before the route time is worked out. |
| Entity.Sequence, Entity.Jobstep, Entity.Station | The same names | Assign Entity.Sequence before a Route by sequence. Assigning it does not set Entity.Jobstep back to 0: to start a part on a new sequence, assign `Entity.Jobstep = 0` as well. Entity.Station is the destination from the moment a part sets off, so a route time formula can use it. |
| NE | NE | Parts on their way to a location, from the moment they set off until they go on from it. A part waiting at the end of its route for room still counts. |
| Transporter, Distance | Transporter | Free-path transporters. Number of Units is "Units", and Velocity is "Speed", in metres per second, empty or loaded. Every unit starts at one location. The Distance data module is on the Transporter, as "Distances": one line for each pair of locations, the same both ways. A location named only there, such as a depot, needs no connections. |
| Request | Request | The selection rules Cyclical, Random, Preferred Order, Specific Member, Largest Distance and Smallest Distance, and a priority formula. The unit comes to the location the part is at, so the part must have reached one. Waiting for a unit and the unit's trip to the part count as transfer time. |
| Transport | Transport | Destination Type Station, By Sequence or Expression, as on a Route. The trip takes the distance at the transporter's speed. |
| Free | Free | The unit stays where it is, and goes to the first part waiting for it, in priority order. |
| NT, MT | NT, MT | A transporter's busy units, and all its units. |
| Conveyor, Segment | Conveyor | Velocity is "Speed", in metres per second, and Cell Size is "Cell size", in metres. Type Non-Accumulating is "The whole belt stops" and Accumulating is "Parts behind it bunch up". The Segment data module is on the Conveyor, as "Segments": one line per segment, in order along the belt, each a whole number of cells long. A last segment back to the first location makes a loop. A location on the belt where no part stops needs no connections. Parts move smoothly, not a cell at a time. Initial Status Active and Inactive are "At the start of each repeat" it runs, or it is stopped until a Start. Max Cells Occupied and Accumulation Length are not offered: parts held up on an accumulating belt take their own cells. |
| Access | Access | "# of Cells" is a formula, 1 when blank. A part's front is at its location, with its cells behind it, so the part must have reached a location on the belt. It waits until those cells are free. Parts get space in the order they asked, and a part waits behind any that asked at the same Access before it. The wait counts as transfer time. A belt that does not accumulate stops from the Access until the part rides. |
| Convey | Convey | Destination Type Station, By Sequence or Expression, as on a Route. The ride counts as transfer time, stopped or not. Sent to the location where it stands, a part goes once round a loop, or is there at once on a belt that is not a loop. A ride against the belt stops the run. At its location, a part stays on the belt until it gets off or rides on, and a belt that does not accumulate stops meanwhile, as for an unload time. |
| Exit | Exit | Gives back all of the part's cells. Arena can give back some of them. |
| Start | Start | Sets the conveyor running again as a part passes, and takes no time. The parts on it go on from where they stand, at the speed set on the Conveyor. |
| Stop | Stop | Stops the conveyor at once, with every part on it, as a part passes, and takes no time. Parts can still get on where there is space, and get off. A ride counts as transfer time while the belt stands. NEC still counts the parts riding, and NEA only those held up behind another. |
| NEC, NEA, LEC | NEC, NEA, LEC | A conveyor's parts riding, stopped or not; its parts held up behind another, on an accumulating belt; and the length its parts take, in metres. |
| Enter | Enter | A location, which routes, sequences, PickStations, transporters, conveyors and NE can name, as they name a Location. Delay is "Unload time", which can be 0, and its Allocation is Transfer unless another is chosen. Transfer In None, Free Transporter, Exit Conveyor and Release Resource are "After that time, the part gives back" nothing, its transporter unit, its place on a conveyor, or one unit of a resource. The part gives it back as it goes on to the element connected after the Enter: while that element is full, the part keeps it. Station sets, Parent Activity Area and Report Statistics are not offered. |
| Leave | Leave | Transfer Out None, Seize Resource, Request Transporter and Access Conveyor are "First, the part takes" nothing, one unit of a resource, a transporter unit, or space on a conveyor, with the options of a Request or an Access. Then the part waits the "Load time", with its allocation, as on an Enter. Connect Type Route, Transport, Convey and Connect are "Then the part leaves" by a route, on its transporter unit, along its conveyor, or by its connection. The first three send it to a location, by Station, By Sequence or Expression, as on a Route. A Transport or a Convey uses the transporter or the conveyor the Leave names, which the part may have taken before it. The results give the wait for what the part takes under the Leave's name. Resource sets, Save Attribute and the Queue fields are not offered. |

## The application's own elements

| Element | What it does | How Arena models it |
|---|---|---|
| Station | A machine that works on one part at a time. It stops when the next element is full. | A Process that seizes, works and releases a resource with a capacity of 1. Arena's Station module is the application's Location. |
| Buffer | Space for a limited number of parts. When it is full, the element before it stops. | Arena's queues have no limit. Seize a resource with that capacity on the way in, and release it on the way out. |
| Travel | Parts move for a time, each on its own, to the element connected after it. A part waits at the end until the next element has room. | A Route between stations, or a Delay. In the application, a Route sends parts to a Location instead. |
| Breakdown | Dropped onto a Station: it breaks down after a working time, and is repaired. | A Failure whose up time counts only while busy. |
| Changeover | Dropped onto a Station: extra time every so many parts. | A further delay every so many parts, counted in a variable. |
| Try Seize | Takes a resource if it is free; if not, the part goes on by Unavailable at once. | A Decide by condition, such as `NR(Machine) < MR(Machine)`, with a Seize on its True branch. |
| Shift Clock | Keeps Clock.Shift and Clock.Hour for conditions to read. | Schedule data modules, and conditions on TNOW. |
| Data collection | Writes chosen values to a CSV file as parts pass. | A ReadWrite of type Write to File. |

## Run Setup

| Arena (Run > Setup) | In the application (Run settings) |
|---|---|
| Number of Replications | Repeats |
| Warm-up Period | Warm-up, not counted |
| Replication Length | Warm-up plus "Simulated time, each repeat" |
| Terminating Condition | Stop each repeat early when |
| Start Date and Time | Clock at simulation start: a time of day only |
| Base Time Units | Seconds, for every formula |
| Hours Per Day | Always 24 |
| Initialize Between Replications | Each repeat starts empty, with new statistics |

## Results

The results follow Arena's Category Overview: parts by entity type, queues, resources and units busy, transporters, conveyors, and value-added, non-value-added, transfer, wait and other time. Blocked time, waiting for room, is the application's own. Each average has a half width, a 95% confidence interval over the repeats. The results also export to an Excel workbook.

## Input Analyzer

Data Analysis fits distributions to a recorded sample, as Arena's Input Analyzer does, beside its own descriptive ranking.

| Arena | In the application |
|---|---|
| Fit All | Fits the Beta, Erlang, Exponential, Gamma, Lognormal, Normal, Poisson, Triangular, Uniform and Weibull families, and lists them best first, by square error. A sample whose values are all the same gets a constant. |
| Each family's fit | Maximum likelihood where the family has a usual form. The Beta is fitted by its moments, over the sample's range widened by a little at each end. A family that starts at 0 is moved up by the largest whole number below the lowest value, as in `11 + EXPO(2.5)`. |
| Square Error | The squared differences between each interval's share of the sample and the fit's chance of the interval, added up. |
| Chi Square Test | Intervals that expect fewer than 5 values are joined to their neighbours. The degrees of freedom are the intervals, less 1, less the parameters fitted. |
| Kolmogorov-Smirnov Test | With Stephens's correction for the sample size. Not given for the Poisson, whose values are whole numbers. |
| Empirical | CONT, linear across each interval of the histogram, or DISC for whole numbers. |
| The expression, copied into a module | **Apply formula** puts the chosen fit into a Create's time between arrivals, or a Process's or Station's time, as a formula in seconds. A sample recorded in minutes is multiplied by 60. |

The p-values use parameters fitted to the same sample, so they are on the high side. A histogram of whole numbers that span fewer than 40 values has one interval for each. Otherwise it has about the square root of the number of values, from 5 to 40.

## Output Analyzer and Process Analyzer

Each run keeps each response's value in each repeat: output, the parts' counts and times, each measure in the results, and each statistic. A response that some repeat did not observe, such as a wait where nothing waited, is left out.

| Arena | In the application |
|---|---|
| Output Analyzer: Compare Means | **Result details → Compare scenario** compares each response that both runs report. Runs with as many repeats are compared repeat by repeat, by a paired t. Others are compared by Welch's t, which does not take the variances to be equal. Each row gives the difference, its 95% interval and the p-value, and is marked when the interval leaves out 0. |
| Compare Variances, One-Way ANOVA | In the model's code, with checks, but not yet on screen: an F test of two variances, and a one-way analysis of variance. |
| Process Analyzer: controls | **Analysis → Scenarios** offers each number an element shows, such as a resource's count or a work time, and each variable whose starting value is one number. Each resource's count is chosen at first. |
| Scenarios | Each scenario has a name and a value for each chosen control. Scenarios save to a file of their own, with the extension .scenarios. |
| Responses | Each response of the runs, by name. **Copy all responses** copies every scenario's controls and averages for a spreadsheet. |
| Identify Best Scenarios | The scenario with the best average, higher or lower as chosen, and each scenario that a paired comparison does not show worse by more than a tolerance. The comparisons hold together at 95% confidence: each uses 1 − 0.05 / (scenarios − 1). |

Every scenario uses the run settings' repeats and seed, so each repeat draws the same random numbers in every scenario. Scenarios run one after the other, without looking for what limits output. A scenario with a value the model cannot take, such as half a person, reports the problem, and the others still run.

## Expressions

| Arena | In the application |
|---|---|
| Distributions | EXPO, UNIF, NORM, TRIA, ERLA, GAMM, BETA, LOGN, WEIB, POIS, DISC, CONT and JOHN. The long names EXPONENTIAL, UNIFORM, NORMAL and TRIANGULAR also work. Each takes Arena's stream as an extra last argument, such as `EXPO(10, 3)`: a whole number from 1 to 1,000,000, written as a number. Formulas that name the same stream take turns on it, wherever they are, and each repeat gives it other numbers. A Create's "Specified distribution" takes no stream; its formula arrivals do. |
| Math functions | ABS, SQRT, EP (or EXP), LN, LOG, MOD, AMOD, AINT, ANINT, MN (or MIN), MX (or MAX), SIN, COS, TAN, ASIN, ACOS, ATAN, HSIN, HCOS and HTAN. |
| Comparisons and logic | `==`, `<>`, `<`, `>`, `<=` and `>=`, with Arena's `.EQ.`, `.NE.`, `.LT.`, `.GT.`, `.LE.` and `.GE.`. `&&` and `.AND.`, `\|\|` and `.OR.`. |
| Variables | TNOW, NREP, MREP, TFIN, J, and the resource states IDLE_RES, BUSY_RES, INACTIVE_RES and FAILED_RES. |
| Entity attributes | Entity.SerialNumber, Entity.CreateTime, Entity.WaitTime, Entity.Type, Entity.Sequence, Entity.Jobstep and Entity.Station. |
| Functions that name an element | NQ, NR, MR, NC, NE, NT, MT, NEC, NEA, LEC, TAVG, TNUM, DAVG and STATE, and NSTO, which names a storage. Arena's `NQ(Inspect.Queue)` also works, as `NQ(Inspect)`. STATE gives a state of the resource's state set as its place in the set. |
| Set functions | MEMBER, NUMMEMBERS and MEMIDX, which name a Set. `MEMBER(Cells, 2)` gives the name of the second member, where Arena gives a number. A place is cut to a whole number, as for arrays, and a place outside the set stops the run. `MEMIDX(Cells, Entity.Station)` takes a name as text, such as Entity.Station or `"Lathe"`, and gives 0 for a name that is not in the set. |

The application adds IF(condition, then, else), COALESCE, ROUND, ROUNDUP, PICK and ResourceUtilization. It also has the part values PartNumber, LineEntry, ElapsedInLine, WaitingTime, WorkingTime and BlockedTime, Clock.Hour and Clock.Shift, and element values such as `Paint.Count` and `Staff.Busy`.

A formula with a name or function the application does not know is refused before the run, with "Unknown value" or "Unknown function".

## Not in the application yet

- **Advanced Process:** queue and storage sets, and storages named by an attribute or an expression; a StateSet state tied to a failure, a resource's Initial State, and setting a state with an Assign.
- **Advanced Transfer:** Allocate, Move, Halt and Activate; guided transporters, and units that start at different locations; Entity.CurrentStation and Entity.PlannedStation; one Station or Enter that stands for each station of a set; and Activity Areas. Travel covers a timed move between elements in the meantime.
- **Module options:**
  - Separate: Percent Cost to Duplicates, and Take Specific Representative Values.
  - Record: Entity Statistics, and Record into Set.
  - ReadWrite: Write to File, Excel and Access files, the keyboard and the screen.
  - Assign: Entity Picture.
- **Data:** counter, tally and entity picture sets, costs, entity pictures, and a variable's Clear Option and Report Statistics. A Statistic collects a variable's average over time.
- **Analysis:** the Input Analyzer's Johnson fit, and a choice of the number of intervals. The Output Analyzer's data files, batch means, plots, and its variance tests on screen. A number of repeats for each scenario, and the Process Analyzer's charts.
- **Expressions:** Arena's other variables and functions, such as EntitiesWIP, the conveyor variables ICS and CLA, and the module counters such as `Process 1.NumberIn`.
