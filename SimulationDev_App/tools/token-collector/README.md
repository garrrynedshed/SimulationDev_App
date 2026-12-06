# Refresh recorded usage for Agent View Hub Management

Open **Open Management.vbs** in Agent View Hub. In **Management → Agent assignments and AI usage**, select **Update token usage**. The workspace host runs the collector, validates its output, replaces `dashboard/tokens.json`, and returns the new snapshot to the tab. A failed update keeps the previous saved snapshot. The watcher rereads that saved snapshot for the dashboard. A plain page reload displays saved usage.

For a manual refresh, run this from the tracked project's repository root with the .NET 11 SDK:

```powershell
dotnet run --file tools/token-collector/CollectTokens.cs -- --output dashboard/tokens.json
```

From another working directory, supply the collector path, the snapshot destination and the tracked project explicitly. For example:

```powershell
$project = 'F:/SimulationDev_App'
dotnet run --file "$project/tools/token-collector/CollectTokens.cs" -- --output "$project/dashboard/tokens.json" --project "$project"
```

The collector infers the repository root from the destination's parent checkout or the working directory. It reads the owners in that repository's `dashboard/tasks.json` on each run. Refreshes replace a single absolute snapshot; the Hub can display its UTC collection time.

## Accounting

- **Claude** reads the current user's project transcript directory, including subagents, and checks each assistant record's working directory against the project or its descendants. It counts each non-synthetic message ID once across all files. Identical repeated observations count once. Conflicting observations for an ID are excluded. Input, cache reads, cache writes and output are additive here. Nested cache-duration detail and output detail are already included. Claude rows have no verified task-owner mapping.
- **Codex** checks the first session metadata record before reading subsequent records in active and archived session stores. It uses the latest cumulative checkpoint per unique matching session ID, including a monotonic extension found in another file. Repeated checkpoints add nothing. It excludes identified forks with potentially inherited history, sessions with mixed working directories or conflicting counters, and unsupported nonzero cache-write breakdowns. Cached input is contained in input. Reasoning output is contained in output. A reported total greater than the classified input plus output preserves the difference as unclassified tokens.
- A verified Codex nickname matching a ledger owner receives that session's total. All remaining observed usage goes in the single null-owner row. A named owner's null total means there is no attributable observation for that name. It cannot establish zero usage. Provider totals and owner rows are two views of the same usage.
- Each refresh atomically replaces the JSON with an absolute snapshot. The UTC timestamp records collection time. Readable local telemetry is the scope; missing files, inactive providers and excluded rows can leave coverage incomplete. The provider summaries record the contributing message/session count, exclusions and issues. The collector emits aggregate numbers, ledger names and the project path. It emits no transcript text, credentials or session/message IDs.
