## Why

`guild-raid-members` keeps each season's hits and verifies who is who, but nothing reads the hits back: the raid status only ever answers with the caller's own. V1's Guild Performance shows a guild its hits, leaderboards, loops and a performance index, and lets the guild decide nothing about who sees what. This change gives leaders that decision and serves the hits and season aggregates through it, so the web can port Guild Performance (Slices 5 and 6) on one gated source.

## What Changes

- Each registered guild stores a raid access level for Officers and for Members: `None`, `Own`, `OwnAndAggregates` or `WholeGuild`. Defaults: Officers `WholeGuild`, Members `OwnAndAggregates`. Leaders and Co-Leaders always have `WholeGuild`.
- A caller's effective level also depends on their claim: an unconfirmed claim gets at most the guild's aggregates, without anything of its own; a rejected claim gets nothing.
- `GET guild`, register and sync responses carry the guild's levels and the caller's effective level. New `PUT guild/raid-access` lets a confirmed Leader or Co-Leader change them.
- New `GET guild/raid/seasons/{season}/hits`: the hits of a stored season in a filter, every player's for `WholeGuild`, the caller's own for `Own` and `OwnAndAggregates`, 403 otherwise. Players are identified by their random player id and label, never by a hash or a Tacticus id.
- New `GET guild/raid/seasons/{season}/summary`: totals, per-enemy figures, top hits, token counts per loop, comps and the performance index (PI), computed at read time over a filter the caller chooses: boss × rarity pairs, encounters, damage and kills. What it includes follows the effective level: a comp's figures appear only when at least three players used it, and `Own` gets the guild's average per enemy but no other guild figure.
- The PI is defined once: a player's mean, over their hits in the filter, of the hit's damage divided by the guild's average on the same enemy and rarity. The default filter is V1's live rule.
- New `GuildRaidHideReadiness` user preference, off by default, so a player can keep their raid tokens and bomb readiness from their guild once Slice 6 shows it. It is only stored here.
- **BREAKING (privacy)**: guildmates may now read another member's hits, as far as the guild's levels allow. The raid status keeps returning only the caller's own.

## Capabilities

### New Capabilities
- `guild-raid-access`: the per-role access levels, the caller's effective level, and changing them.
- `guild-raid-performance`: the hits and summary endpoints, their filter, the PI definition and the comp threshold.

### Modified Capabilities
- `guild-raid-current-status`: the current-user hit read no longer forbids every read of other members' hits, only through the raid status; reads of other members' hits go through `guild-raid-performance`.
- `guild-authority`: the reads authorized from the persisted role include the new hits and summary reads, still gated by the access level.
- `user-settings`: adds the `GuildRaidHideReadiness` preference.

## Impact

- **Data**: two columns on `guilds` (the Officer and Member levels), with one EF Core migration; no backfill, as existing guilds read the defaults. The preference is a new flag in the existing JSON settings and needs no migration.
- **API**: four new or changed operations and fields in `artifacts/openapi`; no existing field is removed.
- **Builds on** `guild-raid-members` (PR #262): the claim states, the player registry and its random ids. This change is stacked on that branch and rebased onto `main` once it merges.
- **Companion**: `tacticus-planner-apps` change `guild-raid-access`: the access card in Guild Settings, the readiness opt-out, and the privacy page. The raid tabs themselves are Slices 5 and 6.
- No infra, docs or V1 changes. V1 (`learn-guild-performance` and its season summary) is the reference for the figures.
