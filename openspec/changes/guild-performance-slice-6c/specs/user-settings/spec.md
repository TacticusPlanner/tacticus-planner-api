## MODIFIED Requirements

### Requirement: Players can keep their raid readiness from the guild

The user-settings `preferences` SHALL accept `GuildRaidHideReadiness`. While it is on, the player's raid tokens and bomb readiness SHALL NOT be shared with their guild; while it is off, which is the default for every profile including those whose settings predate it, they MAY be. It SHALL be saved like every other preference: an update whose `preferences` is null keeps the stored set. The guild readiness read SHALL honour it from the next read (see `guild-raid-readiness`).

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

#### Scenario: Opting out hides the figures from the guild

- **GIVEN** a verified guild member whose readiness a Leader can read
- **WHEN** the member turns `GuildRaidHideReadiness` on and the Leader reads readiness again
- **THEN** the member's row says `NotShared` and carries no tokens or bomb
