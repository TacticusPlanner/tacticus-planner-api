## 1. Exclude players

- [x] 1.1 Add `excludedPlayers` to the shared filter request (repeated or comma-separated UUIDs; 400 when malformed) and `ExcludedPlayers` to the applied filter (distinct, sorted); verify unit tests for parsing and the echo
- [x] 1.2 Drop excluded players' hits in the summary's filtered sections and the hits read, leaving `totals`, `loops`, `availableBosses` and the automatic pick on every hit; verify a unit test for the spec's worked example (with and without C) and that `totals` still counts C
- [x] 1.3 Answer 400 for a non-empty `excludedPlayers` below `WholeGuild` on both reads; verify integration tests for a Member (400), a `WholeGuild` Officer (200 without C's hits), and an unknown UUID (200, nothing excluded)

## 2. Bombs

- [x] 2.1 Add `Bombs` to player rows, counting bomb hits that pass the boss pick, encounters and exclusion; verify unit tests for the spec's two scenarios
- [x] 2.2 Verify the summary integration test: a Member's own row carries `bombs` with the default filter

## 3. Contract and companion

- [x] 3.1 Regenerate `artifacts/openapi` under the en-US culture hook; verify the diff only adds the `excludedPlayers` query parameter to both reads, `excludedPlayers` to the filter schema and `bombs` to the player figures
- [x] 3.2 Give the companion apps change `guild-performance-slice-6a` the commit to pull (`api:pull --local` while unmerged)

## 4. Gates

- [x] 4.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`; verify all pass
