# Agent Studio: design notes

Designer, 2026-12-07. R10 draft for customer review. Open [mockup.html](mockup.html) in a browser. The worker names, session codes, activity and times are sample data.

The customer watches workers in the Agent View Hub and needs short descriptions of what each role does.

## Where it opens

Its own **Agent Studio** tab in the desktop app, so all types can be compared in one list. The **Skills and badge** button in the agent details opens the same tab at that type. The web page shows the same screen, view only.

## Steps

1. Pick a worker type. The list says in one line what each does.
2. Change color, lanyard or background. The full badge and floor markers update at once. The office and the list keep the saved badge.
3. Save badge. Cancel goes back to the saved badge. Reset to default only fills in the choices, so it also needs Save.
4. Find on the office floor. The type is selected, focused and named.

## Rules

- **One look per type, on every floor.** The eight badge choices each use a distinct, fixed version 2 icon. Video programmer and Assistant programmer use the Programmer badge. ThatAI lettering and status marks are fixed. For an unrecognized role, the mockup uses a single "Any other type" category with the person icon and shows the recorded role name.
- **No shared colors.** Only the type's own color and unused colors are offered. Saving checks again and refuses a color another type has.
- **Reset when the default color is taken:** lanyard and background reset, the color stays, and the screen says which type has it. Feasibility says reset removes the saved entry; in this case keep it.
- **Record changed by hand or damaged:** check for two types with one color when loading, too.
- **Lanyard and background** show on the full badge only, and the controls say so.
- **One floor marker per type.** With several workers it shows the highest-priority status and how many workers have it, alongside the total worker count. Status priority is awaiting response, collaborating, working, no recent activity, idle. A disconnected Hub shows a cross.
- **Names:** Dalton and Plato show how two named programmers share the same badge and can have different statuses. Claude programmers show the type name and a sample session code such as "ID 3e8d". The mockup uses four characters. The live Hub uses six, and the badge proposal uses four with six when suffixes collide.
- **Type name** is in the agent list, on hover, on keyboard focus, and above the selected marker.
- **GitHub status** is a plain text label, "Git check", with no worker badge.
- **Agent details** follow Peirce's order. Start with name, type and status, then show the current work and when it began, anything awaiting the customer, and the way to open skills. Give context when a worker is in a meeting room.

## States

Open "Mockup: other states" at the bottom of the page for those marked *.

| State | What the customer sees |
|---|---|
| First use | Default badges and "This is the default badge." |
| Unsaved changes | Amber message by the Save button and in the list |
| Leaving with unsaved changes | Save badge, Don't save, or Keep editing. Escape keeps editing |
| Saved | "Saved. This is now the badge for all programmers." |
| Save failed* | "Not saved", old badge still in the office, choices kept, Try again |
| No role file* | "Skills are unavailable because the Hub has no instructions for this role." The mockup shows this for Project lead and General purpose |
| Summary out of date* | Warning above the skills and in the list. The text stays readable |
| Hub disconnected* | Dashed markers with a cross. Current work is "not known" |
| Web page* | Same badge and skills, no controls |

For a damaged settings file, show the last good badges and say "Badge settings could not be read. Showing the last good badges." This is a programmer handoff item.

Badge changes are kept in the mockup until reload. The browser asks before leaving with unsaved changes. In the desktop app, use the unsaved-changes dialog when closing the window as well as when leaving the studio.

## For the programmer

- Draws with the Hub's colors from `styles.css`. The floor plan is a simplified copy of `drawOffice`.
- **Markers too close in a small window.** At the Hub's smallest size, 40 map units is about 23 pixels, so a 22 pixel marker covers its neighbor's status mark. The mockup keeps at least 28 pixels between markers. Fewer then fit in a row: wrap to a second row sooner.
- **Window size:** three columns fit in 1280 x 800. Below 1120 wide, skills go under the badge. The Save bar stays in view while there are unsaved changes.
- **Keyboard:** Tab reaches every control, arrow keys change a choice, Enter presses a button. Focus goes to Find after saving and to Try again after a failed save. The desktop app has no Tab focus today, so this is the costly part.
- **Show sources** displays the role file name and line number beside the statement and links to its source table in these notes. The tables link to the cited lines. Keep the raw role contents in the project workspace.
- Store the fingerprint of each reviewed role file alongside the summary. Compare it with the current fingerprint to flag changes. The sample shows the earlier summary with a warning so the customer can still read it.

