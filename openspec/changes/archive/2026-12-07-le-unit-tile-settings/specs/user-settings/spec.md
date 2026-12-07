## ADDED Requirements

### Requirement: Players choose what Legendary Event unit tiles show

The user-settings `preferences` SHALL accept nine Legendary Event tile flags: `LegendaryEventTileHide` followed by `Portrait`, `Name`, `Rarity`, `Rank`, `RankShading`, `ActiveAbility`, `PassiveAbility`, `SupportTraits` or `Relic`. Each is off by default, so a tile shows every part. They SHALL be saved like every other preference. The server only stores them; what a tile shows is the client's.

#### Scenario: Default shows every part

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `preferences` contains no `LegendaryEventTileHide*` value

#### Scenario: Hiding the ability levels

- **WHEN** the profile sends an update whose `preferences` contains `LegendaryEventTileHideActiveAbility` and `LegendaryEventTileHidePassiveAbility`, with the current revision
- **THEN** later reads list both and the revision advances by one
