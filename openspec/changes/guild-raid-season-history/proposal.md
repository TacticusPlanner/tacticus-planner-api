## Why

The Guild Raid pages read only the seasons a guild stored while it was registered, and they keep every hit of every season forever. A newly registered guild has no history, so Tokens shows one column and Performance has nothing to compare against. A long-registered guild keeps growing by about 1,200 hits and 7,000 unit rows per season. Tacticus serves past seasons by number (`GET /api/v1/guildRaid/{season}`) and lists the ones it serves (`guildRaidSeasons` on `GET /api/v1/guild`). Keeping the two newest seasons in full, and every older season as a per-player, per-enemy summary, gives history that is complete for Tokens, Performance and per-boss averages, at a fraction of the storage. Slice 6b (Tokens) ships with it.

## What Changes

- **Two seasons in full, older ones as summaries.** The guild's two newest stored seasons keep their hits: the live season and the one that ended before it, or the two last ended seasons during a break. Once a third season is stored, the oldest full season is replaced, if it is final, by **summary rows**. There is one row per player, enemy position (difficulty, set, encounter index, unit set), damage type and kill flag, holding the hit count, damage sum and top hit. The hits and their units are then deleted. Summaries are kept until the guild's registration is deleted.
- **Past seasons load as summaries on demand.** `POST guild/raid/seasons/{season}/load` reads a past season from Tacticus once, stores only its summary, and returns the season. The web calls it when a past season is picked in the season picker. `POST guild/raid/seasons/load-history` loads every missing season of Tokens's 12-season window in one request, newest first, and answers once with what it loaded, what Tacticus no longer serves, and where a failed read stopped it.
- **The seasons list shows what can be opened.** The summary's `seasons` entries gain `detail`: `Full`, `Summary` or `NotLoaded`. `NotLoaded` entries are past seasons Tacticus serves that the guild hasn't loaded. The list comes from the recorded `guildRaidSeasons`, or from the season calendar's window when that list is empty. It stops at a floor set when Tacticus answers 404 three times or returns no entries.
- **Summary seasons read from summaries.** For a `Summary` season, the summary endpoint computes the same totals, overall figures, enemies and player figures (hits, bombs, damage, average, max, PI, per-enemy figures) as it would from the hits, under every filter. Its `topHits` are each player's highest hit on the enemy (or overall), one entry per player, with that hit's team. Summary rows are split by team and keep the best hit's units, so `comps` come out as from the hits; a season's loops are kept as computed when it is summarised or loaded. The hits endpoint answers 409 `guildRaidSeasonSummarized`. The tokens read counts summary rows.
- **The served seasons are recorded** on every roster save.
- **BREAKING (spec):**
  - `guild-raid-performance`'s "Aggregates are not retained" is replaced. Hit-level aggregates are still computed at read time, but older seasons are kept only as summaries.
  - Seasons beyond the two newest lose their hits on the next refresh after deploy. "View full season" (next change) fetches them again from Tacticus while it still serves them.

## Capabilities

### New Capabilities

- `guild-raid-season-history`: which seasons are kept in full or as summaries, the summary rows, loading a past season, the `NotLoaded` listing and the floor.

### Modified Capabilities

- `guild-raid-performance`:
  - seasons carry `detail` and include `NotLoaded` ones
  - aggregates of older seasons are retained as summaries
  - the summary of a `Summary` season and its unavailable sections
  - the hits read refuses a `Summary` season
- `guild-raid-current-status`: a refresh may also summarise one season; past seasons are read only through the load endpoint.
- `guild-member-verification`: a roster save records the seasons Tacticus serves.

## Impact

- **API:**
  - a new endpoint, `POST guild/raid/seasons/{season}/load`
  - `GuildRaidSeasonRef.detail` (additive)
  - `NotLoaded` entries in `seasons`
  - the 409 on hits
  - `artifacts/openapi` changes

  The deployed web ignores `detail`, but would show `NotLoaded` seasons as empty. So the companion web change ships with it.
- **Data:**
  - one migration: a new `guild_raid_season_summaries` table, `guild_raid_seasons.detail`, `guilds.raid_seasons_served` (an `integer[]`), and `guild_raid_sync_states.history_floor`
  - existing hits beyond each guild's two newest seasons are summarised and deleted, one season per refresh, after deploy
- **Upstream load:** one `guildRaid/{season}` request per loaded season, once per guild. Both load endpoints are rate-limited like the other Tacticus-calling endpoints; Tokens makes one load-history request per visit, however many seasons it loads.
- **Companion:** the `tacticus-planner-apps` change `guild-raid-season-history`:
  - loading seasons that aren't loaded yet (on Tokens and in the season picker)
  - the `Summary` badge
  - "Detail isn't kept for this season" in place of the hit list, comps, top-hit lineups and Loops
- **Follow-up:** `guild-raid-full-season-view` adds "View full season": a past season fetched from Tacticus, computed on the fly and not stored.
- **Base:** stacked on `guild-performance-slice-6b` (api #336), and ships with it.
