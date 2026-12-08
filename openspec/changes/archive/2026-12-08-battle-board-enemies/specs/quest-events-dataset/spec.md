## ADDED Requirements

### Requirement: Quest battles serve their enemy lineup

Each quest battle SHALL carry `enemyLineup`: a single team listing one `{ id (string), ladderIndex (integer) }` per raw enemy in the raw order, repeats kept, with `ladderIndex` the enemy's `ProgressionIndex` (1 when absent), as the grouped `enemies` use it.

#### Scenario: Order and repeats kept

- **GIVEN** a quest battle whose raw enemies are A:2, B:1, A:2
- **WHEN** a client reads it
- **THEN** its `enemyLineup` is `[[A 2, B 1, A 2]]` while `enemies` stays `[A 2 x2, B 1 x1]`
