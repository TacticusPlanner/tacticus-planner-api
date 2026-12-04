# Tasks

Build and test commands: see this repo's AGENTS.md.

## 1. Automatic pick

- [x] 1.1 Add a test where the catalog's loop is Mythic 1 to 3 and Legendary 4 and 5 but the guild's hits reach only Legendary 3 (one of them a prime hit), and see it fail against the current pick. Verify: `GuildRaidSummaryCalculatorTests.AGuildBelowTheLoopGetsTheHighestSetsItHit` fails with the loop as the actual pick.
- [x] 1.2 In `GuildRaidBosses.Automatic`, take the sets from the hits with a known boss only, and drop the catalog-season parameter from it and from `GuildRaidFilterQuery.Resolve`. Verify: the new test passes, and a guild in the loop still gets the loop.
- [x] 1.3 A season without hits gets no pair. Verify: `ASeasonWithoutHitsHasNoAutomaticPick` (unit) and `ASeasonWithoutHitsHasNoAutomaticPickAndNoAvailableBosses` (integration) pass with a catalog season that has a loop.

## 2. Verification

- [x] 2.1 Run `dotnet test tests/TacticusPlanner.Api.Tests` and the Guild Raid integration tests (`--filter FullyQualifiedName~GuildRaid`). Verify: all pass.
- [x] 2.2 Run `dotnet format TacticusPlanner.slnx --verify-no-changes` and a Release build, and regenerate the OpenAPI artifact under en-US. Verify: both succeed and the artifact does not change.
