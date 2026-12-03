## Context

See proposal.md for why. `guild-raid-access` stored the raid access levels as two columns on `guilds`, written by `PUT guild/raid-access` behind `GuildManagerAccess` (verified Leader or Co-Leader) with no client revision; this change moves them into the settings document below. The summary and hits reads parse `{season}` (a number or `latest`) with `GuildRaidFilterQuery.TryParseSeason`, gate on `GuildRaidAccessPolicy`, and list encounters from the catalog season config through `GuildRaidBosses`. The player labels guildmates see come from the guild player registry (assigned name, else synced name, else a masked id).

Companion: `tacticus-planner-apps` change `guild-raid-settings`. The shared contract is the four endpoints below and their OpenAPI shapes.

## Goals / Non-Goals

**Goals:**

- One read that every page can call cheaply for the first page and default filters, and one atomic write with optimistic concurrency.
- Modifiers keyed by an encounter's position in the season, so they survive catalog renames of display data and map one-to-one to what the Loops dialog and the Overview boss card show.

**Non-Goals:**

- Token and readiness settings: stored with Slice 6b, next to the pages that read them.
- Merging the raid access endpoint into the settings write: `PUT guild/raid-access` keeps its own request, but the levels are stored in the settings document and share its revision.
- Applying the default filters on the server: the summary and hits reads keep treating absent parameters as the automatic pick. The client reads the defaults and always sends an explicit filter (see apps design).

## Decisions

### One jsonb document on `guilds`

The settings are always read and written whole, so they are one nullable `raid_settings` jsonb column on `guilds` (`Guild.RaidSettings`, a Domain record), not a table of columns (review-guidelines §2a). Null means nothing is stored: the defaults, with revision 0. The defaults live once, in the Domain record; there are no database defaults.

The document holds its own `revision`, `updatedAt` and `updatedByPlayerId`, the raid access levels, and the settings. Every per-role value is a map keyed by `GuildRole` (`access`, `firstPage`, `hiddenPages`), so a new in-game role needs an enum value but no migration. The access and hidden-page maps hold Officers and Members only, because Leaders and Co-Leaders always read the whole guild and see every page; `firstPage.leaders` in the contract is stored for Leader, Co-Leader and Officer. `filterBosses` stays null for the automatic pick, apart from any list. `updatedByPlayerId` is not a foreign key: a removed player reads as nobody.

Both writes go through `GuildRaidSettingsStore`: read the document, apply the change, and `ExecuteUpdate` it only where the column still holds the document read (a jsonb equality compare-and-swap), retrying a few times when another write slipped in. The guild row's own revision is never used, so a roster sync (which saves the guild) cannot fail a settings save, and a settings save cannot fail a sync.

Alternatives considered:
- **A `guild_raid_settings` table, as first built:** nothing queries, joins or indexes the fields on their own, and a column per role group needs a migration for every new role.
- **Sharing the guild's revision:** any sync would make a settings save answer 409.
- **An owned JSON type:** cannot keep the automatic pick (null) apart from an empty list.

### One revision for the settings and the access levels

The levels are part of the document, so `PUT guild/raid-access` takes the settings `revision` like `PUT guild/raid/settings`, answers 409 `concurrency` on a mismatch, moves the revision, records the last change, and returns the new revision. A write without a revision next to one with it would let the two cards overwrite each other unseen.

### Pages and filter values are Domain enums, stored by name

`GuildRaidPage`, `GuildRaidEncounterFilter`, `GuildRaidDamageFilter` and `GuildRaidKillsFilter` live in `TacticusPlanner.Domain` and the document stores them by name (pages by their wire ids). A persistence test reads a fixed stored document back, so renaming a member without a data migration fails a test instead of resetting every guild's choices. The page enum lists all nine handout pages now, so Slice 6 needs no migration or contract change to offer them. The contract uses the summary's exact values, so the web passes a stored default straight into a summary read.

### Modifiers belong to their season

`guild_raid_modifiers` has one row per stored season (`guild_raid_season_id`, a foreign key with cascade delete), difficulty, set and encounter index, with the `text` (at most 60 characters) and the `unit_set_id` at that position when it was saved. The text goes with its season, and with the guild through it.

A position names an encounter only through the season's configuration, which a later read can replace. The read shows a text only while the unit it was saved for still holds the position, so a text never moves to another boss; a config change hides it instead.

### Modifiers keyed by position, listed from the catalog

An encounter is `(difficulty, set, encounterIndex)`, the same position the summary's enemies and the loop rows carry. The read walks the season's catalog config for its Legendary and Mythic tiers (from the stored `SeasonConfigId`), joins the stored texts, and returns ids only. The write validates each item against that same list. The read and the write share one encounter-listing helper next to `GuildRaidBosses`. Keying by `unitSetId` was rejected: the same unit can appear in more than one set.

### Who reads what

- **Settings read:** any linked member, including `None` access and pending claims. The first page and the default filters reveal nothing about hits, and a `None` member still needs to land somewhere.
- **Modifiers read:** follows the raid access gate (`None` gets 403), since modifiers are part of the raid view.
- **Writes:** reuse `GuildManagerAccess` (verified Leader or Co-Leader).
- **`updatedBy`:** resolved to the same label the players list uses, so a pending member sees no more than they already can.

### Concurrency

The settings and access writes compare the request's `revision` with the stored one inside the compare-and-swap above; a mismatch, or other writes winning every retry, answers 409 `concurrency`. The modifiers write is a merge inside one transaction: it upserts each listed encounter's row and deletes the row of one whose text is blank, leaving the rest untouched. The web saves a field on its own (the apps style guide saves settings as they change), so a replace-all would let one leader's save wipe another's edits elsewhere. On the same encounter the later save wins, which suits free-text notes.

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
- [`updatedBy` points at a player removed from the registry] → the read finds no player and the last change reads as unknown instead of failing.
- [A stored document holds an enum name the code no longer has] → reading the guild fails loudly. The persistence test that reads a fixed document guards renames.

## Migration Plan

- **Migration:** part of the PR's one migration, `AddGuildRaidPerformance` (generated with `dotnet ef migrations add`): the `raid_settings` jsonb column on `guilds` and the `guild_raid_modifiers` table. No data migration or backfill: nothing ran in production.
- **OpenAPI artifact:** regenerated under the en-US culture hook, then the companion apps change pulls it.
