# guild-raid-performance Specification

## Purpose
Serves a guild's stored raid hits and the season aggregates the web's Guild Performance tabs need, computed in the API and limited by the caller's raid access level.

## Requirements

### Requirement: Seasons are read from what the guild stored

`{season}` in the endpoints below SHALL be a season number stored for the caller's guild, live or final, or `latest` (see "The newest stored season can be read as `latest`"). An unknown season SHALL answer 404 `guildRaidSeasonNotFound`. Both endpoints SHALL answer 404 for an unprovisioned profile and 409 `guildNotLinked` without a linked registered guild. They SHALL read only stored data and SHALL NOT call the Tacticus API. The summary response SHALL list `seasons`, every stored season of the guild as `{ season, final }`, newest first, at every level other than `None`, including a newer season without hits.

#### Scenario: Season the guild never stored

- **WHEN** a verified Member requests season 90, which the guild has no hits for
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: No upstream call

- **WHEN** any caller reads hits or the summary
- **THEN** no request is made to the Tacticus API

### Requirement: Players are identified by their guild player id

Wherever a response names a player, it SHALL use `player`: `{ playerId, label, isCaller, isFormer }`. `playerId` SHALL be the random id of the guild's player record. `label` SHALL be the leader-assigned name, else the linked player name while the player is a current member, else the masked Tacticus id, else null. `isFormer` SHALL be true for a player no longer on the roster. A response SHALL NOT contain a user id hash, a full Tacticus user id, a profile id or a display name of an account.

#### Scenario: Former member keeps a stable label

- **GIVEN** a player a leader named "Kraken" who has since left the guild
- **WHEN** a `WholeGuild` caller reads that season's hits
- **THEN** their hits carry the same `playerId`, `label` "Kraken" and `isFormer` true

#### Scenario: Nothing identifying in the body

- **WHEN** any caller reads hits or the summary
- **THEN** the body contains no hash, full Tacticus user id or profile id

### Requirement: Hits follow the effective level

`GET guild/raid/seasons/{season}/hits` SHALL accept the summary's filter, with the same defaults and validation, and SHALL echo the applied `filter`. It SHALL return `hits` in the filter, in completion order:

- `WholeGuild`: every such hit of the season;
- `Own` and `OwnAndAggregates`: only such hits of the caller's own Tacticus user id;
- `GuildAggregates` and `None`: 403 `guildRaidAccessDenied`.

Each hit SHALL carry `player`, `tier`, `set`, `encounterIndex`, `encounterType`, `unitSetId`, `progressionIndex` (nullable), `difficulty`, `damageDealt`, `damageType`, `remainingHp`, `maximumHp`, `startedAt` (nullable), `completedAt`, and `units`: each `{ unitId, kind, position, power }`. Values are stable ids and numbers; display names and icons are the client's.

#### Scenario: Officer with the defaults

- **GIVEN** a verified Officer of a guild with the default levels
- **WHEN** they read the hits of a stored season
- **THEN** they receive every hit of that season

#### Scenario: Member with the defaults

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read the hits of a stored season
- **THEN** they receive only their own hits, each with `player.isCaller` true

#### Scenario: Waiting for confirmation

- **GIVEN** a Member with a pending claim
- **WHEN** they read hits
- **THEN** the response is 403 `guildRaidAccessDenied`

### Requirement: The summary is computed over a filter

`GET guild/raid/seasons/{season}/summary` SHALL accept a filter as query parameters:

- `bosses`: boss × rarity pairs to include, one per value, as `<bossId>:<difficulty>`; a pair covers that boss's encounters (the boss and its two primes) at that rarity. Default ("automatic"): the loop, meaning the main bosses of the season's five highest sets, ordered by difficulty then set, both descending. The sets SHALL come from the season's catalog configuration, else from the sets with a hit in the season;
- `encounters`: `Boss`, `Primes` or `All`; default `All` (the boss and its primes);
- `damage`: `Battle`, `Bomb` or `All`; default `Battle`;
- `kills`: `Include` or `Exclude`; default `Exclude`. A kill is a hit that leaves the encounter at 0 HP.

