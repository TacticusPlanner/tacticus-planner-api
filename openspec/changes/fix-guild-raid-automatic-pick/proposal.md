# Proposal

API-only fix for the first half of tacticus-planner-api#307. There is no apps half: the web reads the applied pick from the summary's `filter.bosses`, and nothing about the contract changes.

## Why

When the request names no bosses, the summary and hits reads use the automatic pick: the main bosses of the season's five highest sets. Those sets come from the season's catalog configuration first, so the pick is always the loop (Mythic 1 to 3 and Legendary 4 and 5 today). A guild that does not reach the loop has no hits on those bosses, so Damage, Leaderboard and Loops open empty until someone picks bosses in Filters. On staging, season 114 showed nothing by default for such a guild.

## What Changes

- The automatic pick takes the five highest sets that have a hit whose boss is known. A guild in the loop still gets the loop, and a guild below it gets the highest sets it fought.
- The season's catalog configuration is used only when the season has no such hit yet.
- A hit's boss is still resolved as before: the catalog configuration first, so a prime-only set counts for its main boss.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `guild-raid-performance`: "The summary is computed over a filter": the automatic pick's sets come from the hits first, then the catalog configuration.

## Impact

- `src/TacticusPlanner.Api/Features/Guilds/GuildRaidBosses.cs` (`Automatic`).
- `tests/TacticusPlanner.Api.Tests/GuildRaidSummaryCalculatorTests.cs`: a test for a guild below the loop.
- No contract, OpenAPI, database or migration change. The guild's saved default filter (`defaultFilter.bosses`) is untouched; only `null` (automatic) behaves differently.
- The second half of #307 (non-Leaders see no data) is not covered here. Its cause is not traced yet.
