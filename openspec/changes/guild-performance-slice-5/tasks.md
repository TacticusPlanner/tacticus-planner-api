## 1. Latest season

- [x] 1.1 Bind `{season}` as a string on the shared filter request; parse a number or `latest` (case-insensitive); resolve `latest` to the guild's highest stored season; 400 for anything else; verify integration tests for `latest` with two seasons, `latest` with none (404 `guildRaidSeasonNotFound`), and `newest` (400) on both reads

## 2. Loop outcomes

- [x] 2.1 Add `GuildRaidLoopOutcome` and the new `GuildRaidLoopSummary` fields; extend the loop builder to track kills, hits, bombs, players, boss HP and first and last times per row, and resolve outcomes when emitting; verify a unit test for the spec's worked example and for primes hit before the boss
- [x] 2.2 Verify the summary integration tests: loops carry the new fields at `OwnAndAggregates` and are null at `Own`

## 3. Fight order and overall figures

- [x] 3.1 Add `bossId`, `set` and `encounterIndex` to enemy entries and `set` to `availableBosses`, sorting enemies in fight order; verify a unit test for a prime under its boss and the lowest-set rule
- [x] 3.2 Add `overall` with the per-level trimming of an enemy; verify the spec's "All encounters" example and that `overall` is average-only at `Own`

## 4. Contract and companion

- [x] 4.1 Regenerate `artifacts/openapi` under an en-US culture; verify the diff changes only the `{season}` parameter type and adds the loop fields, `GuildRaidLoopOutcome`, the enemy order fields and `overall`
- [ ] 4.2 Give the companion apps change `guild-performance-slice-5` the commit SHA to pin

## 5. Gates

- [x] 5.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`; verify all pass
