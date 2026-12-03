## Purpose

Serves a guild's stored raid hits and the season aggregates the web's Guild Performance tabs need, computed in the API and limited by the caller's raid access level.

## ADDED Requirements

### Requirement: Seasons are read from what the guild stored

`{season}` in the endpoints below SHALL be a season number stored for the caller's guild, live or final. An unknown season SHALL answer 404 `guildRaidSeasonNotFound`. Both endpoints SHALL answer 404 for an unprovisioned profile and 409 `guildNotLinked` without a linked registered guild. They SHALL read only stored data and SHALL NOT call the Tacticus API. The summary response SHALL list `seasons`, every stored season of the guild as `{ season, final }`, newest first, at every level other than `None`.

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

- `bosses`: boss × rarity pairs to include, one per value, as `<bossId>:<difficulty>`; a pair covers that boss's encounters (the boss and its two primes) at that rarity. Default ("automatic"): every boss fought at the two highest rarities with a main-boss hit in the season, or every pair fought when there is no main-boss hit;
- `encounters`: `Boss`, `Primes` or `All`; default `Boss`;
- `damage`: `Battle`, `Bomb` or `All`; default `Battle`;
- `kills`: `Include` or `Exclude`; default `Exclude`. A kill is a hit that leaves the encounter at 0 HP.

A hit's boss SHALL be the main-boss unit set of its tier and set in the season's catalog configuration, else the `unitSetId` of a main-boss hit on the same difficulty and set in the season. A hit whose boss cannot be found SHALL match no pair. Enum values are read case-insensitively and returned in PascalCase, like every enum (see `openapi-contract`). An unknown value or a malformed pair SHALL answer 400; a well-formed pair the season never fought SHALL match nothing. The response SHALL echo the applied `filter`, with the defaults resolved: `bosses` as the pairs used, sorted by difficulty and boss id, and `automatic` true when no pair was sent.

At every level other than `None`, the summary SHALL list `availableBosses`: every boss × rarity pair with a hit in the season, whatever the filter, each `{ bossId, difficulty }`, sorted by difficulty and boss id.

#### Scenario: Defaults are V1's live rule

- **GIVEN** a season whose main-boss hits reach Epic, Legendary and Mythic
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is every boss fought at Legendary and Mythic, `automatic` is true, and the rest is `Boss`, `Battle` and `Exclude`

#### Scenario: A pick includes the boss's primes

- **GIVEN** hits on Legendary Mortarion and on its left prime, and on Legendary Magnus
- **WHEN** a caller reads the summary with `bosses=<Mortarion>:Legendary&encounters=All`
- **THEN** the figures count the Mortarion and left-prime hits and none on Magnus

#### Scenario: Unknown filter value

- **WHEN** a caller sends `encounters=Minions`, or `bosses=Mortarion` without a rarity
- **THEN** the response is 400

### Requirement: The performance index has one definition

For a filter, an enemy SHALL be a pair of `unitSetId` and `difficulty`. An enemy's guild average SHALL be the mean damage of every hit in the filter on it. A hit's ratio SHALL be its damage divided by its enemy's guild average. A player's `pi` SHALL be the mean of the ratios of their hits in the filter, and their per-enemy `pi` the mean over their hits on that enemy. An enemy whose guild average is 0 SHALL contribute no ratios. A player without hits in the filter SHALL have no `pi`.

#### Scenario: Worked example

- **GIVEN** a filter whose hits on Legendary Mortarion are A 120, A 80 and B 100, and on Mythic Mortarion A 300 and B 100
- **WHEN** the summary is computed
- **THEN** the guild averages are 100 and 200, A's ratios are 1.2, 0.8 and 1.5 with `pi` 1.1667, and B's are 1.0 and 0.5 with `pi` 0.75

### Requirement: The summary's sections follow the effective level

The summary SHALL carry these sections, each null where the table says so:

| Section | Content | `Own` | `OwnAndAggregates` | `GuildAggregates` | `WholeGuild` |
|---|---|---|---|---|---|
| `totals` | season-wide, ignoring the filter: battle damage, battle hits, bombs, and battle kills of a main boss | null | guild | guild | guild |
| `enemies` | per enemy in the filter: hits, players, average damage, max damage, and up to five top hits | average only | guild | guild | guild |
| `loops` | season-wide, per loop and boss: battle hits on the boss and on each prime | null | guild | guild | guild |
| `comps` | per enemy in the filter and lineup: hits, players, average damage | null | guild | guild | guild |
| `players` | per player with hits in the filter: hits, damage, average and max damage, `pi`, and the same per enemy | own row | own row | null | every row |

"Average only" SHALL mean each enemy with its `averageDamage`, and `hits`, `players`, `maxDamage` and `topHits` null: an average compares, while a count, a maximum or a top hit is a guild total. `players`' guild averages and `pi` SHALL always be computed over every hit in the filter, whatever the level. A top hit SHALL carry `damage`, `units` and `player`; `player` SHALL be null for another player's hit below `WholeGuild`. A lineup SHALL be the sorted hero ids and the Machine of War id of a hit. A lineup used by fewer than three distinct players on an enemy SHALL be left out of `comps`, and a top hit's `units` SHALL be null for such a lineup below `WholeGuild`. `None` SHALL answer 403 `guildRaidAccessDenied`.

#### Scenario: Member sees their place without others' rows

- **GIVEN** a verified Member of a guild with the default levels
- **WHEN** they read the summary
- **THEN** `players` holds only their own row, whose `pi` is measured against the whole guild, and `enemies` holds the guild's figures

#### Scenario: Others' top hits stay unnamed

- **GIVEN** a `OwnAndAggregates` caller and an enemy whose best hit is another player's
- **WHEN** they read the summary
- **THEN** that top hit has `player` null

#### Scenario: Rare lineup

- **GIVEN** a lineup on Legendary Mortarion used by two players
- **WHEN** any caller reads the summary
- **THEN** `comps` has no entry for it, and below `WholeGuild` a top hit with it has `units` null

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
