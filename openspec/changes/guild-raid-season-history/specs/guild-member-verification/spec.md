## ADDED Requirements

### Requirement: A roster save records the seasons Tacticus serves

Every roster save from a guild response (registration, `POST guild/sync` and the daily roster refresh) SHALL record the response's `guildRaidSeasons` for the guild, replacing what was recorded before. A save that stores nothing (the key answers for another guild, or the response is incomplete, rejected or unavailable) SHALL leave the recorded list unchanged. The list SHALL be used only to decide which past Guild Raid seasons can be loaded (see `guild-raid-season-history`). It SHALL NOT be returned by any endpoint.

#### Scenario: Sync records the list

- **WHEN** a sync's guild response lists seasons 112, 113, 114 and 115
- **THEN** those four seasons are recorded for the guild

#### Scenario: A failed refresh keeps the list

- **GIVEN** recorded seasons 112 to 115
- **WHEN** the daily roster refresh times out
- **THEN** seasons 112 to 115 stay recorded
