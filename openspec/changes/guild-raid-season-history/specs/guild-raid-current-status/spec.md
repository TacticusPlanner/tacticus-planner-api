## MODIFIED Requirements

### Requirement: Reading status never calls upstream; forced refresh is a separate cooldown-gated endpoint

`GET /api/v1/guild/raid-status` SHALL always return the latest persisted observation for the caller's guild and SHALL NOT call the upstream Guild Raid API, regardless of how old that observation is.

`POST /api/v1/guild/raid-status/refresh` SHALL perform the upstream call, persist a successful result, and return the same discriminated response. It SHALL be gated by a one-minute per-guild cooldown measured from the guild's last sync attempt, successful or failed; a request inside that window SHALL NOT call upstream and SHALL return the current persisted result instead of an error, unless no successful observation has ever been persisted for the guild, in which case it SHALL return a service-unavailable response without calling upstream. Concurrent refresh requests for the same guild within one API instance SHALL share one upstream operation regardless of the cooldown.

After persisting a successful observation, that operation MAY also do any of these:

- read the season that ended (see below)
- summarise one season (see `guild-raid-season-history`)
- refresh the roster (see `guild-member-verification`)

Their outcome SHALL NOT change the refresh response, and a failure of any of them SHALL NOT fail the refresh.

#### Scenario: Read never triggers a sync

- **WHEN** any `GET` request arrives, fresh or long-stale
- **THEN** the response is served from the latest persisted observation and no upstream call is made

#### Scenario: Refresh within the cooldown reuses the last attempt

- **WHEN** a `POST /refresh` request arrives less than one minute after the guild's last sync attempt
- **THEN** the endpoint returns the current persisted result without calling upstream

#### Scenario: Refresh within the cooldown has no persisted result to reuse

- **WHEN** a `POST /refresh` request arrives less than one minute after the guild's last sync attempt and no successful observation has ever been persisted for the guild
- **THEN** the endpoint returns a service-unavailable response without calling upstream

#### Scenario: Manual and automatic refresh overlap

- **WHEN** multiple `POST /refresh` requests for the same guild require an upstream call concurrently
- **THEN** exactly one upstream current-status request runs and every caller receives its result

#### Scenario: Reading the ended season fails

- **WHEN** a refresh succeeds and the read of the season that ended answers 503
- **THEN** the refresh still returns its successful result

#### Scenario: Summarising a season fails

- **WHEN** a refresh succeeds and summarising a season fails to save
- **THEN** the refresh still returns its successful result and the season keeps its hits

### Requirement: The season that ended is read once more

When a successful refresh persists an active season higher than the season the guild last observed as active, that earlier season SHALL become the guild's ended season, replacing any previous one. While an ended season is set, a successful refresh that persisted an active season SHALL request it by number once, with the stored key, at most once per hour per guild. A refresh SHALL request only the ended season. Other past seasons SHALL be requested only when loaded (see `guild-raid-season-history`).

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
