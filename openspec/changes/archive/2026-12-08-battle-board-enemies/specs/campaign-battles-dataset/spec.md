## ADDED Requirements

### Requirement: Campaign battles serve their enemy lineup

Each served campaign battle SHALL carry `enemyLineup`: one array per enemy team, in the order of the battle's `units` lists, leaving out teams that fight with the player (`playerTeams` 1). Each team lists one `{ id (string), ladderIndex (integer) }` per unit in the game's order, repeats kept: `id` is the NPC id and `ladderIndex` the 1-based row of its served stat ladder that the battle's `detailedEnemyTypes` resolve the unit to.

#### Scenario: Two enemy teams

- **WHEN** a client reads Octarius battle 45 (`campaign3` battle `45`)
- **THEN** its `enemyLineup` has two teams: 10 Black Templars led by the Ancient, then a Termagant and two Ripper Swarms, which the game starts on the board's two enemy teams of spawn point set 0 in that order

#### Scenario: One unit per entry

- **WHEN** a client reads Fall of Cadia battle 9 (`campaign2` battle `09`)
- **THEN** its single team lists 3 Lascannon entries, then 9 Guardsman entries
