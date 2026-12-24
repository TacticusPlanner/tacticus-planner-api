# Guild Raid Current Status Specification

## Purpose

Provides an authenticated, normalized view of a registered guild's current raid position so clients can show live boss context without consuming raw hit history.

## Requirements

### Requirement: Current Guild Raid status is scoped to a ready registered guild

The system SHALL expose an authenticated `GET /api/v1/guild/raid-status` endpoint. It SHALL use the caller's linked guild and that guild's stored encrypted API token without returning the token or another member's hit history.

The endpoint SHALL return conflict status when the caller has no linked registered guild, the guild has never completed synchronization, the guild has no usable stored token, or the guild has never had a successful Guild Raid status observation persisted. An unprovisioned profile SHALL receive a not-found response.

#### Scenario: Ready guild requests its status

- **WHEN** an authenticated caller belongs to a registered guild with a successful synchronization and usable stored token
- **THEN** the endpoint returns the normalized current Guild Raid status for that guild

#### Scenario: Guild access is not ready

- **WHEN** the caller is not linked to a registered and successfully synchronized guild
- **THEN** the endpoint returns a conflict response that identifies the missing prerequisite without exposing any guild credential

#### Scenario: Guild is ready but has no raid-status observation yet

- **WHEN** the caller's guild is registered, synchronized, and holds a usable token, but no Guild Raid status observation has ever been persisted for it
- **THEN** the endpoint returns a conflict response instead of performing an inline first upstream fetch

### Requirement: The endpoint returns a stable discriminated response

Both `GET /api/v1/guild/raid-status` and `POST /api/v1/guild/raid-status/refresh` SHALL return the same discriminated response on success. Every successful response SHALL contain:

- `state`: `active` or `noActiveSeason`;
- `observedAt`: UTC timestamp of the upstream observation represented by the payload;
- `freshness`: `fresh` or `stale`;
- `lastGuildSyncSucceededAt`: UTC timestamp from the registered guild;
- `season`: null for `noActiveSeason`, otherwise the active-season object.

An active-season object SHALL contain:

- `seasonNumber`: positive integer from the upstream response;
- `seasonConfigId`: stable id from the upstream response;
- `endsAt`: UTC timestamp when a matching explicitly-authored active event occurrence supplies one, otherwise null;
- `tierIndex`: zero-based non-negative catalog tier index;
- `setIndex`: zero-based non-negative set index within that tier;
- `setCount`: positive number of sets in the tier before any configured loop;
- `difficulty`: stable rarity string from the current boss observation/catalog progression;
- `boss`: current boss object;
- `primes`: ordered array of zero or more current support encounters.

A boss object SHALL contain `unitSetId` (string), `progressionIndex` (positive integer), `remainingHp` (non-negative integer), `maximumHp` (positive integer), and `isUpcoming` (boolean).

A prime object SHALL contain `encounterIndex`, `unitSetId`, `progressionIndex`, nullable integer `remainingHp` and `maximumHp`, plus an ordered `modifiers` array. Each modifier SHALL contain string `modifierId`, `type`, and `target`; nullable string `subtarget`; numeric `amount`; nullable integer `activationRemainingHp`; and nullable boolean `active`. `activationRemainingHp` and `active` SHALL both be null when the prime's maximum HP cannot be resolved.

The server SHALL send stable ids and structured values only. The client SHALL derive names, icons, localized modifier descriptions, and display labels.

#### Scenario: Active season is normalized

- **WHEN** the upstream response identifies an active season and its config resolves in the raid-boss catalog
- **THEN** the response contains the current position, boss HP, prime state, modifier thresholds, observation time, and guild-sync time in the declared shape

#### Scenario: No season is active

- **WHEN** the upstream source reports that no Guild Raid season is active
- **THEN** the endpoint returns `state: noActiveSeason`, `season: null`, and freshness metadata rather than an error or an invented season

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

### Requirement: Modifier progress is calculated against current prime HP

For each current prime, the system SHALL scale the encounter's authored `hpLost` thresholds to that prime's resolved maximum HP using the same proportional rule as the raid-boss catalog. A modifier is active when resolved HP lost is at least its scaled threshold. `activationRemainingHp` SHALL equal maximum HP minus the scaled HP-lost threshold.

When current prime maximum HP cannot be resolved, its HP and derived modifier activation values SHALL be null rather than estimated from a different encounter.

#### Scenario: Prime crosses a modifier threshold

- **WHEN** a prime with 1,000,000 maximum HP has lost enough HP to pass a modifier's scaled 250,000 HP-lost threshold
- **THEN** the modifier is returned as active with `activationRemainingHp: 750000`

#### Scenario: Prime HP is unknown

- **WHEN** neither a current observation nor the selected catalog progression provides the prime's maximum HP
- **THEN** the prime remains present with `remainingHp: null` and `maximumHp: null`, and every modifier has `activationRemainingHp: null` and `active: null`

