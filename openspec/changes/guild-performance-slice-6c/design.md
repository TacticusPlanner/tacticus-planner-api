## Context

See proposal.md for why. The code this builds on, from the Slice 6b branch:

- **Tokens** (`GuildRaidTokensEndpoint`, `GuildRaidTokensCalculator`) sets the pattern: the endpoint loads, a pure calculator computes over everyone, and `Shape` cuts the result to the caller's level. `GuildRaidPageAccess` answers for hidden pages.
- **Player tokens** exist only in `PlayerDataSnapshot.LiveProgress.GameModeTokens.GuildRaid`. A snapshot changes only when its owner syncs.
- **Raid hits** are stored for every player with start and completion times. They change when someone refreshes the guild's raid status.
- **PI** is computed in `GuildRaidSummaryCalculator` as the mean over a player's hits of damage ÷ the enemy's guild average.
- **Season history** (`guild-raid-season-history`, #342, a draft) will keep only the two newest seasons' hits and store older seasons as summary rows.

## Goals / Non-Goals

**Goals:**

- One replay rule for tokens and bombs that the web can continue locally.
- History figures that cannot drift from the summary's.
- Reads that still work, or need one added source, once #342 lands.

**Non-Goals:**

- Reading other players' rosters, or syncing their data for them.
- Notifications about capped players.

## Decisions

### 1. Replay the sync instead of serving it

`GuildRaidReadinessEstimator` is a pure function of `(bucket, syncedAt, spendTimes, asOf)`. It follows the spec's three steps and returns `current`, `max`, `nextAt` and `regenSeconds`.

- *Alternative: serve the synced values with their age.* Simpler, but a player who synced yesterday at 0 would read as unable to attack while capped, which is the exact case the page is for.
- *Alternative: estimate in the web.* The web has no access to guildmates' snapshots, and shipping them would leak more than the estimate does.

The response carries `nextAt` and `regenSeconds`, so the web's countdown keeps applying step 2 without asking again.

### 2. Loading readiness

1. Resolve the caller and check access and hidden pages, as the tokens read does.
2. For verified members, project from `PlayerDataSnapshots` only the Guild Raid buckets and `SyncedAt`, joined with `TacticusIntegrations` using the "synced with the key held now" condition `GuildClaimEvaluator.LoadNamesAsync` uses. Both need `IgnoreQueryFilters`, because the profiles are not the caller's. The condition moves to one shared query helper so the two can't differ.
3. Read those profiles' `EffectivePreferences`. Profiles that opted out are dropped before their buckets are used, except the caller's.
4. Load the hits of the two newest seasons once, as `(season, player hash, start, damage type, damage, remaining HP)` without units. The replays, the active players and the bomb damage all read from them.
5. Load the lineups of the two newest seasons for `compIds`, distinct per player.

The 14-day limit keeps step 4 inside the two newest seasons, which #342 keeps in full. A season cycle is 14 days, so a limit that long never reaches a third.

A row without a usable sync gets its figures from the hits (added on 2026-12-23, when the maintainer chose to show them for players without an account too). Tokens stop at 3 and come back on a fixed clock, so a replay from 0 and one from 3 close in on each other. In the one guild's data the two agree for 29 of 30 members with both seasons and for 23 with the current one only, no player attacks at 0 in 1,137 hits, and for the one player with a sync the replay is 10 seconds off its next token. It is almost 3 hours off if killing blows were free, so they do cost a token.

*Alternative: assume a full start.* One replay instead of two, but it shows too many tokens for new members without saying so.

*Alternative: use the hits for everyone.* A sync also knows what a player did in another guild, so it stays the better source where there is one. Players who opted out stay hidden either way.

Bomb damage comes from the guild's own hits too. In the one guild's data at hand (seasons 115 and 116), 342 bomb hits that didn't kill did 14,349 to 18,940, about 16,600 on average, whatever the player, boss, prime or rarity. The game files we read don't state it, and whether it differs between guilds is unknown, so it is measured instead of fixed in code.

A Discord bot the maintainer uses gives 14,340 to 18,960 for the same guild and says it depends on the guild's level. The measured range is within 10 of it, and the hits spread evenly over it, so the web can work out a kill chance from the two ends. After a level-up the range mixes two levels until the older season drops out.

"Usually active" needs hits in the same hour on 2 days. In the same data that flags 5 to 21 of 30 members per hour; one day flags most of the guild, and five days almost nobody.

### 3. Comps come from hits

`GuildRaidCompMatcher` maps a hit's heroes to a served `guild-raid-meta` comp id by signature, then by how many of the comp's own heroes the hit has. The web already resolves these comps' names and icons.

*Alternative: match rosters, as the design handout describes.* It needs every guildmate's roster. The opt-out promises only "raid tokens and bomb readiness", so it would share data players were not asked about.

### 4. History shares one PI formula with the summary

The PI step moves out of `GuildRaidSummaryCalculator` into `GuildRaidPerformanceIndex`, which works on accumulated figures: (player, enemy position, hits, damage). A player's PI is Σ over enemies of `damage ÷ enemy average`, divided by their hits on enemies whose average is above 0. That equals the mean of per-hit ratios, and both reads call it.

`GuildRaidHistoryEndpoint` groups hits in SQL by season, player, difficulty, set, encounter index and type, unit set, damage type and kill, with a count and a damage sum. Twelve seasons are then a few thousand small rows instead of about 14,000 hits with their units. Bosses and the automatic pick are resolved from the grouped rows, which hold every field `GuildRaidBosses` reads for them.

*Alternative: run the summary calculator once per season.* It loads every hit with its units and computes sections nobody reads.

### 5. Working with season history (#342)

The grouping above is close to #342's summary-row grain, so covering summarised seasons means concatenating a second query, as the tokens read does there. Whichever change merges second does that work:

- If #342 is first, this change adds the second query and a test that a season's history is the same before and after summarising.
- If this change is first, #342 adds it.

### 6. Hidden pages with a shared read

History answers 403 `guildRaidPageHidden` while `history` is hidden from the role, as Tokens does. Readiness has no page of its own (decided 2026-12-22): the Overview shows the roster, and Your overview shows the caller's own row and the totals. Your overview can't be hidden, so the readiness read stays open, and a hidden Overview narrows `WholeGuild` to `OwnAndAggregates` instead. The `readiness` value of `GuildRaidPage` shipped in Slice 1 and stays in the contract, unused.

### 7. No migration

Nothing is stored. `lastDefeated` comes from the latest defeated boss attack that `GuildRaidStatusService` already loads for the projection.

## Risks / Trade-offs

- [The replay rules are assumptions about the game] → Task 1.1 replays 1,398 stored hits without a contradiction, which rules out estimates that run too high. Rules that make them too low, such as a killing blow that costs no token, would not show. Accepted by the maintainer; the next sync corrects any estimate.
- [A full bucket may report no regeneration time] → Not verified, because the one sync available has no full bucket. Such a sync is not used: the player's figures come from the guild's hits, like those of a player without a sync, and read `NoData` only if the hits were never read.
- [Estimates are too high when hits are old] → `hitsObservedAt` is returned, and the web shows it and refreshes hits older than an hour.
- [Players without a Planner account cannot opt out] → Accepted by the maintainer. Whoever sees them by name can already read all their hits.
- [Readiness reveals more than before] → Only verified claims are used, the opt-out is applied before figures are computed, and totals don't vary by caller.
- [The base branch isn't merged] → The PR targets `feat/guild-raid-tokens` and moves to `main` after #336 merges.

## Migration Plan

Deploy before the web half. The API change is additive, so rolling it back only affects the new pages.
