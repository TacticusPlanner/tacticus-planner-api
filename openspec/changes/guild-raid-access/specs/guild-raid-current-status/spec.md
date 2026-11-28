## MODIFIED Requirements

### Requirement: Current-user hit access is caller scoped

A server-side current-user hit read SHALL accept one guild raid season and the authenticated caller's linked Tacticus identity and SHALL return only that caller's hits in completion-time order. It SHALL NOT return or materialize another guild member's hits or participating units. This read SHALL remain server-side and SHALL NOT add raw hit history to the current-status response. `GET guild/raid-status` and its refresh SHALL never return another member's hits. Reading other members' hits SHALL go only through `guild-raid-performance`, limited by the caller's raid access level.

#### Scenario: Current user's hits are queried selectively

- **WHEN** a server-side consumer requests hits for the authenticated caller in one guild raid season
- **THEN** the read filters by that season and caller identity and returns only the requested projection for matching hits

#### Scenario: Other guild members have hits in the same season

- **WHEN** the current-user hit query runs for a season containing hits from multiple members
- **THEN** no other member's hit or unit rows are materialized or returned

#### Scenario: Whole-guild access does not widen the raid status

- **GIVEN** a caller whose raid access is `WholeGuild`
- **WHEN** they read `GET guild/raid-status`
- **THEN** the response carries no other member's hits
