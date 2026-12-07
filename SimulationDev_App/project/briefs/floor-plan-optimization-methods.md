# Layout optimization for the Animation workspace

## Concordia coursework

INDU 421, Facilities Design and Material Handling Systems, Lab 5 includes an IBM ILOG CPLEX OPL facility-layout model and dataset. It minimizes the sum of directed interdepartmental flow multiplied by rectilinear centroid distance. Decision variables place rectangular departments, with binary east/north relations enforcing non-overlap. The model has dimensions and aspect constraints. Use the course model as the starting method for an application design.

Course sources are the OPL model and its paired data specification in `F:/Concordia/Fall 2024/INDU 421/Lab 5`. The model's objective is on line 55 and the data specification reads the five-department from-to matrix from `Data!B5:F9`. The course title and scope also appear in the [Concordia undergraduate calendar](https://www.concordia.ca/academics/undergraduate/calendar/current/section-71-gina-cody-school-of-engineering-and-computer-science/section-71-60-engineering-course-descriptions/industrial-engineering-courses.html).

Two constraints need strengthening in a product implementation. The sum of width and height can pass the lab's area proxy even if the actual rectangular area is too small. The building bounds must constrain the absolute placement coordinates of each rectangle, including its far edges. Use enumerated feasible room dimensions and orientations, or an explicit area constraint, and verify containment, openings and corridor access. INDU 411 Lab 4 documents station positions and linear or via-point motion. It is a guide to communicating a route in playback.

## Suggested implementation order

| Method | What it would do in Animation |
| --- | --- |
| Space and capacity check | From calibrated, measured polygons, calculate usable area, subtract protected circulation and clearance, and flag furniture that overlaps walls, doors or reserved spaces. Show assumptions and identify which rule limits each room. Treat code-specific approved occupancy as a supplied input. |
| From-to flow and Dijkstra routing | Count transitions from a selected run or import a from-to matrix. Connect rooms through doors and corridors and calculate shortest accessible path length. Show unreachable pairs. Score flow × route distance by patient class, movement type or department. |
| CRAFT-style swaps | Swap eligible department assignments among existing spaces and re-score each candidate. Keep the ambulance dock, resuscitation, doors, and other fixed elements pinned. Require feasible size and adjacency before offering a swap. Show the baseline score, changes, and savings. |
| Constrained block layout | For renovation proposals, use the INDU 421 objective with mixed-integer programming or CP-SAT over candidate rectangular footprints. Enforce non-overlap, true minimum area, allowable orientations, building containment, and user-specified adjacency or separation. Use centroid distance for search where it helps, then re-score the candidates on walkable paths. Show search limits and solver status. |
| Simulation comparison | Save candidate layouts separately. Let the user explicitly choose whether to apply measured route lengths and speeds to the simulation. Rerun common demand and seeds. Compare travel, waiting, nurse escort utilization and overflow along with the geometry score. |

Start with the validation and from-to score. They make the calculation visible and provide a useful comparison even when the imported plan places every room. Add swaps next and expose block layout for projects with space to change room geometry.

For an optional waiting-room sensitivity, divide net seating area by an allowance per furnished seat, then compare this with an independently supplied whole-room planning headcount less reserved places. The smaller nonnegative integer is the modeled patient seat capacity. A 20 ft² per seat programming example already includes circulation within the seating area. Door swings, protected routes, wheelchair spaces, and an approved occupancy limit still need site-specific inputs. [NYU Langone Health design guidelines](https://nyulangone.org/files/2026-nyu-langone-design-guidelines.pdf#page=84)

## Acceptance examples

- A shared corridor connects two named rooms. Closing their only connecting door makes the pair unreachable. The path avoids walls and preserves the drawing's calibrated units.
- A room held fixed stays put, and an 8 × 2 rectangle fails a 25-square-unit area rule.
- A hand-worked flow matrix verifies the route cost. With 40 trips at 25 ft and 10 at 50 ft, the combined cost is 1,500 trip-ft. A proposed change with both legs at 30 ft has the same cost.
- A candidate floor plan keeps its geometry separate from model timing. Applying a proposed timing change is an explicit model edit, followed by a paired simulation comparison.
