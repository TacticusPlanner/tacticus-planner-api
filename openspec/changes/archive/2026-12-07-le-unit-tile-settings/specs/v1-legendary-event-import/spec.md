## ADDED Requirements

### Requirement: V1's unit tile view is copied onto the account

When the `legendaryEventPlans` part is selected, the import SHALL copy each V1 `viewPreferences.lreTileShowUnit*` boolean onto its `LegendaryEventTileHide*` preference (Icon→Portrait, RankBackground→RankShading, HealTraits→SupportTraits, the others by the same name): on when V1 has `false`, off when `true`. An absent or non-boolean key leaves its preference unchanged; `lreTileShowUnitBias` is not read. Other settings SHALL be kept.

#### Scenario: Tile view copied

- **GIVEN** a V2 account with `GuildRaidHideReadiness` and `LegendaryEventTileHideRarity` on
- **AND** V1 `viewPreferences` with `lreTileShowUnitName` false, `lreTileShowUnitRarity` true and `lreTileShowUnitRankBackground` false
- **WHEN** the `legendaryEventPlans` part is imported
- **THEN** the account's preferences are `GuildRaidHideReadiness`, `LegendaryEventTileHideName` and `LegendaryEventTileHideRankShading`

#### Scenario: Part not selected

- **WHEN** the import runs without `legendaryEventPlans` selected
- **THEN** the account's preferences are unchanged

### Requirement: A V1 tile view never hides both portrait and name

When V1 hides both the icon and the name, the import SHALL keep the portrait shown. A failed settings write SHALL NOT fail the `legendaryEventPlans` part.

#### Scenario: Both hidden in V1

- **GIVEN** V1 `viewPreferences` with `lreTileShowUnitIcon` and `lreTileShowUnitName` false
- **WHEN** the `legendaryEventPlans` part is imported
- **THEN** `LegendaryEventTileHideName` is on and `LegendaryEventTileHidePortrait` is off