A hit's boss SHALL be the main-boss unit set of its tier and set in the season's catalog configuration, else the `unitSetId` of a main-boss hit on the same difficulty and set in the season. A hit whose boss cannot be found SHALL match no pair. Enum values are read case-insensitively and returned in PascalCase, like every enum (see `openapi-contract`). An unknown value or a malformed pair SHALL answer 400; a well-formed pair the season never fought SHALL match nothing. The response SHALL echo the applied `filter`, with the defaults resolved: `bosses` as the pairs used, sorted by difficulty and boss id, and `automatic` true when no pair was sent.

At every level other than `None`, the summary SHALL list `availableBosses`: every boss × rarity pair with a hit in the season, whatever the filter, each `{ bossId, difficulty }`, sorted by difficulty and boss id.

#### Scenario: The automatic pick is the loop

- **GIVEN** a season whose catalog configuration has Legendary sets 1 to 5 and Mythic sets 1 to 3
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the main bosses of Mythic 3, 2 and 1 and Legendary 5 and 4, `automatic` is true, and the rest is `All`, `Battle` and `Exclude`

#### Scenario: A higher Mythic set moves the loop

- **GIVEN** a season whose catalog configuration has Legendary sets 1 to 5 and Mythic sets 1 to 4
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the main bosses of Mythic 4 to 1 and Legendary 5

#### Scenario: Without a catalog configuration the hits decide

- **GIVEN** a season the catalog has no configuration for, with main-boss hits on Legendary sets 1 to 3 only
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the bosses of Legendary 3, 2 and 1

#### Scenario: A pick includes the boss's primes

- **GIVEN** hits on Legendary Mortarion and on its left prime, and on Legendary Magnus
- **WHEN** a caller reads the summary with `bosses=<Mortarion>:Legendary&encounters=All`
- **THEN** the figures count the Mortarion and left-prime hits and none on Magnus

#### Scenario: Unknown filter value

- **WHEN** a caller sends `encounters=Minions`, or `bosses=Mortarion` without a rarity
- **THEN** the response is 400

### Requirement: The performance index has one definition

For a filter, an enemy SHALL be an encounter position: a `difficulty`, `set` and `encounterIndex` (0 the boss, 1 the left prime, 2 the right prime). Two slots with the same unit SHALL be two enemies. An enemy's guild average SHALL be the mean damage of every hit in the filter on it. A hit's ratio SHALL be its damage divided by its enemy's guild average. A player's `pi` SHALL be the mean of the ratios of their hits in the filter, and their per-enemy `pi` the mean over their hits on that enemy. An enemy whose guild average is 0 SHALL contribute no ratios. A player without hits in the filter SHALL have no `pi`.

#### Scenario: Worked example

- **GIVEN** a filter whose hits on Legendary Mortarion are A 120, A 80 and B 100, and on Mythic Mortarion A 300 and B 100
- **WHEN** the summary is computed
- **THEN** the guild averages are 100 and 200, A's ratios are 1.2, 0.8 and 1.5 with `pi` 1.1667, and B's are 1.0 and 0.5 with `pi` 0.75

#### Scenario: Two primes with the same unit

- **GIVEN** Mythic set 2 whose left and right primes are both Menhir, with hits on each
- **WHEN** a caller reads the summary with `encounters=All`
- **THEN** `enemies` has one Menhir at encounter index 1 and one at index 2, each with only its own side's hits

### Requirement: The summary's sections follow the effective level

The summary SHALL carry these sections, each null where the table says so:

| Section | Content | `Own` | `OwnAndAggregates` | `GuildAggregates` | `WholeGuild` |
|---|---|---|---|---|---|
| `totals` | season-wide, ignoring the filter: battle damage, battle hits, bombs, and battle kills of a main boss | null | guild | guild | guild |
| `enemies` | per enemy in the filter: hits, players, average damage, max damage, and up to five top hits | average only | guild | guild | guild |
| `loops` | season-wide, per loop and boss: battle hits on the boss and on each prime | null | guild | guild | guild |
| `comps` | per enemy in the filter and lineup: hits, players, average damage | null | guild | guild | guild |
| `players` | per player with hits in the filter: hits, damage, average and max damage, `pi`, and the same per enemy | own row | own row | null | every row |

