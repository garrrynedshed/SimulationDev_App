# Stage 1, slice 2: Assign block, and a data collection prototype

**Status**: R5 is at 70, so Part A (Assign) is production work. R9 is at 45, so Part B (Data collection) is a feasibility prototype in `prototypes/R9-data-collection/`, not product code. If Part B passes the project manager's rerun, R9 reaches 70 and you will be asked to move it into the application.

**Read first**: R5 and R9 in `project/requirements.md`, and the existing code in `src/` and `tests/`.

**Why**: The customer wants parts to carry attributes, and to record those attributes and the model's variables to CSV files for use in Excel. The student, standing in for the process engineer, supplied the needs and test models below.

## Part A: Assign in the application

1. **Attributes** (this part) and **variables** (whole model), numbers or text, created deliberately and chosen from a list. A mistyped name is an error before the run, naming the block, line and value. Variables have a starting value and reset at each repeat, not at warm-up.
2. **Assign block**: one or more lines, run top to bottom when the part really moves on, in the order drawn. Make Assign and Data collection act at the same point.
3. **Formulas**: `+ - * /`, brackets, comparisons, AND, OR, NOT, IF, MIN, MAX, ROUND, ROUNDUP, MOD, TimeNow, and random draws (exponential, uniform, triangular, normal, pick by percent). Each block has its own random stream. One time unit inside formulas, shown on screen.
4. **Built-in values**: part number, time entered the line (left Create), time in line; waiting, working and blocked time; repeat number; parts in the line; parts in a buffer or queue; station state.
5. **Formulas in Station and Process times**, so an attribute or a triangular time can be used. Define what happens for a negative time.

Keep the formula language separate from the engine, so R7 (named data sets) and R6 (Python) can use the same names later.

**Report, do not build**: how Decide could test an attribute set by an Assign directly in front of it, since Decide chooses before the part moves.

## Part B: data collection prototype

It uses the Part A engine and shows:

- one row per part that passes, with chosen columns, headings, units and decimals; Repeat, Time and Part always included
- several blocks, each with its own file; two blocks with the same file name are refused
- repeat 1 after warm-up by default, or all repeats, with rows in a stable order although repeats run in parallel; improvement test runs are never recorded
- "Excel on this PC" (regional separator and decimal sign, UTF-8 with BOM) and "Standard" styles; text containing separators or quotes written correctly, and text starting with `=`, `+`, `-` or `@` not run as a formula by Excel; no trailing separator; an unset value left blank
- an existing file replaced only when the run succeeds; a file open in Excel, a missing folder or a full disk gives a clear message and keeps the results
- no effect on results or random numbers, and the time cost for one million rows

## Test models

Fixed times, Create always available, warm-up 0, no breakdowns or changeovers.

**Test A**: Create > Assign 1 > S1 (60 s) > Assign 2 > Data collection > Dispose, run 396 s. Start: Count = 0, TotalWeight = 0, LastType = "".
Assign 1: `Count = Count + 1`, `Serial = Count`, `PartType = IF(MOD(Serial,3)=0,"B","A")`, `NewType = IF(PartType=LastType,0,1)`, `LastType = PartType`, `Weight = IF(PartType="A",2.5,4)`, `EnterTime = TimeNow`. Assign 2: `TotalWeight = TotalWeight + Weight`, `TimeInLine = TimeNow - EnterTime`.

```
Time (s),Serial,PartType,NewType,TotalWeight,TimeInLine (s)
60,1,A,1,2.5,60
120,2,A,0,5,60
180,3,B,1,9,60
240,4,A,1,11.5,60
300,5,A,0,14,60
360,6,B,1,18,60
```

With 2 repeats recorded: 12 rows, Serial starting at 1 again. With a 144 s warm-up and the same end time: 4 rows, Serial 3 to 6, TotalWeight still 9 to 18.

**Test B**: Create > Assign 1 > S1 (30 s) > Assign 2 > File 1 > Buffer (1 place) > Assign 3 > S2 (50 s) > Assign 4 > File 2 > Dispose, run 432 s.
Assign 1: `Count = Count + 1`, `Serial = Count`, `EnterTime = TimeNow`. Assign 2: `LeftS1 = TimeNow`. Assign 3: `StartS2 = TimeNow`. Assign 4: `Blocked = LeftS1 - EnterTime - 30`, `BufferWait = StartS2 - LeftS1`, `TimeInLine = TimeNow - EnterTime`.
File 1 has 10 rows, at 30, 60, 90, 130, 180, 230, 280, 330, 380 and 430 s. File 2:

```
Time (s),Serial,Count,EnterTime,Blocked,BufferWait,TimeInLine
80,1,3,0,0,0,80
130,2,4,30,0,20,100
180,3,5,60,0,40,120
230,4,6,90,10,50,140
280,5,7,130,20,50,150
330,6,8,180,20,50,150
380,7,9,230,20,50,150
430,8,10,280,20,50,150
```

The results must be identical with and without the two recording blocks. If your timing rules give a different Count, explain why before changing the expected value.

**M/M/1**: recorded waits average within 2% of the formula. At 50% load this needs about 300,000 rows or more. Also compare each recorded wait with the engine's own.

## Acceptance for Part A

Existing tests still pass. New tests cover Tests A and B by value, each formula function, errors reported before the run, save and reopen, and old model files still opening. Look at pictures of the Assign properties and an error, and save them in `build-evidence/slice2/`.

**Out of scope**: Batch, Separate, Record, Queue, conditions in Decide, Python, data import, animation, git commits. No downloads.

**Report back**: as set out in your role, with rerun commands for both parts, an estimate for moving Part B into the application, and one sample CSV file from Test B.
