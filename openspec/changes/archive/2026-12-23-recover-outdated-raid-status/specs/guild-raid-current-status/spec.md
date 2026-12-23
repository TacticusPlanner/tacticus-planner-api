## RENAMED Requirements

- FROM: `### Requirement: A retained observation that cannot be projected is a bad-gateway response`
- TO: `### Requirement: A retained observation that cannot be projected counts as not observed`

## MODIFIED Requirements

### Requirement: A retained observation that cannot be projected counts as not observed

When the retained observation cannot be projected against the current game-catalog version, `GET /api/v1/guild/raid-status` SHALL return the same conflict response, `issueCode` and `detail` as for a guild with no observation yet. `POST /api/v1/guild/raid-status/refresh` SHALL return a service-unavailable response when such an observation is all it could return.

#### Scenario: Retained observation no longer resolves against the catalog

- **WHEN** `GET /raid-status` reads a retained observation whose season config or encounter data is no longer resolvable in the current game-catalog version
- **THEN** the endpoint returns the "no observation yet" conflict instead of an unhandled, empty or bad-gateway response

#### Scenario: A refresh replaces the outdated observation

- **GIVEN** a guild whose retained observation can no longer be projected
- **WHEN** `POST /refresh` succeeds
- **THEN** it returns the fresh status, and later reads return it too

#### Scenario: The outdated observation cannot be refreshed yet

- **GIVEN** a guild whose retained observation can no longer be projected
- **WHEN** `POST /refresh` arrives within the cooldown or Tacticus is unavailable
- **THEN** the endpoint returns service unavailable

### Requirement: The current position is derived from one canonical season sequence

The system SHALL resolve `seasonConfigId` against the served raid-boss catalog and use that config's ordered tiers, sets, encounters, and loop metadata as the canonical sequence. It SHALL select the latest main-boss observation by completion timestamp among those whose position and boss exist in that config; when there are main-boss observations and none does, the status cannot be projected. A living latest boss is current; a defeated latest boss advances to the next configured position. When no main-boss hit exists, the first configured position is current and its HP SHALL come from the selected catalog progression step.

For a position revisited by a configured loop, observations completed before the most recent main-boss defeat SHALL NOT be reused as the current boss or prime HP. Current tier/set, full HP, and modifier thresholds SHALL all be derived from the same selected catalog position. The endpoint SHALL NOT calculate or return a preview of the subsequent boss.

#### Scenario: Latest boss is still alive

- **WHEN** the latest main-boss observation has positive remaining HP
- **THEN** that observation's matching catalog position is current and its reported remaining/maximum HP are returned

#### Scenario: Latest boss was defeated

- **WHEN** the latest main-boss observation has zero remaining HP
- **THEN** the next configured position becomes current with `isUpcoming: true`, including configured loop behavior

#### Scenario: A loop revisits an earlier boss id

- **WHEN** the current configured position reuses a boss or prime unit-set id seen before the latest main-boss defeat
- **THEN** earlier-loop observations are ignored when calculating current HP and modifier progress

#### Scenario: Latest boss hit is on a moved boss

- **GIVEN** a game update moved the boss of the latest stored hit, and an earlier hit still fits the config
- **WHEN** status is projected
- **THEN** the current position comes from the earlier hit

### Requirement: The season that ended is read once more

When a successful refresh persists an active season higher than the season the guild last observed as active, that earlier season SHALL become the guild's ended season, replacing any previous one. While an ended season is set, a refresh that persisted an active season, even one whose status cannot be projected, SHALL request it by number once, with the stored key, at most once per hour per guild. Only the ended season SHALL be requested; seasons the guild never observed as active SHALL NOT be.

The ended season SHALL be cleared, and its season marked final, when a response for it carrying its own season number has been stored with at least one valid entry, or with none when no hits were stored for it and no entries were skipped. A third 404 for it SHALL clear it without marking it final. Any other failure SHALL leave it set. Stored hits SHALL be kept in every case.

Reading the ended season SHALL NOT change the guild's live observation, active season or refresh cooldown.

#### Scenario: First refresh of a new season

- **GIVEN** a guild that last observed season 113 as active
- **WHEN** a refresh first observes active season 114
- **THEN** season 113 is requested once after the live status is stored, and the season becomes final

#### Scenario: Gap between seasons

- **GIVEN** a guild that last observed season 113 as active
- **WHEN** a refresh observes no active season
- **THEN** season 113 is not requested yet

#### Scenario: Several seasons missed

- **GIVEN** a guild that last observed season 110 as active
- **WHEN** a refresh first observes active season 114
- **THEN** only season 110 is requested

#### Scenario: Retry after a failure

- **GIVEN** the read of season 113 timed out 20 minutes ago
- **WHEN** another refresh succeeds
- **THEN** season 113 is not requested again until an hour has passed

#### Scenario: Wrong season returned

- **WHEN** season 113 is requested and the response identifies season 114
- **THEN** nothing is stored from it and season 113 stays the ended season

#### Scenario: Suspicious empty response

- **GIVEN** 900 stored hits for season 113
- **WHEN** Tacticus returns season 113 with no entries
- **THEN** the hits are kept and season 113 stays the ended season

### Requirement: Ended-season hits are stored from their own data

A hit read from an ended season SHALL be stored with the season, tier, set, encounter, unit set, rarity, HP, damage, times and units reported by Tacticus, whether or not its position or season config exists in the current catalog. `progressionIndex` SHALL be the number in the hit's own unit id suffix, or null when there is none. The upstream tier SHALL be stored unchanged.

An entry with no player id, no completion time, no unit id, no unit before its suffix, a malformed unit id suffix, or negative HP SHALL be skipped and counted in the log. It SHALL NOT prevent the other entries from being stored. A response that cannot be read at all SHALL store nothing.

A hit read from an ended season SHALL match a stored hit of the same season when player, tier, set, encounter, encounter type, unit set, rarity, remaining and maximum HP, damage, damage type, start time and completion time are equal. A match SHALL NOT be stored again, even when the upstream config hash differs. Stored hits missing from the response SHALL be kept.

Live refresh SHALL skip and log a hit outside its season config, and SHALL reject the response when it has main-boss hits and none fits.

#### Scenario: The config changed during the season

- **GIVEN** a hit on `guildBossAvatarMortarion:3` at a position where today's config has another boss
- **WHEN** its ended season is read
- **THEN** the hit is stored with that unit set and `progressionIndex` 3

#### Scenario: Season was partly seen live

- **GIVEN** 900 hits stored during live refreshes
- **WHEN** the ended season returns 1,200 hits including those 900
- **THEN** the season holds 1,200 hits

#### Scenario: One malformed entry

- **WHEN** one of 1,200 entries has no completion time
- **THEN** 1,199 hits are stored

#### Scenario: Live response with a hit on a moved boss

- **WHEN** a live refresh returns one boss hit outside the season config and another that fits
- **THEN** the second is stored, the first is skipped, and the refresh succeeds
