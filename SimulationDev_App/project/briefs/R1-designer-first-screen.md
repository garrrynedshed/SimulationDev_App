# R1 designer brief: first screen draft

**Status**: R1 scores 45. This is a draft for customer feedback.

**Requirement (confirmed 2026-12-06)**: The user builds a model of a production line without writing code, using stations, buffers, breakdowns and changeovers. The software runs it, shows which station limits throughput, and estimates how much output improves if that station is improved.

**Why**: The customer wants to find the bottleneck on a production line and know what fixing it would gain.

## Design

One main workspace in `design/R1-line-workspace/`, as `mockup.html` and `notes.md`, for a five-station line. It should let the customer click through:

1. Build: add or select a station or buffer and edit its cycle time, breakdowns, changeovers or capacity.
2. Run: start the simulation and see that it is running.
3. Result: which station is the bottleneck, line throughput with its range, and the gain from improving that station.

Include one model error that points to the station with the problem. Results are sample data and must be labeled so. They must be consistent with the sample inputs shown, and must not appear to recalculate if they do not.

Start `design/style-guide.md` with only what this screen uses.

**Unknown**: who builds the models, and desktop or web. Assume a process engineer on a desktop-size screen and list that as an assumption.

**Out of scope**: live plant data, equipment control, 3D, data import, login, product code.

**Report back**: as set out in your role, with at most three questions for the customer.
