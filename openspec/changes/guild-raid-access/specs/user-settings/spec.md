## ADDED Requirements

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
