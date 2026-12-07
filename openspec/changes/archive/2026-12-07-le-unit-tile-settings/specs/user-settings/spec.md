## ADDED Requirements

### Requirement: Players choose what Legendary Event unit tiles show

User settings SHALL carry `legendaryEventTileHidden`, a list of the Legendary Event unit tile parts the player hides: `Portrait`, `Name`, `Rarity`, `Rank`, `RankShading`, `ActiveAbility`, `PassiveAbility`, `SupportTraits` or `Relic`. It is its own field, apart from `preferences`, and empty by default, so a tile shows every part. An update whose `legendaryEventTileHidden` is null SHALL keep the stored list, and an update that changes only `preferences` SHALL NOT touch it.

#### Scenario: Default shows every part

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `legendaryEventTileHidden` is empty

#### Scenario: Hiding the ability levels

- **WHEN** the profile sends an update whose `legendaryEventTileHidden` is `ActiveAbility` and `PassiveAbility`, with the current revision
- **THEN** later reads list both, `preferences` is unchanged and the revision advances by one

#### Scenario: Older client omits the tile parts

- **GIVEN** a profile whose `legendaryEventTileHidden` is `Name`
- **WHEN** an update with `legendaryEventTileHidden` null is saved
- **THEN** later reads still list `Name`
