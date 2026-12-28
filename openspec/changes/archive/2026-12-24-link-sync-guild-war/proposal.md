## Why

Players on PC with Tacticus Planner Link have the live Guild War in the game's progress file: their tokens, the units they used and every enemy slot they cleared. Guild War Offense makes them log all of it by hand. This change lets a Link sync carry the war, so Offense fills itself in ("Auto mode"), and the synced war reaches every device of the account.

Companion change: `link-sync-guild-war` in `tacticus-planner-apps` (parser, Auto/Manual switch, war map). This API half applies first.

## What Changes

- `POST link/sync` accepts a `guildWar` section: the game's war id (`liveEventId`), the season the web app resolved, the war window, the battlefield level, tokens left, the units used, and the enemy slots the player cleared (zone, cell, half, slot, the enemy lineup and board, and the player's lineup when the file still has the battle). Unit ids, ranks and numbers only: no player ids or names.
- The sync finds the war by the game's war id; else it adopts the current war when it started inside the war window and has no game id; else it ends the current war and starts the file's war.
- The war keeps the synced tokens used, units used and sync time. Responses gain `sync`, `tokensUsed` becomes the larger of the attacks and the synced count, and `deployedUnitIds` adds the synced units.
- Each cleared slot becomes (or updates) one won attack keyed by its cell, half and slot, marked `source: "link"`. A won attack logged by hand on the same zone and slot is adopted instead of duplicated. Notes stay the player's.
- Manual writes keep today's rules.

## Capabilities

### Modified Capabilities

- `link-sync`: a `guildWar` section.
- `guild-war-offense`: synced wars and attacks.

## Impact

- One migration, `AddGuildWarLinkSync`: on `guild_wars` the game war id (unique per profile), synced tokens, synced units, war end and sync time; on `guild_war_attacks` a source key (unique per war).
- Additive for clients: new optional request section, new response fields.
