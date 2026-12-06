# Arena DOE preview verification

Run from the repository root on Windows with .NET SDK 11 and the local Arena Smarts examples installed.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet build src/LineSimulator.App --nologo
dotnet run --project tests/DoePreview.Tests
```

Observed on 2026-12-06 with SDK 11.0.100. Both commands exited 0.

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Order Entry Personnel | Jane, Sam, Pete, Mary, Joe
Using Resource Sets.doe | Contents   ·   Stream (86534 bytes) | SHA-256 unchanged
Loan Officers | Loan Officer 1, Loan Officer 2, Loan Officer 3, Loan Officer 4, Loan Officer 5, Senior Loan Officer 1, Senior Loan Officer 2
Senior Approval Officers | Senior Loan Officer 1, Senior Loan Officer 2
Resource Sets.doe | Contents   ·   Stream (119971 bytes) | SHA-256 unchanged
Set 2 | Resource 3, Resource 4, Resource 2, Resource 1, Resource 5, Resource 6
Select Member of Resource Set.doe | Contents   ·   Stream (160127 bytes) | SHA-256 unchanged
All Staff Set 2 | Quality Team Set (set reference), Physician Set (set reference), Nurse Set (set reference)
Set Hierarchy.doe | Contents   ·   Stream (98050 bytes) | SHA-256 unchanged
Batch and Separate.doe | Contents   ·   Stream (62721 bytes) | SHA-256 unchanged
Basic Accumulating.doe | Contents   ·   Stream (78496 bytes) | SHA-256 unchanged
Unsupported and truncated forms reported.
Incomplete manual list skipped without displaying partial members.
```

The reader opens temporary local copies and inspects only the top-level Contents stream for set definitions. The supported layout uses length-prefixed printable ASCII fields, a manual resource list, repeated member names, an explicit member type, and a Set footer. Every row must match the declared count and layout before any members of that set are displayed. Element Set entries retain their stored position and appear as set references. Selection behavior and runnable model conversion are outside this mapping.

Limits are 4 MiB per Contents stream, 64 KiB per candidate record, 4,096 module candidates, 64 sets and 128 members per set. Unrecognized layouts can contain additional sets. The native picker and modal window were compiled. Interactive UI and live Arena behavior were outside this test run.
