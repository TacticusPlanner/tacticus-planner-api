## Purpose

Serves who in the guild can attack in the Guild Raid right now: each current member's estimated raid tokens and bomb, the guild's totals and the raid comps each player has used, limited by raid access, hidden pages and each player's own opt-out.

## ADDED Requirements

### Requirement: The readiness read returns one row per current member

`GET guild/raid/readiness` SHALL answer 200 with `{ asOf, hitsObservedAt, totals, players }`. It SHALL read only stored data and SHALL NOT call the Tacticus API. Nothing it computes SHALL be stored.

| Field | Type | Meaning |
| --- | --- | --- |
| `asOf` | instant | the server time the estimates are worked out for |
| `hitsObservedAt` | instant or null | when the guild's raid hits were last read successfully; null when they never were |
| `totals` | object or null | see "Totals count only what is shared" |
| `players` | list | one row per member of the guild's current roster, as far as the caller's level allows |

Each row SHALL be `{ player, state, syncedAt, tokens, bomb, burned, compIds }`:

- `player` is the guild player reference every raid read uses.
- `state` is `Shared`, `NotShared` or `NoData`.
- `syncedAt` is when the player's data the figures start from was last synced; null when they come from the guild's hits.
- `tokens` and `bomb` are `{ current, atMost, max, nextAt, regenSeconds }`: whole numbers, the instant the next one arrives (null when full, and while `atMost` is above `current`), and the regeneration time of one. `atMost` equals `current` unless the count is only known to a range (see "Without a sync, the guild's hits tell the tokens and the bomb").
- `burned` is described in "Burned tokens count what a full bucket missed".
- `compIds` is described in "Rows list the raid comps a player has used".

`tokens`, `bomb` and `burned` SHALL be null unless `state` is `Shared`, with the one exception for the caller's own row below. Rows SHALL be ordered by label, then by `playerId`. Former members SHALL have no row.

#### Scenario: Read without upstream calls

- **GIVEN** a registered guild with 24 current members and 3 former players with stored hits
- **WHEN** a `WholeGuild` caller reads readiness
- **THEN** `players` has 24 rows and no request is made to the Tacticus API

### Requirement: A row's state says why figures are missing

The first matching rule SHALL decide a member's `state`:

1. `NotShared` when the member has a verified claim by a Planner profile whose preferences contain `GuildRaidHideReadiness`.
2. `Shared` when the member has a usable sync, or when `hitsObservedAt` is not null.
3. `NoData` otherwise.

A sync is usable when the member's claim is verified, the profile's data was synced with the API key it holds now and at most 14 days before `asOf`, and it has Guild Raid tokens whose buckets both have a positive regeneration time. An unverified claim does not prove whose data the profile holds, so its data SHALL NOT be used.

The caller's own row SHALL carry the same figures as if it were `Shared` even when its `state` is `NotShared`. No other response SHALL carry them.

#### Scenario: Guildmate without a Planner account

- **GIVEN** a current member no Planner profile is linked to, in a guild whose hits were read
- **WHEN** a Leader reads readiness
- **THEN** that row has `state` `Shared`, a null `syncedAt`, and the `tokens` and `bomb` the guild's hits tell

#### Scenario: Hits never read

- **GIVEN** the same member in a guild whose hits were never read
- **WHEN** a Leader reads readiness
- **THEN** that row has `state` `NoData` with null `tokens` and `bomb`

#### Scenario: Opted out

- **GIVEN** a verified member who turned readiness sharing off
- **WHEN** a Leader reads readiness
- **THEN** that row has `state` `NotShared`, with `syncedAt`, `tokens` and `bomb` null

#### Scenario: Opted-out caller reads their own row

- **GIVEN** the same member
- **WHEN** they read readiness themselves
- **THEN** their own row has `state` `NotShared` and carries their `tokens` and `bomb`

#### Scenario: Pending claim or old sync

- **GIVEN** a member whose claim waits for confirmation and whose profile has synced data, and a verified member who last synced 15 days ago
- **WHEN** a Leader reads readiness
- **THEN** both rows have a null `syncedAt`, and their figures come from the guild's hits

### Requirement: Tokens and bombs are estimated from the last sync and the stored hits

