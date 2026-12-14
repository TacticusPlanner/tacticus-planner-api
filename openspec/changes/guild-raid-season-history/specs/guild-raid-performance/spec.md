## MODIFIED Requirements

### Requirement: Seasons are read from what the guild stored

`{season}` in the endpoints below SHALL be a season number stored for the caller's guild, live or final, full or summarised, or `latest` (see "The newest stored season can be read as `latest`"). An unknown season, including one listed `NotLoaded`, SHALL answer 404 `guildRaidSeasonNotFound`. Both endpoints SHALL answer 404 for an unprovisioned profile and 409 `guildNotLinked` without a linked registered guild. They SHALL read only stored data and SHALL NOT call the Tacticus API.

The summary response SHALL list `seasons` at every level other than `None`, newest first. It SHALL include every stored season of the guild, including a newer season without hits, and every season the guild can load (see `guild-raid-season-history`). Each entry is `{ season, final, detail, startsAt, endsAt }`, where `detail` is:

- `Full` when its hits are stored
- `Summary` when only its summary is stored
- `NotLoaded` when it can be loaded but is not stored (`final` true)

#### Scenario: Season the guild never stored

- **WHEN** a verified Member requests season 90, which the guild has no hits for
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: A season that can be loaded

- **GIVEN** season 110 listed `NotLoaded`
- **WHEN** a Member requests its summary
- **THEN** the response is 404 `guildRaidSeasonNotFound`

#### Scenario: Seasons by detail

- **GIVEN** live season 115, full final season 114, summarised seasons 112 and 113, and loadable season 111
- **WHEN** a Member reads a summary
- **THEN** `seasons` lists 115 `Full` not final, 114 `Full`, 113 and 112 `Summary`, and 111 `NotLoaded`

#### Scenario: No upstream call

- **WHEN** any caller reads hits or the summary
- **THEN** no request is made to the Tacticus API

### Requirement: Aggregates are not retained

The summary SHALL be computed at read time: from stored hits for a `Full` season, and from its summary rows for a `Summary` season. No ranking, PI, average, token figure or comp figure SHALL be stored. The only stored aggregates SHALL be a season's summary rows and kept loops (see `guild-raid-season-history`). The API and the web SHALL produce the same numbers on the same fixtures.

#### Scenario: New hits change the summary

- **GIVEN** a refresh that stored new hits of the live season
- **WHEN** a caller reads that season's summary
- **THEN** the figures include those hits

## ADDED Requirements

### Requirement: A summarised season reads its figures from the summary

For a `Summary` season, the summary endpoint SHALL apply the same filter (boss picks, encounters, damage, kills, excluded players) and level shaping as for a `Full` season. It SHALL return, from the summary rows:

- `totals`
- `overall` (hits, players, average damage, max damage)
- `enemies` (hits, players, average damage, max damage)
- `players` (hits, bombs, damage, average damage, max damage, `pi`, and per-enemy hits, average damage, max damage and `pi`)
- the boss options and the automatic pick
- `comps`, from the rows' teams, with the same team minimum as for a `Full` season
- `loops`, as the season keeps them (see `guild-raid-season-history`), with the same level shaping as for a `Full` season

These SHALL equal what the season's hits gave before it was summarised.

Each `topHits` list SHALL hold, for its enemy or overall, the highest single hit of each player with a hit in the filter, highest first, up to 5 entries, with the same player and team shaping as for a `Full` season and the units of that hit. A player SHALL appear at most once in a list.

#### Scenario: The same figures after summarising

- **GIVEN** the worked example of "The performance index has one definition", stored as season 113
- **WHEN** season 113 is summarised and its summary read with the same filter
- **THEN** the guild averages, every ratio-derived `pi` and every player's hits, damage and max damage are unchanged

#### Scenario: Kills excluded

- **GIVEN** a summarised season where player A has a 300 kill hit and two non-kill hits totalling 200
- **WHEN** a Whole guild caller reads it with kills excluded
- **THEN** A has 2 hits and damage 200

#### Scenario: Comps and loops after summarising

- **GIVEN** a season whose summary a Whole guild caller read with a filter
- **WHEN** the season is summarised and its summary read with the same filter
- **THEN** `loops` and `comps` are unchanged, and each enemy's highest top hit has the same units

#### Scenario: Top hits from the summary

- **GIVEN** a summarised season where on Mythic Mortarion player A's hits were 900 and 850 and player B's best was 700
- **WHEN** a Whole guild caller reads its summary
- **THEN** that enemy's `topHits` are A 900 then B 700, each with the units of that hit

### Requirement: A summarised season has no hit list

`GET guild/raid/seasons/{season}/hits` for a `Summary` season SHALL answer 409 `guildRaidSeasonSummarized` after the access checks.

#### Scenario: Hits of a summarised season

- **GIVEN** season 112 with detail `Summary`
- **WHEN** a Whole guild caller reads its hits
- **THEN** the response is 409 `guildRaidSeasonSummarized`
