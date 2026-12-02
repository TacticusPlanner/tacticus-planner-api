## 1. Schema

- [x] 1.1 Add `GuildRaidSettings` (guild id key, revision, first pages, filter fields, `UpdatedAt`, `UpdatedByPlayerId`) and `GuildRaidModifier` (guild id, season number, difficulty, set, encounter index, text) to the domain, with their configurations, the unique modifier key, cascade from `guilds` and set-null from `guild_players`; verify `dotnet build`
- [x] 1.2 Run `dotnet ef migrations add AddGuildRaidSettings` (never hand-edit `Migrations/`); verify a persistence integration test that a guild delete removes both and a player delete nulls `updated_by_player_id`

## 2. Settings endpoints

- [x] 2.1 Add `GET guild/raid/settings` with the defaults for a guild without a row and `updatedBy` resolved to the players-list label; verify integration tests for a new guild, a pending Member, a `None` Member, 404 unprovisioned and 409 `guildNotLinked`
- [x] 2.2 Add `PUT guild/raid/settings` behind `GuildManagerAccess`, with validation (missing or unknown values, empty, over 40 or duplicate boss pairs, blank `bossId`) and the revision check; verify tests for a Leader saving, a stale revision, two saves of one revision, an Officer's 403 and each 400

## 3. Modifiers endpoints

- [x] 3.1 Add the encounter-listing helper next to `GuildRaidBosses` (Legendary and Mythic sets of a season config, in fight order); verify unit tests on a catalog season, including a config the catalog lacks
- [x] 3.2 Add `GET guild/raid/seasons/{season}/modifiers` (number or `latest`) behind the raid access gate; verify tests for `latest`, a stored text among `null`s, `None` → 403 `guildRaidAccessDenied` and an unknown season → 404 `guildRaidSeasonNotFound`
- [x] 3.3 Add `PUT guild/raid/seasons/{season}/modifiers` as a merge in one transaction (upsert listed encounters, delete blanks, keep the rest), trimming texts; verify tests for a Co-Leader saving, two leaders on two encounters, an empty list, an encounter outside the season, a duplicate, a 61-character text, a control character, and a Member's 403

## 4. Contract and gates

- [x] 4.1 Add both endpoints' reads to `HandlerCommandCeilingTests`; verify they stay within their ceilings
- [x] 4.2 Rebuild under the en-US culture hook and verify `artifacts/openapi` gains the four endpoints and nothing else changes; hand the commit to the companion apps change `guild-raid-settings`
- [x] 4.3 Run `dotnet format TacticusPlanner.slnx --verify-no-changes --no-restore`, `dotnet build TacticusPlanner.slnx -c Release --no-restore` and `dotnet test TacticusPlanner.slnx -c Release --no-build`; verify all pass

## 5. The loop and enemy positions

- [x] 5.1 Make `GuildRaidBosses.Automatic` the loop: the main bosses of the five highest sets (difficulty, then set, descending) from the season's catalog configuration, else from the sets with hits; pass the catalog season through `GuildRaidFilterQuery.Resolve` for the summary and hits reads; verify unit tests for Mythic 3 (M3 to L4), Mythic 4 (M4 to L5), no catalog configuration, and a season without hits
- [x] 5.2 Key the summary's enemies, PI averages, `comps` and player enemies by `(difficulty, set, encounterIndex)`, and add `set` and `encounterIndex` to `GuildRaidCompSummary` and `GuildRaidPlayerEnemyFigures`; verify calculator tests for two same-unit primes and the PI worked example
- [x] 5.3 Rebuild under the en-US culture hook, check `artifacts/openapi` changes only by the new fields, and run `dotnet format --verify-no-changes`, the Release build and `dotnet test`; hand the commit to the apps change
- [x] 5.4 Default Encounters to `All` in the summary and hits reads and in a guild's default filter; verify the settings and summary tests
- [x] 5.5 Resolve `latest` for the summary and hits reads to the newest season with a hit (else the newest stored), and keep the newest stored season for the modifiers; verify an integration test with an empty newer season

## 6. Privacy

- [x] 6.1 Add `TeamMinimumPlayers` (default 3) and `ShowNames` (default false) to `GuildRaidSettings` with a `dotnet ef` migration; expose them as `privacy` on the settings read and write, rejecting a missing field or a minimum outside 1 to 10; verify the settings integration tests
- [x] 6.2 Read the guild's privacy in the summary and pass it to `GuildRaidSummaryCalculator.Compute`: names on others' top hits below Whole guild when `ShowNames`, and the team minimum for `comps` and top-hit teams; verify a calculator test for the default, 2 with names, and 1
- [x] 6.3 Rebuild under the en-US culture hook, check `artifacts/openapi` changes only by `privacy`, and run the format check, the Release build and `dotnet test`; hand the commit to the apps change

## 7. One migration

- [x] 7.1 The combined PR adds at most one migration, newer than `main`'s newest (AGENTS.md "Database Migrations", `scripts/ci/check-migrations.sh`): remove the branch's six (`AddGuildRaidMembers`, `AddGuildMemberRosterPosition`, `AddGuildRaidAccess`, `AddGuildRaidSettings`, `AddGuildRaidHiddenPages`, `AddGuildRaidPrivacy`; none ran in production), restore `main`'s model snapshot and run `dotnet ef migrations add AddGuildRaidPerformance` once; verify the snapshot is unchanged, `has-pending-model-changes`, the migration-order script and the persistence tests