A bucket SHALL be worked out by replaying what happened between the player's sync and `asOf`:

1. Start at `syncedAt` with the synced `current` and `max`. Below `max`, the next one arrives at `syncedAt` + `nextTokenInSeconds`.
2. When one arrives, add 1. Still below `max`, the next arrives `regenDelayInSeconds` later; at `max`, none is on its way.
3. For each stored hit of that player that started after `syncedAt`, in start order, subtract 1, never going below 0. If the bucket was at `max`, the next one arrives `regenDelayInSeconds` after the hit started. An arrival at the same instant as a hit counts first.

Battle hits SHALL spend raid tokens and bomb hits SHALL spend bombs. A hit without a start time SHALL use its completion time. Hits of every stored season SHALL count.

Assumptions:

- A battle hit spends one raid token when it starts, a killing blow included. A bomb hit spends one bomb and no token.
- Tokens and bombs regenerate one at a time at the synced interval, only while below the maximum, and through the break between seasons.
- Nothing else changes them. Tokens cannot be bought.
- A hit made after `hitsObservedAt` is not known, so an estimate can be too high until the next refresh.

#### Scenario: Worked example

- **GIVEN** a player synced at 08:00 with 1 of 3 raid tokens, `nextTokenInSeconds` 7,200 and `regenDelayInSeconds` 43,200, and one battle hit that started at 13:00
- **WHEN** readiness is read at 23:00 the same day
- **THEN** a token arrives at 10:00 (2 of 3, next at 22:00), the hit spends one at 13:00 (1 of 3, next still at 22:00), and a token arrives at 22:00 (2 of 3)
- **AND** `tokens` is `{ current: 2, max: 3, regenSeconds: 43200 }` with `nextAt` 10:00 the next day

#### Scenario: A hit from a full bucket starts regeneration

- **GIVEN** a player synced at 08:00 with 3 of 3 raid tokens and the same interval, and one battle hit that started at 09:00
- **WHEN** readiness is read at 20:00 and again at 23:00
- **THEN** the first read has `current` 2 with `nextAt` 21:00, and the second has `current` 3 with `nextAt` null

#### Scenario: A bomb hit spends no token

- **GIVEN** a player synced with 3 of 3 raid tokens and 1 of 1 bombs, and one bomb hit after the sync
- **WHEN** readiness is read right after the hit
- **THEN** `tokens.current` is 3 and `bomb.current` is 0

#### Scenario: Hits before the sync are already counted

- **GIVEN** a player whose only stored hits started before `syncedAt`
- **WHEN** readiness is read
- **THEN** no hit is subtracted

### Requirement: Without a sync, the guild's hits tell the tokens and the bomb

A row without a usable sync SHALL get its figures from the guild's stored hits, with the game's maximums and times: 3 tokens, one every 43,200 seconds, and 1 bomb, back after 64,800.

**Tokens.** The player's battle hits SHALL be replayed from the moment the hits hold everything they did, once from 0 tokens and once from 3. Both regenerate continuously up to 3, and each hit takes 1 from both, the lower one never going below 0. `current` is the lower result and `atMost` the higher, in whole tokens. When they are equal and below 3, `nextAt` is when the lower one gains its next token.

The replay SHALL start at the later of the guild's first stored hit and when the member came on the roster, or at the member's own first stored hit if that is earlier. Only the newest stored season and the one numbered right before it SHALL count, so that no season is missing in between.

**Bomb.** When the player's last stored bomb hit started less than 18 hours before `asOf`, `current` is 0 and `nextAt` is 18 hours after that start. Otherwise `current` is 1 and `nextAt` is null. `atMost` equals `current`.

A player who opted out SHALL keep both hidden from everyone else.

Assumptions:

- A player holds at most 3 raid tokens and 1 bomb.
- Hits a player made in another guild before joining are not known. Their tokens then start as the range 0 to 3, and their bomb can read as ready up to 18 hours too early.
- A player who left, played elsewhere and came back within the two seasons can read as holding too many until their tokens are full once.

#### Scenario: The hits settle the count

- **GIVEN** a member without a sync, on the roster for five days, whose only battle hits started 30 and 5 hours before the read
- **WHEN** a Leader reads readiness
- **THEN** `tokens` has `current` 2, `atMost` 2 and `nextAt` 7 hours after the read

