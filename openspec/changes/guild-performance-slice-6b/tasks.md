## 1. Season dates

- [x] 1.1 Add `GuildRaidSeasonCalendar` (`From(catalog)`, `StartsAt`, `EndsAt`, `TokenDays`), computed from the `guild-raid-season` definition. Verify with unit tests: season 112 is at the anchor, season 115 runs 2026-12-02T10:00Z to 2026-12-15T10:00Z, season 110 starts 2026-09-23T10:00Z, and a missing definition, a non-`Fixed` recurrence or a missing `seasonNumberAtAnchor` gives null.
- [x] 1.2 Add `startsAt` and `endsAt` to `GuildRaidSeasonRef` and fill them in the summary. Verify with a summary integration test that `seasons` carries the dates.

## 2. Tokens settings

- [x] 2.1 Add `GuildRaidTokensSettings` and `GuildRaidTokensMode` (stored by name) to `GuildRaidSettings`, with the spec's defaults. Verify with a `RaidSettingsJson` round-trip test, including a stored document without `tokens` that reads the defaults.
- [x] 2.2 Return `tokens` from `GET guild/raid/settings`. Verify the "New guild" scenario in an integration test.
- [x] 2.3 Accept an optional `tokens` on `PUT guild/raid/settings`. When it is null, keep the stored value. Validate the ranges, `warnBelow` ≤ `fullSpendAt`, and `fullSpendAt` ≤ the maximum (`perSeason`, or `perDay` × the definition's `intervalDays`). Verify the integration tests for "Leader saves the tokens", "Older client saves without tokens", "Bands out of order" and "Bands over the season's tokens".

## 3. Personal Tokens view

- [x] 3.1 Add the Tokens view to `UserSettingsData` (`GuildRaidTokensGradient`, `GuildRaidTokensFullSpendAt?`, `GuildRaidTokensWarnBelow?`) and `guildRaidTokens` to the user settings response, defaulted to `Thresholds` with null bands. Verify with a read test for a profile without the field.
- [x] 3.2 Accept an optional `guildRaidTokens` on the user settings update. When it is null, keep the stored value. Require both bands or neither, in order, from 0 to 200. Verify the integration tests for "Own bands", "Back to the guild's bands", "Older client omits it" and "One band only".

- [x] 3.3 Add the empty migration `AddUserGuildRaidTokensView`, which records the three properties added inside the owned `settings` JSON column (no DDL), with the comments `AGENTS.md` asks for. Verify that `MigrationSnapshotTests` passes.

## 4. Tokens read

- [x] 4.1 Add `GuildRaidTokensCalculator`, a pure function from seasons, per-player per-season counts, roster hashes and players to the full table: cells, live-season zeros for current members, per-player and guild averages over final seasons, and `tokenDays` and `tokensPerSeason` per mode. Verify with unit tests for the spec's worked example, "Per-day tokens", the level shaping and the empty cases.
- [x] 4.2 Add `GET guild/raid/tokens`, loading the newest 12 seasons and hit counts grouped in SQL, and add access shaping per level. Verify with integration tests for a `WholeGuild` Officer (every row), a Member (own row and the guild row), an unconfirmed Member (no rows) and `None` (403 `guildRaidAccessDenied`), plus "No season stored" and "More than 12 stored seasons".
- [x] 4.3 Add `GuildRaidPageAccess.IsHidden` and answer 403 `guildRaidPageHidden` after the `None` check. Verify with integration tests for "Members cannot see Tokens" (the summary still answers 200) and "Leader".
- [x] 4.4 Verify that the tokens read makes no Tacticus API call, using the same upstream-client assertion the summary tests use.

## 5. Contract and companion

- [x] 5.1 Regenerate `artifacts/openapi` under the en-US culture hook. Verify the diff only adds the tokens endpoint and its schemas, `startsAt` and `endsAt` on `GuildRaidSeasonRef`, `tokens` on the Guild Raid settings response and request, and `guildRaidTokens` on the user settings response and request.
- [x] 5.2 Give the companion apps change `guild-performance-slice-6b` the commit to pull (`api:pull --local` while unmerged).

## 6. Gates

- [x] 6.1 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`, and verify that all pass.
- [x] 6.2 Found in manual testing: Guild Raid settings stored before this change added `tokens` could never be saved again (every save answered 409), because `GuildRaidSettingsStore` compared the stored document with a re-serialised copy that had gained the default `tokens`. Compare the document as stored (`raid_settings::text`, `IS NOT DISTINCT FROM`). Verify with `GuildRaidSettingsTests.SettingsStoredBeforeAFieldExistedStillSave`, which failed with 409 before the fix.
- [x] 6.3 Found in manual testing: season 111's Leaderboard had no Avatar of Khaine card. A prime's boss came from today's catalog layout of the season's configuration first, and configuration 2 now has Belisarius on Mythic 2 where season 111 fought Avatar, so Avatar's primes counted for Belisarius and the automatic pick took Belisarius. Name a prime's boss from the season's own main-boss hit on that difficulty and set first, and use the catalog's boss only when that set lists the prime. Verify with `ThePrimesBossIsTheBossTheSeasonFoughtOnItsSet` and `ACatalogSetWithoutThePrimeDoesNotNameItsBoss`.
