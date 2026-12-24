## ADDED Requirements

### Requirement: The record carries the energy cap of each Power Level

The record SHALL carry `maxStaminaByPowerLevel`, the energy cap at each Power Level with level 1 first (the game's
`gameconfig/player.json` `powerLevelsConfig[].maxStamina`), while `maxStamina` stays the cap at level 1. An empty list, a
missing or non-positive cap, or a cap below the level before SHALL fail the load, naming the level.

#### Scenario: The energy cap at Power Level 62

- **WHEN** the dataset is served at datamine `v1.45.68.3243`
- **THEN** `maxStaminaByPowerLevel` has 100 entries, the first is 60, the 62nd is 147 and the last is 185

#### Scenario: A cap below the level before

- **WHEN** Power Level 2 has a lower cap than Power Level 1
- **THEN** the load fails and names Power Level 2
