## ADDED Requirements

### Requirement: Spawns say whether they are wave spawn points

Besides `team`, `column` and `row`, every spawn of a record's `spawnPointSets` SHALL carry `wave` (boolean): true for a wave spawn point, where the game spawns enemies during the battle instead of placing one at the start (the point's `SpawnPointType` is not 0 or its `SecondarySpawn` is not 0), false otherwise.

#### Scenario: A Legendary Event board's wave spawn points

- **WHEN** a client reads the `LE1_01` record
- **THEN** its set 0 lists 5 team 0 spawns with `wave` false and 2 team 1 spawns with `wave` true

#### Scenario: Pre-placed enemy hexes

- **WHEN** a client reads the `C2_01` record
- **THEN** every spawn of its set 1 has `wave` false

### Requirement: Boards serve their guild raid boss platforms

Every record SHALL carry `bossPlatforms` (array, game order, empty when the board has none) from the board's `BossPlatforms`: each `{ size, hexes, initial }`, where `size` is the boss's footprint in hexes, `hexes` the `{ column, row }` hexes it covers and `initial` true when the boss can start the battle there (`InitialSpawnPosition` is not 0).

#### Scenario: A Tervigon board

- **WHEN** a client reads the `GB_01` record
- **THEN** it has two initial 3-hex platforms, the first covering (2, 7), (2, 8) and (1, 8)

#### Scenario: A board without boss platforms

- **WHEN** a client reads the `C2_01` record
- **THEN** its `bossPlatforms` is empty

### Requirement: The build rejects broken boss platforms

The build SHALL fail, naming the board, when a boss platform has no tiles or a tile off the grid.

#### Scenario: A platform tile off the grid

- **WHEN** a board's boss platform lists a tile outside its grid
- **THEN** the build fails and names the board
