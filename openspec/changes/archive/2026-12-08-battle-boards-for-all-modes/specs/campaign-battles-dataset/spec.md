## ADDED Requirements

### Requirement: Campaign battles serve their board and spawn point set

Each served campaign battle SHALL carry `boardId` (string), the raw battle's `BoardId` in `battles/campaigns.json`, and `spawnPointsSet` (integer), its `SpawnPointsSet`, 0 when absent. Together they name the record and spawn set to read in `battle-boards`.

#### Scenario: A storyline battle's board

- **GIVEN** Indomitus battle 24 is on `C1_23` with `SpawnPointsSet` 1
- **WHEN** the served battle `I24` is read
- **THEN** `boardId` is `C1_23` and `spawnPointsSet` is 1
