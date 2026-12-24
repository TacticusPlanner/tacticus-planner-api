## ADDED Requirements

### Requirement: Players choose how raids are planned

The user-settings `preferences` SHALL accept `PlanCombineGoals` (every plan farms all goals' materials as one list instead of goal by goal) and `PlanFewerRaids` (among locations with equal energy per item, only the ones that take the fewest raids). Both are off by default and are saved like every other preference. The API SHALL only store them.

#### Scenario: Default plans by priority

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `preferences` contains neither `PlanCombineGoals` nor `PlanFewerRaids`

### Requirement: Players choose which raid locations plans may use

User settings SHALL carry `excludedRaidLocations`: pairs of a material (`Common`, `Uncommon`, `Rare`, `Epic`, `Legendary`, `Mythic` or `Shard`) and a campaign type (`Elite`, `Extremis`, `Standard`, `Mirror`, `Normal` or `Early`) that no plan may use. It lists each pair once, by material then campaign type, and is empty by default, so every location is allowed. An update whose `excludedRaidLocations` is null SHALL keep the stored list; an empty list SHALL allow every location again.

#### Scenario: Default allows every location

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `excludedRaidLocations` is empty

#### Scenario: Older client omits the locations

- **GIVEN** a profile that excludes `Epic` in `Mirror`
- **WHEN** an update with `excludedRaidLocations` null is saved
- **THEN** later reads still list `Epic` in `Mirror`
