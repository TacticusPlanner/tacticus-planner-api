## MODIFIED Requirements

### Requirement: The summary is computed over a filter

`GET guild/raid/seasons/{season}/summary` SHALL accept a filter as query parameters:

- `bosses`: boss × rarity pairs to include, one per value, as `<bossId>:<difficulty>`; a pair covers that boss's encounters (the boss and its two primes) at that rarity. Default ("automatic"): the main bosses of the five highest sets, ordered by difficulty then set, both descending. The sets SHALL be those with a hit in the season whose boss is known, so a guild in the loop gets the loop and a guild below it gets the highest sets it fought. A season with no such hit SHALL get no pair: the automatic pick never falls back to the season's catalog configuration;
- `encounters`: `Boss`, `Primes` or `All`; default `All` (the boss and its primes);
- `damage`: `Battle`, `Bomb` or `All`; default `Battle`;
- `kills`: `Include` or `Exclude`; default `Exclude`. A kill is a hit that leaves the encounter at 0 HP.

A hit's boss SHALL be the main-boss unit set of its tier and set in the season's catalog configuration, else the `unitSetId` of a main-boss hit on the same difficulty and set in the season. A hit whose boss cannot be found SHALL match no pair. Enum values are read case-insensitively and returned in PascalCase, like every enum (see `openapi-contract`). An unknown value or a malformed pair SHALL answer 400; a well-formed pair the season never fought SHALL match nothing. The response SHALL echo the applied `filter`, with the defaults resolved: `bosses` as the pairs used, sorted by difficulty and boss id, and `automatic` true when no pair was sent.

At every level other than `None`, the summary SHALL list `availableBosses`: every boss × rarity pair with a hit in the season, whatever the filter, each `{ bossId, difficulty }`, sorted by difficulty and boss id.

#### Scenario: The automatic pick is the loop

- **GIVEN** a season whose catalog configuration has Legendary sets 1 to 5 and Mythic sets 1 to 3, and a guild with hits on every one of them
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the main bosses of Mythic 3, 2 and 1 and Legendary 5 and 4, `automatic` is true, and the rest is `All`, `Battle` and `Exclude`

#### Scenario: A guild below the loop gets the sets it fought

- **GIVEN** a season whose catalog configuration has Epic sets 1 to 5, Legendary sets 1 to 5 and Mythic sets 1 to 3, and a guild whose hits reach Legendary 3 only, its Legendary 3 hits all on a prime
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the main bosses of Legendary 3, 2 and 1 and Epic 5 and 4, the Legendary 3 boss taken from the catalog configuration

#### Scenario: A higher Mythic set moves the loop

- **GIVEN** a guild with hits on Legendary sets 1 to 5 and Mythic sets 1 to 4
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` is the main bosses of Mythic 4 to 1 and Legendary 5

#### Scenario: A season without hits has no automatic pick

- **GIVEN** a stored season with no hits yet, whose catalog configuration has Legendary sets 1 to 5 and Mythic sets 1 to 3
- **WHEN** a caller reads the summary without a filter
- **THEN** `filter.bosses` and `availableBosses` are empty and `automatic` is true, so the client can tell the season has no hits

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