### Requirement: Season timing uses explicit event occurrences only

The `guild-raid-season` catalog definition MAY be a `Fixed` recurrence, projected into the events calendar like any other `Fixed` definition (currently a 14-day interval, 13-day duration, anchored 2026-10-21T10:00:00Z). `endsAt` SHALL still be populated only from an explicitly authored `GuildRaidSeason` occurrence matching the active observation by `season` or `seasonConfigId`; projected placeholders carry no parameters and SHALL NOT be used for `endsAt`. The endpoint considers only the current game-catalog projection window and version. If no matching authored occurrence exists, `endsAt` SHALL be null while all other active status remains available.

#### Scenario: Explicit season end is available

- **WHEN** the current catalog version contains an active Guild Raid occurrence matching the observed season
- **THEN** its end timestamp is returned as `endsAt`

#### Scenario: Season end is not known

- **WHEN** no explicit matching occurrence exists, even though a projected Guild Raid placeholder covers the observation time
- **THEN** `endsAt` is null and the server does not derive a countdown from the projection

### Requirement: Successful Guild Raid observations are retained

The system SHALL retain each successful normalized Guild Raid observation by registered guild and upstream season so the same current-status projection remains available after an API process restart. It SHALL NOT retain credentials or derived rankings, performance scores, token summaries, or team recommendations as part of the observation. Repeated or overlapping refreshes of the same logical observation SHALL NOT create duplicate season or hit facts.

#### Scenario: Successful refresh persists source facts

- **WHEN** the upstream source returns an active season for a ready guild
- **THEN** a subsequent status read can reproduce that guild's observation after an API process restart without duplicating its season or hits

#### Scenario: No-active observation is persisted

- **WHEN** the upstream source successfully reports that no season is active
- **THEN** a subsequent status read can reproduce the no-active result and observation time without losing previously retained season observations

#### Scenario: Repeated refresh is idempotent

- **WHEN** the same upstream season and hits are observed again or overlapping API instances complete refresh
- **THEN** uniqueness constraints prevent duplicate season and hit facts while preserving one reproducible observation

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

### Requirement: Reading status never calls upstream; forced refresh is a separate cooldown-gated endpoint

`GET /api/v1/guild/raid-status` SHALL always return the latest persisted observation for the caller's guild and SHALL NOT call the upstream Guild Raid API, regardless of how old that observation is.

`POST /api/v1/guild/raid-status/refresh` SHALL perform the upstream call, persist a successful result, and return the same discriminated response. It SHALL be gated by a one-minute per-guild cooldown measured from the guild's last sync attempt, successful or failed; a request inside that window SHALL NOT call upstream and SHALL return the current persisted result instead of an error, unless no successful observation has ever been persisted for the guild, in which case it SHALL return a service-unavailable response without calling upstream. Concurrent refresh requests for the same guild within one API instance SHALL share one upstream operation regardless of the cooldown.

After persisting a successful observation, that operation MAY also read the season that ended (see below) and refresh the roster (see `guild-member-verification`). Their outcome SHALL NOT change the refresh response, and a failure of either SHALL NOT fail the refresh.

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

### Requirement: Refresh failures distinguish transient unavailability from rejected source data

When `POST /refresh` fails because of transient unavailability or timeout and a retained successful observation exists, the endpoint SHALL return that observation with `freshness: stale` and its original `observedAt`, including after a process restart. Without retained data, transient unavailability or timeout SHALL produce a service-unavailable response.

When Tacticus refuses the stored guild credential (upstream 400, 401 or 403), `POST /refresh` SHALL answer 422 `guildRaidTokenRejected`; when it returns response data that cannot be used, a bad-gateway response. Both apply even when retained status exists. A failed refresh or a successful no-active observation SHALL NOT delete previously retained active-season facts.

#### Scenario: Refresh fails with persisted retained data

- **WHEN** `POST /refresh` fails transiently and the guild has a previously persisted successful observation
- **THEN** that observation is returned with `freshness: stale`

#### Scenario: Refresh fails without usable retained data

- **WHEN** `POST /refresh` fails and no successful persisted observation exists
- **THEN** the endpoint returns the mapped upstream error and does not fabricate status

#### Scenario: Upstream credential is rejected while retained data exists

- **WHEN** `POST /refresh` is rejected because the guild credential is invalid and a successful observation was retained earlier
- **THEN** the endpoint returns 422 `guildRaidTokenRejected` and does not serve the retained observation as stale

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

### Requirement: Stored hits keep a partial player id

Every newly stored hit SHALL keep the last four characters of the player's Tacticus user id. A stored hit without them SHALL receive them when the same hit is stored again. The full id SHALL NOT be stored with a hit. Stored hits SHALL be kept until the guild's registration is deleted; deleting a Planner account SHALL NOT delete them.

#### Scenario: Former player stays recognizable

- **WHEN** a hit by a player no longer in the guild is stored
- **THEN** it is stored with the keyed hash and the last four characters of that player's id
