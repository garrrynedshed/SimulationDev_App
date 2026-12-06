# Stage 1, slice 1: first working application

**Status**: R1 and R5 score 70 and the customer said "Yes, start building" on 2026-12-06. This is production work.

**Read first**: R1, R5 and R6 in `project/requirements.md`; `design/R5-modeling-canvas/` and `design/style-guide.md`; the engines in `prototypes/R5-blocking-conveyor/` and `prototypes/R1-line-engine/`.

**Why**: The customer wants an Arena-style Windows application that process engineers use to find a line's bottleneck. This slice gives them something real to try early. The rest of stage 1 follows in later slices.

## Build

Production code in `src/`, tests in `tests/`, one solution file in the project root. C# and WPF on the installed .NET SDK. Leave the prototypes unchanged.

1. **Engine library** with no user interface code. Design it for what comes later: conveyors and forklifts (stage 3), Python elements that handle blocking (stage 2), and an animation that follows the simulation's own events.
2. **Worker process** that runs simulations apart from the window, with progress, stop, and a clear message if it fails.
3. **Canvas**: toolbox, drag to add, connect, select, move, delete, undo and redo, zoom and pan, properties panel with units.
4. **Elements**: Create, Process with a Resource, Decide, Dispose, Station, Buffer, Breakdown, Changeover. Do not show elements that do not work yet.
5. **Checking**: problems are listed with the element and what to do, as in the design.
6. **Run and result**: output with its range, the bottleneck or "not clear", and the gain from a 10% shorter cycle, a repair half as long and a changeover half as long.
7. **Files**: new, open, save, with a version number in the file and a warning before losing unsaved work.
8. **Sample model**: the five-station line A from the R1 prototype, opened from the File menu.

**Rules** (defaults given to the customer, who may still change them): a worker stays with a finished part that cannot move on; a part whose chosen exit is full waits and does not switch. Failed parts wait before rework: a loop with no waiting space is reported as a deadlock that names the elements and suggests adding a buffer.

Follow the design. Where WPF makes something costly, choose the simpler version and report it.

## Acceptance for this slice

- Automated tests pass and return a nonzero exit code on failure: M/M/1, lines A and B within 2% with the correct bottleneck, same seed same result, parts balance, deadlock reporting, save and reopen gives identical results, worker stop and worker crash.
- Line A built by placing and connecting elements through the application's own commands gives the same result as the sample file.
- The application starts, and you have looked at real pictures of it: empty, sample model, a model with a problem, and a finished result. Save them in `build-evidence/slice1/`. A developer option that draws the window to an image file is fine.
- Results on screen match what the engine returned.

**Out of scope**: Batch, Separate, Assign, Record, Queue as its own element, material handling, Python, data import, the animation section, installer, git commits.

**Downloads**: none approved. Use a plain console test project, and list any package you would like.

**Report back**: as set out in your role, with the commands to build, test and start the application, what differs from the design, and what you recommend for slice 2. If you cannot finish, deliver a smaller part that works and say exactly what is missing.
