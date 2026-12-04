# Tasks

Build and test commands: see this repo's AGENTS.md.

## 1. Automatic pick

- [x] 1.1 Add a test where the catalog's loop is Mythic 1 to 3 and Legendary 4 and 5 but the guild's hits reach only Legendary 3 (one of them a prime hit), and see it fail against the current pick. Verify: `GuildRaidSummaryCalculatorTests.AGuildBelowTheLoopGetsTheHighestSetsItHit` fails with the loop as the actual pick.
- [x] 1.2 In `GuildRaidBosses.Automatic`, take the sets from the hits with a known boss, and fall back to the catalog configuration only when there are none. Verify: the new test passes, and the existing catalog-only and hits-only tests still pass.

## 2. Verification

- [x] 2.1 Run `dotnet test tests/TacticusPlanner.Api.Tests` and the Guild Raid integration tests (`--filter FullyQualifiedName~GuildRaid`). Verify: all pass.
- [x] 2.2 Run `dotnet format TacticusPlanner.slnx --verify-no-changes` and a Release build. Verify: both succeed.
