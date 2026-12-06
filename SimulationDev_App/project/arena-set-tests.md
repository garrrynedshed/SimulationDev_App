# Arena Smarts resource-set tests

2026-12-06. All four installed Smarts examples completed one replication in Rockwell's SIMAN 16.20.00 runtime using Arena exports from copies. The independent checks below were run earlier. No comparison with the project engine was made.

## Actual Arena outcomes

Counts come from the final replication reports. **In** is the sum of entity NumberIn values, **out** is System.NumberOut, and member counts are NumberSeized. Each row describes one run at the supplied model settings.

| Example | End time | In | Out | Seizes by member |
|---|---:|---:|---:|---|
| Resource Sets | 480 minutes | 36 | 36 | Loan Officers 1–5 had 24, 8, 4, 0, 0. Senior Loan Officers 1 and 2 had 18 each. |
| Select Member of Resource Set | 120 hours | 2,923 | 2,920 | Resources 1–6 had 473, 490, 513, 539, 452, 456. |
| Set Hierarchy | 115.58978 hours | 100 | 100 | MD1, MD2, MD3 and Nurse1 had 13 each. Nurse2, Nurse3, Admin1 and Analyst1 had 12 each. |
| Using Resource Sets | 8 hours | 470 | 469 | Jane 94, Sam 95, Pete 94, Mary 94, Joe 93. |

**Hierarchy behavior.** The linker warned once for each repeated MD1, Nurse2 and Nurse3 in each of All Staff Set 1 and All Staff Set 2. It retained the first occurrence in each parent set. The link produced a runnable program with zero errors and six warnings. The process seized from All Staff Set 1. Its eight distinct member counts sum to 100. All Staff Set 2 was checked at link time only. The original model stops creating entities after 100 arrivals. Its experiment has no fixed end time, and the reported run used that original setting.

**Checks and limits.** Ticket-agent seizes sum to 2,923, with three more arrivals than departures at the cutoff. The exported ticket processes specify preferred order and the saved attribute `Set Selection`. The aggregate report does not expose individual saved values or the event-by-event selection sequence. Order-entry seizes sum to 470, with one more arrival than departure. These are single stochastic replications in Training/Evaluation Mode. The six-step rotation further below uses controlled availability.

**Execution and evidence.** Arena's model-specific `WriteSIMAN` exported the model and experiment from each copy. The interactive run attempt encountered another model window in Run Mode. No save, end or close command was directed to the unrelated document. The reported numbers came from standalone `model.exe test`, `expmt.exe test`, `linker.exe test test test`, and `siman.exe test` in that order, accepting default output names. All four runtime logs end with `Simulation run complete.` The other three links finished without errors or warnings.

The evidence root is `C:\Users\gnach\.codex\visualizations\2026\12\06\01a24cb5-26a7-73f1-b7dd-caf8eb9861e3\arena-sets\live-25caaed79d6b4ad8b599ce6f33982470`. Each folder below contains the exact executed inputs `test.mod` and `test.exp`, linked program `test.p`, report `test.out`, and `model.log`, `expmt.log`, `linker.log` and `siman.log`. The detailed hierarchy warnings are in `Set Hierarchy SIMAN\test.lls`.

| Evidence folder | SHA-256 of test.out |
|---|---|
| Resource Sets SIMAN | AFBC659F8C0A685925A78F2E85043BDFB063C4EF29380262B962683D2F7868E5 |
| Select Member of Resource Set SIMAN | BF9FB3BF927B869766AC87576D7DF6B8FD58872312DF7A4A4665A180F06BF334 |
| Set Hierarchy SIMAN | D941E4F614030AC9B80AA8F88E4183FB452AA31A305077B1F751C5DAD065CD93 |
| Using Resource Sets SIMAN | 0AE0A831147DB0D718F8FB5943766A92FEBA478211FD67B3E2E4D4D4428B90FD |

## Earlier independent test conditions

Installed Arena version 16,20,09,333. A read-only desktop COM query found one open model, `set_staff.doe`, in the existing Training & Evaluation session (PID 21232). Its save state was unverified. No model was activated, run, saved or closed in that session. The installation contains `model.exe`, `expmt.exe`, `linker.exe` and `siman.exe`. The Resources example directory contains 24 DOE files only. There were no matching compiled or exported SIMAN inputs there, and no verified standalone DOE-to-batch route was identified.

Source directory: `C:\Users\Public\Documents\Rockwell Software\Arena\Smarts\Resources`. Working copies with the same filenames: `C:\Users\gnach\.codex\visualizations\2026\12\06\01a24cb5-26a7-73f1-b7dd-caf8eb9861e3\arena-sets`.

