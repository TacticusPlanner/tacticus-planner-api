## ADDED Requirements

### Requirement: Campaign battles serve their boss

Every battle of the served `campaign-battles` dataset SHALL carry `boss` (string or null): the battle's `boss` in `battles/campaigns.json`, the unit the game shows on a boss battle's map node, and null when the battle has none. On storyline battles it is a character id; on campaign-event battles it is an NPC id.

#### Scenario: Indomitus boss battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** `I15` has `boss` `necroWarden` and `I14` has `boss` null

#### Scenario: Campaign-event boss battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** the Death Guard event's Standard node 30 has `boss` `deathBossMortarion`