## Decisions for review

The mockup treats unrecognized roles as one badge type and retains their recorded names in the agent list. The product needs a distinct icon for each unrecognized role if those roles should count as separate badge types.

1. Should unrecognized roles share one "Any other type" badge, or should each have its own icon?
2. When another type uses the original badge color, should Reset keep the current color and reset the other settings?

## Skill wording

The summaries start from [Meitner's skill cards](student-notes/skill-cards.md). The Designer card also says it checks built screens and tells the customer to ask the project manager to assign it. "What it can use (Claude)" applies to Claude sessions. The same role's Codex file does not state tool access.

The type list and agent details repeat the "What it does" text.

## Skill sources

The citations refer to the project workspace revisions of the Claude role files checked on 2026-12-07. Recheck them after the Caveman review. In the public repository, the project manager file is an older revision and the GitHub role file and the student skill cards are absent. Those references identify the local sources.

<a id="project-manager"></a>

### project-manager.md

| Part | Statement | Line |
|---|---|---|
| What it does | Finds out what you need, plans the work and checks the results. | [7](../../.claude/agents/project-manager.md#L7), [64](../../.claude/agents/project-manager.md#L64), [68](../../.claude/agents/project-manager.md#L68), [70](../../.claude/agents/project-manager.md#L70) |
| When to ask | You have a new request, feedback or a question about progress. | [3](../../.claude/agents/project-manager.md#L3), [79](../../.claude/agents/project-manager.md#L79) |
| What it delivers | Written requirements, assignments for the team, and short status reports with a confidence score. | [31](../../.claude/agents/project-manager.md#L31), [34](../../.claude/agents/project-manager.md#L34), [68](../../.claude/agents/project-manager.md#L68), [97-102](../../.claude/agents/project-manager.md#L97-L102) |
| What it can use | Project files, commands on this PC, questions to you, and the other five roles. | [4](../../.claude/agents/project-manager.md#L4), [21](../../.claude/agents/project-manager.md#L21) |
| What it must not do | Write product code or make designs. | [19](../../.claude/agents/project-manager.md#L19) |
| What it must not do | Decide requirements for you. | [19](../../.claude/agents/project-manager.md#L19) |
| What it must not do | Allow full building below 70% confidence, unless you say yes after hearing the risk. | [50](../../.claude/agents/project-manager.md#L50), [56](../../.claude/agents/project-manager.md#L56) |
| What it must not do | Have anything uploaded without your yes. | [75](../../.claude/agents/project-manager.md#L75) |

<a id="programmer"></a>

### programmer.md

| Part | Statement | Line |
|---|---|---|
| What it does | Tests whether an idea can work, builds approved features and fixes defects. | [3](../../.claude/agents/programmer.md#L3) |
| When to ask | You want to know if something is possible, or something needs building or fixing. | [3](../../.claude/agents/programmer.md#L3) |
| When to ask | The project manager sends the assignment. | [7](../../.claude/agents/programmer.md#L7) |
| What it delivers | A prototype or working software, test results, an estimate and the risks. | [15-16](../../.claude/agents/programmer.md#L15-L16), [47-48](../../.claude/agents/programmer.md#L47-L48), [50](../../.claude/agents/programmer.md#L50) |
| What it can use | Project files, commands on this PC, web search and a browser. | [4](../../.claude/agents/programmer.md#L4) |
| What it must not do | Add features nobody asked for. | [26](../../.claude/agents/programmer.md#L26) |
| What it must not do | Start full building below 70% confidence without your recorded decision. | [15](../../.claude/agents/programmer.md#L15) |
| What it must not do | Send commands to real equipment. | [43](../../.claude/agents/programmer.md#L43) |
| What it must not do | Say a test passed without seeing it pass. | [53](../../.claude/agents/programmer.md#L53) |

<a id="designer"></a>

### designer.md

| Part | Statement | Line |
|---|---|---|
| What it does | Plans how people use the software, designs screens and checks built screens against the design. | [3](../../.claude/agents/designer.md#L3), [40](../../.claude/agents/designer.md#L40) |
| When to ask | You need a new screen, want a design changed, or want a built screen checked against its design. | [3](../../.claude/agents/designer.md#L3) |
| When to ask | Ask the project manager, who assigns the designer. | [7](../../.claude/agents/designer.md#L7) |
| What it delivers | One recommended design as a mockup you can open, notes for the programmer, and up to three questions for you. | [19](../../.claude/agents/designer.md#L19), [20](../../.claude/agents/designer.md#L20), [24](../../.claude/agents/designer.md#L24), [47](../../.claude/agents/designer.md#L47) |
| What it can use | Project files, web search and a browser. | [4](../../.claude/agents/designer.md#L4) |
| What it must not do | Change product code. | [11](../../.claude/agents/designer.md#L11) |
| What it must not do | Call a design approved before you do. | [13](../../.claude/agents/designer.md#L13) |
| What it must not do | Add controls for real equipment without an approved requirement. | [36](../../.claude/agents/designer.md#L36) |

<a id="visual-designer"></a>

### visual-designer.md

| Part | Statement | Line |
|---|---|---|
| What it does | Draws original logos and the moving artwork for the simulation. | [3](../../.claude/agents/visual-designer.md#L3), [7](../../.claude/agents/visual-designer.md#L7) |
| When to ask | You need a logo, or pictures of equipment and how it moves. | [3](../../.claude/agents/visual-designer.md#L3) |
| When to ask | The project manager sends the assignment. | [7](../../.claude/agents/visual-designer.md#L7) |
| What it delivers | A preview you can open on this PC, artwork that can be edited, the checks it made, and decisions left for you. | [7](../../.claude/agents/visual-designer.md#L7) |
| What it can use | Project files. It cannot run commands or open a browser. | [4](../../.claude/agents/visual-designer.md#L4) |
| What it must not do | Use other people's artwork without a clear license. | [8](../../.claude/agents/visual-designer.md#L8) |
| What it must not do | Treat a name or logo as final before you choose. | [7](../../.claude/agents/visual-designer.md#L7) |
| What it must not do | Show a machine's state by color alone. | [8](../../.claude/agents/visual-designer.md#L8) |
| What it must not do | Pass off sample motion as real results. | [8](../../.claude/agents/visual-designer.md#L8) |

<a id="student"></a>

### student.md

| Part | Statement | Line |
|---|---|---|
| What it does | Brings industrial engineering course knowledge and tries the software as a new user. | [7](../../.claude/agents/student.md#L7), [15](../../.claude/agents/student.md#L15), [17](../../.claude/agents/student.md#L17) |
| When to ask | You need a worked example, a test with a known answer, or a first-time user's opinion. | [3](../../.claude/agents/student.md#L3), [15-17](../../.claude/agents/student.md#L15-L17) |
| What it delivers | A short answer with its source, how sure it is, and what it means for the software. | [71](../../.claude/agents/student.md#L71) |
| What it can use | Course files and commands on this PC. | [4](../../.claude/agents/student.md#L4), [7](../../.claude/agents/student.md#L7) |
| What it must not do | Approve work for you. | [9](../../.claude/agents/student.md#L9) |
| What it must not do | Open personal files, or company files you have not cleared. | [45-48](../../.claude/agents/student.md#L45-L48) |
| What it must not do | Change course files. | [54](../../.claude/agents/student.md#L54) |
| What it must not do | Share grades or classmates' names. | [50](../../.claude/agents/student.md#L50) |
| What it must not do | Copy course material into the product. | [68](../../.claude/agents/student.md#L68) |

<a id="github"></a>

### github.md

| Part | Statement | Line |
|---|---|---|
| What it does | Prepares finished changes, then uploads them to the project's public page. | [3](../../.claude/agents/github.md#L3), [9](../../.claude/agents/github.md#L9) |
| When to ask | A delivery has been checked and is ready to publish. | [3](../../.claude/agents/github.md#L3) |
| What it delivers | First, a list of files, notes on each change and any concerns. | [21](../../.claude/agents/github.md#L21) |
| What it delivers | After your approval, a link to the upload. | [30](../../.claude/agents/github.md#L30) |
| What it can use | Project files, commands on this PC, and a temporary copy of the public project. | [4](../../.claude/agents/github.md#L4), [17](../../.claude/agents/github.md#L17) |
| What it must not do | Upload without your own words approving that upload. | [25](../../.claude/agents/github.md#L25) |
| What it must not do | Add files that are not on the list. | [18](../../.claude/agents/github.md#L18) |
| What it must not do | Continue if it finds passwords or personal or company data. | [19](../../.claude/agents/github.md#L19) |
| What it must not do | Erase past versions. | [28](../../.claude/agents/github.md#L28) |
