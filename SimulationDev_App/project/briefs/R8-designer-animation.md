# R8 designer brief: Animation workspace and split screen

**Status**: R8 scores 45. This is a draft for customer feedback.

**Read first**: R8 in `project/requirements.md`, the customer's feedback in `project/log.md`, and `design/R5-modeling-canvas/`.

**Why**: The customer wants the person building a model to show visually how operations flow, with simulation and animation kept as clearly separate work, and a split screen to see both at once.

## Design

In `design/R8-animation/`, as `mockup.html` and `notes.md`, that the customer can click through:

1. **Switch views**: Simulation, Animation, or Split with a movable divider. Also show how to open the animation in its own window. It must always be clear which workspace a toolbar or panel belongs to.
2. **Lay out**: a floor plan background, elements listed as "not placed yet", placing them, choosing pictures, drawing a path, and adding a label, a counter or a chart.
3. **Play**: parts moving, queues growing, and machines shown as working, waiting, blocked, down or changing over, with play, pause, step and speed.
4. **Split screen in use**: selecting a station in one view highlights it in the other.
5. **Presentation view** without editing tools.

Use the same sample model as the canvas draft. This replaces its "Watch" button. Draw your own simple pictures and floor plan. The movement may be a stored example, but must be labeled so and consistent with the sample model. State must not rely on color alone.

Also draw one message for a model that locks up (deadlock): it names the elements that are waiting for each other and suggests a fix. The engine can supply the time and which element waits for which.

**Out of scope**: 3D, video export screens, live plant data, data import, product code. The programmer is working in `src/`, `tests/` and `build-evidence/`; stay out of those folders.

**Report back**: as set out in your role, with at most three questions for the customer.
