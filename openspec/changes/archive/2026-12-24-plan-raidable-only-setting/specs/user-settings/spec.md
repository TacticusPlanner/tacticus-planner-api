## ADDED Requirements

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
