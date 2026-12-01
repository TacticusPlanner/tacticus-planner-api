## Context

See proposal.md for why. The raid access levels from `guild-raid-access` are two columns on `guilds`, written by `PUT guild/raid-access` behind `GuildManagerAccess` (verified Leader or Co-Leader, 409 `concurrency` through the guild's revision). The summary and hits reads parse `{season}` (a number or `latest`) with `GuildRaidFilterQuery.TryParseSeason`, gate on `GuildRaidAccessPolicy`, and list encounters from the catalog season config through `GuildRaidBosses`. The player labels guildmates see come from the guild player registry (assigned name, else synced name, else a masked id).

Companion: `tacticus-planner-apps` change `guild-raid-settings`. The shared contract is the four endpoints below and their OpenAPI shapes.

## Goals / Non-Goals

**Goals:**

- One read that every page can call cheaply for the first page and default filters, and one atomic write with optimistic concurrency.
- Modifiers keyed by an encounter's position in the season, so they survive catalog renames of display data and map one-to-one to what the Loops dialog and the Overview boss card show.

**Non-Goals:**

- Token and readiness settings: stored with Slice 6b, next to the pages that read them.
- Folding the raid access levels into these settings: they stay in `guild-raid-access`, which is in flight with its own spec and endpoint.
- Applying the default filters on the server: the summary and hits reads keep treating absent parameters as the automatic pick. The client reads the defaults and always sends an explicit filter (see apps design).

## Decisions

### Own tables, not more columns on `guilds`

`guild_raid_settings` has one row per guild: `guild_id` is the PK and an FK with cascade delete. It holds `revision` (the concurrency token), `first_page_leaders` and `first_page_members` (strings, max 32), `filter_bosses` (jsonb list of `{ bossId, difficulty }`, or null for automatic), `filter_encounters`, `filter_damage`, `filter_kills` (strings), `updated_at`, and `updated_by_player_id`. That last one is an FK to `guild_players` with set-null on delete.

`guild_raid_modifiers` has one row per guild, season number, difficulty, set and encounter index. The key is unique, the `text` is at most 60 characters, and `guild_id` cascades.

Alternatives considered:
- **Columns on `guilds`:** would put the settings' revision on the guild, so a roster sync would conflict with a settings save. A separate revision keeps them apart.
- **One jsonb document for everything:** would make the modifiers hard to key and validate.

A missing settings row means the defaults, with revision 0. The first save inserts the row; a save that loses the insert race answers 409 `concurrency`, like a stale revision. No backfill is needed.

### Pages and filter values are enums stored as strings

The page enum lists all nine handout pages now, so Slice 6 needs no migration or contract change to offer them. Those summary types live in the API project, so the domain entity stores plain strings. The endpoints map them to and from the summary's existing `GuildRaidEncounterFilter`, `GuildRaidDamageFilter`, `GuildRaidKillsFilter` and `GuildRaidBossPick`. The contract therefore uses the summary's exact values, and the web passes a stored default straight into a summary read.

### Modifiers keyed by position, listed from the catalog

An encounter is `(difficulty, set, encounterIndex)`, the same position the summary's enemies and the loop rows carry. The read walks the season's catalog config for its Legendary and Mythic tiers (from the stored `SeasonConfigId`), joins the stored texts, and returns ids only. The write validates each item against that same list. The read and the write share one encounter-listing helper next to `GuildRaidBosses`. Keying by `unitSetId` was rejected: the same unit can appear in more than one set.

### Who reads what

- **Settings read:** any linked member, including `None` access and pending claims. The first page and the default filters reveal nothing about hits, and a `None` member still needs to land somewhere.
- **Modifiers read:** follows the raid access gate (`None` gets 403), since modifiers are part of the raid view.
- **Writes:** reuse `GuildManagerAccess` (verified Leader or Co-Leader).
- **`updatedBy`:** resolved to the same label the players list uses, so a pending member sees no more than they already can.

### Concurrency

The settings write compares the request's `revision` with the stored one before changing anything, then saves. EF's concurrency token catches the race in between. Both cases answer 409 `concurrency` through `GuildManagerAccess.TrySaveAsync`. The modifiers write is a merge inside one transaction: it upserts each listed encounter's row and deletes the row of one whose text is blank, leaving the rest untouched. The web saves a field on its own (the apps style guide saves settings as they change), so a replace-all would let one leader's save wipe another's edits elsewhere. On the same encounter the later save wins, which suits free-text notes.

### The automatic pick is the loop

A Guild Raid season fights every set once, then repeats only its highest sets: the loop. The automatic pick is the main bosses of the five highest sets, ordered by difficulty then set, both descending. It is read from the season's catalog configuration, so it is known before the first hit and a season with Mythic 4 or 5 moves it on its own. Without a catalog configuration it falls back to the sets that have hits. Five is a constant (`GuildRaidBosses.LoopSets`), not a setting. The old rule (every boss at the two highest rarities with a main-boss hit) took Legendary 1 to 3, which are fought only once.

Alternatives considered:
- **Derive the loop from the hits (the sets fought more than once):** empty or wrong early in a season, and it moves while loop 2 is in progress.
- **Make the count a guild setting:** a custom default pick already covers a guild that wants something else.

### An enemy is a position

The summary groups hits by `(difficulty, set, encounterIndex)`, the same position the hits, the loop rows and the modifiers carry, and takes `unitSetId` from the hits. Grouping by `(unitSetId, difficulty)` pooled two slots that share a unit (Silent King's left and right Menhir) and the same unit in two sets of one rarity. The PI averages, `enemies`, `comps` and each player's `enemies` all use the position. `comps` and the player rows gain `set` and `encounterIndex` (additive), so the web can match them to `enemies` and to hits.

## Risks / Trade-offs

- [A web build that still keys enemies by unit set] → it reads the new shape, since the fields are additive, but pools same-unit slots again. The companion apps change switches its key in the same release.
- [A boss pair saved as a default does not exist in a later season] → it matches nothing there. The client shows that season's automatic pick and flags the stale default in the settings.
- [A catalog season config disappears] → the modifiers read lists no encounters, and the rows stay until the guild is deleted. This is rare and harmless.
- [`updatedBy` points at a player removed from the registry] → set-null makes the last change read as unknown instead of failing.

## Migration Plan

- **Migration:** one migration, generated with `dotnet ef migrations add AddGuildRaidSettings`, creates both tables, their keys, the unique index and the FKs. It needs no data migration or backfill. Rolling back means reverting the migration, which only drops the two new tables.
- **OpenAPI artifact:** regenerated under the en-US culture hook, then the companion apps change pulls it.
