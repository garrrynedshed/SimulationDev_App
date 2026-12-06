# R5 and R6 programmer brief: general engine and Python speed test

**Status**: R5 and R6 score 45, so this is feasibility work only. No production code.

**Read first**: R1, R5 and R6 in `project/requirements.md`, and `prototypes/R1-line-engine/`.

**Why**: The customer wants a Windows application with Arena-style elements that users can extend in Python, as AnyLogic is extended in Java. They chose C# with Python built in, subject to this test. If it fails, the technology choice goes back to them.

## Build

In `prototypes/R6-python-engine/`, with no user interface:

1. A minimal general engine in C#: entities flowing through connected elements, with Create, Process with a resource and queue, Decide and Dispose.
2. Python hosted inside the C# process, with user code that runs on an element's events.
3. A custom inspection station written entirely in one Python file, used in two different models without changing the C# code.
4. The same M/M/1 model in plain Python, for a fair speed comparison.

## Measure and check

Print expected value, actual value and pass or fail, and return a nonzero exit code on any failure:

- M/M/1 average wait within 2% in the C# engine, and in the plain Python version
- both custom station models within 2% of an independently calculated answer
- same seed, same result, including random numbers used by Python code
- a mistake in user code reports the element and line number, and the process carries on and can run the next model
- one million calls into realistic user code (read and set entity attributes, return a routing choice) within 60 seconds

Also report time per million events for C# only, C# with Python, and plain Python; whether an endless loop in user code can be stopped; and whether replications can run in parallel when they use Python.

## Downloads and setup

- The customer approved downloading Python.NET, from nuget.org. Download nothing else; list anything else you need.
- Python 3.14 is at `C:/Users/gnach/AppData/Local/Python/bin/python.exe`; the plain `python` command does not work. Check that Python.NET supports that version. If it does not, say so, and test another approach that needs no further download if one is practical.
- Install nothing system-wide.

## Also answer in writing

- How Python would be packaged so that one installer is enough, including licenses.
- How conveyors, forklifts and routes fit the engine design, and the riskiest of them. This is not prototyped yet, so do not call it proven.
- New estimate ranges for three stages: (1) flow and production elements with R1, (2) Python and custom elements, (3) material handling.

**Out of scope**: user interface, material handling code, git commits.

**Report back**: as set out in your role, including the exact command to rerun the checks.
