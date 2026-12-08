## ADDED Requirements

### Requirement: Incursion battles serve their enemy lineup

Each Incursion battle SHALL carry `enemyLineup`: a single team listing one `{ id (string), ladderIndex (integer) }` per raw `npcId:level` enemy in the raw order, repeats kept, with `ladderIndex` the 1-based level the grouped `enemies` serve.

#### Scenario: Order and repeats kept

- **GIVEN** an Incursion battle whose raw enemies are `A:3`, `B:3`, `A:3`
- **WHEN** a client reads it
- **THEN** its `enemyLineup` is `[[A 3, B 3, A 3]]` while `enemies` stays `[A 3 x2, B 3 x1]`
