## ADDED Requirements

### Requirement: Raid encounters serve their spawn point set

Each served raid-boss `encounter` SHALL carry `spawnPointsSet` (integer): the raw encounter's `spawnPointsSet`, 0 when absent. With `boardId` it names the record and spawn set to read in `battle-boards`.

#### Scenario: An encounter with a spawn set

- **GIVEN** season config 1's third set's boss encounter is on `GB_03` with `spawnPointsSet` 1
- **WHEN** its served encounter is read
- **THEN** `boardId` is `GB_03` and `spawnPointsSet` is 1