Every per-enemy entry in `enemies`, `comps` and a player's `enemies` SHALL carry the enemy's `unitSetId`, `difficulty`, `set` and `encounterIndex`. "Average only" SHALL mean each enemy with its `averageDamage`, and `hits`, `players`, `maxDamage` and `topHits` null: an average compares, while a count, a maximum or a top hit is a guild total. `players`' guild averages and `pi` SHALL always be computed over every hit in the filter, whatever the level. A top hit SHALL carry `damage`, `units` and `player`; `player` SHALL be null for another player's hit below `WholeGuild` unless the guild's `privacy.showNames` is true (see `guild-raid-settings`) and the caller's claim is confirmed: at `GuildAggregates` it SHALL stay null. A lineup SHALL be the sorted hero ids and the Machine of War id of a hit. A lineup used by fewer distinct players on an enemy than the guild's `privacy.teamMinimumPlayers` (default 3) SHALL be left out of `comps`, and a top hit's `units` SHALL be null for such a lineup below `WholeGuild`, except on the caller's own hit. `None` SHALL answer 403 `guildRaidAccessDenied`.

#### Scenario: Member sees their place without others' rows

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read the summary
- **THEN** `players` holds only their own row, whose `pi` is measured against the whole guild, and `enemies` holds the guild's figures

#### Scenario: Others' top hits stay unnamed

- **GIVEN** a `OwnAndAggregates` caller and an enemy whose best hit is another player's
- **WHEN** they read the summary
- **THEN** that top hit has `player` null

#### Scenario: Rare lineup

- **GIVEN** a guild with the default `privacy` and a lineup on Legendary Mortarion used by two players
- **WHEN** any caller reads the summary
- **THEN** `comps` has no entry for it, and below `WholeGuild` another player's top hit with it has `units` null

#### Scenario: The guild lowers the team minimum and shows names

- **GIVEN** a guild whose `privacy` is `{ teamMinimumPlayers: 2, showNames: true }`, and that same lineup
- **WHEN** an `OwnAndAggregates` caller reads the summary
- **THEN** `comps` has an entry for it, and every top hit with it carries `units` and `player`

#### Scenario: Names need a confirmed claim

- **GIVEN** that same guild and lineup
- **WHEN** a `GuildAggregates` caller (an unconfirmed claim) reads the summary
- **THEN** every top hit with it carries `units`, and `player` is null on others' hits

#### Scenario: Own only

- **GIVEN** a verified Officer whose level is `Own`
- **WHEN** they read the summary
- **THEN** `players` is their own row with its `pi`, `enemies` carries only the guild's average per enemy, and `totals`, `loops` and `comps` are null

### Requirement: Aggregates are not retained

The summary SHALL be computed from stored hits at read time. No ranking, PI, token summary or comp figure SHALL be stored. The API and the web SHALL produce the same numbers on the same fixtures.

#### Scenario: New hits change the summary

- **GIVEN** a refresh that stored new hits of the live season
- **WHEN** a caller reads that season's summary
- **THEN** the figures include those hits

### Requirement: The newest stored season can be read as `latest`

The `{season}` segment of `GET guild/raid/seasons/{season}/hits` and `GET guild/raid/seasons/{season}/summary` SHALL accept a season number or `latest`, read case-insensitively. For these reads `latest` SHALL mean the newest season the caller's guild stored with at least one hit, battle or bomb, else the newest stored season, live or final, so a season that has only just started does not open empty. A guild with no stored season SHALL answer 404 `guildRaidSeasonNotFound` for `latest`, as for an unknown number. Any other value SHALL answer 400. Both responses SHALL carry `season`, the number they answered for.

#### Scenario: First visit

- **GIVEN** a guild that stored seasons 113 (final) and 114 (live), both with hits
- **WHEN** a verified Member reads `GET guild/raid/seasons/latest/summary`
- **THEN** the response is season 114's summary with `season` 114, and `seasons` lists 114 and 113

#### Scenario: A new season without hits

- **GIVEN** a guild with hits in season 114 and a stored season 115 without any
- **WHEN** a caller reads the summary or hits for `latest`
- **THEN** both answer season 114, and `seasons` still lists 115 first

#### Scenario: Nothing stored yet

- **GIVEN** a registered guild with no stored season
- **WHEN** a caller reads `latest`
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: Malformed season

