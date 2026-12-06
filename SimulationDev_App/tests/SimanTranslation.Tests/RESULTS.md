# Source translation and installed DOE check

Run in PowerShell from the repository root on the Windows machine with the verified export cache installed.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$digest = 'B6B788716A5B792B1B961424A73A99C84929AE85DF52B11FD44880DFC632DCDB'
$mod = Join-Path $env:LOCALAPPDATA "LineSimulator/ArenaExports/$digest/test.mod"
dotnet run --project tests/SimanTranslation.Tests -- $mod
dotnet run --project tests/DoeImporter.Tests
```

The translator follows SIMAN block labels, explicit NEXT destinations and implicit fall-through. A runnable import requires one supported path through CREATE, QUEUE, SEIZE, DELAY, RELEASE and DISPOSE. It checks the generated accounting assignments and stack/tally operations on that path. The native model records its own results. Arena's presentation, cost reports and individual time tallies are outside this translation. Unsupported statements or expressions stop the import before the workspace changes.

The experiment supplies the FIFO queue, resource declarations, capacities, set membership and order, horizon and replication count. This subset accepts unit capacities, one cyclic selection, a zero first-arrival offset, exponential interarrival time, triangular service and zero warm-up. Seconds, minutes and hours are converted from each source time expression. Alternative first offsets, member capacities and selection rules produce diagnostics.

Observed on 2026-12-06 using the installed example and temporary edited exports:

```text
Orders are received -> Orders are processed by operators -> Orders are Finished; 60 s, TRIANGULAR(30,60,90) s, 1 x 8 h; first member Jane
Receive -> Handle -> Ship; 90 s, TRIANGULAR(10,20,45) s, 3 x 3 h; first member Joe
Rejected ASSIGN
Rejected CREATE
Rejected first-arrival
Rejected SEIZE
Rejected RELEASE
Rejected destination
Rejected unreachable
Rejected QUEUES
Rejected capacity
Rejected ENTITIES
Rejected duplicate member
Rejected FAILURES
```

The WPF test calls the same open handler as the native file picker, runs the production worker, saves and reopens the native file, and opens the installed original directly. Observed output:

```text
Cancel, canceled save, modified fixture and unsupported file preserve unsaved work.
Eight-hour worker run: 470 in, 469 out, 1 inside, 58.625 orders/h.
Jane 95, Sam 95, Pete 93, Mary 94, Joe 93
Fresh native save, reopen and repeat verified; both DOE hashes unchanged.
Opening the installed DOE found the verified export automatically.
32 replications: 60.480 orders/h, 95% CI [59.336, 61.625].
```
