## ADDED Requirements

### Requirement: Levels past the game's ladder up to 65 are predicted

When the game's ladder ends below level 65, the served dataset SHALL add one rung per level up to 65, each `{ level, gold, salvage, badges, forgeBadges, components, predicted: true }`. Gold, badge and forge-badge amounts SHALL grow per level by the difference between the last two game rungs, at the last rung's rarities; salvage and components SHALL stay at the last rung's. Game rungs SHALL carry no `predicted`.

#### Scenario: The shipped ladder

- **WHEN** the dataset is served at datamine `v1.44.648.3152`
- **THEN** levels 2 to 60 come from the game, and levels 61 to 65 are predicted with gold 130,000 to 150,000, Mythic badges and forge badges 6 to 10, and 50 components

#### Scenario: The game ships the levels

- **WHEN** a datamine's ladder reaches level 65
- **THEN** no rung is predicted
