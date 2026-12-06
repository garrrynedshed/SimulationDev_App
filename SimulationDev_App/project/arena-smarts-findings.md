# Arena Smarts: what we learned

2026-12-06, project manager. These initial observations came from the installed Smarts examples. Four resource-set examples subsequently completed a replication in Arena’s installed SIMAN engine. See [set test results](arena-set-tests.md) for outputs and scope.

## Customer's requests

- "use these files as reference test files that you can try in arena on my computer and seeing how arena has their features for sets"
- "also look into the other smart files included to be inspired for more features in the app software the team is building"

## Before running anything in Arena

- Arena was open with the customer's unsaved `set_staff.doe`. Arena automation (COM, `Arena.Application`) attaches to that same window, so wait until the customer has saved and closed it. Work on copies.
- Arena's title bar says "Training & Evaluation Mode - Commercial Use Prohibited". Ask the customer whether the application will be commercial before using Arena results as acceptance evidence for R5.

## How sets work in Arena

- A set is a named group of elements of one type: resources, queues, stations, counters, pictures, expressions.
- A part can use any free member of a resource set instead of waiting for one machine. A selection rule decides which; the examples use Preferred Order, where list order matters.
- A resource can belong to several sets (senior officers in two pools). A set can contain other sets. An element cannot appear twice in one set.
- The chosen member's position can be saved and reused, for example for operator-specific times or to release the right machine.
- An attribute can pick the member (customer type 1 to 4 picks queue 1 to 4).
- Members can be read from Excel.
- Gather takes units from several members at once; Seize takes them from one.

Examples: Resources (Using Resource Sets, Set Hierarchy, Resource Sets, Select Member of Resource Set, Order Preference for Machines, Process Time Specific to Resource), Queues (Placing Entities in Queue Sets), Advanced Concepts (Using Counter Sets, GatherVSeize), Basic Concepts (Station Sets).

## Feature ideas, proposed order (not requirements until the customer decides)

1. Resource and station sets, with selection rules and the chosen member saved
2. Shift schedules, breaks and scheduled stops
3. Products and production plans, with changeovers that depend on the product
4. Queue rules: priority, ranking by attribute, limited size
5. Batch by attribute or maximum wait; Match parts for assembly
6. Decide by condition, shortest queue, or several exits by chance
7. Custom machine states; several failure types per machine
8. Stop a run after a number of parts, when empty, or when the result is precise enough
9. Results by hour or shift; compare scenarios side by side
10. Submodels, routings read from a file, operator-specific speeds, learning curves
11. Conveyors: merging, part sizes, failures, sensors that change machine speed
12. Later: costs, dashboards, tanks and fluid flow, palletizers

Good first reference models: Using Resource Sets, Batch and Separate, Basic Accumulating, Basic NonAccumulating, Writing CSV File with Header.
