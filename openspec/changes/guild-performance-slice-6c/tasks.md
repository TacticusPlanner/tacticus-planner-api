## 1. Check the estimate

- [x] 1.1 Check the replay rules against the data at hand: the hits one guild has stored and the one player sync available. Verify that no replayed player attacks at 0 and that wrong rules are caught. (Reduced on 2026-12-22 from comparing at least 5 pairs of consecutive syncs: the maintainer chose to build the estimate on the existing data.)
- [x] 1.2 List what that sync shows for `regenDelayInSeconds`. (Reduced on 2026-12-22 with 1.1: it has no full bucket, so whether the value stays positive when full is an accepted, unverified assumption.)

Evidence so far (2026-12-22, one guild's locally stored hits and one synced snapshot):

- Replaying seasons 115 and 116 for 31 players with the spec's rules (raid tokens 3 every 12 h, bombs 1 every 18 h, starting full) never has a player attack at 0: 0 contradictions in 1,062 battle hits and 336 bomb hits, the season break included.
- Wrong rules are caught: 12.1 h instead of 12 h gives 24 contradictions, a maximum of 2 gives 145, pausing during the break gives 31, and restarting the timer on every hit gives 311. For bombs, 18.1 h gives 4 and pausing gives 9.
- The replay cannot rule out that the game is more generous than these rules, for example with faster regeneration or a killing blow that costs nothing. Estimates would then be too low. Only sync pairs can.
- The snapshot has `regenDelayInSeconds` 43,200 for tokens (1 of 3) and 64,800 for bombs (0 of 1). Its next token is due at 07:55:09, 13 seconds before the time the replay gives from a hit at a full bucket five days earlier.
- Not verified: any pair of consecutive syncs, and a snapshot with a full bucket. None of the five game-mode buckets in the sync is full. If the game reports no regeneration time for a full bucket, players who synced while capped read from the guild's hits instead, and `NoData` only if those were never read.

## 2. Readiness

- [x] 2.1 Add `GuildRaidReadinessEstimator`. Verify with unit tests for "Worked example", "A hit from a full bucket starts regeneration", "A bomb hit spends no token", "Hits before the sync are already counted", an arrival at the instant of a hit, and a hit at 0.
- [x] 2.2 Add `GuildRaidCompMatcher` over the served `guild-raid-meta` comps. Verify with unit tests for "A comp whose core belongs to another comp's signature", "No known comp" and a tie that goes to the earlier comp.
- [x] 2.3 Add `GuildRaidReadinessCalculator` (states, totals, ordering, level shaping). Verify with unit tests for each state rule in order, the totals worked example and every row of the level table.
- [x] 2.4 Share the "synced with the key held now" condition between `GuildClaimEvaluator` and the readiness query. Verify that the existing claim-evaluator tests still pass.
- [x] 2.5 Add `GET guild/raid/readiness`. Verify with integration tests for a Leader, a Member, `Own`, `GuildAggregates`, `None`, "Opted out", "Opted-out caller reads their own row", "Pending claim", "Old sync", "Overview hidden" and "Overview shown", and that no Tacticus API call is made.
- [x] 2.6 Work out the bomb of a member without a usable sync from their last stored bomb hit, and count it in `bombPlayers` and `bombsReady`. Verify with unit tests for the 18-hour limit, no hit, no hits ever read and "Opted out stays hidden", and an integration test for "A bomb used by a guildmate without an account".
- [x] 2.7 Return `bombDamage`, `bombsAssumed` and `activeNow` in the totals. Verify with unit tests for each, an integration test for "Bomb damage" and "Usually active players", and that a guild with fewer than 10 bomb hits gets null.
- [x] 2.8 Work out the tokens of a member without a usable sync by replaying the guild's hits from both ends, and return `atMost` and `tokensHeldAtMost`. Verify with unit tests for "The hits settle the count", "Just joined" and a missing season, an integration test, and against the synced player in the local guild.
- [x] 2.9 Return the tokens each player and the guild burned in the newest season. Verify with unit tests for the scenarios, more hits than tokens and the season's end, an integration test against the calendar, and an independent replay of the local guild's hits.

## 3. History

- [x] 3.1 Move PI into `GuildRaidPerformanceIndex` over accumulated figures and use it in the summary. Verify that every existing summary test and fixture passes unchanged, within 1e-9.
- [x] 3.2 Add `GuildRaidHistoryCalculator` (cells, median, rank, `matched`, level shaping). Verify with unit tests for the worked example, an even and an odd median, tied ranks and an enemy averaging 0.
- [x] 3.3 Add `GET guild/raid/history`, grouped in SQL, with the filter resolved per season. Verify with integration tests for "Same figure as the summary" over several filters, "A boss the season never had", "More than 12 stored seasons", "Malformed filter", each access level and "Members cannot see History", and that no Tacticus API call is made.
- [ ] 3.4 If #342 has merged, read summarised seasons too. Verify with a test that a season's history is identical before and after summarising. If it hasn't, record on #342 that it needs this, and verify the note is there.

## 4. Current status

- [x] 4.1 Add `lastDefeated` to the status projection. Verify with projector tests for "After a kill" and "No kill yet", and an integration test on both the read and the refresh.

## 5. Contract and companion

- [x] 5.1 Regenerate `artifacts/openapi` under the en-US culture hook. Verify the diff only adds the two endpoints, their schemas and `lastDefeated`.
- [x] 5.2 Give the companion apps change `guild-performance-slice-6c` the contract to pull: `api:pull --local` copies it from this checkout, so no commit is needed until the apps PR pins the merged one. Verify that `api:pull --local` there succeeds.

## 6. Gates

- [x] 6.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`, and verify that all pass.
