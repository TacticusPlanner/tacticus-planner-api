## ADDED Requirements

### Requirement: Spawns say whether they are wave spawn points

Besides `team`, `column` and `row`, every spawn of a record's `spawnPointSets` SHALL carry `wave` (boolean): true for a wave spawn point, where the game spawns enemies during the battle instead of placing one at the start (the point's `SpawnPointType` is not 0 or its `SecondarySpawn` is not 0), false otherwise.

#### Scenario: A Legendary Event board's wave spawn points

- **WHEN** a client reads the `LE1_01` record
- **THEN** its set 0 lists 5 team 0 spawns with `wave` false and 2 team 1 spawns with `wave` true

#### Scenario: Pre-placed enemy hexes

- **WHEN** a client reads the `C2_01` record
- **THEN** every spawn of its set 1 has `wave` false
