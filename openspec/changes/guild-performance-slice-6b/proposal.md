## Why

Slice 6b of the Guild Performance port (apps #927, parent #925) adds the Tokens page: who spent their raid tokens and bombs each season and who left them unused, coloured against the guild's expectations. The API has the hits to count from, but not the rest: seasons carry no dates (needed for "day 9 of 13" and for pro-rating the live season), Guild Raid settings hold no tokens expectations, the user settings have nowhere to keep a player's own colour bands, and no read gives tokens per player across seasons.

## What Changes

- **Season dates.** Each entry of the summary's `seasons` gains `startsAt` and `endsAt`. They are computed from the catalog's `guild-raid-season` definition (anchor, 14-day interval, 13-day duration, `seasonNumberAtAnchor` 112), and are null when the catalog cannot place the season.
- **Tokens settings.** Guild Raid settings gain `tokens`, with these defaults:
  - `mode` `Fixed` or `PerDay`, default `Fixed`
  - `perSeason` 28
  - `perDay` 2
  - `fullSpendAt` 26
  - `warnBelow` 23
  - `allowPersonalBands` true

  They are read with the other settings. On `PUT guild/raid/settings`, `tokens` is optional: if it is left out, the stored tokens settings are kept, so the web build deployed today keeps saving without it.
- **Personal token view.** User settings gain `guildRaidTokens: { colourBy, fullSpendAt, warnBelow }`. The bands are null while the player uses the guild's. If the field is left out of an update, the stored value is kept.
- **Tokens read.** `GET guild/raid/tokens` covers the newest 12 stored seasons, oldest first. For each season it gives the dates and the effective tokens per season. It returns one row per player, and each row holds one cell per season, `{ tokens, bombs }`, or null when the player has no hit there. It also gives each player's average over final seasons and a guild average row. What it returns is shaped by the caller's raid access level. It answers 403 `guildRaidPageHidden` when the guild hides Tokens from the caller's role.
- **"Not in guild" is inferred.** No membership history is stored. A player with no hit in a season gets an empty cell (`tokens` and `bombs` null), except that current roster members read `{ tokens: 0, bombs: 0 }` in the live season.

## Capabilities

### New Capabilities

- `guild-raid-tokens`: the tokens read. It covers rows and cells, averages, live-season zeros, access shaping and the hidden-page 403.

### Modified Capabilities

- `guild-raid-performance`: seasons carry `startsAt` and `endsAt`.
- `guild-raid-settings`: the settings carry `tokens`; `PUT` accepts it optionally and validates it.
- `user-settings`: user settings carry `guildRaidTokens`.

## Impact

- **API**:
  - the new endpoint `GET guild/raid/tokens`
  - `GuildRaidSeasonRef` gains two fields
  - the settings read and write gain `tokens`
  - the user settings read and write gain `guildRaidTokens`
  - `artifacts/openapi` changes

  All of these are additive: the deployed web ignores the new fields and does not send the new request fields.
- **Data**: no DDL. `tokens` is stored in the existing `Guild.RaidSettings` JSON, and the personal view in the existing `UserSettingsData` JSON. That second one is an EF-owned JSON column, so one empty migration records the model snapshot. Token counts are computed from stored hits at read time and are not retained.
- **Catalog**: no dataset changes. The season dates read the `guild-raid-season` definition's existing `recurrence` and `config.seasonNumberAtAnchor`.
- **Companion**: the `tacticus-planner-apps` change `guild-performance-slice-6b` builds the Tokens page, the Guild Settings › Tokens category, personal bands, and Your overview's day count.
- **Base**: stacked on `guild-performance-slice-6a` (api #334), whose `bombs` and `excludedPlayers` work this change does not touch. It is rebased onto `main` after #334 merges.
