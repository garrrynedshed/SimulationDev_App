# Animation layout alternatives design

The customer asked for an interface that lets modelers create different layout alternatives. Design this within the existing Floor Plan and Layout study design, building on the INDU 421 optimizer assignment. This is a design deliverable coordinated with the native optimizer build.

Use the emergency department as the example. Show a modeler creating a named alternative by duplicating the baseline, importing or tracing a plan, moving or assigning eligible areas, pinning protected locations, resolving overlap and minimum-area issues, and creating another option from the optimizer's suggestion. Show how a user switches and compares the baseline, hand-authored options and solver-generated candidates with the same flow counts, distance units and feasibility checks. Include rename, save/reopen, and removal or archiving behavior, plus uncalibrated/invalid/empty cases. Distinguish harmless plan edits from any explicit later decision to apply new simulation Travel times.

Consult the programmer's actual first-slice surface and schema, and label what is implemented, what the clickable design illustrates, and what requires a follow-on. Reuse the existing Floor Plan design. Deliver a self-contained browser mockup and handoff in `design/R8-layout-alternatives/`, with browser validation of the main task.