- **WHEN** a caller reads `GET guild/raid/seasons/newest/summary`
- **THEN** the response is 400

### Requirement: Encounters carry their place in the fight order

Each `enemies` entry SHALL carry `bossId` (the boss of its set, as the filter resolves it; the entry's own `unitSetId` for a main boss), `set` and `encounterIndex` (0 boss, 1 left prime, 2 right prime). Each `availableBosses` pair SHALL carry `set`. Where the same unit set and difficulty appear in more than one set, the lowest set SHALL be used. Fight order SHALL be difficulty, then set, then encounter index, and `enemies` SHALL be sorted in it. The web needs no catalog lookup to order or group encounters.

#### Scenario: A prime under its boss

- **GIVEN** Legendary set 2 is `guildBossAvatarMagnus` with hits on it and on its left prime
- **WHEN** a caller reads the summary with `encounters=All`
- **THEN** the prime's entry has `bossId` `guildBossAvatarMagnus`, `set` 2 and `encounterIndex` 1, and follows the boss's entry

### Requirement: The summary carries the filter's overall figures

The summary SHALL carry `overall`: the same shape as an `enemies` entry without its identity fields, computed over every hit in the filter. That is `hits`, `players`, `averageDamage`, `maxDamage` and up to five `topHits`, under the same rules per level as `enemies`: average only at `Own`, null at `None`. `averageDamage` SHALL be the mean damage of every hit in the filter, not a mean of the per-enemy averages.

#### Scenario: All encounters

- **GIVEN** a filter matching 3 hits of 100, 200 and 600 by two players on two enemies
- **WHEN** a `WholeGuild` caller reads the summary
- **THEN** `overall` has `hits` 3, `players` 2, `averageDamage` 300 and `maxDamage` 600

### Requirement: Loops carry outcomes, bombs, members, HP and times

Each `loops` row (one loop, one boss: its difficulty and set) SHALL carry, besides `loop`, `unitSetId`, `difficulty`, `set`, `bossHits`, `leftPrimeHits` and `rightPrimeHits`:

| Field | Type | Derivation from the loop's hits on the boss (encounter index 0) and its primes (1 and 2) |
|---|---|---|
| `bossOutcome`, `leftPrimeOutcome`, `rightPrimeOutcome` | `Killed` \| `Alive` \| `Skipped` \| `NotStarted` | per encounter, below |
| `bombs` | int | bomb hits on the three encounters |
| `members` | int | distinct players with any hit, battle or bomb, on the three encounters |
| `bossRemainingHp` | int, nullable | the lowest remaining HP reported by a hit on the boss; null without one |
| `bossMaximumHp` | int, nullable | the highest maximum HP reported by a hit on the boss; null without one |
| `firstHitAt`, `lastHitAt` | timestamp | completion time of the earliest and latest hit, battle or bomb, on the three encounters |

An encounter's outcome SHALL be `Killed` when a hit on it, battle or bomb, left it at 0 HP; else `Alive` when it has hits; else, for a prime, `Skipped` when the boss has a hit in the loop; else `NotStarted`. Rows keep V1's loop rule and remain season-wide, ignoring the filter, with the same visibility per level as `loops` today (null at `Own`).

Assumptions: a prime is optional, so a boss can be hit while a prime has none; bombs spend no raid token, so they count in `bombs` and `members` but never in the `*Hits` token counts.

#### Scenario: Worked example

- **GIVEN** loop 1 at Legendary set 2, `guildBossAvatarMagnus`, with: player A two battle hits on the left prime (index 1), the second leaving it at 0 HP; player B one bomb on the boss leaving 30,100,000 of 37,500,000 HP; player C one battle hit on the boss leaving 21,400,000 HP; no hit on the right prime; first hit at 10:00, last at 14:05
- **WHEN** a `OwnAndAggregates` caller reads the summary
- **THEN** that row has `bossHits` 1, `leftPrimeHits` 2, `rightPrimeHits` 0, `leftPrimeOutcome` `Killed`, `bossOutcome` `Alive`, `rightPrimeOutcome` `Skipped`, `bombs` 1, `members` 3, `bossRemainingHp` 21,400,000, `bossMaximumHp` 37,500,000, `firstHitAt` 10:00 and `lastHitAt` 14:05

#### Scenario: Primes before the boss

- **GIVEN** a loop row where only the right prime has hits, none of them a kill
- **WHEN** the summary is read
- **THEN** `rightPrimeOutcome` is `Alive`, and `bossOutcome` and `leftPrimeOutcome` are `NotStarted`

### Requirement: A Whole guild caller can exclude players from the filter

The hits and summary reads SHALL accept `excludedPlayers`: guild player ids (the `playerId` a response names), one per value or comma-separated. Hits by an excluded player SHALL be dropped before the filter's figures are computed, so `enemies`, `overall`, `comps`, `players` and every `pi` and guild average SHALL be computed as if those hits did not exist, and the hits read SHALL leave them out. `totals`, `loops`, `availableBosses` and the automatic boss pick SHALL ignore the exclusion. An id that is a well-formed UUID but names no player with a hit in the season SHALL exclude nothing. A malformed id, or more than 100 distinct ids, SHALL answer 400. A non-empty `excludedPlayers` from a caller the read allows but whose effective level is not `WholeGuild` SHALL answer 400, whatever the ids, so a caller below `WholeGuild` cannot read another player's damage from the change in an average. Malformed filter values, a malformed id included, SHALL answer 400 before access is checked; otherwise a caller the read does not allow SHALL get the read's 403, with or without `excludedPlayers`. The applied `filter` SHALL echo `excludedPlayers` as the distinct ids sent, sorted; an empty list when none was sent.

#### Scenario: Excluding a player moves the guild average and PI

- **GIVEN** a filter whose hits on Legendary Mortarion are A 120, A 80, B 100 and C 40
- **WHEN** a `WholeGuild` caller reads the summary with `excludedPlayers=<C>`
- **THEN** the guild average on Legendary Mortarion is (120 + 80 + 100) ÷ 3 = 100, A's ratios are 1.2 and 0.8 with `pi` 1.0, B's ratio is 1.0 with `pi` 1.0, `players` has no row for C, and `filter.excludedPlayers` is `[<C>]`

#### Scenario: Without the exclusion

- **GIVEN** the same hits
- **WHEN** a `WholeGuild` caller reads the summary without `excludedPlayers`
- **THEN** the guild average is (120 + 80 + 100 + 40) ÷ 4 = 85, A's `pi` is (120 ÷ 85 + 80 ÷ 85) ÷ 2 = 1.1765, and `filter.excludedPlayers` is empty

#### Scenario: Season-wide sections ignore the exclusion

- **GIVEN** a season where C made 5 battle hits
- **WHEN** a `WholeGuild` caller reads the summary with `excludedPlayers=<C>`
- **THEN** `totals.battleHits` and `loops` still count C's hits

#### Scenario: The hits read leaves excluded hits out

- **WHEN** a `WholeGuild` caller reads hits with `excludedPlayers=<C>`
- **THEN** no returned hit has `player.playerId` C

#### Scenario: Below Whole guild

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read the summary or the hits with any non-empty `excludedPlayers`
- **THEN** the response is 400

#### Scenario: Malformed id

- **WHEN** a `WholeGuild` caller sends `excludedPlayers=kraken`
- **THEN** the response is 400

### Requirement: Player rows count their bombs

Each `players` row SHALL carry `bombs`: the number of the player's bomb hits that match the filter's boss pick and encounters, whatever its `damage` and `kills`, and that are not excluded. It SHALL follow the row's visibility: present on every row the level returns. A player whose only hits in the pick are bombs (or killing blows the filter leaves out) SHALL have no row: rows come from the filtered hits, and bombs are counted onto them.

#### Scenario: Battle filter still counts bombs

- **GIVEN** a Member with 16 battle hits and 3 bombs on the picked bosses, and 1 bomb on a boss outside the pick
- **WHEN** they read the summary with the default filter (`damage=Battle`)
- **THEN** their row has `hits` 16 and `bombs` 3

#### Scenario: Encounters filter applies to bombs

- **GIVEN** that Member's 3 bombs are 2 on main bosses and 1 on a prime
- **WHEN** they read the summary with `encounters=Boss`
- **THEN** their row has `bombs` 2