#### Scenario: Just joined

- **GIVEN** a member who came on the roster an hour before the read and has no stored hit
- **WHEN** a Leader reads readiness
- **THEN** `tokens` has `current` 0, `atMost` 3 and a null `nextAt`

#### Scenario: A bomb used by a guildmate without an account

- **GIVEN** a member no Planner profile is linked to, whose last bomb hit started 5 hours before the read
- **WHEN** a Leader reads readiness
- **THEN** that row has `bomb` with `current` 0 and `nextAt` 13 hours after the read

#### Scenario: No bomb hit in the last 18 hours

- **GIVEN** the same member, whose last bomb hit started 19 hours before the read
- **WHEN** a Leader reads readiness
- **THEN** `bomb.current` is 1 and `nextAt` is null

#### Scenario: Opted out stays hidden

- **GIVEN** a verified member who turned readiness sharing off and made a bomb hit an hour ago
- **WHEN** a Leader reads readiness
- **THEN** that row's `bomb` is null and it counts in neither `bombPlayers` nor `bombsReady`

### Requirement: Burned tokens count what a full bucket missed

A row's `burned` SHALL be `{ least, most }`: the time the player spent at 3 raid tokens in the guild's newest stored season, divided by 12 hours, as a fraction. The time SHALL run from the season's start to its end in the catalog's calendar, or to `asOf` while it runs, so the break between seasons does not count.

It SHALL come from the guild's stored hits, also for a player with a usable sync, by the two replays of "Without a sync, the guild's hits tell the tokens and the bomb": the one from 0 tokens gives `least`, the one from 3 `most`. `burned` SHALL be null when the calendar cannot place the season, when the guild's hits don't tell, or when the player came after the season's end.

#### Scenario: Idle at the maximum

- **GIVEN** a season that started 48 hours ago, and a player who had 3 tokens then and made no hit since
- **WHEN** a Leader reads readiness
- **THEN** `burned` is `{ least: 4, most: 4 }`

#### Scenario: A player who opted out

- **GIVEN** the same player with sharing turned off
- **WHEN** a Leader reads readiness
- **THEN** their `burned` is null and `totals.burned` does not count them

### Requirement: Totals count only what is shared

`totals` SHALL be `{ members, sharedPlayers, notSharedPlayers, noDataPlayers, tokensHeld, tokensHeldAtMost, tokenSlots, tokenSlotsShared, tokenSlotsNotShared, tokenSlotsNoData, bombPlayers, bombsReady, cappedPlayers, bombsAssumed, bombDamage, burned, activeNow }`:

- `members` is the number of current members, and equals `sharedPlayers` + `notSharedPlayers` + `noDataPlayers`.
- `tokensHeld` is the sum of `tokens.current` over `Shared` rows, `tokensHeldAtMost` the sum of `tokens.atMost`, and `tokenSlotsShared` the sum of their `tokens.max`.
- `tokenSlotsNotShared` and `tokenSlotsNoData` are 3 per player in that state. 3 is the game's raid token maximum; a player's real one is not known.
- `tokenSlots` is the sum of the three slot counts.
- `bombPlayers` is the number of `Shared` rows with a `bomb`, and `bombsReady` the number of those with at least one.
- `cappedPlayers` is the number of `Shared` rows whose `tokens.current` is the maximum.
- `bombsAssumed` is how many of `bombsReady` belong to players without a usable sync or a bomb hit in the guild's two newest stored seasons.
- `bombDamage` is `{ lowest, highest }` over the bomb hits of the guild's two newest stored seasons. `lowest` SHALL ignore killing bombs, as the target's HP cuts them short. It SHALL be null with fewer than 10 bomb hits that left the target alive.
- `burned` is `{ season, least, most }`: the sums over the `Shared` rows with a `burned`, and the season they are for. It SHALL be null without any such row.
- `activeNow` is `{ from, to, players, bombsReady }` for the UTC hour that holds `asOf`: `players` are those counted in `bombPlayers` who started a hit in that hour of the day on at least 2 days of the two newest stored seasons, and `bombsReady` those of them who hold a bomb.

