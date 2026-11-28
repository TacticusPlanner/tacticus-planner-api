## 1. Access levels

- [ ] 1.1 Add the level enum, the two `Guild` columns with database defaults, and run `dotnet ef migrations add AddGuildRaidAccess`; verify the migration only adds the two columns and a fresh guild reads the defaults
- [ ] 1.2 Add `GuildRaidAccessPolicy.Effective`; verify a unit test covers every role, claim state and level against the spec's table
- [ ] 1.3 Add `raidAccess` and `callerRaidAccess` to `GET guild`, register and sync; verify integration tests for a verified, pending and rejected caller and a guild registered before the columns
- [ ] 1.4 Add `PUT guild/raid-access`; verify tests for a Leader, a Co-Leader, an Officer (403), a pending leader (403), an unknown level (400), no guild (409) and the next read seeing the change

## 2. Hits

- [ ] 2.1 Add the player reference resolution (player id, label, caller, former) shared by both endpoints; verify a unit test for an assigned name, a linked name, a masked id, a former member and a hit without a suffix
- [ ] 2.2 Add `GET guild/raid/seasons/{season}/hits`; verify integration tests per effective level, own hits only below `WholeGuild`, 404 for an unknown season, completion order, and no hash, Tacticus id or profile id in the body

## 3. Summary

- [ ] 3.1 Add the filter with its defaults and validation; verify tests for the default rarities with and without main-boss hits and a 400 per unknown value
- [ ] 3.2 Add `SeasonSummaryCalculator` (totals, enemies with top hits, loops, comps with the three-player threshold, players with PI); verify it against the JSON fixtures, including the spec's PI worked example
- [ ] 3.3 Add `GET guild/raid/seasons/{season}/summary` with the cuts per level and `seasons`; verify integration tests that `OwnAndAggregates` gets only its own row with a guild-wide PI, `GuildAggregates` gets no rows, `Own` gets nulls, unnamed top hits and hidden rare lineups below `WholeGuild`, and `None` gets 403
- [ ] 3.4 Add both reads to `HandlerCommandCeilingTests`; verify the ceiling holds with 30 members and 3,000 hits
- [ ] 3.5 Verify `GET guild/raid-status` still carries no other member's hits for a `WholeGuild` caller

## 4. Readiness opt-out

- [ ] 4.1 Add `UserPreferences.GuildRaidHideReadiness` and `GuildRaidHideReadiness`; verify tests that the default leaves it off, saving it keeps it, and an update with null preferences keeps it

## 5. Contract and companion

- [ ] 5.1 Regenerate `artifacts/openapi` under an en-US culture; verify it only adds operations, schemas, fields and the enum value, and drops nothing
- [ ] 5.2 Give the companion apps change `guild-raid-access` the merge SHA and the fixture folder path

## 6. Gates

- [ ] 6.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`; verify all pass
- [ ] 6.2 Rebase onto `main` once `guild-raid-members` merges; verify the migration still sorts after `AddGuildMemberRosterPosition` and the gates pass again

## Deferred / out-of-session

- [ ] 7.1 With the user's agreement, compare the summary for a real stored season with V1's Guild Performance for the same guild and filter, and record in the PR, without ids or names, which figures match and why any differ
