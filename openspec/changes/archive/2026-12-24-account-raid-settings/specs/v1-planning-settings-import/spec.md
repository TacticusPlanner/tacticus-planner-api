## ADDED Requirements

### Requirement: The planning settings part carries over V1 raid order and locations

When `planningSettings` is imported, the import SHALL also replace the account's raid settings with V1's:

- farm order "By total materials" turns `PlanCombineGoals` on, "By goals priority" turns it off
- strategy "Least energy, fewest raid tickets" turns `PlanFewerRaids` on, any other strategy turns it off
- strategy "Custom" sets `excludedRaidLocations` to the campaign types V1's matrix leaves out for each upgrade rarity and for shards, any other strategy empties it

A value V1 has not saved SHALL keep the account's. V1's Mythic Shard row is not imported.

#### Scenario: Custom matrix

- **GIVEN** a V1 profile on "Custom" whose Epic row allows every type but Mirror
- **WHEN** the part is imported
- **THEN** `excludedRaidLocations` lists `Epic` in `Mirror`

#### Scenario: A saved matrix that V1 does not use

- **GIVEN** a V1 profile with a saved matrix whose strategy is "Least energy"
- **WHEN** the part is imported
- **THEN** `excludedRaidLocations` is empty

### Requirement: V1 strategies that raid more than the cheapest locations are reported

A V1 profile on "All locations" SHALL import like "Least energy" and report `Imported` with code `all_locations_not_supported`, also when its daily energy was adjusted.

V1's "Custom" raids every location its matrix allows, while plans here raid the cheapest of them. A V1 profile on "Custom" SHALL report `Imported` with code `custom_uses_least_energy`, also when its daily energy was adjusted.

#### Scenario: All locations

- **WHEN** the part is imported from a V1 profile on "All locations"
- **THEN** it reports `Imported` with code `all_locations_not_supported`

#### Scenario: Custom

- **WHEN** the part is imported from a V1 profile on "Custom"
- **THEN** it reports `Imported` with code `custom_uses_least_energy`
