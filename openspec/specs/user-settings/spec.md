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
