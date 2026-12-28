# user-settings Specification

## Purpose

Defines the account-wide user settings a profile persists and reads through the API, starting with the XP-book rarity preference the client uses to express a Rank or Ability goal's required-level XP need as a book equivalent.

## Requirements

### Requirement: User settings expose an XP-book rarity

The user-settings resource SHALL include an `xpBookRarity` value that is exactly one of `Common`, `Uncommon`, `Rare`, `Epic`, `Legendary`, or `Mythic`. The value is a stable id; the server SHALL NOT send display names or icons for it. A profile that has never chosen a value, including one whose stored settings predate this field, SHALL read as `Legendary`.

#### Scenario: New profile reads the default

- **WHEN** an authenticated profile with no stored settings requests its user settings
- **THEN** the response has `xpBookRarity` equal to `Legendary` alongside the existing `dailyEnergy` and `revision`

#### Scenario: Legacy stored settings read the default

- **WHEN** a profile's stored settings contain a `dailyEnergy` but no XP-book rarity
- **THEN** its response has that `dailyEnergy` and `xpBookRarity` equal to `Legendary`

### Requirement: XP-book rarity is saved with user settings

A user-settings update SHALL require `xpBookRarity` together with `dailyEnergy` and `revision`, and SHALL persist all supported values under the existing revision check. An update whose `xpBookRarity` is missing, empty, or not one of the six supported values SHALL be rejected as a validation error and SHALL NOT change stored settings or the revision. Values are read case-insensitively and returned in PascalCase, like every enum (see `openapi-contract`).

#### Scenario: Saving a supported rarity

- **WHEN** the profile submits an update with `xpBookRarity` equal to `Epic`, a supported `dailyEnergy`, and the current `revision`
- **THEN** the response and later reads return `Epic` and the revision advances by one

#### Scenario: Rejecting an unsupported rarity

- **WHEN** an update carries `xpBookRarity` equal to `Godly`, or omits it
- **THEN** the request is rejected as a bad request and stored settings and revision are unchanged

#### Scenario: Stale revision still conflicts

- **WHEN** an update with a valid `xpBookRarity` carries a revision that is not current
- **THEN** it is rejected as a conflict and nothing is stored

### Requirement: Players can keep their raid readiness from the guild

The user-settings `preferences` SHALL accept `GuildRaidHideReadiness`. While it is on, the player's raid tokens and bomb readiness SHALL NOT be shared with their guild; while it is off, which is the default for every profile including those whose settings predate it, they MAY be. It SHALL be saved like every other preference: an update whose `preferences` is null keeps the stored set. This change SHALL only store the choice: no endpoint shares raid readiness yet.

#### Scenario: Default shares readiness

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `preferences` does not contain `GuildRaidHideReadiness`

#### Scenario: Opting out

- **WHEN** the profile sends an update whose `preferences` contains `GuildRaidHideReadiness`, with the current revision
- **THEN** later reads list `GuildRaidHideReadiness` and the revision advances by one

#### Scenario: Older client omits preferences

- **GIVEN** a profile that opted out
- **WHEN** an update with `preferences` null is saved
- **THEN** later reads still list `GuildRaidHideReadiness`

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

### Requirement: Players can limit planning to raidable battles

The user-settings `preferences` SHALL accept `PlanRaidableOnly`. It SHALL be off by default for every profile, including those whose settings predate it, and SHALL be saved like every other preference: an update whose `preferences` is null keeps the stored set, and turning it on or off changes no other setting. The API SHALL only store the choice; it SHALL NOT change any other response.

#### Scenario: Default plans every reached battle

- **WHEN** a profile with no stored settings, or with settings saved before this preference existed, requests its user settings
- **THEN** `preferences` does not contain `PlanRaidableOnly`

#### Scenario: Turning it on

- **GIVEN** a profile whose `preferences` are `GuildRaidHideReadiness`
- **WHEN** it sends an update whose `preferences` are `GuildRaidHideReadiness` and `PlanRaidableOnly`, with the current revision
- **THEN** later reads list both, `dailyEnergy` and `xpBookRarity` are unchanged, and the revision advances by one

#### Scenario: Turning it off

- **GIVEN** a profile whose `preferences` contain `PlanRaidableOnly`
- **WHEN** it sends an update whose `preferences` leave it out, with the current revision
- **THEN** later reads do not list it

#### Scenario: Older client omits preferences

- **GIVEN** a profile whose `preferences` contain `PlanRaidableOnly`
- **WHEN** an update with `preferences` null is saved
- **THEN** later reads still list `PlanRaidableOnly`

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

### Requirement: Players can save the XP they earn

User settings SHALL carry `xpIncome` with two nullable parts, both null by default:

- `xpPerDay`: the XP a day the player typed. Zero counts no XP. Null leaves it to `calculator`, and the income is not known when that is null too.
- `calculator`: the player's answers in the XP income calculator. The API SHALL only store them: the client works out the XP, because part of it depends on the roster.

An update SHALL replace both parts together. An update whose `xpIncome` is null SHALL keep them. Amounts below zero or above what the calculator offers SHALL be rejected with 400.

#### Scenario: Default is not known

- **WHEN** a profile with no stored settings requests its user settings
- **THEN** `xpIncome` has null `xpPerDay` and null `calculator`

#### Scenario: A typed amount keeps the answers

- **WHEN** an update sends `xpPerDay` 25,000 with calculator answers
- **THEN** later reads return both

#### Scenario: Older client omits the income

- **GIVEN** a profile with saved calculator answers
- **WHEN** an update without `xpIncome` is saved
- **THEN** later reads still return the answers
