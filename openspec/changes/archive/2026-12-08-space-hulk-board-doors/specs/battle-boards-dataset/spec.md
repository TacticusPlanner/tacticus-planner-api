## MODIFIED Requirements

### Requirement: Spawns say whether they are wave spawn points

Besides `team`, `column` and `row`, every spawn of a record's `spawnPointSets` SHALL carry `wave` (boolean): true for a wave spawn point, where the game spawns enemies during the battle instead of placing one at the start (the point's `SpawnPointType` is 10 or 11), false otherwise. Space Hulk points (`SpawnPointType` 12) are pre-placed and not wave spawn points.

#### Scenario: A Legendary Event board's wave spawn points

- **WHEN** a client reads the `LE1_01` record
- **THEN** its set 0 lists 5 team 0 spawns with `wave` false and 2 team 1 spawns with `wave` true

#### Scenario: Pre-placed enemy hexes

- **WHEN** a client reads the `C2_01` record
- **THEN** every spawn of its set 1 has `wave` false

#### Scenario: Space Hulk enemy hexes

- **WHEN** a client reads the `C6_04` record
- **THEN** no spawn of any set has `wave` true

## ADDED Requirements

### Requirement: Spawns say whether they are secondary

Every spawn SHALL carry `secondary` (boolean): true for a spare point the game does not fill at the start (its `SecondarySpawn` is not 0), false otherwise.

#### Scenario: A Space Hulk board's spare hexes

- **WHEN** a client reads set 2 of the `C6_04` record
- **THEN** 11 enemy spawns have `secondary` false and 9 have `secondary` true

### Requirement: Boards serve their Space Hulk doors

Every record SHALL carry `doors` (array, game order, empty when the board has none) from the board's `Doors`: each `{ column, row, triggers }`, where `column` and `row` are the door's hex and `triggers` the `{ column, row }` hexes that open it when a unit steps on one. The build SHALL fail, naming the board, when a door or trigger hex is off the grid.

#### Scenario: A Space Hulk board with one door

- **WHEN** a client reads the `C6_02` record
- **THEN** it has one door at (3, 4) opened from (3, 3) or (3, 5)

#### Scenario: A board without doors

- **WHEN** a client reads the `C2_01` record
- **THEN** its `doors` is empty
