## ADDED Requirements

### Requirement: Legendary Event battles serve their spawn point set

Each `lre-battles` record SHALL carry `spawnPointsSet` (integer): the battle's raw `SpawnPointsSet` in `battles/battleSets.json`, 0 when absent. With `mapId` it names the record and spawn set to read in `battle-boards`.

#### Scenario: A battle with no spawn set in the raw file

- **GIVEN** the raw battle `LE1_01` of `legendary_event_10_lane_1` has no `SpawnPointsSet`
- **WHEN** its served record is read
- **THEN** `spawnPointsSet` is 0
