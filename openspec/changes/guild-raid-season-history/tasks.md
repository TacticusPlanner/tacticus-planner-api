## 1. Data model

- [x] 1.1 Add `GuildRaidSeasonSummaryRow` and its configuration (the `guild_raid_season_summaries` table, split by team, the best hit's units as compact text (`GuildRaidTeamCode`), an index on the season only, cascade from season) and `GuildRaidSeason.SummaryLoops` (jsonb). Add `GuildRaidSeason.Detail` (`Full`/`Summary`) and `Source` (`Observed`/`Loaded`), stored by name; `Guild.RaidSeasonsServed` (`int[]?`); and `GuildRaidSyncState.HistoryFloor`, `HistoryMissSeason` and `HistoryMissCount`. Verify that the model builds and `GuildRaidPersistencePostgresTests` round-trips a season with summary rows, their best team and its loops, and deletes them with the guild.
- [x] 1.2 Generate one migration on top of main with `dotnet ef migrations add AddGuildRaidSeasonHistory`. Existing seasons default to `Full` and `Observed`. Verify that `MigrationSnapshotTests` passes and `scripts/ci/check-migrations.sh origin/main HEAD` reports "Migration order OK".

## 2. Builder and reader

- [x] 2.1 Add `GuildRaidSeasonSummaryBuilder.Build(attacks)` (pure; `IsKill` = remaining HP 0; boss id from `GuildRaidBosses`). Add `Loops(attacks)` for the kept loops; the summarizer and the loader store them. Verify with unit tests for "Summarising keeps the counts", "Summarising keeps each team", rows per player, enemy position, damage type and kill flag, and the player's hash and suffix carried over.
- [x] 2.2 Move fetch-and-map out of `GuildRaidEndedSeasonService` into `GuildRaidPastSeasonReader`, which returns an outcome and the mapped attacks. Leave the ended-season storage unchanged. Verify that every `GuildRaidEndedSeasonTests` test passes unchanged.

## 3. Summary computation over rows

- [x] 3.1 Rework `GuildRaidSummaryCalculator` to accumulate (hits, damage, max) per key, with `pi` as Σ damage/avg ÷ hits, and keep the hit entry point. Verify that every existing calculator and summary test passes, including the PI worked example, within a 1e-9 tolerance.
- [x] 3.2 Add the summary-row entry point: totals, overall, enemies, players, boss options, the automatic pick, top hits from the rows (one per player, with the best hit's units), comps from the rows' teams, and the season's kept loops. Verify with a property-style unit test: for the existing calculator fixtures, `Compute(hits)` and `Compute(Build(hits), Loops(hits))` agree on every figure, comps, loops and the top hit's units, under each encounters, damage and kills filter value, with and without excluded players.

## 4. Summarising stored seasons

- [x] 4.1 Add `GuildRaidSeasonSummarizer.RunIfDueAsync` (decision 4) and run it in `RunFollowUpsAsync` after the ended-season read and before the roster refresh, with or without an active season. Verify with integration tests for "A new season starts", "Between seasons", "Existing history after deploy" (one per refresh, oldest first), "An ended season not read yet", "Summarising a season fails" (the refresh succeeds and the hits are kept), and that the units are deleted with the hits.
- [x] 4.2 Verify with an integration test that two concurrent summarisers of the same guild summarise a season once: one row set, and no duplicate-key failure surfaced.

## 5. Recording served seasons and listing loadable ones

- [x] 5.1 Record `upstream.GuildRaidSeasons` in `SaveRosterAsync`. Verify with integration tests for "Sync records the list", through registration and the daily roster refresh, and "A failed refresh keeps the list".
- [x] 5.2 Add `GuildRaidSeasonHistory.Loadable` (decision 6). Verify with unit tests for "Without a list", "Below the floor", a guild with no stored season, and a list holding only the current season.
- [x] 5.3 Add `detail` to `GuildRaidSeasonRef` and append `NotLoaded` entries to the summary's `seasons`, with dates. Verify with summary integration tests for "Seasons by detail" and "A season that can be loaded" (404).

## 6. Load endpoints

- [x] 6.1 Add `POST guild/raid/seasons/{season}/load` with the access checks, `UpstreamRateLimit.Fast`, the per-(guild, season) coordinator, the store as `Summary`/`Loaded`/final, player registration, and the miss and floor bookkeeping (decision 5). Verify with integration tests against the Tacticus test doubles for "Opening an older season", "Already loaded" (no upstream call), "Two Members open Tokens at once" (one upstream call), "A season Tacticus no longer serves" (404, nothing stored; the third 404 sets the floor), an empty answer setting the floor, a wrong-season answer giving 502, a 503 upstream giving 503, `None` access giving 403, and a non-listed season giving 404.
- [x] 6.2 Verify that loading changes no stored season, live observation, ended season or refresh cooldown, with assertions in the 6.1 tests.
- [x] 6.3 Add `POST guild/raid/seasons/load-history` (decision 5a): loadable seasons newest first through the coordinator until 12 are stored, skipping not-found seasons and stopping at the first other failure, reported in the 200 body. Verify with integration tests for "A new guild opens Tokens", "Twelve stored seasons" (no upstream call), "Tacticus fails partway", a guild with nothing stored, and `None` access giving 403.
- [x] 6.4 Let the served list add to the 11-season window instead of replacing it (decision 6). Verify with unit tests for "A short recorded list" and "The recorded list reaches further back", and the summary listing test.

## 7. Readers of summarised seasons

- [x] 7.1 Serve a `Summary` season's summary from its rows. Verify the "The same figures after summarising", "Kills excluded" and "Sections without hits" scenarios in summary integration tests, at Whole guild and Own levels.
- [x] 7.2 Answer 409 `guildRaidSeasonSummarized` from the hits endpoint for a `Summary` season, after the access checks. Verify with an integration test.
- [x] 7.3 Count `Summary` seasons from their rows in `GET guild/raid/tokens`. Verify "A summarised season keeps its cells" and "A loadable season is not a column" in `GuildRaidTokensTests`.

## 8. Contract, companion and checks

- [x] 8.1 Regenerate `artifacts/openapi` under the en-US culture hook. Verify the diff adds only the two load endpoints, `GuildRaidHistoryLoadResponse`, `detail` and its enum, and the 409 response on hits.
- [ ] 8.2 Propose the companion `tacticus-planner-apps` change `guild-raid-season-history` (design decision 8), and give it this branch's commit to pull.
- [ ] 8.3 Run `dotnet test`, `dotnet format TacticusPlanner.slnx --verify-no-changes` and the migration order check. Verify that all pass.
- [ ] 8.4 Against the local stack with a real guild key, check three things: seasons beyond the two newest are summarised over a few refreshes, Tokens loads past seasons newest first, and a summarised season's Performance figures match those read before it was summarised.
