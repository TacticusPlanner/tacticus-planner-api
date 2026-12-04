## Why

The Guild Raid pages need guild-wide defaults that only leaders should set: which page people land on and which filters a page opens with. Today the API stores only the raid access levels. This is change #5 of the Guild Performance V2 handout ("Guild Raid settings read and write"). It comes before Slice 6 because Overview and the default landing page read these values.

## What Changes

- New per-guild **Guild Raid settings**: the first page per role group (Leaders, Co-Leaders and Officers; Members) and the default filters (bosses Automatic or a boss × rarity pick, Encounters, Damage, Kills). Each comes with a revision, the time of the last change, and the guild player who made it.
- `GET guild/raid/settings` returns the guild's effective settings (stored, or the defaults when none are stored) to any linked member of a registered guild.
- `PUT guild/raid/settings` replaces them, for a confirmed Leader or Co-Leader only. It carries the revision it read and answers 409 `concurrency` when another change came first.
- The settings, raid access levels included, are one `raid_settings` jsonb document on `guilds`, with per-role maps and its own revision; `PUT guild/raid-access` now takes that revision too. One migration adds the column.
- The summary's **automatic boss pick becomes the loop**: the main bosses of the season's five highest sets (highest rarity first, then highest set), from the season's catalog configuration, else from the sets with hits. Today that is Mythic 3 to Legendary 4; a season with Mythic 4 or 5 moves it up. It replaces "every boss at the two highest rarities with a main-boss hit", which also took Legendary 1 to 3, the sets fought only on the first pass.
- The summary keys an **enemy by its position** (difficulty, set, encounter index) instead of its unit set. A set whose two primes are the same unit (Silent King's two Menhirs) now has two enemies instead of one that pooled both sides. `comps` and each player's per-enemy figures carry `set` and `encounterIndex` too.
- The summary's and hits' **Encounters default becomes `All`** (the boss and its primes), and so does a guild's default filter until a leader changes it. Primes count unless a caller asks for Boss or Primes alone.
- The summary and hits reads take `latest` as the **newest season with a hit**, else the newest stored season, so a season that has only just started does not open empty.
- Guild Raid settings gain **hidden pages**: per role group (Officers, Members), the Guild Raid pages it does not see. Leaders and Co-Leaders see every page and everyone sees Your overview; the guild Overview is hidden from Members by default. A migration adds the two `text[]` columns.
- Guild Raid settings gain **privacy**: how many players must have used a team on an encounter before it shows on others' top hits and in the team breakdown (1 to 10, default 3, which was fixed before), and whether callers below Whole guild see the names on others' top hits (default off). The summary reads them per guild; a migration adds the two columns.
- Boss and prime modifiers are out of scope here. They were built and then removed before release: they bundled two things, modifiers for the performance graphs and the guild's notes or raid plan, and nothing used them yet. They may come back, split, with Slice 6.
- **No feature flag:** Guild Raid performance is not released until it is ready, so the API and the companion apps PR deploy together instead. The claim checks on guild delete and key replacement need the apps confirm UI, which ships in the same release.
- The guild testing switches (skip the leader check, switch roles) are allowed outside Production and on by default in Development and Staging. A role reset after an API restart syncs the roster to restore the game role.
- Out of scope here: the token and readiness settings, which ship with the Tokens and Readiness pages in Slice 6 (6b). Raid access levels keep their own `PUT guild/raid-access` from `guild-raid-access`.

## Capabilities

### New Capabilities

- `guild-raid-settings`: the guild-wide Guild Raid defaults: who reads them, who writes them, their shape, validation and concurrency.

### Modified Capabilities

- `guild-raid-performance` (added by `guild-raid-access`, which archives first): the automatic boss pick, what an enemy is, and the position fields on `comps` and on each player's enemies.

## Impact

- **Domain and persistence**: the `GuildRaidSettings` document on `Guild` and one migration, generated with `dotnet ef migrations add`.
- **API**: two endpoints in `Features/Guilds`. They reuse `GuildManagerAccess` for the leader gate. The OpenAPI artifact gains them.
- **Companion**: `tacticus-planner-apps` change `guild-raid-settings` adds the Raid defaults card to Guild Settings, next to the raid access card from its `guild-raid-access` change. It also makes `/guild/raid` open the role's first page, and applies the default filters.
- Stacked on `feat/guild-raid-access`. Nothing here calls the Tacticus API.
