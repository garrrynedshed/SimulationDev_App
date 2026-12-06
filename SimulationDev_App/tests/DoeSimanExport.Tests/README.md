# Verify or provision the Arena export cache

Run `dotnet run --project tests/DoeSimanExport.Tests -- "<Smarts Resources folder>" "<live evidence root>"` from the repository. The evidence root and source hashes are recorded in [the Arena run report](../../project/arena-set-tests.md). The command verifies all four installed DOE files against the actual MOD and EXP files from the corresponding SIMAN runs.

Append `--install` to provision the verified pairs for the current Windows user. Each new pair is verified in a staging folder and published by directory rename. An existing cache entry is checked in place. A mismatch fails the command and preserves the existing entry. The command requires local access to the installed examples and their export evidence.

The digest manifest is the `Verified` table in [DoeSimanExport.cs](../../src/LineSimulator.App/DoeSimanExport.cs). Each entry binds the SHA-256 of the original DOE bytes to the SHA-256 of both exported files, including line endings. Lookup uses `%LOCALAPPDATA%\LineSimulator\ArenaExports\<uppercase DOE hash>\test.mod` and its sibling `test.exp`. Cache lookup alone establishes no provenance. Always pass the selected DOE and returned path to `ReadVerified`.

For an unregistered model, follow `ExportInstructions` and open its exported pair explicitly. The verified Arena operation used for the reference files was `WriteSIMAN()` on the model object whose full path matched the temporary DOE copy. The app-side reader has no Arena session, worker process or temporary workspace to time out or clean up. It reads immutable snapshots under read-sharing locks, caps DOE input at 64 MiB and each text file at 32 MiB, and immediately reports Windows sharing violations.
