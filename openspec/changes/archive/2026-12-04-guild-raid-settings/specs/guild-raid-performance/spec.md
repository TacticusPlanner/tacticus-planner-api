## MODIFIED Requirements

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

### Requirement: Seasons are read from what the guild stored

`{season}` in the endpoints below SHALL be a season number stored for the caller's guild, live or final, or `latest` (see "The newest stored season can be read as `latest`"). An unknown season SHALL answer 404 `guildRaidSeasonNotFound`. Both endpoints SHALL answer 404 for an unprovisioned profile and 409 `guildNotLinked` without a linked registered guild. They SHALL read only stored data and SHALL NOT call the Tacticus API. The summary response SHALL list `seasons`, every stored season of the guild as `{ season, final }`, newest first, at every level other than `None`, including a newer season without hits.

#### Scenario: Season the guild never stored

- **WHEN** a verified Member requests season 90, which the guild has no hits for
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: No upstream call

- **WHEN** any caller reads hits or the summary
- **THEN** no request is made to the Tacticus API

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