Totals SHALL be computed over every member, whatever the caller's level, and SHALL be the same for every caller, so an opted-out caller does not count in them either.

#### Scenario: Worked example

- **GIVEN** 24 members: 21 `Shared` with a maximum of 3 who hold 41 tokens together, 1 `NotShared` and 2 `NoData`
- **WHEN** a Leader reads readiness
- **THEN** `tokensHeld` is 41, `tokenSlotsShared` 63, `tokenSlotsNotShared` 3, `tokenSlotsNoData` 6 and `tokenSlots` 72

#### Scenario: Bomb damage

- **GIVEN** a guild whose two newest seasons hold ten bomb hits of 1,000, 1,100 and so on up to 1,900 that left the target alive, and one of 5 that killed it
- **WHEN** a Leader reads readiness
- **THEN** `bombDamage` is `{ lowest: 1000, highest: 1900 }`

#### Scenario: Usually active players

- **GIVEN** a read at 11:25 UTC, a player who made hits at 11:05 and 11:50 on two different days, and one who made two hits after 11:00 on a single day, both holding a bomb
- **WHEN** a Leader reads readiness
- **THEN** `activeNow` runs from 11:00 to 12:00 with `players` 1 and `bombsReady` 1

### Requirement: Rows list the raid comps a player has used

`compIds` SHALL list the ids of the served `guild-raid-meta` comps the player fielded in a battle hit of the guild's two newest stored seasons, in the catalog's order. A hit fields at most one comp:

- A comp is a candidate when the hit's heroes include its `signatureUnitId`.
- Among candidates, the one with the most of its own heroes in the hit wins, counting its signature and `coreCharacterIds` once each. A tie goes to the earlier one in the catalog.

A hit without a candidate SHALL add nothing. `compIds` comes from hits the guild already stores, not from anyone's roster, so it SHALL be filled whatever the row's `state`.

#### Scenario: A comp whose core belongs to another comp's signature

- **GIVEN** the comps Neuro (signature and core `tyranNeurothrope`) and Z'Kar (signature `thousDaemonPrince`, core `tyranNeurothrope`)
- **WHEN** a player's only hit has both `thousDaemonPrince` and `tyranNeurothrope`
- **THEN** Z'Kar has two of its heroes in the hit and Neuro one, so `compIds` holds only Z'Kar

#### Scenario: No known comp

- **GIVEN** a player whose hits hold no comp's signature hero
- **WHEN** readiness is read
- **THEN** their `compIds` is empty

### Requirement: The readiness read follows the effective level

The response SHALL follow the caller's effective level (see `guild-raid-access`):

| Level | `players` | `totals` |
| --- | --- | --- |
| `WholeGuild` | every row | present |
| `OwnAndAggregates` | the caller's own row | present |
| `GuildAggregates` | empty | present |
| `Own` | the caller's own row | null |
| `None` | answers 403 `guildRaidAccessDenied` | |

#### Scenario: Member with the default levels

- **WHEN** a verified Member reads readiness
- **THEN** `players` holds only their own row and `totals` covers the whole guild

#### Scenario: Own hits only

- **GIVEN** an Officer whose level is `Own`
- **WHEN** they read readiness
- **THEN** `players` holds only their own row and `totals` is null

### Requirement: The readiness read honours a hidden Overview

The guild Overview shows the roster, and Your overview, which no setting hides, shows the caller's own row and the totals. The read SHALL therefore stay open whatever `hiddenPages` holds. While `hiddenPages` hides `overview` from the caller's role, a `WholeGuild` caller SHALL get the `OwnAndAggregates` response: their own row and the totals. Leaders and Co-Leaders see every page. Checks run in the order of the tokens read: 404 for an unprovisioned profile, 409 `guildNotLinked`, then 403 `guildRaidAccessDenied`.

#### Scenario: Overview hidden

- **GIVEN** a guild whose Members have `WholeGuild` and whose `hiddenPages.members` holds `overview`
- **WHEN** a verified Member reads readiness
- **THEN** `players` holds only their own row and `totals` covers the whole guild

#### Scenario: Overview shown

- **GIVEN** the same guild with `overview` shown to Members
- **WHEN** a verified Member reads readiness
- **THEN** `players` holds every current member's row
