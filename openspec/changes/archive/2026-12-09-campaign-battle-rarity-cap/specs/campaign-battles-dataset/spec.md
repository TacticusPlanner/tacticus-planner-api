## ADDED Requirements

### Requirement: Campaign-event battles serve their rarity cap

Every battle of the served `campaign-battles` dataset SHALL carry `rarityCap` (string or null): for a campaign-event battle, its `rarity` in `liveEvents/campaignEvent.json`, the highest unit rarity the battle allows (`Common`, `Uncommon` or `Rare` on the Standard track, `Epic`, `Legendary` or `Mythic` on Extremis); null for every other battle. A rarity outside those six SHALL fail the compile.

#### Scenario: Blood Angels event sections

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** the Blood Angels event's Standard battles 01-11 have `rarityCap` `Common`, 12-22 `Uncommon` and 23-30 `Rare`, and its Extremis battles 01-11 `Epic`, 12-22 `Legendary` and 23-30 `Mythic`

#### Scenario: Storyline battles

- **WHEN** `campaign-battles` is served from datamine `v1.44.648.3152`
- **THEN** every Indomitus battle has `rarityCap` null
