## ADDED Requirements

### Requirement: Incursion battles serve their spawn point set

Each Incursion tier battle SHALL carry `spawnPointsSet` (integer): the raw battle's `SpawnPointsSet` in `liveEvents/mowEvent.json`, 0 when absent. With `boardId` it names the record and spawn set to read in `battle-boards`.

#### Scenario: A battle's spawn set

- **GIVEN** the first tier's first battle is on `C5_03` with `SpawnPointsSet` 9
- **WHEN** its served battle is read
- **THEN** `boardId` is `C5_03` and `spawnPointsSet` is 9
