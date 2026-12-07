## ADDED Requirements

### Requirement: V1's unit tile view is copied onto the account

When the `legendaryEventPlans` part is selected, the import SHALL copy each V1 `viewPreferences.lreTileShowUnit*` boolean onto the account's `legendaryEventTileHidden` list (Icon→Portrait, RankBackground→RankShading, HealTraits→SupportTraits, the others by the same name): the part is hidden when V1 has `false`, shown when `true`. An absent or non-boolean key leaves its part unchanged; `lreTileShowUnitBias` is not read. Other settings, `preferences` included, SHALL be kept.

#### Scenario: Tile view copied

- **GIVEN** a V2 account with `GuildRaidHideReadiness` on and `Rarity` and `Relic` hidden
- **AND** V1 `viewPreferences` with `lreTileShowUnitName` false, `lreTileShowUnitRarity` true and `lreTileShowUnitRankBackground` false
- **WHEN** the `legendaryEventPlans` part is imported
- **THEN** the account's `legendaryEventTileHidden` is `Name`, `RankShading` and `Relic`
- **AND** its preferences are still `GuildRaidHideReadiness`

#### Scenario: Part not selected

- **WHEN** the import runs without `legendaryEventPlans` selected
- **THEN** the account's `legendaryEventTileHidden` is unchanged

### Requirement: A V1 tile view never hides both portrait and name

When V1 hides both the icon and the name, the import SHALL keep the portrait shown. A failed settings write SHALL NOT fail the `legendaryEventPlans` part.

#### Scenario: Both hidden in V1

- **GIVEN** V1 `viewPreferences` with `lreTileShowUnitIcon` and `lreTileShowUnitName` false
- **WHEN** the `legendaryEventPlans` part is imported
- **THEN** `legendaryEventTileHidden` lists `Name` but not `Portrait`
