## MODIFIED Requirements

### Requirement: Guild reads may use the persisted role until the next sync

Guild reads SHALL be authorized from the persisted link and role without an upstream call. These reads are `GET guild`, `GET guild/raid-status`, the raid refresh, and `GET guild/raid/seasons/{season}/hits` and `/summary`, which are further limited by the caller's raid access level. A member who has departed or been demoted upstream MAY keep this access until the next guild sync revokes it. A profile SHALL be linked to at most one guild.

#### Scenario: Departed member before the next sync

- **GIVEN** a member removed from the guild upstream, before any guild sync has run
- **WHEN** they send `GET guild`
- **THEN** the response is 200 with the guild as last synchronized

#### Scenario: Demoted Officer before the next sync

- **GIVEN** a verified Officer of a guild whose Officer level is `WholeGuild` and Member level `Own`, demoted upstream to Member before any guild sync has run
- **WHEN** they read a season's hits
- **THEN** they receive every hit of that season, and after the next sync only their own
