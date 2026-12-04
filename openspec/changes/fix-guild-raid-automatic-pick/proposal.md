# Proposal

API half of the paired change `fix-guild-raid-automatic-pick` (companion: `tacticus-planner-apps`, same name), for the first half of tacticus-planner-api#307. This half applies first. The contract does not change: the apps half reads fields the summary already returns.

## Why

When the request names no bosses, the summary and hits reads use the automatic pick. Its sets came from the season's catalog configuration, so the pick was always the loop (Mythic 1 to 3 and Legendary 4 and 5 today). Most guilds do not reach the loop, and every guild starts a season below it, so Damage, Leaderboard and Loops opened empty until someone picked bosses in Filters. On staging, season 114 showed nothing by default for such a guild.

## What Changes

- The automatic pick takes the five highest sets that have a hit whose boss is known. A guild in the loop still gets the loop, and a guild below it gets the highest sets it fought.
- A season with no such hit gets an empty pick. There is no fallback to the catalog configuration, so `filter.bosses` and `availableBosses` are both empty. The apps half shows a "no hits in this season yet" state for that case.
- A hit's boss is still resolved as before: the catalog configuration first, so a prime-only set counts for its main boss.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `guild-raid-performance`: "The summary is computed over a filter": the automatic pick's sets are the highest sets with hits, and a season without hits has none.

## Impact

- `src/TacticusPlanner.Api/Features/Guilds/GuildRaidBosses.cs` (`Automatic` no longer takes the catalog season) and its two callers through `GuildRaidFilterQuery.Resolve`.
- Tests: `GuildRaidSummaryCalculatorTests` (loop from hits, below the loop, no hits) and `GuildRaidSummaryTests` (an empty season has no pick and no available bosses).
- No contract, OpenAPI, database or migration change. The guild's saved default filter (`defaultFilter.bosses`) is untouched; only `null` (automatic) behaves differently.
- The second half of #307 (non-Leaders see no data) is not covered here: with default settings, every role and claim state reads what the spec allows.
