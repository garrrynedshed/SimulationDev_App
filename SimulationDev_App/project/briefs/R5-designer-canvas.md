# R5 and R6 designer brief: modeling canvas draft

**Status**: R5 and R6 score 45. This is a draft for customer feedback.

**Read first**: R1, R5 and R6 in `project/requirements.md`, and your earlier draft in `design/R1-line-workspace/`.

**Why**: The customer now wants a fully integrated Windows application with Arena-style elements that can be programmed in Python, as AnyLogic is in Java. The earlier line workspace becomes part of this larger application. Keep what still works, especially the bottleneck answer. The customer has not given feedback on it yet.

## Design

One desktop window in `design/R5-modeling-canvas/`, as `mockup.html` and `notes.md`, that the customer can click through:

1. **Build**: a toolbox grouped into Flow, Production, Material handling and My elements, covering every R5 element. Drag one onto the canvas, connect it, and edit its properties.
2. **Program**: open an element and see its Python code for an event. Show a code mistake reported with its element and line. Show a custom inspection station under My elements.
3. **Run and result**: run the model and see the bottleneck result.

Use one small example model with a few elements, including a conveyor. An engineer must be able to ignore Python completely. Show or describe the warning for opening a model that contains someone else's code.

Make dragging and connecting work for the example; other elements can be simple. Results are labeled sample data, and the mockup must not appear to recalculate or to run Python. Do not copy Arena's or AnyLogic's icons or screens.

**Out of scope**: live plant data, 3D, data import, login, product code.

**Report back**: as set out in your role, with at most three questions for the customer.
