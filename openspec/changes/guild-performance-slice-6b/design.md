## Context

The pieces this change builds on:

- **Raid settings.** These are one JSON document on `Guild.RaidSettings` (`GuildRaidSettings`, mapped by `RaidSettingsJson`). They are read by `GET guild/raid/settings` and replaced whole by `PUT guild/raid/settings` (`GuildRaidSettingsEndpoints.cs`), and every field of that `PUT` is required today.
- **User settings.** These are a JSON document on `UserSettings.Settings` (`UserSettingsData`). On update, the optional fields `preferences` and `legendaryEventTileHidden` keep the stored value when null.
- **Seasons and hits.** Seasons (`GuildRaidSeason`) store a number, a config id, `ObservedAt` and `FinalizedAt`, but no dates. Hits (`GuildRaidAttack`) carry `DamageType` (`Battle` or `Bomb`) and the attacker's `TacticusUserIdHash`. Players are resolved through `GuildRaidPlayers.Resolve`, which the summary and hits reads share. Access is decided by `GuildRaidAccessPolicy.Effective`.
- **Season dates.** The catalog's `guild-raid-season` definition carries a `Fixed` recurrence (anchor 2026-10-21T10:00Z, interval 14, duration 13) and `config.seasonNumberAtAnchor` 112. Today the API only uses the definition's projected occurrences, in `GuildRaidStatusProjector`. No dataset or served projection changes, so the public manifest and its snapshot test are untouched.

## Goals / Non-Goals

**Goals:**

- Give the web season dates, the guild's tokens expectations, a player's own Tokens page view, and a tokens table.
- Every addition is backward compatible with the web build deployed today.

**Non-Goals:**

- Storing roster history per season. The user chose to infer "not in guild" (see the `guild-raid-tokens` spec).
- Readiness, history and overview reads (Slice 6c).
- Recording which tokens settings applied to past seasons: the current settings apply to every served season.

## Decisions

### Season dates come from the catalog definition, computed per read

A record, `GuildRaidSeasonCalendar.From(IGameCatalogProvider)`, reads the definition's recurrence and `config.seasonNumberAtAnchor`, or is null when the catalog cannot place seasons. It gives `StartsAt(season)`, `EndsAt(season)` and `TokenDays`. The summary and the tokens read both call it.

- *Alternative: store dates on `GuildRaidSeason`.* Upstream sends none, so they would still be computed, and a migration and backfill would be needed for no gain.
- *Alternative: the projected `EventOccurrences`.* These only reach forward from the calendar day, so past seasons have none.

### `tokens` is a nested record in the settings document, optional on `PUT`

`GuildRaidSettings` gains `Tokens: GuildRaidTokensSettings` (`Mode`, `PerSeason`, `PerDay`, `FullSpendAt`, `WarnBelow`, `AllowPersonalBands`), defaulted with the spec's values. `GuildRaidTokensMode` is stored by name.

`SetGuildRaidSettingsRequest` gains `Tokens` (nullable). A null value copies `current.Tokens` into the new document, as `preferences` does for user settings. Every other field stays required, so a deployed web that predates `tokens` still saves the rest.

The maximum `fullSpendAt` in `PerDay` mode needs the season's token days. The validator reads them from the same catalog definition (`intervalDays`, 14), or uses `perSeason` when the catalog lacks it.

Token days are the interval, not the duration: attacks happen on 13 days, but tokens keep regenerating on the break day and are spent in the next season. The tokens read serves `tokenDays` per season, so the web pro-rates the live season without knowing the catalog's recurrence.

- *Alternative: a separate `PUT guild/raid/settings/tokens`.* That would be a second revision path for one document. The existing "replace the settings" contract with one optional section is simpler and matches how access is already folded in.

### Personal view in `UserSettingsData`

`UserSettingsData` gains one nested value, `GuildRaidTokens? { ColourBy, Bands? { FullSpendAt, WarnBelow } }`, with `ColourBy` stored by name. A missing key reads as thresholds with the guild's bands. The nullable `Bands` makes "both or neither" part of the shape, and a third colouring mode needs no new field. The contract exposes them as `guildRaidTokens: { colourBy, fullSpendAt, warnBelow }`. `UpdateUserSettingsRequest` gains it as an optional parameter. Null keeps the stored value, and the validator enforces both-or-neither bands and their order.

The API does not check it against `allowPersonalBands`. User settings are account-wide, while the guild's switch can change at any time, so the web decides at render time. This also keeps a player's bands if a leader switches the setting off and back on.

### One calculator, `GuildRaidTokensCalculator`, pure over hits

The endpoint loads:

- the newest 12 seasons of the guild
- `(seasonId, TacticusUserIdHash, DamageType)` counts, grouped in SQL: hit rows are not loaded
- the roster's hashes
- the guild players

The calculator is a pure function over those inputs. It builds the full table (every row, the guild row), and then access shaping filters the rows. That way the guild row is always computed over every player, and the shaping cannot change a figure. Unit tests cover the spec's worked example directly.

- *Alternative: extend the summary.* The summary is per season and filtered. Tokens spans seasons and ignores filters, and adding it there would make every summary read pay for 12 seasons.

### Hidden-page 403 lives with the read

A helper, `GuildRaidPageAccess.IsHidden(settings, role, GuildRaidPage.Tokens)`, wraps `HiddenPagesOf`. The tokens endpoint answers 403 with the issue code `guildRaidPageHidden` after the `None` check. The summary and hits reads do not call it, since every page shares them. 6c's readiness and history reads will reuse it.

### Contract

The OpenAPI artifact changes:

- `GuildRaidSeasonRef` gains `startsAt` and `endsAt` (nullable `date-time`).
- `GuildRaidSettingsResponse` and the request gain `tokens`.
- `UserSettingsResponse` and the update request gain `guildRaidTokens`.
- There is a new `GuildRaidTokensResponse`.

`artifacts/openapi` is regenerated under the en-US culture hook.

### Companion

The `tacticus-planner-apps` change `guild-performance-slice-6b` shares these contract surfaces: `GET guild/raid/tokens`, `seasons[].startsAt/endsAt`, `tokens` on the Guild Raid settings, and `guildRaidTokens` on the user settings.

## Risks / Trade-offs

- [The raid cadence differed in the past, so old seasons' dates are off] → Only the live season's dates drive colouring and "day N of M"; past dates are labels. Correcting the definition's anchor moves every date on the next read.
- [An empty cell is ambiguous: not in the guild, or in the guild but idle] → The spec states it, and the web's legend says "no hits recorded". Current members read 0 in the live season, so the page catches the case that matters while there is still time to act.
- [12 seasons of grouped counts per read] → One grouped query over at most 12 seasons × 30 players × 2 types.
- [A leader lowers `perSeason` below a player's personal bands] → The web clamps personal bands to the season's tokens at render. The API keeps them.

## Migration Plan

No DDL and no backfill. Both new settings shapes are JSON fields with defaults, so stored documents without them read the defaults.

`Guild.RaidSettings` is a value-converted JSON string, so its change needs no migration. `UserSettings.Settings`, however, is an EF-owned JSON column (`ToJson`): new properties there change the model snapshot. That needs one empty migration, `AddUserGuildRaidTokensView`, which records the snapshot and has no DDL, because startup refuses pending model changes. The API deploys before the web. Rollback is a redeploy: a stored `tokens` or `guildRaidTokens` is ignored by older code.