| Working copy | SHA-256 |
|---|---|
| Using Resource Sets.doe | B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB |
| Resource Sets.doe | 272B7D5022B5C147A40BD2D8194005F906F6A80B74310AC7407B2DCB989AF50B |
| Select Member of Resource Set.doe | 4770D4C17308F74BA6D2DB8AF2E212D8FE191C1D66888B6495E03DA3D077AE37 |
| Set Hierarchy.doe | 80AD65576DBE6675B0652BE2A17EA1D28F2073BEDDF199D1A007BBB8B2C144C4 |

## What the checks exercised

| Example and configuration | Deterministic input and observed result |
|---|---|
| Using Resource Sets. The order-entry process references Order Entry Personnel with rule CYC. | With all members available and a cursor starting at the first member, six successive requests with immediate release selected Jane, Sam, Pete, Mary, Joe, Jane. |
| Resource Sets. Loan Officers uses preferred order (POR). Its last two members also belong to Senior Approval Officers, whose process uses CYC. | Hold five ordinary officers and Senior Loan Officer 1. A general request takes Senior Loan Officer 2 at position 7. The senior pool has no free member until that officer is released, then selects the same officer at position 2. |
| Select Member of Resource Set. Processes 1–4 use POR and save the position in Set Selection. The sets list the same resources in different orders. | With only Resource 4 free, its one-based positions were 4, 2, 2, 3 respectively. With everyone free, the first choices were Resource 1, Resource 3, Resource 3, Resource 5. |
| Set Hierarchy. All Staff Set 1 lists Physician, Nurse and Quality Team sets. All Staff Set 2 lists Quality Team first, then Physician and Nurse. Quality Team overlaps both other sets. | Both hierarchies reached 8 distinct people across 11 leaf references. With MD1 occupied, both excluded MD1 on every path and had 7 distinct people available. |

The model evidence is limited to readable instance values in the four binaries. The script reads ordered member names adjacent to the individual member-type fields. It does not interpret the DOE format as a whole. Workload, initial cursor, availability, one-unit requests and release timing are test fixtures. The checks provide hand-checkable expected identities and positions for software tests. Arena's cursor initialization, hierarchical traversal and indexing, queue arbitration, stochastic timing, utilization and throughput remain unverified.

## Reproduce

Run this block with Python 3 and the working-copy directory as its sole argument. The code uses only the standard library.

```python
from pathlib import Path
import re
import sys

directory = Path(sys.argv[1])


def read_sets(filename):
    data = (directory / (filename + ".doe")).read_bytes()
    sets = {}
    for record in data.split(b"MODULEVALUES")[1:]:
        record = re.split(rb"MODULE(?:EXTRADATA|FOOTER)", record, 1)[0]
        fields = re.findall(rb"[ -~]+", record)
        if b"Manual List" not in fields:
            continue
        at = fields.index(b"Manual List")
        if fields[at - 2] != b"Resource":
            continue
        members = [fields[i + 1].decode() for i, field in enumerate(fields)
                   if field in (b"Single Element", b"Element Set")]
        assert len(members) == int(fields[at + 1])
        sets[fields[at - 3].decode()] = members
    return sets


def pick(members, busy, start=0):
    for offset in range(len(members)):
        index = (start + offset) % len(members)
        if members[index] not in busy:
            return index + 1, members[index]
    return None


staff = read_sets("Using Resource Sets")["Order Entry Personnel"]
cursor = 0
rotation = []
for request in range(6):
    cursor, person = pick(staff, set(), cursor)
    rotation.append(person)
assert rotation == ["Jane", "Sam", "Pete", "Mary", "Joe", "Jane"]
print("Rotation:", rotation)

loan = read_sets("Resource Sets")
general, senior = loan["Loan Officers"], loan["Senior Approval Officers"]
busy = {f"Loan Officer {i}" for i in range(1, 6)} | {"Senior Loan Officer 1"}
position, held = pick(general, busy)
assert (position, held) == (7, "Senior Loan Officer 2")
busy.add(held)
assert pick(senior, busy) is None
busy.remove(held)
assert pick(senior, busy) == (2, held)
print("Shared officer:", held, position, "blocked", pick(senior, busy))

ticket = read_sets("Select Member of Resource Set")
lines = [ticket[f"Set {i}"] for i in range(1, 5)]
busy = {f"Resource {i}" for i in (1, 2, 3, 5, 6)}
saved = [pick(line, busy) for line in lines]
first = [pick(line, set())[1] for line in lines]
assert saved == [(i, "Resource 4") for i in (4, 2, 2, 3)]
assert first == [f"Resource {i}" for i in (1, 3, 3, 5)]
print("Ticket sets:", saved, first)

groups = read_sets("Set Hierarchy")
for i in (1, 2):
    children = groups[f"All Staff Set {i}"]
    leaves = [person for child in children for person in groups[child]]
    free = [person for person in leaves if person != "MD1"]
    assert leaves.count("MD1") == 2
    assert (len(leaves), len(set(leaves)), len(set(free))) == (11, 8, 7)
    print("Hierarchy:", children, len(leaves), len(set(leaves)), len(set(free)))
```
