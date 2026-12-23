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
