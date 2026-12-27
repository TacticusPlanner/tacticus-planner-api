## ADDED Requirements

### Requirement: The record carries the Guild Raid damage tiers of each Power Level

The record SHALL carry `guildRaidDamageTiersByPowerLevel`: for each Power Level, level 1 first, the damage from which one
Guild Raid battle reaches each battle-end tier, lowest tier first (the game's `gameconfig/battles/guildBoss.json`
`battleEndTiers`, whose ranges of Power Levels are served level by level). Ranges that skip or repeat a Power Level, damage
that does not rise from 0, or a different number of tiers between levels SHALL fail the load, naming the Power Level.

#### Scenario: The damage tiers at Power Level 63

- **WHEN** the dataset is served at datamine `v1.45.68.3243`
- **THEN** the 63rd entry is `[0, 1, 52000, 173333, 346667, 520000]`

#### Scenario: A Power Level without damage tiers

- **WHEN** the ranges cover Power Levels 1 to 6 and then 8
- **THEN** the load fails and names Power Level 7
